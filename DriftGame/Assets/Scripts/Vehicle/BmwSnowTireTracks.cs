using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Real-time 3D sculpted snow tire tracks for all 4 BMW M5 F10 wheels (FL, FR, RL, RR):
    /// - Builds a true 5-column 3D cross-section mesh per wheel: outer feathered snow skirts, physically raised
    ///   displaced snow berm ridges on BOTH sides (piling higher on the outside edge during sideways drifts!),
    ///   and a lowered compacted snow/ice tire trough in the middle,
    /// - Renders all 4 wheels in a single zero-allocation world-space ring-buffered Mesh (1 draw call),
    /// - Pairs with SnowTireTrack.shader for parallax relief depth, Michelin winter tread lugs, and crystal glints.
    /// </summary>
    [DefaultExecutionOrder(105)]
    public sealed class BmwSnowTireTracks : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("Track Dimensions & 3D Snow Berm Relief")]
        [Tooltip("Front BMW M5 265mm tire + displaced side snow berms total width (meters).")]
        public float frontTrackWidth = 0.44f;
        [Tooltip("Rear BMW M5 295mm tire + displaced side snow berms total width (meters).")]
        public float rearTrackWidth = 0.50f;
        [Tooltip("Minimum distance moved by a wheel before stamping a new sculpted snow cross-section.")]
        public float minSegmentDistance = 0.28f;
        [Tooltip("Base height of the sunken trough floor above road mesh to avoid z-fighting.")]
        public float troughFloorLift = 0.008f;
        [Tooltip("Physical 3D height of the raised snow berm lips plowed beside the tire (meters).")]
        public float bermRidgeHeight = 0.022f;

        private const int WheelCount = 4;
        private const int Cols = 5; // 5-column sculpted 3D profile: outerL, bermL, troughCenter, bermR, outerR
        private const int QuadsAcross = Cols - 1;
        private const int SegsPerWheel = 280; // ~110-140m persistent 3D carved tracks per wheel (11,200 verts, 16-bit safe!)
        private const int TotalSegs = WheelCount * SegsPerWheel;
        private const int VertsPerSeg = Cols * 2;
        private const int IndicesPerSeg = QuadsAcross * 6;
        private const int FadeTailCount = 24;

        // Cross-section normalized offsets [-1..+1] and UVs [0..1] for the 5 columns
        private static readonly float[] ColPosNorm = { -1.00f, -0.66f, 0.00f, 0.66f, 1.00f };
        private static readonly float[] ColUvX     = {  0.00f,  0.17f, 0.50f, 0.83f, 1.00f };

        private struct WheelTrackState
        {
            public bool hasAnchor;
            public Vector3 prevContact;
            public Vector3 prevNormal;
            public Vector3[] prevRowVerts;
            public Vector3[] prevRowNormals;
            public Vector3 prevSideDir;
            public float prevDepth;
            public float prevSmear;
            public float prevBank;
            public float distanceMeters;
            public int headSeg;
            public int activeCount;
        }

        private WheelTrackState[] states;

        [System.NonSerialized] private GameObject tracksMeshGo;
        [System.NonSerialized] private Mesh trackMesh;
        [System.NonSerialized] private Material trackMat;

        [System.NonSerialized] private Vector3[] vertices;
        [System.NonSerialized] private Vector3[] normals;
        [System.NonSerialized] private Vector4[] tangents;
        [System.NonSerialized] private Vector2[] uvs;
        [System.NonSerialized] private Color32[] colors;
        [System.NonSerialized] private int[] indices;

        [System.NonSerialized] private Vector3[] scratchRowVerts;
        [System.NonSerialized] private Vector3[] scratchRowNormals;

        [System.NonSerialized] private bool meshDirty;
        [System.NonSerialized] private bool initialized;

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
            if (initialized && vertices != null && trackMesh != null && states != null && states.Length == WheelCount && states[0].prevRowVerts != null)
                return;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Shader trackShader = Shader.Find("DriftGame/SnowTireTrack");
            if (trackShader == null)
            {
                Debug.LogWarning("[BMW Winter Drift] Nie znaleziono shadera DriftGame/SnowTireTrack.");
                enabled = false;
                return;
            }

            // Clean up any stale mesh/world holder left over from an Editor Play-Mode hot-reload
            if (trackMesh != null) Destroy(trackMesh);
            if (trackMat != null) Destroy(trackMat);
            if (tracksMeshGo != null) Destroy(tracksMeshGo);
            var staleWorld = GameObject.Find("BMW_SnowTireTracks_World");
            if (staleWorld != null) Destroy(staleWorld);

            states = new WheelTrackState[WheelCount];
            for (int w = 0; w < WheelCount; w++)
            {
                states[w].prevRowVerts = new Vector3[Cols];
                states[w].prevRowNormals = new Vector3[Cols];
            }
            scratchRowVerts = new Vector3[Cols];
            scratchRowNormals = new Vector3[Cols];
            initialized = true;

            int vCount = TotalSegs * VertsPerSeg;
            vertices = new Vector3[vCount];
            normals  = new Vector3[vCount];
            tangents = new Vector4[vCount];
            uvs      = new Vector2[vCount];
            colors   = new Color32[vCount];
            indices  = new int[TotalSegs * IndicesPerSeg];

            for (int s = 0; s < TotalSegs; s++)
            {
                int vBase = s * VertsPerSeg;
                int iBase = s * IndicesPerSeg;

                for (int k = 0; k < VertsPerSeg; k++)
                {
                    normals[vBase + k] = Vector3.up;
                    tangents[vBase + k] = new Vector4(1f, 0f, 0f, 1f);
                    colors[vBase + k] = new Color32(0, 0, 0, 0);
                }

                // 4 quads across connecting prevRow [0..4] -> currRow [5..9] facing upward (+normal)
                for (int c = 0; c < QuadsAcross; c++)
                {
                    int p0 = vBase + c;
                    int p1 = vBase + c + 1;
                    int c0 = vBase + Cols + c;
                    int c1 = vBase + Cols + c + 1;
                    int idx = iBase + c * 6;

                    indices[idx + 0] = p0;
                    indices[idx + 1] = c0;
                    indices[idx + 2] = c1;
                    indices[idx + 3] = p0;
                    indices[idx + 4] = c1;
                    indices[idx + 5] = p1;
                }
            }

            trackMesh = new Mesh { name = "BMW_SnowTireTracks_3D_Mesh" };
            trackMesh.MarkDynamic();
            trackMesh.vertices = vertices;
            trackMesh.normals = normals;
            trackMesh.tangents = tangents;
            trackMesh.uv = uvs;
            trackMesh.colors32 = colors;
            trackMesh.SetTriangles(indices, 0, false);
            trackMesh.bounds = new Bounds(transform.position, new Vector3(450f, 120f, 450f));

            trackMat = new Material(trackShader) { name = "BMW_SnowTireTracks_Mat" };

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
            if (!initialized || vertices == null || trackMesh == null || states == null
                || states.Length < WheelCount || states[0].prevRowVerts == null || scratchRowVerts == null)
            {
                initialized = false;
                InitializeTireTracks();
                if (!initialized) return;
            }

            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (car == null || car.wheels == null) return;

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

        private void BuildSculptedProfileRow(
            Vector3 contactOnGround,
            Vector3 nrm,
            Vector3 sideDir,
            float halfW,
            float depth,
            float smear,
            float bank,
            float driftPushRight,
            Vector3[] outVerts,
            Vector3[] outNormals)
        {
            // During a sideways drift, snow piles notably higher on the pushed outer edge of the slide!
            float baseRidge = bermRidgeHeight * (0.72f + depth * 0.42f + bank * 0.55f);
            float leftRidgeH  = baseRidge * (1f + Mathf.Clamp01(-driftPushRight) * 0.55f);
            float rightRidgeH = baseRidge * (1f + Mathf.Clamp01( driftPushRight) * 0.55f);
            float skirtH      = troughFloorLift * 0.45f;
            float floorH      = troughFloorLift;

            outVerts[0] = contactOnGround + sideDir * (ColPosNorm[0] * halfW) + nrm * skirtH;
            outVerts[1] = contactOnGround + sideDir * (ColPosNorm[1] * halfW) + nrm * leftRidgeH;
            outVerts[2] = contactOnGround + sideDir * (ColPosNorm[2] * halfW) + nrm * floorH;
            outVerts[3] = contactOnGround + sideDir * (ColPosNorm[3] * halfW) + nrm * rightRidgeH;
            outVerts[4] = contactOnGround + sideDir * (ColPosNorm[4] * halfW) + nrm * skirtH;

            // Sculpted geometric vertex normals accentuate the outer snow mounds & inner beveled trench walls!
            float slopeTilt = 0.28f + smear * 0.14f + bank * 0.16f;
            outNormals[0] = nrm;
            outNormals[1] = (nrm - sideDir * (slopeTilt * 0.35f)).normalized;
            outNormals[2] = nrm;
            outNormals[3] = (nrm + sideDir * (slopeTilt * 0.35f)).normalized;
            outNormals[4] = nrm;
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
            Vector3 contact = w.contactPoint;

            // Break trail cleanly on respawn / teleport (> 3.5m single-frame jump)
            if (st.hasAnchor)
            {
                float jumpSqr = (contact - st.prevContact).sqrMagnitude;
                if (jumpSqr > 12.25f)
                {
                    st.hasAnchor = false;
                }
            }

            float slipAngleDeg = w.slipAngleRad * Mathf.Rad2Deg;
            float slipAngleNorm = Mathf.Clamp01(Mathf.Abs(slipAngleDeg) / 34f);
            float wheelSpinNorm = Mathf.Clamp01(Mathf.Abs(w.slipRatioLong) / 1.15f);
            float smear = Mathf.Clamp01(Mathf.Max(slipAngleNorm * 0.92f, wheelSpinNorm * 0.88f));
            float bank = Mathf.Clamp01(w.snowbankDepth);
            float depth = Mathf.Clamp01(0.56f + smear * 0.30f + bank * 0.36f);
            float driftPushRight = Mathf.Clamp(slipAngleDeg / 26f, -1f, 1f);

            float baseWidth = w.isFront ? frontTrackWidth : rearTrackWidth;
            // Organic world-space snow-depth meander breaks repetitive ruler width while drifts carve wider trenches!
            float organicWidthJitter = Mathf.Lerp(0.86f, 1.14f, Mathf.PerlinNoise(contact.x * 0.34f + wheelIdx * 3.7f, contact.z * 0.34f));
            float halfW = baseWidth * 0.5f * organicWidthJitter * (1f + slipAngleNorm * 0.42f + bank * 0.26f);

            if (!st.hasAnchor)
            {
                Vector3 fwdDir = Vector3.ProjectOnPlane(transform.forward, nrm);
                if (fwdDir.sqrMagnitude < 0.001f) fwdDir = Vector3.forward;
                fwdDir.Normalize();
                Vector3 rightDir = Vector3.Cross(nrm, fwdDir).normalized;

                st.hasAnchor = true;
                st.prevContact = contact;
                st.prevNormal = nrm;
                st.prevSideDir = rightDir;
                st.prevDepth = depth;
                st.prevSmear = smear;
                st.prevBank = bank;
                BuildSculptedProfileRow(contact, nrm, rightDir, halfW, depth, smear, bank, driftPushRight, st.prevRowVerts, st.prevRowNormals);
                return;
            }

            Vector3 delta = contact - st.prevContact;
            float dist = delta.magnitude;
            if (dist < minSegmentDistance) return;

            Vector3 travelDir = Vector3.ProjectOnPlane(delta, nrm);
            if (travelDir.sqrMagnitude < 0.0001f) return;
            travelDir.Normalize();

            Vector3 sideDir = Vector3.Cross(nrm, travelDir).normalized;
            // Prevent cross-section twist when reversing direction seamlessly!
            if (Vector3.Dot(sideDir, st.prevSideDir) < 0f)
            {
                for (int c = 0; c < Cols / 2; c++)
                {
                    int rev = Cols - 1 - c;
                    Vector3 tv = st.prevRowVerts[c]; st.prevRowVerts[c] = st.prevRowVerts[rev]; st.prevRowVerts[rev] = tv;
                    Vector3 tn = st.prevRowNormals[c]; st.prevRowNormals[c] = st.prevRowNormals[rev]; st.prevRowNormals[rev] = tn;
                }
            }

            BuildSculptedProfileRow(contact, nrm, sideDir, halfW, depth, smear, bank, driftPushRight, scratchRowVerts, scratchRowNormals);

            float prevDistM = st.distanceMeters;
            st.distanceMeters += dist;

            int globalSegIdx = wheelIdx * SegsPerWheel + st.headSeg;
            int vBase = globalSegIdx * VertsPerSeg;

            Vector4 tanPrev = new Vector4(st.prevSideDir.x, st.prevSideDir.y, st.prevSideDir.z, 1f);
            Vector4 tanCurr = new Vector4(sideDir.x, sideDir.y, sideDir.z, 1f);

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

            for (int c = 0; c < Cols; c++)
            {
                vertices[vBase + c]        = st.prevRowVerts[c];
                normals[vBase + c]         = st.prevRowNormals[c];
                tangents[vBase + c]        = tanPrev;
                uvs[vBase + c]             = new Vector2(ColUvX[c], prevDistM);
                colors[vBase + c]          = cPrev;

                vertices[vBase + Cols + c] = scratchRowVerts[c];
                normals[vBase + Cols + c]  = scratchRowNormals[c];
                tangents[vBase + Cols + c] = tanCurr;
                uvs[vBase + Cols + c]      = new Vector2(ColUvX[c], st.distanceMeters);
                colors[vBase + Cols + c]   = cCurr;
            }

            // Advance ring buffer & smoothly dissolve oldest tail segments
            st.headSeg = (st.headSeg + 1) % SegsPerWheel;
            if (st.activeCount < SegsPerWheel) st.activeCount++;

            if (st.activeCount >= SegsPerWheel - 1)
            {
                int wheelBase = wheelIdx * SegsPerWheel;
                for (int k = 0; k < FadeTailCount; k++)
                {
                    int tailSlot = (st.headSeg + k) % SegsPerWheel;
                    int tvBase = (wheelBase + tailSlot) * VertsPerSeg;
                    byte a0 = (byte)Mathf.RoundToInt((k / (float)FadeTailCount) * 255f);
                    byte a1 = (byte)Mathf.RoundToInt(((k + 1) / (float)FadeTailCount) * 255f);
                    for (int c = 0; c < Cols; c++)
                    {
                        colors[tvBase + c].a = a0;
                        colors[tvBase + Cols + c].a = a1;
                    }
                }
            }

            st.prevContact = contact;
            st.prevNormal = nrm;
            st.prevSideDir = sideDir;
            st.prevDepth = depth;
            st.prevSmear = smear;
            st.prevBank = bank;
            for (int c = 0; c < Cols; c++)
            {
                st.prevRowVerts[c] = scratchRowVerts[c];
                st.prevRowNormals[c] = scratchRowNormals[c];
            }

            meshDirty = true;
        }
    }
}
