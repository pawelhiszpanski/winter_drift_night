using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Procedural 3D hanging pine-tree air freshener ("choinka zapachowa") mounted directly beneath
    /// the BMW M5 F10 interior rear-view mirror. Simulates realistic 2-axis damped pendulum swing and
    /// elastic string twist driven by true car lateral/longitudinal accelerations, drift transitions,
    /// yaw centrifugal force, and snowbank jolts (inspired by RAVE34).
    /// </summary>
    [DefaultExecutionOrder(98)]
    public sealed class BmwMirrorAirFreshener : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("Dimensions (meters)")]
        public float cordLength = 0.036f;
        public float treeHeight = 0.088f;
        public float treeWidth = 0.058f;
        public float treeThickness = 0.0024f;
        [Tooltip("Resting yaw angle (deg) so the pine tree faces slightly toward the driver seat.")]
        public float restYawDeg = 16f;

        [Header("Pendulum Physics")]
        public float swingStiffness = 30f;
        public float swingDamping = 3.5f;
        public float lateralAccelScale = 1.30f;
        public float longitudinalAccelScale = 1.20f;
        public float maxRollDeg = 46f;
        public float maxPitchBackDeg = 42f;
        public float maxPitchForwardDeg = 28f;
        public float twistStiffness = 7.5f;
        public float twistDamping = 1.9f;

        private Rigidbody carRb;
        private Transform pendulumPivot;
        private Transform treeTwistTransform;
        private Renderer[] freshenerRenderers;

        private Mesh treeMesh;
        private Material treeMat;
        private Material cordMat;
        private Texture2D treeTex;

        private Vector3 prevFixedWorldVel;
        private Vector3 prevFixedAngVel;
        private bool hasPrevFixedState;
        private Vector3 fixedWorldPointAccel;
        private float fixedYawRateRad;

        private float rollDeg;
        private float rollVel;
        private float pitchDeg;
        private float pitchVel;
        private float twistDeg;
        private float twistVel;

        public Renderer[] Renderers => freshenerRenderers;

        private void Start()
        {
            InitializeAirFreshener();
        }

        private void OnDestroy()
        {
            if (treeTex != null) Destroy(treeTex);
            if (treeMat != null) Destroy(treeMat);
            if (cordMat != null) Destroy(cordMat);
            if (treeMesh != null) Destroy(treeMesh);
        }

        public void InitializeAirFreshener()
        {
            if (pendulumPivot != null) return;

            if (car == null) car = GetComponent<BmwSnowDriftController>();
            carRb = car != null ? car.GetComponent<Rigidbody>() : GetComponent<Rigidbody>();

            Vector3 mountLocalPos = FindMirrorBottomMountLocalPos();

            Transform parent = transform.Find("VisualRoot");
            if (parent == null) parent = transform;

            var pivotGo = new GameObject("BMW_MirrorAirFreshener_Pivot");
            pivotGo.transform.SetParent(parent, false);
            pivotGo.transform.localPosition = mountLocalPos;
            pivotGo.transform.localRotation = Quaternion.identity;
            pendulumPivot = pivotGo.transform;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            var rendList = new List<Renderer>(2);

            // 1. Thin matte dark hanging cord from mirror bezel down to tree eyelet
            var cordGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cordGo.name = "AirFreshener_Cord";
            Destroy(cordGo.GetComponent<Collider>());
            cordGo.transform.SetParent(pendulumPivot, false);
            cordGo.transform.localPosition = new Vector3(0f, -cordLength * 0.5f, 0f);
            cordGo.transform.localScale = new Vector3(0.0011f, cordLength * 0.52f, 0.0011f);

            cordMat = new Material(urpLit) { name = "BMW_AirFreshener_Cord_Mat" };
            cordMat.SetColor("_BaseColor", new Color(0.07f, 0.07f, 0.08f, 1f));
            cordMat.SetFloat("_Metallic", 0f);
            cordMat.SetFloat("_Smoothness", 0.12f);
            cordMat.SetShaderPassEnabled("MotionVectors", true);

            var cordMr = cordGo.GetComponent<MeshRenderer>();
            cordMr.sharedMaterial = cordMat;
            cordMr.shadowCastingMode = ShadowCastingMode.Off;
            cordMr.receiveShadows = false;
            cordMr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            rendList.Add(cordMr);

            // 2. Crisp 3D extruded Wunder-Baum / classic pine-tree silhouette hanging at cord end
            var treeGo = new GameObject("AirFreshener_PineTree");
            treeGo.transform.SetParent(pendulumPivot, false);
            treeGo.transform.localPosition = new Vector3(0f, -cordLength, 0f);
            treeGo.transform.localRotation = Quaternion.Euler(0f, restYawDeg, 0f);
            treeTwistTransform = treeGo.transform;

            treeMesh = BuildExtrudedPineTreeMesh(treeWidth, treeHeight, treeThickness);
            treeTex = BuildPineTreeCardboardTexture();

            treeMat = new Material(urpLit) { name = "BMW_AirFreshener_Pine_Mat" };
            treeMat.SetTexture("_BaseMap", treeTex);
            treeMat.SetColor("_BaseColor", Color.white);
            treeMat.SetFloat("_Metallic", 0f);
            treeMat.SetFloat("_Smoothness", 0.14f); // Authentic matte pressed felt-cardboard finish
            treeMat.SetFloat("_SpecularHighlights", 0f);
            treeMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            treeMat.SetShaderPassEnabled("MotionVectors", true);

            treeGo.AddComponent<MeshFilter>().sharedMesh = treeMesh;
            var treeMr = treeGo.AddComponent<MeshRenderer>();
            treeMr.sharedMaterial = treeMat;
            treeMr.shadowCastingMode = ShadowCastingMode.Off;
            treeMr.receiveShadows = false;
            treeMr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            rendList.Add(treeMr);

            freshenerRenderers = rendList.ToArray();
        }

        private void FixedUpdate()
        {
            if (carRb == null || pendulumPivot == null) return;

            float fdt = Mathf.Max(0.0005f, Time.fixedDeltaTime);
            Vector3 vel = carRb.linearVelocity;
            Vector3 omega = carRb.angularVelocity;

            if (hasPrevFixedState)
            {
                // Exact rigid-body acceleration at the mirror mount point: a_p = a_com + alpha x r + omega x (omega x r)
                // Computed in FixedUpdate so there is zero frame-rate aliasing / velocity-step jitter!
                Vector3 aCom = (vel - prevFixedWorldVel) / fdt;
                Vector3 alpha = (omega - prevFixedAngVel) / fdt;
                Vector3 rWorld = pendulumPivot.position - carRb.worldCenterOfMass;
                Vector3 aTangential = Vector3.Cross(alpha, rWorld);
                Vector3 aCentripetal = Vector3.Cross(omega, Vector3.Cross(omega, rWorld));
                Vector3 rawAccel = Vector3.ClampMagnitude(aCom + aTangential + aCentripetal, 28f);

                // Gentle low-pass to filter single-step collision spikes while keeping drift whips immediate
                fixedWorldPointAccel = Vector3.Lerp(fixedWorldPointAccel, rawAccel, 1f - Mathf.Exp(-16f * fdt));
            }

            prevFixedWorldVel = vel;
            prevFixedAngVel = omega;
            hasPrevFixedState = true;
            fixedYawRateRad = Vector3.Dot(omega, transform.up);
        }

        private void LateUpdate()
        {
            if (pendulumPivot == null) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.05f);

            // Transform true world gravity and inertial reaction (-a) into car local space:
            //   g_eff = g_world - a_point
            // - Forward acceleration (+aZ) -> gEffLocal.z < 0 (pulls tree BACKWARD toward cabin)
            // - Braking (-aZ)              -> gEffLocal.z > 0 (swings tree FORWARD toward windshield)
            // - Right turn (+aX)           -> gEffLocal.x < 0 (swings tree LEFT, outside the turn)
            // - Left turn (-aX)            -> gEffLocal.x > 0 (swings tree RIGHT, outside the turn)
            Vector3 gLocal = transform.InverseTransformDirection(Physics.gravity);
            Vector3 aLocal = transform.InverseTransformDirection(fixedWorldPointAccel);
            Vector3 gEffLocal = new Vector3(
                gLocal.x - aLocal.x * lateralAccelScale,
                gLocal.y - aLocal.y * 0.45f,
                gLocal.z - aLocal.z * longitudinalAccelScale);

            float downMag = Mathf.Max(2.5f, -gEffLocal.y);

            // Unity left-handed Euler(pitchDeg, 0, rollDeg) acting on hanging vector (0, -L, 0):
            //   Rx(+pitch) * (0, -L, 0) = (0, -L*cos(pitch), -L*sin(pitch))  -> +pitch swings BACKWARD (-Z)!
            //   Rz(+roll)  * (0, -L, 0) = (+L*sin(roll), -L*cos(roll), 0)    -> +roll swings RIGHT (+X)!
            float eqPitchDeg = Mathf.Atan2(-gEffLocal.z, downMag) * Mathf.Rad2Deg;
            float eqRollDeg  = Mathf.Atan2( gEffLocal.x, downMag) * Mathf.Rad2Deg;

            // Subtle snowbank bump jitter when hitting deep snowbanks at speed
            float bumpPitch = 0f;
            float bumpRoll = 0f;
            if (car != null && car.SnowbankImpactIntensity > 0.12f && car.SpeedKmh > 6f)
            {
                float t = Time.time;
                float s = car.SnowbankImpactIntensity;
                bumpRoll  = (Mathf.PerlinNoise(t * 15f, 3.7f) - 0.5f) * 18f * s;
                bumpPitch = (Mathf.PerlinNoise(7.1f, t * 15f) - 0.5f) * 12f * s;
            }

            float targetPitch = Mathf.Clamp(eqPitchDeg + bumpPitch, -maxPitchForwardDeg, maxPitchBackDeg);
            float targetRoll  = Mathf.Clamp(eqRollDeg  + bumpRoll,  -maxRollDeg, maxRollDeg);

            // Smooth under-damped pendulum integration (natural overshoot & settle on drift flicks)
            float rollAcc = (targetRoll - rollDeg) * swingStiffness - rollVel * swingDamping;
            rollVel += rollAcc * dt;
            rollDeg = Mathf.Clamp(rollDeg + rollVel * dt, -maxRollDeg * 1.15f, maxRollDeg * 1.15f);

            float pitchAcc = (targetPitch - pitchDeg) * swingStiffness - pitchVel * swingDamping;
            pitchVel += pitchAcc * dt;
            pitchDeg = Mathf.Clamp(pitchDeg + pitchVel * dt, -maxPitchForwardDeg * 1.10f, maxPitchBackDeg * 1.15f);

            // Subtle elastic cord twist excited by sideways swing motion & yaw rotation
            float twistExcitation = Mathf.Clamp(-rollVel * 0.14f - fixedYawRateRad * 16f, -90f, 90f);
            float twistAcc = (-twistDeg) * twistStiffness + twistExcitation - twistVel * twistDamping;
            twistVel += twistAcc * dt;
            twistDeg = Mathf.Clamp(twistDeg + twistVel * dt, -48f, 48f);

            pendulumPivot.localRotation = Quaternion.Euler(pitchDeg, 0f, rollDeg);
            if (treeTwistTransform != null)
                treeTwistTransform.localRotation = Quaternion.Euler(0f, restYawDeg + twistDeg, 0f);
        }

        private Vector3 FindMirrorBottomMountLocalPos()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.name.ToLowerInvariant().Contains("mirrormiddle")) continue;
                Bounds b = r.bounds;
                Vector3 worldAnchor = new Vector3(b.center.x, b.min.y, b.center.z);
                Vector3 localAnchor = transform.InverseTransformPoint(worldAnchor);
                // Tuck the string knot cleanly under the bottom bezel of the rear-view mirror housing
                return localAnchor + new Vector3(0f, -0.006f, 0.006f);
            }

            // Fallback matching BMW M5 F10 interior rear-view mirror bottom center
            return new Vector3(0f, 1.19f, 0.24f);
        }

        /// <summary>
        /// Builds a true 3D extruded 4-tier evergreen pine-tree air freshener mesh with verified
        /// left-handed outward winding on front (-Z), back (+Z), and 2.4mm cardboard perimeter walls
        /// (pivot at top eyelet y = 0, hanging down to -height).
        /// </summary>
        private static Mesh BuildExtrudedPineTreeMesh(float width, float height, float thickness)
        {
            // Clockwise 2D perimeter outline as viewed from -Z (driver looking forward: +X right, +Y up)
            Vector2[] outline =
            {
                new Vector2( 0.000f,  0.000f), // 0: Top tip
                new Vector2( 0.145f, -0.200f), // 1: Tier 1 outer R
                new Vector2( 0.068f, -0.185f), // 2: Tier 1 notch R
                new Vector2( 0.280f, -0.410f), // 3: Tier 2 outer R
                new Vector2( 0.145f, -0.390f), // 4: Tier 2 notch R
                new Vector2( 0.400f, -0.640f), // 5: Tier 3 outer R
                new Vector2( 0.220f, -0.615f), // 6: Tier 3 notch R
                new Vector2( 0.500f, -0.872f), // 7: Tier 4 outer R
                new Vector2( 0.115f, -0.855f), // 8: Trunk top R
                new Vector2( 0.115f, -1.000f), // 9: Trunk bottom R
                new Vector2(-0.115f, -1.000f), // 10: Trunk bottom L
                new Vector2(-0.115f, -0.855f), // 11: Trunk top L
                new Vector2(-0.500f, -0.872f), // 12: Tier 4 outer L
                new Vector2(-0.220f, -0.615f), // 13: Tier 3 notch L
                new Vector2(-0.400f, -0.640f), // 14: Tier 3 outer L
                new Vector2(-0.145f, -0.390f), // 15: Tier 2 notch L
                new Vector2(-0.280f, -0.410f), // 16: Tier 2 outer L
                new Vector2(-0.068f, -0.185f), // 17: Tier 1 notch L
                new Vector2(-0.145f, -0.200f), // 18: Tier 1 outer L
            };

            // Center spine points for 100% convex, non-overlapping triangulation of drooping pine boughs
            Vector2[] spine =
            {
                new Vector2(0f, -0.185f), // 19: C1
                new Vector2(0f, -0.390f), // 20: C2
                new Vector2(0f, -0.615f), // 21: C3
                new Vector2(0f, -0.855f), // 22: C4
            };

            int nOut = outline.Length;
            int nFace = nOut + spine.Length;
            var facePts = new Vector2[nFace];
            for (int i = 0; i < nOut; i++) facePts[i] = outline[i];
            for (int i = 0; i < spine.Length; i++) facePts[nOut + i] = spine[i];

            // Every triangle strictly CW when viewed from -Z (normal = Vector3.back toward driver!)
            int[] faceTris =
            {
                // Tier 1 crown
                0, 1, 19,    0, 19, 18,
                // Tier 2 boughs
                19, 2, 3,    19, 3, 20,    19, 20, 16,   19, 16, 17,
                // Tier 3 boughs
                20, 4, 5,    20, 5, 21,    20, 21, 14,   20, 14, 15,
                // Tier 4 lower boughs
                21, 6, 7,    21, 7, 22,    21, 22, 12,   21, 12, 13,
                // Rectangular trunk
                11, 8, 9,    11, 9, 10
            };

            float hz = thickness * 0.5f;
            var verts = new List<Vector3>(nFace * 2 + nOut * 4);
            var norms = new List<Vector3>(nFace * 2 + nOut * 4);
            var uvs   = new List<Vector2>(nFace * 2 + nOut * 4);
            var tris  = new List<int>(faceTris.Length * 2 + nOut * 6);

            // 1. Front face (-Z, facing driver)
            int frontBase = 0;
            for (int i = 0; i < nFace; i++)
            {
                verts.Add(new Vector3(facePts[i].x * width, facePts[i].y * height, -hz));
                norms.Add(Vector3.back);
                uvs.Add(new Vector2(facePts[i].x + 0.5f, 1f + facePts[i].y));
            }
            for (int i = 0; i < faceTris.Length; i += 3)
            {
                tris.Add(frontBase + faceTris[i]);
                tris.Add(frontBase + faceTris[i + 1]);
                tris.Add(frontBase + faceTris[i + 2]);
            }

            // 2. Back face (+Z, visible from windshield / exterior)
            int backBase = verts.Count;
            for (int i = 0; i < nFace; i++)
            {
                verts.Add(new Vector3(facePts[i].x * width, facePts[i].y * height, hz));
                norms.Add(Vector3.forward);
                uvs.Add(new Vector2(0.5f - facePts[i].x, 1f + facePts[i].y));
            }
            for (int i = 0; i < faceTris.Length; i += 3)
            {
                tris.Add(backBase + faceTris[i]);
                tris.Add(backBase + faceTris[i + 2]);
                tris.Add(backBase + faceTris[i + 1]);
            }

            // 3. Extruded 2.4mm cardboard side walls around outer perimeter (outward normals)
            for (int i = 0; i < nOut; i++)
            {
                int next = (i + 1) % nOut;
                Vector3 aF = new Vector3(outline[i].x * width, outline[i].y * height, -hz);
                Vector3 bF = new Vector3(outline[next].x * width, outline[next].y * height, -hz);
                Vector3 aB = new Vector3(aF.x, aF.y, hz);
                Vector3 bB = new Vector3(bF.x, bF.y, hz);

                Vector3 edge = bF - aF;
                Vector3 sideNrm = new Vector3(-edge.y, edge.x, 0f).normalized;

                int s = verts.Count;
                verts.Add(aF); norms.Add(sideNrm); uvs.Add(new Vector2(0.05f, 0.05f));
                verts.Add(bF); norms.Add(sideNrm); uvs.Add(new Vector2(0.05f, 0.05f));
                verts.Add(bB); norms.Add(sideNrm); uvs.Add(new Vector2(0.05f, 0.05f));
                verts.Add(aB); norms.Add(sideNrm); uvs.Add(new Vector2(0.05f, 0.05f));

                tris.Add(s); tris.Add(s + 2); tris.Add(s + 1);
                tris.Add(s); tris.Add(s + 3); tris.Add(s + 2);
            }

            var mesh = new Mesh { name = "BMW_MirrorAirFreshener_PineMesh" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Procedural pressed felt-paper "Black Ice / Midnight Pine" air freshener texture
        /// with subtle diagonal classic emblem band and organic matte paper grain.
        /// </summary>
        private static Texture2D BuildPineTreeCardboardTexture()
        {
            const int S = 256;
            var pixels = new Color32[S * S];

            for (int y = 0; y < S; y++)
            {
                float v = y / (float)(S - 1); // 0 = trunk bottom, 1 = top tip
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)(S - 1);

                    // Subtle felt-paper fiber noise
                    float grain = Mathf.PerlinNoise(u * 38f + 1.7f, v * 38f + 4.3f) * 0.14f
                                + Mathf.PerlinNoise(u * 96f, v * 96f) * 0.08f;

                    // Classic deep Royal Pine / Wunder-Baum evergreen felt palette (readable even in dark night cabin)
                    Color baseCol = Color.Lerp(
                        new Color(0.075f, 0.165f, 0.100f),
                        new Color(0.145f, 0.310f, 0.180f),
                        Mathf.Clamp01(v * 0.85f + grain));

                    // Classic subtle light-silver / frost-white diagonal emblem ribbon across center (like Wunder-Baum!)
                    float diag = (v - 0.36f) - (u - 0.50f) * 0.34f;
                    float band = 1f - Mathf.SmoothStep(0.042f, 0.052f, Mathf.Abs(diag));
                    float bandTrim = 1f - Mathf.SmoothStep(0.050f, 0.058f, Mathf.Abs(diag));
                    float withinWidth = 1f - Mathf.SmoothStep(0.28f, 0.32f, Mathf.Abs(u - 0.50f));
                    band *= withinWidth;
                    bandTrim = Mathf.Clamp01(bandTrim - band) * withinWidth;

                    // Subtle dark eyelet dot near top tip
                    float dEye = Vector2.Distance(new Vector2(u, v), new Vector2(0.50f, 0.90f));
                    float eyeHole = 1f - Mathf.SmoothStep(0.016f, 0.024f, dEye);

                    // Crisp classic tree trunk darkening below v < 0.145
                    float trunkMask = 1f - Mathf.SmoothStep(0.135f, 0.155f, v);
                    baseCol = Color.Lerp(baseCol, new Color(0.045f, 0.048f, 0.045f), trunkMask * 0.7f);

                    // Apply subtle frost-silver emblem stripe
                    Color ribbonCol = new Color(0.62f, 0.68f, 0.66f) * (0.90f + grain * 0.45f);
                    Color trimCol   = new Color(0.22f, 0.32f, 0.26f);
                    Color col = Color.Lerp(baseCol, trimCol, bandTrim * 0.8f);
                    col = Color.Lerp(col, ribbonCol, band * 0.82f);

                    // Embossed tiny dark text-like strokes along the ribbon so it reads realistically even close-up
                    if (band > 0.5f && Mathf.Abs(diag) < 0.018f)
                    {
                        float letterPulse = Mathf.Sin(u * 195f) * Mathf.Cos(diag * 220f);
                        if (letterPulse > 0.25f)
                            col *= 0.38f;
                    }

                    // Dark punched eyelet
                    col = Color.Lerp(col, new Color(0.015f, 0.015f, 0.018f), eyeHole);

                    pixels[y * S + x] = (Color32)col;
                }
            }

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "BMW_AirFreshener_PineTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }
    }
}
