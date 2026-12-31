using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Full BMW M5 F10 night interior illumination system:
    /// - Activates crisp BMW Classic Amber-Orange backlighting on all 60+ modeled cockpit buttons
    ///   (steering wheel M1/M2/MODE/LIM/RES/paddles, dual-zone climate controls, radio 1-8, iDrive,
    ///   START STOP ENGINE, M-DCT shifter + illuminated ///M logo, headlight dial, door/mirror switches,
    ///   roof SOS) while preserving vivid red Hazard triangle and red/blue hot-cold accents,
    /// - Restores glossy Piano-Black console panels & BMW steering wheel roundel on reflector_cp,
    /// - Auto-fits a crisp procedural BMW F10 Black-Panel Dual-Zone Climate Control Amber LCD display
    ///   flush onto the piano-black climate panel face,
    /// - Adds subtle BMW F10 Classic Amber cabin ambient lighting (overhead waterfall LED, console spill,
    ///   driver/passenger footwells, left/right door card glow),
    /// - Press [I] to cycle interior lighting intensity (Normal / Bright / Stealth / Off).
    /// </summary>
    [DefaultExecutionOrder(95)]
    public sealed class BmwInteriorLighting : MonoBehaviour
    {
        [Header("Optional Serialized References (Auto-Resolved If Null)")]
        public Texture2D interiorColorAtlas;
        public Texture2D interiorAlphaMask;

        [Header("BMW Classic Amber Tuning")]
        [Range(0f, 2.5f)] public float baseBacklightIntensity = 1.15f;
        [Range(0f, 2.0f)] public float ambientLightMultiplier = 1.0f;

        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int MaskMapId = Shader.PropertyToID("_MaskMap");
        private static readonly int BacklightIntensityId = Shader.PropertyToID("_BacklightIntensity");
        private static readonly int IsSeatEmblemId = Shader.PropertyToID("_IsSeatEmblem");
        private static readonly int IsClimateLcdId = Shader.PropertyToID("_IsClimateLcd");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private Material backlitButtonsMat;
        private Material seatEmblemMat;
        private Material steeringRoundelMat;
        private Material climateLcdMat;
        private Texture2D climateLcdTex;
        private Renderer climateLcdRenderer;

        private readonly List<Light> ambientLights = new List<Light>(6);
        private readonly List<float> ambientBaseIntensities = new List<float>(6);

        private int lightingPreset; // 0 = Normal (100%), 1 = Bright (140%), 2 = Stealth (42%), 3 = Off (0%)
        private float currentLevel = 1f;
        private float targetLevel = 1f;
        private bool initialized;

        public Renderer ClimateLcdRenderer => climateLcdRenderer;

        private void Start()
        {
            InitializeInteriorLighting();
        }

        private void OnDestroy()
        {
            if (climateLcdTex != null) Destroy(climateLcdTex);
            if (climateLcdMat != null) Destroy(climateLcdMat);
            if (steeringRoundelMat != null) Destroy(steeringRoundelMat);
            if (seatEmblemMat != null) Destroy(seatEmblemMat);
            if (backlitButtonsMat != null) Destroy(backlitButtonsMat);
        }

        public void InitializeInteriorLighting()
        {
            if (initialized) return;
            initialized = true;

            ResolveTextures();
            SetupButtonBacklightingAndReflectors();
            InstallClimateControlLcd();
            SetupCabinAmberAmbientLights();
            ApplyIntensity(1f);
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.iKey.wasPressedThisFrame)
            {
                lightingPreset = (lightingPreset + 1) % 4;
                targetLevel = lightingPreset switch
                {
                    0 => 1.00f,
                    1 => 1.40f,
                    2 => 0.42f,
                    _ => 0.00f
                };
            }

            if (Mathf.Abs(currentLevel - targetLevel) > 0.002f)
            {
                currentLevel = Mathf.Lerp(currentLevel, targetLevel, 1f - Mathf.Exp(-10f * Time.deltaTime));
                ApplyIntensity(currentLevel);
            }
        }

        private void ResolveTextures()
        {
            // 1. Reuse textures already referenced on BMW_badge_cp material in scene/build
            if (interiorColorAtlas == null || interiorAlphaMask == null)
            {
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material m = mats[i];
                        if (m == null) continue;
                        string mn = m.name.ToLowerInvariant();
                        if (!mn.Contains("badge_cp") && !mn.Contains("reflector_cp")) continue;

                        if (interiorColorAtlas == null && m.HasProperty(BaseMapId))
                            interiorColorAtlas = m.GetTexture(BaseMapId) as Texture2D;
                        if (interiorAlphaMask == null && m.HasProperty(MaskMapId))
                            interiorAlphaMask = m.GetTexture(MaskMapId) as Texture2D;
                    }
                }
            }

