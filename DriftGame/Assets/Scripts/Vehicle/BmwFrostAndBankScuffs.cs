using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Feature #10 (Exterior Winter Realism):
    /// 1) Progressive frost &amp; wind-streaked snow dusting accumulating on the BMW M5 hood, front/rear bumpers,
    ///    fenders, and roof as you drive through the blizzard or brush roadside snowbanks (can be shaken off in [ESC]!),
    /// 2) Sculpted crushed-snowbank scuff/dent marks stamped onto roadside zaspy wherever the BMW brushes or digs in.
    /// </summary>
    [DefaultExecutionOrder(108)]
    public sealed class BmwFrostAndBankScuffs : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Range(0f, 1f)]
        public float frostAmount = 0.08f;
        public float weatherIntensityMultiplier = 1.0f;

        private static readonly int FrostAmountId = Shader.PropertyToID("_FrostAmount");

        // Frost shell
        [System.NonSerialized] private GameObject frostShellGo;
        [System.NonSerialized] private Mesh frostShellMesh;
        [System.NonSerialized] private Material frostShellMat;

        // Snowbank impact scuff decals (ring buffer of 64 world-space quads in 1 draw call)
        private const int MaxScuffs = 64;
        [System.NonSerialized] private GameObject scuffWorldGo;
        [System.NonSerialized] private Mesh scuffMesh;
        [System.NonSerialized] private Material scuffMat;
        [System.NonSerialized] private Texture2D scuffTex;
        [System.NonSerialized] private Vector3[] sVerts;
        [System.NonSerialized] private Vector2[] sUvs;
        [System.NonSerialized] private Color32[] sCols;
        [System.NonSerialized] private int scuffHead;
        [System.NonSerialized] private float[] wheelScuffCooldown;
        [System.NonSerialized] private bool scuffDirty;
        [System.NonSerialized] private bool initialized;

        public float FrostAmount => frostAmount;

        private void Start()
        {
            InitializeFrostAndScuffs();
        }

        private void OnDestroy()
        {
            if (frostShellMesh != null) Destroy(frostShellMesh);
            if (frostShellMat != null) Destroy(frostShellMat);
            if (frostShellGo != null) Destroy(frostShellGo);
            if (scuffMesh != null) Destroy(scuffMesh);
            if (scuffMat != null) Destroy(scuffMat);
            if (scuffTex != null) Destroy(scuffTex);
            if (scuffWorldGo != null) Destroy(scuffWorldGo);
        }

        public void InitializeFrostAndScuffs()
        {
            if (initialized && frostShellMat != null && scuffMesh != null && sVerts != null) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();
            wheelScuffCooldown = new float[4];

            BuildConformalFrostShell();
            BuildSnowbankScuffPool();
        }

        public void ShakeOffSnow()
        {
            frostAmount = 0f;
            if (frostShellMat != null)
                frostShellMat.SetFloat(FrostAmountId, 0f);
        }

        private void BuildConformalFrostShell()
        {
            Transform visualRoot = transform.Find("VisualRoot");
            if (visualRoot == null) visualRoot = transform;

            Transform old = visualRoot.Find("BMW_WinterFrostShell");
            if (old != null) Destroy(old.gameObject);

            Shader frostShader = Shader.Find("DriftGame/BmwFrostOverlay");
            if (frostShader == null) return;

            var verts = new List<Vector3>(4096);
            var norms = new List<Vector3>(4096);
            var cols = new List<Color32>(4096);
            var tris = new List<int>(8192);

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                // Cover ALL exterior painted BMW M5 body panels uniformly (hood, roof, doors, fenders, side skirts, mirrors, trunk, wing, bumpers!)
                bool isExteriorBody =
                    n.Contains("cockpit_hooda_body")
                    || n.Contains("lod0_body_body")
                    || n.Contains("bumperfa_body")
                    || n.Contains("bumperra_body")
                    || n.Contains("trunk_body")
                    || n.Contains("skirtla_body")
                    || n.Contains("skirtra_body")
                    || n.Contains("mirrorl_body")
                    || n.Contains("mirrorr_body")
                    || n.Contains("winga_body");
                if (!isExteriorBody) continue;

                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;

                Mesh sm = mf.sharedMesh;
                Vector3[] sv = sm.vertices;
                int[] st = sm.triangles;
                Transform tf = r.transform;

                for (int t = 0; t + 2 < st.Length; t += 3)
                {
                    Vector3 a = visualRoot.InverseTransformPoint(tf.TransformPoint(sv[st[t]]));
                    Vector3 b = visualRoot.InverseTransformPoint(tf.TransformPoint(sv[st[t + 1]]));
                    Vector3 c = visualRoot.InverseTransformPoint(tf.TransformPoint(sv[st[t + 2]]));

                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    float area2 = cross.magnitude;
                    if (area2 < 1e-7f) continue;
                    Vector3 fn = cross / area2;

                    // Skip underside downward-facing chassis lip faces (underbody stays dark)
                    if (fn.y < -0.52f) continue;

                    Vector3 cent = (a + b + c) / 3f;
                    // Seamless whole-body winter snow & road-spray exposure:
                    // - Upward faces (hood, roof, trunk, upper fenders): strongest snow dusting (0.68..1.00)
                    // - Lower doors, side skirts, wheel arches, front & rear bumpers (kicked-up slush/snow spray): strong cohesive dusting (0.58..0.88)
                    // - Upper doors, pillars, side panels & mirrors: even wind-blown winter frost coating (0.48..0.68) so there is ZERO artificial patch boundary!
                    float upWeight = Mathf.Lerp(0.48f, 1.00f, Mathf.InverseLerp(0.05f, 0.85f, fn.y));
                    float roadSprayWeight = Mathf.InverseLerp(1.02f, 0.28f, cent.y) * 0.86f;
                    float noseWeight = (cent.z > 1.65f && fn.z > 0.15f) ? Mathf.Lerp(0.60f, 0.94f, fn.z) : 0f;
                    float rearKickWeight = (cent.z < -2.05f && fn.z < -0.15f) ? 0.82f : 0f;
                    float exposure = Mathf.Clamp01(Mathf.Max(upWeight, Mathf.Max(roadSprayWeight, Mathf.Max(noseWeight, rearKickWeight))));

                    // Offset 1.6mm outward along surface normal -> zero z-fighting with BMW clearcoat paint!
                    Vector3 push = fn * 0.0016f;
                    byte expByte = (byte)Mathf.Clamp(Mathf.RoundToInt(exposure * 255f), 0, 255);
                    Color32 col = new Color32(expByte, expByte, expByte, 255);

                    int baseIdx = verts.Count;
                    verts.Add(a + push);
                    verts.Add(b + push);
                    verts.Add(c + push);
                    norms.Add(fn);
                    norms.Add(fn);
                    norms.Add(fn);
                    cols.Add(col);
                    cols.Add(col);
                    cols.Add(col);
                    tris.Add(baseIdx);
                    tris.Add(baseIdx + 1);
                    tris.Add(baseIdx + 2);
                }
            }

            if (verts.Count < 3) return;

            frostShellMesh = new Mesh { name = "BMW_WinterFrostShell_Mesh" };
            if (verts.Count > 65000) frostShellMesh.indexFormat = IndexFormat.UInt32;
            frostShellMesh.SetVertices(verts);
            frostShellMesh.SetNormals(norms);
            frostShellMesh.SetColors(cols);
            frostShellMesh.SetTriangles(tris, 0);
            frostShellMesh.RecalculateBounds();

            frostShellMat = new Material(frostShader) { name = "BMW_WinterFrostShell_Mat" };
            frostShellMat.SetFloat(FrostAmountId, frostAmount);

            frostShellGo = new GameObject("BMW_WinterFrostShell");
            frostShellGo.transform.SetParent(visualRoot, false);
            frostShellGo.AddComponent<MeshFilter>().sharedMesh = frostShellMesh;
            var mr = frostShellGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = frostShellMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
        }

        private void BuildSnowbankScuffPool()
        {
            var old = GameObject.Find("BMW_SnowbankScuffs_World");
            if (old != null) Destroy(old);

            Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (pShader == null) return;

            scuffTex = BuildCrushedSnowDentTexture();
            scuffMat = new Material(pShader) { name = "BMW_SnowbankScuff_Mat" };
            scuffMat.SetTexture("_BaseMap", scuffTex);
            scuffMat.SetColor("_BaseColor", new Color(0.24f, 0.34f, 0.50f, 0.62f));
            scuffMat.SetFloat("_Surface", 1f);
            scuffMat.SetFloat("_Blend", 0f);
            scuffMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            scuffMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            scuffMat.SetFloat("_ZWrite", 0f);
            scuffMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            scuffMat.SetOverrideTag("RenderType", "Transparent");
            scuffMat.renderQueue = (int)RenderQueue.Transparent - 26;

            sVerts = new Vector3[MaxScuffs * 4];
            sUvs = new Vector2[MaxScuffs * 4];
            sCols = new Color32[MaxScuffs * 4];
            var sTris = new int[MaxScuffs * 6];

            for (int q = 0; q < MaxScuffs; q++)
            {
                int v = q * 4;
                int t = q * 6;
                sUvs[v + 0] = new Vector2(0f, 0f);
                sUvs[v + 1] = new Vector2(1f, 0f);
                sUvs[v + 2] = new Vector2(0f, 1f);
                sUvs[v + 3] = new Vector2(1f, 1f);
                sCols[v] = sCols[v + 1] = sCols[v + 2] = sCols[v + 3] = new Color32(255, 255, 255, 0);

                sTris[t + 0] = v + 0;
                sTris[t + 1] = v + 2;
                sTris[t + 2] = v + 3;
                sTris[t + 3] = v + 0;
                sTris[t + 4] = v + 3;
                sTris[t + 5] = v + 1;
            }

            scuffMesh = new Mesh { name = "BMW_SnowbankScuffs_Mesh" };
            scuffMesh.MarkDynamic();
            scuffMesh.vertices = sVerts;
            scuffMesh.uv = sUvs;
            scuffMesh.colors32 = sCols;
            scuffMesh.SetTriangles(sTris, 0, false);
            scuffMesh.bounds = new Bounds(transform.position, new Vector3(500f, 140f, 500f));

            scuffWorldGo = new GameObject("BMW_SnowbankScuffs_World");
            scuffWorldGo.AddComponent<MeshFilter>().sharedMesh = scuffMesh;
            var mr = scuffWorldGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = scuffMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private void Update()
        {
            if (!initialized || frostShellMat == null || scuffMesh == null || sVerts == null)
            {
                initialized = false;
                InitializeFrostAndScuffs();
            }
            if (car == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // 1. Progressive snow/frost accumulation on hood & bumpers while driving in the winter blizzard!
            float speedFactor = 0.25f + Mathf.Clamp01(car.SpeedKmh / 90f) * 0.85f;
            float bankSplash = car.SnowbankImpactIntensity > 0.14f && car.SpeedKmh > 10f
                ? car.SnowbankImpactIntensity * 0.055f
                : 0f;
            float buildupRate = (0.0028f * speedFactor * weatherIntensityMultiplier) + bankSplash;
            frostAmount = Mathf.Clamp01(frostAmount + buildupRate * dt);

            if (frostShellMat != null)
                frostShellMat.SetFloat(FrostAmountId, frostAmount);

            // 2. Stamp sculpted crushed-snow scuffs wherever wheels dig into roadside snowbanks
            if (car.wheels != null && wheelScuffCooldown != null && car.SpeedKmh > 8f)
            {
                int wCount = Mathf.Min(4, car.wheels.Length);
                for (int i = 0; i < wCount; i++)
                {
                    if (wheelScuffCooldown[i] > 0f)
                        wheelScuffCooldown[i] -= dt;

                    var w = car.wheels[i];
                    if (w == null || !w.isGrounded || w.snowbankDepth < 0.14f || wheelScuffCooldown[i] > 0f)
                        continue;

                    StampSnowbankScuff(w.contactPoint, w.hitNormal, w.snowbankDepth);
                    wheelScuffCooldown[i] = 0.14f;
                }
            }

            if (scuffDirty && scuffMesh != null)
            {
                scuffDirty = false;
                scuffMesh.vertices = sVerts;
                scuffMesh.colors32 = sCols;
                scuffMesh.bounds = new Bounds(transform.position, new Vector3(500f, 140f, 500f));
            }
        }

        private void StampSnowbankScuff(Vector3 contact, Vector3 normal, float bankDepth)
        {
            Vector3 nrm = normal.sqrMagnitude > 0.25f ? normal.normalized : Vector3.up;
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, nrm);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(nrm, fwd).normalized;

            float hw = Mathf.Lerp(0.45f, 0.92f, Mathf.Clamp01(bankDepth));
            float hl = Mathf.Lerp(0.68f, 1.35f, Mathf.Clamp01(bankDepth));
            Vector3 center = contact + nrm * 0.022f;

            int v = scuffHead * 4;
            sVerts[v + 0] = center - right * hw - fwd * hl;
            sVerts[v + 1] = center + right * hw - fwd * hl;
            sVerts[v + 2] = center - right * hw + fwd * hl;
            sVerts[v + 3] = center + right * hw + fwd * hl;

            byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(110f, 215f, Mathf.Clamp01(bankDepth))), 0, 255);
            var col = new Color32(255, 255, 255, alpha);
            sCols[v + 0] = col;
            sCols[v + 1] = col;
            sCols[v + 2] = col;
            sCols[v + 3] = col;

            scuffHead = (scuffHead + 1) % MaxScuffs;
            scuffDirty = true;
        }

        private static Texture2D BuildCrushedSnowDentTexture()
        {
            const int S = 64;
            var pixels = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx * 1.15f + ny * ny * 0.85f);
                    float n = Mathf.PerlinNoise(nx * 3.2f + 4.1f, ny * 3.2f + 7.5f);
                    float dent = Mathf.Clamp01(1f - Mathf.InverseLerp(0.28f, 0.96f, r + (n - 0.5f) * 0.36f));
                    // Subtle uneven gouge ridges inside crushed snowbank dent
                    float gouge = 0.65f + 0.35f * Mathf.PerlinNoise(nx * 9.0f + 1.2f, ny * 4.0f + 3.4f);
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(dent * gouge * 255f), 0, 255);
                    pixels[y * S + x] = new Color32(255, 255, 255, ab);
                }
            }
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "BMW_SnowbankScuffDent_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }
    }
}
