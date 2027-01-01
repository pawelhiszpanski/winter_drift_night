using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Authentic 2012 BMW M5 F10 M-View Windshield Head-Up Display (HUD) + Live Center Instrument Cluster OLED:
    /// 1) Cluster Center Screen snapped directly onto the BMW gauge cluster gap between Speedo & Tach:
    ///    - Live amber-orange Gear (R / 1..6 / M1..M6) & exterior winter temp (-6°C),
    ///    - Live blinking green Left/Right Turn Signal arrows (< >) & blue High-Beam tell-tale icon!
    /// 2) Holographic M-View Windshield HUD projected optically above the gauge binnacle (Cockpit view only):
    ///    - 24-segment color-shifting M-View RPM Shift Bar (Green -> Amber -> Flashing Crimson Shift Lights!),
    ///    - Crisp digital KM/H speed (matched 1:1 with speedometer visual scale) + bold current gear!
    ///    - Press [U] to show/hide the windshield HUD anytime.
    /// </summary>
    [DefaultExecutionOrder(102)]
    public sealed class BmwMViewHudAndCluster : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public BmwCockpitController cockpit;
        public BmwTurnSignals turnSignals;

        public bool hudVisible = true;
        public string HudToastText { get; private set; } = string.Empty;
        public float HudToastTimer { get; private set; }

        private const int ClusterW = 192;
        private const int ClusterH = 192;
        private const int HudW = 512;
        private const int HudH = 192;

        private Texture2D clusterTex;
        private Color32[] clusterPixels;
        private Material clusterMat;
        private Renderer clusterRenderer;

        private Texture2D hudTex;
        private Color32[] hudPixels;
        private Material hudMat;
        private Renderer hudRenderer;

        private float redrawTimer;
        private int lastClusterHash = int.MinValue;
        private int lastHudHash = int.MinValue;
        private bool initialized;

        public Renderer ClusterRenderer => clusterRenderer;
        public Renderer HudRenderer => hudRenderer;

        private void Start()
        {
            InitializeHudAndCluster();
        }

        private void OnDestroy()
        {
            if (clusterTex != null) Destroy(clusterTex);
            if (clusterMat != null) Destroy(clusterMat);
            if (hudTex != null) Destroy(hudTex);
            if (hudMat != null) Destroy(hudMat);
        }

        public void InitializeHudAndCluster()
        {
            if (initialized) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (cockpit == null) cockpit = GetComponent<BmwCockpitController>();
            if (turnSignals == null) turnSignals = GetComponent<BmwTurnSignals>();

            Shader opticalShader = Shader.Find("DriftGame/BmwHudOptical");
            if (opticalShader == null) return;

            Transform visualRoot = transform.Find("VisualRoot");
            if (visualRoot == null) visualRoot = transform;

            BuildCenterClusterDisplay(visualRoot, opticalShader);
            BuildWindshieldMViewHud(visualRoot, opticalShader);
            RedrawBoth(force: true);
        }

        private void BuildCenterClusterDisplay(Transform visualRoot, Shader opticalShader)
        {
            if (visualRoot.Find("BMW_ClusterCenter_OLED") != null) return;

            Vector3 steerLocal = (cockpit != null && cockpit.steeringWheelPivot != null)
                ? transform.InverseTransformPoint(cockpit.steeringWheelPivot.position)
                : new Vector3(-0.398f, 0.89f, 0.28f);

            // Auto-detect exact center cluster rectangle (tri 11..12) of bmw_m5_12_cockpit_interior_digital_gauge_
            Vector3 screenCenter = new Vector3(steerLocal.x, steerLocal.y + 0.005f, steerLocal.z + 0.275f);
            Vector3 screenNormal = new Vector3(0f, 0.24f, -0.97f).normalized;
            float foundW = 0.046f;
            float foundH = 0.056f;

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.name.ToLowerInvariant().Contains("interior_digital_gauge")) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;

                Mesh m = mf.sharedMesh;
                Vector3[] verts = m.vertices;
                int[] tris = m.triangles;
                Transform tf = r.transform;

                var centerPts = new List<Vector3>(8);
                Vector3 nAccum = Vector3.zero;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    Vector3 a = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t]]));
                    Vector3 b = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t + 1]]));
                    Vector3 c = transform.InverseTransformPoint(tf.TransformPoint(verts[tris[t + 2]]));
                    Vector3 triC = (a + b + c) / 3f;
                    // Strictly pick the center cluster slot between speedo & tach (within 2.5cm of steering X!)
                    if (Mathf.Abs(triC.x - steerLocal.x) > 0.028f) continue;

                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    if (cross.magnitude * 0.5f < 0.00005f) continue;
                    Vector3 n = cross.normalized;
                    if (n.z > 0f) n = -n;
                    centerPts.Add(a);
                    centerPts.Add(b);
                    centerPts.Add(c);
                    nAccum += n;
                }

                if (centerPts.Count >= 6)
                {
                    screenNormal = nAccum.normalized;
                    Vector3 sum = Vector3.zero;
                    for (int i = 0; i < centerPts.Count; i++) sum += centerPts[i];
                    sum /= centerPts.Count;
                    // Shift slightly upward (+1.5cm) to utilize the clean pure-black lane between speedo & tach rings!
                    screenCenter = sum + Vector3.up * 0.014f;
                }
                break;
            }

            Vector3 rAxis = Vector3.Cross(Vector3.up, -screenNormal).normalized;
            if (rAxis.x < 0f) rAxis = -rAxis;
            Vector3 uAxis = Vector3.Cross(-screenNormal, rAxis).normalized;
            if (uAxis.y < 0f) uAxis = -uAxis;

            Vector3 lift = screenNormal * 0.0032f;
            float hw = foundW * 0.5f;
            float hh = foundH * 0.5f;

            var mesh = new Mesh { name = "BMW_ClusterCenter_OLED_Mesh" };
            mesh.vertices = new[]
            {
                screenCenter - rAxis * hw - uAxis * hh + lift,
                screenCenter + rAxis * hw - uAxis * hh + lift,
                screenCenter - rAxis * hw + uAxis * hh + lift,
                screenCenter + rAxis * hw + uAxis * hh + lift
            };
            mesh.normals = new[] { screenNormal, screenNormal, screenNormal, screenNormal };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();

            clusterPixels = new Color32[ClusterW * ClusterH];
            clusterTex = new Texture2D(ClusterW, ClusterH, TextureFormat.RGBA32, false, false)
            {
                name = "BMW_ClusterCenter_OLED_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            clusterMat = new Material(opticalShader) { name = "BMW_ClusterCenter_OLED_Mat" };
            clusterMat.SetTexture("_BaseMap", clusterTex);
            clusterMat.SetFloat("_Intensity", 1.28f);
            clusterMat.SetFloat("_AdditiveMode", 0f);
            clusterMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);

            var go = new GameObject("BMW_ClusterCenter_OLED");
            go.transform.SetParent(visualRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = clusterMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            clusterRenderer = mr;
        }

        private void BuildWindshieldMViewHud(Transform visualRoot, Shader opticalShader)
        {
            if (visualRoot.Find("BMW_Windshield_MViewHUD") != null) return;

            Vector3 eyeLocal = (cockpit != null && cockpit.cockpitEyeAnchor != null)
                ? transform.InverseTransformPoint(cockpit.cockpitEyeAnchor.position)
                : new Vector3(-0.398f, 1.135f, -0.08f);

            // Project cleanly onto the lower driver windshield right above the gauge binnacle (never obscures the road!)
            Vector3 hudCenter = new Vector3(eyeLocal.x, eyeLocal.y - 0.082f, eyeLocal.z + 0.62f);
            Vector3 hudNormal = (eyeLocal - hudCenter).normalized;
            Vector3 rAxis = Vector3.Cross(Vector3.up, -hudNormal).normalized;
            if (rAxis.x < 0f) rAxis = -rAxis;
            Vector3 uAxis = Vector3.Cross(-hudNormal, rAxis).normalized;
            if (uAxis.y < 0f) uAxis = -uAxis;

            float hw = 0.072f; // 14.4 cm optical projection width
            float hh = 0.027f; // 5.4 cm optical projection height

            var mesh = new Mesh { name = "BMW_Windshield_MViewHUD_Mesh" };
            mesh.vertices = new[]
            {
                hudCenter - rAxis * hw - uAxis * hh,
                hudCenter + rAxis * hw - uAxis * hh,
                hudCenter - rAxis * hw + uAxis * hh,
                hudCenter + rAxis * hw + uAxis * hh
            };
            mesh.normals = new[] { hudNormal, hudNormal, hudNormal, hudNormal };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();

            hudPixels = new Color32[HudW * HudH];
            hudTex = new Texture2D(HudW, HudH, TextureFormat.RGBA32, false, false)
            {
                name = "BMW_Windshield_MViewHUD_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            hudMat = new Material(opticalShader) { name = "BMW_Windshield_MViewHUD_Mat" };
            hudMat.SetTexture("_BaseMap", hudTex);
            hudMat.SetFloat("_Intensity", 1.15f);
            hudMat.SetFloat("_AdditiveMode", 1f);
            hudMat.SetFloat("_DstBlend", (float)BlendMode.One); // Pure optical holographic additive reflection!
            hudMat.renderQueue = (int)RenderQueue.Transparent - 8;

            var go = new GameObject("BMW_Windshield_MViewHUD");
            go.transform.SetParent(visualRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = hudMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            hudRenderer = mr;
        }

        private void LateUpdate()
        {
            if (!initialized || car == null) return;

            float dt = Time.deltaTime;
            if (HudToastTimer > 0f)
                HudToastTimer = Mathf.Max(0f, HudToastTimer - dt);

            var kb = Keyboard.current;
            if (kb != null && kb.uKey.wasPressedThisFrame)
            {
                hudVisible = !hudVisible;
                HudToastText = hudVisible ? "BMW M-VIEW HUD: WŁĄCZONY  [U]" : "BMW M-VIEW HUD: WYŁĄCZONY  [U]";
                HudToastTimer = 2.0f;
            }

            if (hudRenderer != null)
            {
                bool showHudNow = hudVisible && (cockpit == null || !cockpit.IsExteriorCamera);
                if (hudRenderer.enabled != showHudNow)
                    hudRenderer.enabled = showHudNow;
            }

            redrawTimer += dt;
            if (redrawTimer >= 0.032f) // Smooth ~30 Hz refresh, ultra-low CPU
            {
                redrawTimer = 0f;
                RedrawBoth(force: false);
            }
        }

        private void RedrawBoth(bool force)
        {
            if (car == null) return;
            if (turnSignals == null) turnSignals = GetComponent<BmwTurnSignals>();

            int gear = car.CurrentGear;
            bool isManual = car.manualTransmission;
            bool leftBlink = turnSignals != null && turnSignals.LeftBlinkOn;
            bool rightBlink = turnSignals != null && turnSignals.RightBlinkOn;
            bool highBeam = cockpit != null && cockpit.IsHighBeamActive;

            // 1. Update Center Cluster Screen ONLY when state changes!
            int clusterHash = (gear + 10) * 100 + (isManual ? 1 : 0) * 16 + (leftBlink ? 4 : 0) + (rightBlink ? 2 : 0) + (highBeam ? 1 : 0);
            if (clusterTex != null && (force || clusterHash != lastClusterHash))
            {
                lastClusterHash = clusterHash;
                RenderClusterTexture(gear, isManual, leftBlink, rightBlink, highBeam);
            }

            // 2. Update Windshield M-View HUD ONLY when speed/gear/RPM-bar changes!
            float speedScale = cockpit != null ? Mathf.Max(0.1f, cockpit.speedometerVisualScale) : 1.5f;
            int dispSpeed = Mathf.Clamp(Mathf.RoundToInt(car.SpeedKmh * speedScale), 0, 330);
            int rpmSegs = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(800f, 7150f, car.CurrentRpm) * 24f), 0, 24);
            bool shiftFlash = car.CurrentRpm > 6600f && ((int)(Time.time * 14f) & 1) == 0;

            int hudHash = dispSpeed * 10000 + rpmSegs * 100 + (gear + 10) * 4 + (isManual ? 2 : 0) + (shiftFlash ? 1 : 0);
            if (hudTex != null && (hudRenderer == null || hudRenderer.enabled) && (force || hudHash != lastHudHash))
            {
                lastHudHash = hudHash;
                RenderMViewHudTexture(dispSpeed, gear, isManual, rpmSegs, shiftFlash);
            }
        }

        private void RenderClusterTexture(int gear, bool isManual, bool leftBlink, bool rightBlink, bool highBeam)
        {
            System.Array.Clear(clusterPixels, 0, clusterPixels.Length);

            Color32 amber = new Color32(255, 112, 16, 255);
            Color32 dimAmber = new Color32(220, 92, 14, 215);
            Color32 green = new Color32(36, 245, 78, 255);
            Color32 blue = new Color32(35, 140, 255, 255);

            // Top tell-tale row: Left green arrow (<), Center blue High Beam icon, Right green arrow (>)
            if (leftBlink)
                DrawArrow(clusterPixels, ClusterW, ClusterH, 16, 150, 26, 26, pointingRight: false, green);
            if (rightBlink)
                DrawArrow(clusterPixels, ClusterW, ClusterH, 150, 150, 26, 26, pointingRight: true, green);
            if (highBeam)
                DrawHighBeamIcon(clusterPixels, ClusterW, ClusterH, 74, 150, blue);

            // Subtle divider bar
            FillRect(clusterPixels, ClusterW, ClusterH, 24, 134, ClusterW - 48, 2, new Color32(220, 90, 12, 95));

            // Center bold BMW Gear Readout ("R", "1..6" or "M1..M6")
            if (gear == -1)
            {
                DrawMiniText(clusterPixels, ClusterW, ClusterH, 74, 62, 8, "R", new Color32(255, 180, 120, 255));
            }
            else if (isManual)
            {
                DrawMiniText(clusterPixels, ClusterW, ClusterH, 36, 68, 6, "M", dimAmber);
                DrawDigit7(clusterPixels, ClusterW, ClusterH, 92, 62, 46, 58, 9, (char)('0' + Mathf.Clamp(gear, 1, 6)), amber);
            }
            else
            {
                DrawMiniText(clusterPixels, ClusterW, ClusterH, 42, 68, 6, "D", dimAmber);
                DrawDigit7(clusterPixels, ClusterW, ClusterH, 92, 62, 46, 58, 9, (char)('0' + Mathf.Clamp(gear, 1, 6)), amber);
            }

            // Bottom winter outside temperature "-6°C"
            FillRect(clusterPixels, ClusterW, ClusterH, 24, 48, ClusterW - 48, 2, new Color32(220, 90, 12, 95));
            DrawDigit7(clusterPixels, ClusterW, ClusterH, 46, 16, 14, 24, 3, '-', dimAmber);
            DrawDigit7(clusterPixels, ClusterW, ClusterH, 66, 16, 18, 24, 3, '6', dimAmber);
            DrawRing(clusterPixels, ClusterW, ClusterH, 93, 36, 4, 2, dimAmber);
            DrawMiniText(clusterPixels, ClusterW, ClusterH, 102, 16, 3, "C", dimAmber);

            clusterTex.SetPixels32(clusterPixels);
            clusterTex.Apply(false, false);
        }

        private void RenderMViewHudTexture(int speedKmh, int gear, bool isManual, int rpmSegs, bool shiftFlash)
        {
            System.Array.Clear(hudPixels, 0, hudPixels.Length);

            Color32 hudWhite = new Color32(235, 242, 252, 210);
            Color32 hudAmber = new Color32(255, 118, 18, 225);
            Color32 barDim   = new Color32(95, 110, 125, 36);
            Color32 barGreen = new Color32(55, 228, 112, 215);
            Color32 barWarn  = new Color32(255, 170, 18, 225);
            Color32 barRed   = new Color32(255, 32, 22, 240);

            // 1. BMW M-View 24-segment arched RPM shift bar across top!
            const int totalSegs = 24;
            int barStartX = 24;
            int segPitch = 19;
            int segW = 14;
            for (int s = 0; s < totalSegs; s++)
            {
                float norm = s / (float)(totalSegs - 1);
                // Slight signature BMW M upward sweep curve toward redline on the right
                int segH = 22 + Mathf.RoundToInt(norm * 20f);
                int yBase = 132 + Mathf.RoundToInt(Mathf.Sin(norm * Mathf.PI) * 8f);
                bool lit = s < rpmSegs;

                Color32 col = barDim;
                if (lit)
                {
                    if (s >= 19) col = shiftFlash ? new Color32(255, 70, 45, 255) : barRed;
                    else if (s >= 14) col = barWarn;
                    else col = barGreen;
                }
                FillRect(hudPixels, HudW, HudH, barStartX + s * segPitch, yBase, segW, segH, col);
            }

            // Crisp thin optical baseline under RPM bar
            FillRect(hudPixels, HudW, HudH, 24, 120, HudW - 48, 2, new Color32(255, 130, 35, 95));

            // 2. Digital Speed (left-center, razor-sharp 7-segment)
            string spdStr = speedKmh.ToString();
            int digitW = 46;
            int digitH = 74;
            int xStart = 34 + (3 - spdStr.Length) * 54;
            for (int k = 0; k < spdStr.Length; k++)
                DrawDigit7(hudPixels, HudW, HudH, xStart + k * 56, 30, digitW, digitH, 9, spdStr[k], hudWhite);

            DrawMiniText(hudPixels, HudW, HudH, 212, 32, 3, "KM/H", new Color32(205, 220, 238, 165));

            // 3. Bold BMW Amber Current Gear Box (right)
            int gx = 338, gy = 24, gw = 148, gh = 86;
            FillRect(hudPixels, HudW, HudH, gx, gy, gw, 3, new Color32(255, 118, 18, 155));
            FillRect(hudPixels, HudW, HudH, gx, gy + gh - 3, gw, 3, new Color32(255, 118, 18, 155));
            FillRect(hudPixels, HudW, HudH, gx, gy, 3, gh, new Color32(255, 118, 18, 155));
            FillRect(hudPixels, HudW, HudH, gx + gw - 3, gy, 3, gh, new Color32(255, 118, 18, 155));

            if (gear == -1)
            {
                DrawMiniText(hudPixels, HudW, HudH, gx + 54, gy + 16, 8, "R", new Color32(255, 195, 140, 235));
            }
            else
            {
                string prefix = isManual ? "M" : "D";
                DrawMiniText(hudPixels, HudW, HudH, gx + 20, gy + 24, 6, prefix, new Color32(255, 140, 35, 185));
                DrawDigit7(hudPixels, HudW, HudH, gx + 76, gy + 14, 46, 58, 9, (char)('0' + Mathf.Clamp(gear, 1, 6)), hudAmber);
            }

            hudTex.SetPixels32(hudPixels);
            hudTex.Apply(false, false);
        }

        private static void Plot(Color32[] buf, int w, int h, int x, int y, Color32 c)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return;
            int idx = y * w + x;
            if (c.a >= buf[idx].a) buf[idx] = c;
        }

        private static void FillRect(Color32[] buf, int w, int h, int x0, int y0, int rw, int rh, Color32 c)
        {
            for (int y = y0; y < y0 + rh; y++)
                for (int x = x0; x < x0 + rw; x++)
                    Plot(buf, w, h, x, y, c);
        }

        private static void DrawRing(Color32[] buf, int w, int h, int cx, int cy, int rOut, int rIn, Color32 c)
        {
            for (int y = cy - rOut; y <= cy + rOut; y++)
                for (int x = cx - rOut; x <= cx + rOut; x++)
                {
                    int d2 = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (d2 <= rOut * rOut && d2 >= rIn * rIn) Plot(buf, w, h, x, y, c);
                }
        }

        private static void DrawArrow(Color32[] buf, int w, int h, int x0, int y0, int aw, int ah, bool pointingRight, Color32 c)
        {
            int midY = ah / 2;
            for (int y = 0; y < ah; y++)
            {
                int dy = Mathf.Abs(y - midY);
                int headHalf = Mathf.Max(0, midY - dy);
                for (int x = 0; x < aw; x++)
                {
                    int lx = pointingRight ? x : (aw - 1 - x);
                    bool inStem = lx < aw / 2 && dy <= ah / 5;
                    bool inHead = lx >= aw / 2 && (aw - 1 - lx) >= dy;
                    if (inStem || (inHead && headHalf >= 0))
                        Plot(buf, w, h, x0 + x, y0 + y, c);
                }
            }
        }

        private static void DrawHighBeamIcon(Color32[] buf, int w, int h, int x0, int y0, Color32 c)
        {
            // Classic BMW horizontal beam rays on left + semi-circular lamp housing on right (≡D)
            for (int r = 0; r < 4; r++)
                FillRect(buf, w, h, x0, y0 + 4 + r * 6, 15, 3, c);

            int cx = x0 + 22;
            int cy = y0 + 13;
            for (int y = -11; y <= 11; y++)
            {
                for (int x = 0; x <= 14; x++)
                {
                    float nx = x / 13.5f;
                    float ny = y / 10.5f;
                    float d = nx * nx + ny * ny;
                    if ((x <= 2 && Mathf.Abs(y) <= 10) || (d <= 1.05f && d >= 0.52f))
                        Plot(buf, w, h, cx + x, cy + y, c);
                }
            }
        }

        private static void DrawDigit7(Color32[] buf, int w, int h, int x, int yBottom, int dw, int dh, int t, char ch, Color32 c)
        {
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

            int halfH = dh / 2;
            int gap = Mathf.Max(1, t / 3);
            if (seg[0]) FillRect(buf, w, h, x + gap, yBottom + dh - t, dw - gap * 2, t, c);
            if (seg[1]) FillRect(buf, w, h, x, yBottom + halfH + gap, t, halfH - gap * 2, c);
            if (seg[2]) FillRect(buf, w, h, x + dw - t, yBottom + halfH + gap, t, halfH - gap * 2, c);
            if (seg[3]) FillRect(buf, w, h, x + gap, yBottom + halfH - t / 2, dw - gap * 2, t, c);
            if (seg[4]) FillRect(buf, w, h, x, yBottom + gap, t, halfH - gap * 2, c);
            if (seg[5]) FillRect(buf, w, h, x + dw - t, yBottom + gap, t, halfH - gap * 2, c);
            if (seg[6]) FillRect(buf, w, h, x + gap, yBottom, dw - gap * 2, t, c);
        }

        private static void DrawMiniText(Color32[] buf, int w, int h, int startX, int yBottom, int scale, string text, Color32 c)
        {
            int cursor = startX;
            for (int ci = 0; ci < text.Length; ci++)
            {
                string[] rows = text[ci] switch
                {
                    'M' => new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" },
                    'D' => new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
                    'R' => new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" },
                    'K' => new[] { "10001", "10010", "10100", "11000", "10100", "10010", "10001" },
                    'H' => new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
                    'C' => new[] { "01111", "10000", "10000", "10000", "10000", "10000", "01111" },
                    '/' => new[] { "00001", "00010", "00100", "00100", "01000", "10000", "00000" },
                    _   => new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" }
                };
                for (int r = 0; r < 7; r++)
                    for (int col = 0; col < 5; col++)
                        if (rows[r][col] == '1')
                            FillRect(buf, w, h, cursor + col * scale, yBottom + (6 - r) * scale, scale, scale, c);
                cursor += 6 * scale;
            }
        }
    }
}