#if UNITY_EDITOR
            if (interiorColorAtlas == null)
                interiorColorAtlas = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/BMW_M5_F10/Textures/interior_lod0.png");
            if (interiorAlphaMask == null)
                interiorAlphaMask = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Models/BMW_M5_F10/Textures/interior_lod0_a.png");
#endif
        }

        private void SetupButtonBacklightingAndReflectors()
        {
            Shader btnShader = Shader.Find("DriftGame/BmwInteriorButtons");
            if (btnShader != null)
            {
                backlitButtonsMat = new Material(btnShader) { name = "BMW_InteriorButtons_Runtime" };
                if (interiorColorAtlas != null) backlitButtonsMat.SetTexture(BaseMapId, interiorColorAtlas);
                if (interiorAlphaMask != null) backlitButtonsMat.SetTexture(MaskMapId, interiorAlphaMask);
                backlitButtonsMat.SetFloat(BacklightIntensityId, baseBacklightIntensity);
                backlitButtonsMat.SetFloat(IsSeatEmblemId, 0f);

                seatEmblemMat = new Material(btnShader) { name = "BMW_SeatEmblem_Runtime" };
                if (interiorColorAtlas != null) seatEmblemMat.SetTexture(BaseMapId, interiorColorAtlas);
                if (interiorAlphaMask != null) seatEmblemMat.SetTexture(MaskMapId, interiorAlphaMask);
                seatEmblemMat.SetFloat(BacklightIntensityId, 0f);
                seatEmblemMat.SetFloat(IsSeatEmblemId, 1f);
            }

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (!n.Contains("cockpit_")) continue;

                // 1. All backlit BMW cockpit & steering wheel buttons
                if ((n.Contains("interior_badge") || n.Contains("steering_wheel_badge")) && backlitButtonsMat != null)
                {
                    r.sharedMaterial = backlitButtonsMat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    continue;
                }

                // 2. Non-glowing seat headrest emblems
                if ((n.Contains("seatl_badge") || n.Contains("seatr_badge")) && seatEmblemMat != null)
                {
                    r.sharedMaterial = seatEmblemMat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    continue;
                }

                // 3. Dedicated glare-free satin material for the curved BMW steering wheel roundel & ///M spoke badge
                //    (disables point-light specular spikes so letters like 'W' never light up as an orange hotspot!)
                if (n.Contains("steering_wheel_reflector"))
                {
                    Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
                    if (urpLit != null)
                    {
                        if (steeringRoundelMat == null)
                        {
                            steeringRoundelMat = new Material(urpLit) { name = "BMW_SteeringRoundel_Runtime" };
                            if (interiorColorAtlas != null) steeringRoundelMat.SetTexture(BaseMapId, interiorColorAtlas);
                            steeringRoundelMat.SetColor(BaseColorId, new Color(0.92f, 0.92f, 0.95f, 1f));
                            steeringRoundelMat.SetFloat("_Metallic", 0.12f);
                            steeringRoundelMat.SetFloat("_Smoothness", 0.36f);
                            steeringRoundelMat.SetFloat("_SpecularHighlights", 0f);
                            steeringRoundelMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                            steeringRoundelMat.SetShaderPassEnabled("MotionVectors", true);
                        }
                        r.sharedMaterial = steeringRoundelMat;
                    }
                    continue;
                }

                // 4. Upgrade glossy Piano-Black console panels (interior_reflector)
                if (n.Contains("interior_reflector"))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        Material m = mats[i];
                        if (m == null) continue;
                        if (interiorColorAtlas != null && m.HasProperty(BaseMapId))
                            m.SetTexture(BaseMapId, interiorColorAtlas);
                        if (m.HasProperty(BaseColorId))
                            m.SetColor(BaseColorId, new Color(0.95f, 0.95f, 0.97f, 1f));
                        if (m.HasProperty("_Metallic"))
                            m.SetFloat("_Metallic", 0.20f);
                        if (m.HasProperty("_Smoothness"))
                            m.SetFloat("_Smoothness", 0.76f);
                    }
                }
            }
        }

        private void InstallClimateControlLcd()
        {
            // Avoid duplicates if already built in scene
            Transform existing = transform.Find("VisualRoot/BMW_Climate_LCD");
            if (existing != null)
            {
                climateLcdRenderer = existing.GetComponent<Renderer>();
                if (climateLcdRenderer != null) climateLcdMat = climateLcdRenderer.material;
                return;
            }

            // Reference steering wheel height so climate panel search is invariant to chassis grounding offset
            var cockpit = GetComponent<BmwCockpitController>();
            float steerY = 0.89f;
            if (cockpit != null && cockpit.steeringWheelPivot != null)
                steerY = transform.InverseTransformPoint(cockpit.steeringWheelPivot.position).y;

            // Auto-detect the exact planar piano-black climate panel face inside bmw_m5_12_cockpit_interior_reflector_
            var panelVerts = new List<Vector3>(16);
            Vector3 avgNormal = Vector3.zero;
            int triCount = 0;

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.name.ToLowerInvariant().Contains("cockpit_interior_reflector")) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;

                Mesh mesh = mf.sharedMesh;
                Vector3[] verts = mesh.vertices;
                int[] tris = mesh.triangles;
                Transform tf = r.transform;

                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    Vector3 a = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t]]));
                    Vector3 b = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t + 1]]));
                    Vector3 c = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t + 2]]));

                    Vector3 center = (a + b + c) / 3f;
                    // Climate control piano-black panel sits ~0.165m below steering wheel center, centered in X
                    if (center.x < -0.15f || center.x > 0.15f) continue;
                    if (center.y < steerY - 0.22f || center.y > steerY - 0.125f) continue;
                    if (center.z < 0.18f || center.z > 0.65f) continue;

                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    float area = cross.magnitude * 0.5f;
                    if (area < 0.0012f) continue;

                    Vector3 n = cross.normalized;
                    if (Mathf.Abs(n.z) < 0.70f) continue;
                    if (n.z > 0f) n = -n; // Face rearward toward driver (-Z in carRoot)

                    panelVerts.Add(a);
                    panelVerts.Add(b);
                    panelVerts.Add(c);
                    avgNormal += n;
                    triCount++;
                }
            }

            if (triCount < 2 || panelVerts.Count < 6)
                return;

            Vector3 panelNormal = avgNormal.normalized;
            Vector3 panelCenter = Vector3.zero;
            for (int i = 0; i < panelVerts.Count; i++) panelCenter += panelVerts[i];
            panelCenter /= panelVerts.Count;

            Vector3 panelRight = Vector3.Cross(Vector3.up, -panelNormal).normalized;
            if (panelRight.x < 0f) panelRight = -panelRight;
            Vector3 panelUp = Vector3.Cross(-panelNormal, panelRight).normalized;
            if (panelUp.y < 0f) panelUp = -panelUp;

            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < panelVerts.Count; i++)
            {
                Vector3 d = panelVerts[i] - panelCenter;
                float u = Vector3.Dot(d, panelRight);
                float v = Vector3.Dot(d, panelUp);
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }

            float panelW = maxU - minU;
            float panelH = maxV - minV;
            if (panelW < 0.14f || panelH < 0.04f)
                return;

            // Place the BMW Black-Panel LCD cleanly in the open top band strictly above all climate buttons
            float lcdU0 = minU + panelW * 0.255f;
            float lcdU1 = maxU - panelW * 0.255f;
            float lcdV0 = maxV - panelH * 0.305f;
            float lcdV1 = maxV - panelH * 0.055f;

            Vector3 lift = panelNormal * 0.0018f;
            Vector3 bl = panelCenter + panelRight * lcdU0 + panelUp * lcdV0 + lift;
            Vector3 br = panelCenter + panelRight * lcdU1 + panelUp * lcdV0 + lift;
            Vector3 tl = panelCenter + panelRight * lcdU0 + panelUp * lcdV1 + lift;
            Vector3 tr = panelCenter + panelRight * lcdU1 + panelUp * lcdV1 + lift;

            var lcdMesh = new Mesh { name = "BMW_Climate_LCD_Mesh" };
            lcdMesh.vertices = new[] { bl, br, tl, tr };
            lcdMesh.normals = new[] { panelNormal, panelNormal, panelNormal, panelNormal };
            lcdMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            lcdMesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            lcdMesh.RecalculateBounds();

            climateLcdTex = BuildClimateLcdTexture();
            Shader lcdShader = Shader.Find("DriftGame/BmwInteriorButtons");
            if (lcdShader == null) return;

            climateLcdMat = new Material(lcdShader) { name = "BMW_Climate_LCD_Mat" };
            climateLcdMat.SetTexture(BaseMapId, climateLcdTex);
            climateLcdMat.SetFloat(IsClimateLcdId, 1f);
            climateLcdMat.SetFloat(IsSeatEmblemId, 0f);
            climateLcdMat.SetFloat(BacklightIntensityId, baseBacklightIntensity);

            Transform parent = transform.Find("VisualRoot");
            if (parent == null) parent = transform;

            var lcdGo = new GameObject("BMW_Climate_LCD");
            lcdGo.transform.SetParent(parent, false);
            lcdGo.AddComponent<MeshFilter>().sharedMesh = lcdMesh;
            var mr = lcdGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = climateLcdMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            climateLcdRenderer = mr;
        }

        private void SetupCabinAmberAmbientLights()
        {
            var cockpit = GetComponent<BmwCockpitController>();
            Vector3 steerLocal = (cockpit != null && cockpit.steeringWheelPivot != null)
                ? transform.InverseTransformPoint(cockpit.steeringWheelPivot.position)
                : new Vector3(-0.398f, 0.89f, 0.28f);

            // Authentic BMW F10 Classic Amber interior glow palette:
            // Kept well-distanced from chrome/glossy trim so GGX specular NEVER blooms into bright orange sun-spots!
            Color waterfallAmber = new Color(1.00f, 0.38f, 0.085f);
            Color footwellAmber  = new Color(1.00f, 0.28f, 0.030f);

            // Disable any legacy close-range console/door point lights that sat within 6-10cm of chrome strips
            DisableLegacyPointLight("CockpitConsoleAmberGlow");
            DisableLegacyPointLight("CockpitDoorAmber_L");
            DisableLegacyPointLight("CockpitDoorAmber_R");

            // 1. Soft, high-mounted overhead BMW "Waterfall" ambient LED (far from chrome/shifter -> ZERO glare hotspots!)
            Vector3 waterfallPos = new Vector3(0.00f, steerLocal.y + 0.35f, steerLocal.z - 0.34f);
            Light waterfall = GetOrCreateCabinPointLight(
                "CockpitCabinAmbientGlow", waterfallPos, waterfallAmber, 0.075f, 1.30f);
            RegisterAmbientLight(waterfall, 0.075f);

            // 2. Low recessed Driver & Passenger footwell BMW ambient LEDs (tucked under dash, cannot hit chrome trim)
            RegisterAmbientLight(
                GetOrCreateCabinPointLight("CockpitFootwellAmber_L",
                    new Vector3(-0.40f, steerLocal.y - 0.50f, steerLocal.z + 0.24f),
                    footwellAmber, 0.085f, 0.58f),
                0.085f);

            RegisterAmbientLight(
                GetOrCreateCabinPointLight("CockpitFootwellAmber_R",
                    new Vector3(0.40f, steerLocal.y - 0.50f, steerLocal.z + 0.24f),
                    footwellAmber, 0.075f, 0.58f),
                0.075f);
        }

        private void DisableLegacyPointLight(string childName)
        {
            Transform t = transform.Find(childName);
            if (t == null) return;
            var l = t.GetComponent<Light>();
            if (l != null)
            {
                l.intensity = 0f;
                l.enabled = false;
            }
        }

        private Light GetOrCreateCabinPointLight(string childName, Vector3 localPos, Color color, float intensity, float range)
        {
            Transform t = transform.Find(childName);
            if (t != null)
            {
                var existing = t.GetComponent<Light>();
                if (existing != null)
                {
                    existing.transform.localPosition = localPos;
                    existing.color = color;
                    existing.intensity = intensity;
                    existing.range = range;
                    existing.shadows = LightShadows.None;
                    return existing;
                }
            }
            return CreateCabinPointLight(childName, localPos, color, intensity, range);
        }

        private Light CreateCabinPointLight(string childName, Vector3 localPos, Color color, float intensity, float range)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            go.AddComponent<UniversalAdditionalLightData>();
            return l;
        }

        private void RegisterAmbientLight(Light l, float baseIntensity)
        {
            if (l == null || ambientLights.Contains(l)) return;
            ambientLights.Add(l);
            ambientBaseIntensities.Add(baseIntensity);
        }

        private void ApplyIntensity(float level)
        {
            if (backlitButtonsMat != null)
                backlitButtonsMat.SetFloat(BacklightIntensityId, baseBacklightIntensity * level);

            if (climateLcdMat != null)
                climateLcdMat.SetFloat(BacklightIntensityId, baseBacklightIntensity * level);

            for (int i = 0; i < ambientLights.Count; i++)
            {
                if (ambientLights[i] == null) continue;
                float v = ambientBaseIntensities[i] * ambientLightMultiplier * level;
                ambientLights[i].intensity = v;
                ambientLights[i].enabled = v > 0.002f;
            }
        }

        /// <summary>
        /// Procedurally renders a razor-sharp 512x128 BMW F10 Black-Panel Dual-Zone Climate Control LCD texture:
        /// Left "21.5° AUTO" | Center fan speed bars + "A/C" + "-6.0°" | Right "22.0° AUTO".
        /// Pure white on transparent alpha so only the glowing amber segments appear inside the piano-black glass.
        /// </summary>
        private static Texture2D BuildClimateLcdTexture()
        {
            const int W = 512;
            const int H = 128;
            var pixels = new Color32[W * H];

            void Plot(int x, int y, byte a)
            {
                if (x < 0 || x >= W || y < 0 || y >= H) return;
                int idx = y * W + x;
                if (a > pixels[idx].a) pixels[idx] = new Color32(255, 255, 255, a);
            }

            void FillRect(int x0, int y0, int w, int h, byte a = 255)
            {
                for (int y = y0; y < y0 + h; y++)
                    for (int x = x0; x < x0 + w; x++)
                        Plot(x, y, a);
            }

            void DrawRing(int cx, int cy, int rOut, int rIn, byte a = 255)
            {
                for (int y = cy - rOut; y <= cy + rOut; y++)
                {
                    for (int x = cx - rOut; x <= cx + rOut; x++)
                    {
                        int d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                        if (d2 <= rOut * rOut && d2 >= rIn * rIn) Plot(x, y, a);
                    }
                }
            }

            // Crisp 7-segment digit renderer (top-down layout converted to Unity bottom-up Y)
            void DrawDigit(int x, int yBottom, int w, int h, int t, char ch, byte a = 255)
            {
                // Segments: 0=top, 1=topL, 2=topR, 3=mid, 4=botL, 5=botR, 6=bot
                bool[] seg = ch switch
                {
                    '0' => new[] { true, true, true, false, true, true, true },
                    '1' => new[] { false, false, true, false, false, true, false },
                    '2' => new[] { true, false, true, true, true, false, true },
                    '3' => new[] { true, false, true, true, false, true, true },
                    '4' => new[] { false, true, true, true, false, true, false },
                    '5' => new[] { true, true, false, true, false, true, true },
                    '6' => new[] { true, true, false, true, true, true, true },
                    '7' => new[] { true, false, true, false, false, true, false },
                    '8' => new[] { true, true, true, true, true, true, true },
                    '9' => new[] { true, true, true, true, false, true, true },
                    '-' => new[] { false, false, false, true, false, false, false },
                    _   => new[] { false, false, false, false, false, false, false }
                };

                int halfH = h / 2;
                int gap = Mathf.Max(1, t / 3);
                if (seg[0]) FillRect(x + gap, yBottom + h - t, w - gap * 2, t, a);
                if (seg[1]) FillRect(x, yBottom + halfH + gap, t, halfH - gap * 2, a);
                if (seg[2]) FillRect(x + w - t, yBottom + halfH + gap, t, halfH - gap * 2, a);
                if (seg[3]) FillRect(x + gap, yBottom + halfH - t / 2, w - gap * 2, t, a);
                if (seg[4]) FillRect(x, yBottom + gap, t, halfH - gap * 2, a);
                if (seg[5]) FillRect(x + w - t, yBottom + gap, t, halfH - gap * 2, a);
                if (seg[6]) FillRect(x + gap, yBottom, w - gap * 2, t, a);
            }

            // Tiny 5x7 bitmap font for "AUTO", "A/C", "C"
            void DrawMiniWord(int startX, int yBottom, int scale, string text, byte a = 220)
            {
                int cursor = startX;
                for (int ci = 0; ci < text.Length; ci++)
                {
                    string[] rows = text[ci] switch
                    {
                        'A' => new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" },
                        'U' => new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" },
                        'T' => new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
                        'O' => new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
                        'C' => new[] { "01111", "10000", "10000", "10000", "10000", "10000", "01111" },
                        '/' => new[] { "00001", "00010", "00100", "00100", "01000", "10000", "00000" },
                        _   => new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" }
                    };
                    for (int r = 0; r < 7; r++)
                    {
                        for (int c = 0; c < 5; c++)
                        {
                            if (rows[r][c] == '1')
                                FillRect(cursor + c * scale, yBottom + (6 - r) * scale, scale, scale, a);
                        }
                    }
                    cursor += 6 * scale;
                }
            }

            // Subtle BMW Black-Panel horizontal accent hairlines
            FillRect(14, 114, W - 28, 2, 75);
            FillRect(14, 12, W - 28, 2, 75);

            // LEFT ZONE: "21.5°" + "AUTO"
            DrawDigit(22, 42, 32, 60, 7, '2');
            DrawDigit(60, 42, 32, 60, 7, '1');
            FillRect(97, 42, 6, 7, 255); // decimal point
            DrawDigit(108, 42, 26, 48, 6, '5');
            DrawRing(144, 94, 6, 3, 240); // degree symbol
            DrawMiniWord(36, 19, 2, "AUTO", 215);

            // CENTER: BMW stepped 5-bar fan indicator + "A/C" + winter outside temp "-6°C"
            for (int b = 0; b < 5; b++)
            {
                int bh = 16 + b * 7;
                byte barAlpha = (b < 4) ? (byte)245 : (byte)85;
                FillRect(198 + b * 17, 50, 12, bh, barAlpha);
            }
            DrawMiniWord(292, 76, 2, "A/C", 230);
            // Outside winter temperature readout "-6°C"
            DrawDigit(292, 48, 12, 22, 3, '-', 200);
            DrawDigit(307, 48, 14, 22, 3, '6', 200);
            DrawRing(327, 67, 3, 1, 200);
            DrawMiniWord(333, 49, 2, "C", 200);
            DrawMiniWord(228, 19, 2, "AUTO", 190);

            // RIGHT ZONE: "22.0°" + "AUTO"
            DrawDigit(366, 42, 32, 60, 7, '2');
            DrawDigit(404, 42, 32, 60, 7, '2');
            FillRect(441, 42, 6, 7, 255);
            DrawDigit(452, 42, 26, 48, 6, '0');
            DrawRing(488, 94, 6, 3, 240);
            DrawMiniWord(396, 19, 2, "AUTO", 215);

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false)
            {
                name = "BMW_Climate_LCD_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
