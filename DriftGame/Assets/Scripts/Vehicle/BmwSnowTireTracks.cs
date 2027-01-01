using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Real-time persistent snow tire tracks for all 4 BMW M5 F10 wheels (FL, FR, RL, RR):
    /// - Conforms millimeter-by-millimeter to the snow road and 3D roadside snowbanks using live
    ///   suspension contact points & surface normals,
    /// - Renders all 4 wheels in a single zero-allocation world-space ring-buffered Mesh (1 draw call),
    /// - Dynamically widens and deepens tracks during sideways snow drifts, wheelspin, and snowbank entries,
    /// - Cleanly breaks tracks when a wheel leaves the ground or when respawning with [R].
    /// </summary>
    [DefaultExecutionOrder(105)]
    public sealed class BmwSnowTireTracks : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("Track Dimensions & Persistence")]
        [Tooltip("Front BMW M5 265mm tire snow track width including raised snow shoulders (meters).")]
        public float frontTrackWidth = 0.35f;
        [Tooltip("Rear BMW M5 295mm tire snow track width including raised snow shoulders (meters).")]
        public float rearTrackWidth = 0.40f;
        [Tooltip("Minimum distance moved by a wheel before stamping a new snow track quad.")]
        public float minSegmentDistance = 0.26f;
        [Tooltip("Vertical lift along road normal to sit flush above the snow without z-fighting.")]
        public float surfaceOffset = 0.012f;

        private const int WheelCount = 4;
        private const int SegsPerWheel = 420; // ~150-190m continuous tracks per wheel -> 6720 verts total (16-bit indices!)
        private const int TotalQuads = WheelCount * SegsPerWheel;
        private const int FadeTailCount = 26;

        private struct WheelTrackState
        {
            public bool hasAnchor;
            public Vector3 prevContact;
            public Vector3 prevNormal;
            public Vector3 prevLeft;
            public Vector3 prevRight;
            public float prevDepth;
            public float prevSmear;
            public float prevBank;
            public float distanceMeters;
            public int headQuad;
            public int activeCount;
        }

        private readonly WheelTrackState[] states = new WheelTrackState[WheelCount];

        private GameObject tracksMeshGo;
        private Mesh trackMesh;
        private Material trackMat;

        private Vector3[] vertices;
        private Vector3[] normals;
        private Vector4[] tangents;
        private Vector2[] uvs;
        private Color32[] colors;
        private int[] indices;

        private bool meshDirty;
        private bool initialized;

        private void Start()
        {
            InitializeTireTracks();
        }

        private void OnDestroy()
        {
            if (trackMesh != null) Destroy(trackMesh);
            if (trackMat != null) Destroy(trackMat);
            if (tracksMeshGo != null) Destroy(tracksMeshGo);
        }

        public void InitializeTireTracks()
        {
            if (initialized) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Shader trackShader = Shader.Find("DriftGame/SnowTireTrack");
            if (trackShader == null)
            {
                Debug.LogWarning("[BMW Winter Drift] Nie znaleziono shadera DriftGame/SnowTireTrack.");
                enabled = false;
                return;
            }

            int vCount = TotalQuads * 4;
            vertices = new Vector3[vCount];
            normals  = new Vector3[vCount];
            tangents = new Vector4[vCount];
            uvs      = new Vector2[vCount];
            colors   = new Color32[vCount];
            indices  = new int[TotalQuads * 6];

            for (int q = 0; q < TotalQuads; q++)
            {
                int v = q * 4;
                int idx = q * 6;
                normals[v] = normals[v + 1] = normals[v + 2] = normals[v + 3] = Vector3.up;
                tangents[v] = tangents[v + 1] = tangents[v + 2] = tangents[v + 3] = new Vector4(1f, 0f, 0f, 1f);
                colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = new Color32(0, 0, 0, 0);

                // CW facing upward (+normal): prevL(0) -> currL(2) -> currR(3) and prevL(0) -> currR(3) -> prevR(1)
                indices[idx + 0] = v + 0;
                indices[idx + 1] = v + 2;
                indices[idx + 2] = v + 3;
                indices[idx + 3] = v + 0;
                indices[idx + 4] = v + 3;
                indices[idx + 5] = v + 1;
            }

            trackMesh = new Mesh { name = "BMW_SnowTireTracks_Mesh" };
            trackMesh.MarkDynamic();
            trackMesh.vertices = vertices;
            trackMesh.normals = normals;
            trackMesh.tangents = tangents;
            trackMesh.uv = uvs;
            trackMesh.colors32 = colors;
            trackMesh.SetTriangles(indices, 0, false);
            trackMesh.bounds = new Bounds(transform.position, new Vector3(450f, 120f, 450f));

            trackMat = new Material(trackShader) { name = "BMW_SnowTireTracks_Mat" };

            // World-origin container so laid snow tracks stay locked to the snowy ground while the BMW moves!
            tracksMeshGo = new GameObject("BMW_SnowTireTracks_World");
            tracksMeshGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            tracksMeshGo.transform.localScale = Vector3.one;

            var mf = tracksMeshGo.AddComponent<MeshFilter>();
            mf.sharedMesh = trackMesh;
            var mr = tracksMeshGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = trackMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private void LateUpdate()
        {
            if (!initialized || car == null || car.wheels == null) return;

            int count = Mathf.Min(WheelCount, car.wheels.Length);
            for (int i = 0; i < count; i++)
            {
                UpdateSingleWheelTrack(i, car.wheels[i]);
            }

            if (meshDirty)
            {
                meshDirty = false;
                trackMesh.vertices = vertices;
                trackMesh.normals = normals;
                trackMesh.tangents = tangents;
                trackMesh.uv = uvs;
                trackMesh.colors32 = colors;
                trackMesh.bounds = new Bounds(transform.position, new Vector3(500f, 140f, 500f));
            }
        }

        private void UpdateSingleWheelTrack(int wheelIdx, BmwSnowDriftController.WheelAxlePoint w)
        {
            if (w == null) return;
            ref WheelTrackState st = ref states[wheelIdx];

            if (!w.isGrounded)
            {
                st.hasAnchor = false;
                return;
            }

            Vector3 nrm = w.hitNormal.sqrMagnitude > 0.25f ? w.hitNormal.normalized : Vector3.up;
            Vector3 contact = w.contactPoint + nrm * surfaceOffset;

            // Break trail cleanly on respawn / teleport (> 3.5m single-frame jump)
            if (st.hasAnchor)
            {
                float jumpSqr = (contact - st.prevContact).sqrMagnitude;
                if (jumpSqr > 12.25f)
                {
                    st.hasAnchor = false;
                }
            }

            float slipAngleNorm = Mathf.Clamp01(Mathf.Abs(w.slipAngleRad) * Mathf.Rad2Deg / 34f);
            float wheelSpinNorm = Mathf.Clamp01(Mathf.Abs(w.slipRatioLong) / 1.15f);
            float smear = Mathf.Clamp01(Mathf.Max(slipAngleNorm * 0.92f, wheelSpinNorm * 0.88f));
            float bank = Mathf.Clamp01(w.snowbankDepth);
            float depth = Mathf.Clamp01(0.56f + smear * 0.30f + bank * 0.32f);

            float baseWidth = w.isFront ? frontTrackWidth : rearTrackWidth;
            // Sideways drifts & snowbank dives carve noticeably wider plowed trenches!
            float halfW = baseWidth * 0.5f * (1f + slipAngleNorm * 0.44f + bank * 0.28f);

            if (!st.hasAnchor)
            {
                Vector3 fwdDir = Vector3.ProjectOnPlane(transform.forward, nrm);
                if (fwdDir.sqrMagnitude < 0.001f) fwdDir = Vector3.forward;
                fwdDir.Normalize();
                Vector3 rightDir = Vector3.Cross(nrm, fwdDir).normalized;

                st.hasAnchor = true;
                st.prevContact = contact;
                st.prevNormal = nrm;
                st.prevLeft = contact - rightDir * halfW;
                st.prevRight = contact + rightDir * halfW;
                st.prevDepth = depth;
                st.prevSmear = smear;
                st.prevBank = bank;
                return;
            }

            Vector3 delta = contact - st.prevContact;
            float dist = delta.magnitude;
            if (dist < minSegmentDistance) return;

            Vector3 travelDir = Vector3.ProjectOnPlane(delta, nrm);
            if (travelDir.sqrMagnitude < 0.0001f) return;
            travelDir.Normalize();

            Vector3 sideDir = Vector3.Cross(nrm, travelDir).normalized;
            // Prevent quad bowtie twist when switching seamlessly between forward and reverse driving!
            if (Vector3.Dot(sideDir, st.prevRight - st.prevLeft) < 0f)
            {
                Vector3 tmp = st.prevLeft;
                st.prevLeft = st.prevRight;
                st.prevRight = tmp;
            }
            Vector3 currLeft = contact - sideDir * halfW;
            Vector3 currRight = contact + sideDir * halfW;

            float prevDistM = st.distanceMeters;
            st.distanceMeters += dist;

            // Write quad into this wheel's dedicated ring slot
            int globalQuadIdx = wheelIdx * SegsPerWheel + st.headQuad;
            int v = globalQuadIdx * 4;

            vertices[v + 0] = st.prevLeft;
            vertices[v + 1] = st.prevRight;
            vertices[v + 2] = currLeft;
            vertices[v + 3] = currRight;

            normals[v + 0] = st.prevNormal;
            normals[v + 1] = st.prevNormal;
            normals[v + 2] = nrm;
            normals[v + 3] = nrm;

            Vector4 tan = new Vector4(sideDir.x, sideDir.y, sideDir.z, 1f);
            tangents[v + 0] = tan;
            tangents[v + 1] = tan;
            tangents[v + 2] = tan;
            tangents[v + 3] = tan;

            uvs[v + 0] = new Vector2(0f, prevDistM);
            uvs[v + 1] = new Vector2(1f, prevDistM);
            uvs[v + 2] = new Vector2(0f, st.distanceMeters);
            uvs[v + 3] = new Vector2(1f, st.distanceMeters);

            byte prevAlpha = st.activeCount == 0 ? (byte)0 : (byte)255;
            Color32 cPrev = new Color32(
                (byte)Mathf.RoundToInt(st.prevDepth * 255f),
                (byte)Mathf.RoundToInt(st.prevSmear * 255f),
                (byte)Mathf.RoundToInt(st.prevBank * 255f),
                prevAlpha);
            Color32 cCurr = new Color32(
                (byte)Mathf.RoundToInt(depth * 255f),
                (byte)Mathf.RoundToInt(smear * 255f),
                (byte)Mathf.RoundToInt(bank * 255f),
                255);

            colors[v + 0] = cPrev;
            colors[v + 1] = cPrev;
            colors[v + 2] = cCurr;
            colors[v + 3] = cCurr;

            // Advance ring buffer & smoothly fade the oldest tail segments so tracks never pop out abruptly!
            st.headQuad = (st.headQuad + 1) % SegsPerWheel;
            if (st.activeCount < SegsPerWheel) st.activeCount++;

            if (st.activeCount >= SegsPerWheel - 1)
            {
                int wheelBase = wheelIdx * SegsPerWheel;
                for (int k = 0; k < FadeTailCount; k++)
                {
                    int tailSlot = (st.headQuad + k) % SegsPerWheel;
                    int tv = (wheelBase + tailSlot) * 4;
                    byte a0 = (byte)Mathf.RoundToInt((k / (float)FadeTailCount) * 255f);
                    byte a1 = (byte)Mathf.RoundToInt(((k + 1) / (float)FadeTailCount) * 255f);
                    colors[tv + 0].a = a0;
                    colors[tv + 1].a = a0;
                    colors[tv + 2].a = a1;
                    colors[tv + 3].a = a1;
                }
            }

            st.prevContact = contact;
            st.prevNormal = nrm;
            st.prevLeft = currLeft;
            st.prevRight = currRight;
            st.prevDepth = depth;
            st.prevSmear = smear;
            st.prevBank = bank;

            meshDirty = true;
        }
    }
}
