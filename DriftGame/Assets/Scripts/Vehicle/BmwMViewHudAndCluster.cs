using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Authentic 2012 BMW M5 F10 M-View Windshield Head-Up Display (HUD) + minimal cluster tell-tales:
    /// 1) Curved optical BMW M-View Windshield HUD projected cleanly above the hood ridge:
    ///    - Arched BMW M cyan/amber/red tachometer band with crisp curved rails & radial tick marks,
    ///    - Parallel curved row of 8 outlined amber->red shift-light segments directly above the arch,
    ///    - Large centered pale-mint Gear numeral (1..6 / R) and crisp digital speed (km/h) to the right!
    ///    - Press [U] to show/hide the windshield HUD anytime.
    /// 2) Clean invisible-when-idle cluster tell-tales ONLY (blinking green turn arrows & blue high-beam icon;
    ///    no orange D1 clutter between the speedo & tachometer!).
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

        private const int TellTaleW = 192;
        private const int TellTaleH = 64;
        private const int HudW = 512;
        private const int HudH = 224;

        [System.NonSerialized] private Texture2D tellTaleTex;
        [System.NonSerialized] private Color32[] tellTalePixels;
        [System.NonSerialized] private Material tellTaleMat;
        [System.NonSerialized] private Renderer tellTaleRenderer;

        [System.NonSerialized] private Texture2D hudTex;
        [System.NonSerialized] private Color32[] hudPixels;
        [System.NonSerialized] private Material hudMat;
        [System.NonSerialized] private Renderer hudRenderer;

        [System.NonSerialized] private float redrawTimer;
        [System.NonSerialized] private int lastTellTaleHash = int.MinValue;
        [System.NonSerialized] private int lastHudHash = int.MinValue;
        [System.NonSerialized] private bool initialized;

        public Renderer ClusterRenderer => tellTaleRenderer;
        public Renderer HudRenderer => hudRenderer;

        private void Start()
        {
            InitializeHudAndCluster();
        }

        private void OnDestroy()
        {
            if (tellTaleTex != null) Destroy(tellTaleTex);
            if (tellTaleMat != null) Destroy(tellTaleMat);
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

            BuildClusterTellTalesOnly(visualRoot, opticalShader);
            BuildWindshieldMViewHud(visualRoot, opticalShader);
            RedrawBoth(force: true);
        }

        /// <summary>
        /// Slim top tell-tale strip strictly for blinking green turn arrows & blue high-beam lamp.
        /// Completely hidden (renderer disabled) whenever turn signals and high beams are OFF!
        /// </summary>
        private void BuildClusterTellTalesOnly(Transform visualRoot, Shader opticalShader)
        {
            if (visualRoot.Find("BMW_ClusterTellTales") != null) return;

            Vector3 steerLocal = (cockpit != null && cockpit.steeringWheelPivot != null)
                ? transform.InverseTransformPoint(cockpit.steeringWheelPivot.position)
                : new Vector3(-0.398f, 0.89f, 0.28f);

            Vector3 screenCenter = new Vector3(steerLocal.x, steerLocal.y + 0.036f, steerLocal.z + 0.275f);
            Vector3 screenNormal = new Vector3(0f, 0.24f, -0.97f).normalized;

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

                    Vector3 tmpR = Vector3.Cross(Vector3.up, -screenNormal).normalized;
                    if (tmpR.x < 0f) tmpR = -tmpR;
                    Vector3 tmpU = Vector3.Cross(-screenNormal, tmpR).normalized;
                    if (tmpU.y < 0f) tmpU = -tmpU;

                    // Slide cleanly along the slanted gauge glass plane up to the upper V-border of the speedo & tach rings!
                    screenCenter = sum + tmpU * 0.075f;
                }
                break;
            }

            Vector3 rAxis = Vector3.Cross(Vector3.up, -screenNormal).normalized;
            if (rAxis.x < 0f) rAxis = -rAxis;
            Vector3 uAxis = Vector3.Cross(-screenNormal, rAxis).normalized;
            if (uAxis.y < 0f) uAxis = -uAxis;

            Vector3 lift = screenNormal * 0.0032f;
            float hw = 0.023f;
            float hh = 0.0074f;

            var mesh = new Mesh { name = "BMW_ClusterTellTales_Mesh" };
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

            tellTalePixels = new Color32[TellTaleW * TellTaleH];
            tellTaleTex = new Texture2D(TellTaleW, TellTaleH, TextureFormat.RGBA32, false, false)
            {
                name = "BMW_ClusterTellTales_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            tellTaleMat = new Material(opticalShader) { name = "BMW_ClusterTellTales_Mat" };
            tellTaleMat.SetTexture("_BaseMap", tellTaleTex);
            tellTaleMat.SetFloat("_Intensity", 1.25f);
            tellTaleMat.SetFloat("_AdditiveMode", 0f);
            tellTaleMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);

            var go = new GameObject("BMW_ClusterTellTales");
            go.transform.SetParent(visualRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = tellTaleMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            mr.enabled = false;
            tellTaleRenderer = mr;
        }

        private void BuildWindshieldMViewHud(Transform visualRoot, Shader opticalShader)
        {
            if (visualRoot.Find("BMW_Windshield_MViewHUD") != null) return;

            Vector3 eyeLocal = (cockpit != null && cockpit.cockpitEyeAnchor != null)
                ? transform.InverseTransformPoint(cockpit.cockpitEyeAnchor.position)
                : new Vector3(-0.398f, 1.135f, -0.08f);

            // Compact authentic BMW M5 F10 HUD tucked low right above the hood ridge (-5.9 deg)!
            Vector3 hudCenter = new Vector3(eyeLocal.x, eyeLocal.y - 0.037f, eyeLocal.z + 0.60f);
            Vector3 hudNormal = (eyeLocal - hudCenter).normalized;
            Vector3 rAxis = Vector3.Cross(Vector3.up, -hudNormal).normalized;
            if (rAxis.x < 0f) rAxis = -rAxis;
            Vector3 uAxis = Vector3.Cross(-hudNormal, rAxis).normalized;
            if (uAxis.y < 0f) uAxis = -uAxis;

            float hw = 0.055f;  // 11.0 cm compact optical projection width
            float hh = 0.0241f; // 4.82 cm compact optical projection height (exact 512x224 aspect!)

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
            hudMat.SetFloat("_Intensity", 1.12f);
            hudMat.SetFloat("_AdditiveMode", 0f);
            // Smooth optical translucent alpha-blend keeps cyan, amber & red razor-sharp even against bright snow!
            hudMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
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
            if (!initialized || hudPixels == null || tellTalePixels == null)
            {
                initialized = false;
                InitializeHudAndCluster();
            }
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
                bool showHudNow = hudVisible
                    && (cockpit == null || !cockpit.IsExteriorCamera)
                    && (car.EngineRunning || car.IsCrankingStarter);
                if (hudRenderer.enabled != showHudNow)
                    hudRenderer.enabled = showHudNow;
            }

            redrawTimer += dt;
            if (redrawTimer >= 0.032f)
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
            bool leftBlink = turnSignals != null && turnSignals.LeftBlinkOn;
            bool rightBlink = turnSignals != null && turnSignals.RightBlinkOn;
            bool highBeam = cockpit != null && cockpit.IsHighBeamActive;

            // 1. Update cluster tell-tales ONLY when blinkers or high beams are active; hide completely otherwise!
            bool anyTellTale = leftBlink || rightBlink || highBeam;
            if (tellTaleRenderer != null && tellTaleRenderer.enabled != anyTellTale)
                tellTaleRenderer.enabled = anyTellTale;

            int ttHash = (leftBlink ? 4 : 0) + (rightBlink ? 2 : 0) + (highBeam ? 1 : 0);
            if (anyTellTale && tellTaleTex != null && (force || ttHash != lastTellTaleHash))
            {
                lastTellTaleHash = ttHash;
                RenderTellTalesTexture(leftBlink, rightBlink, highBeam);
            }

            // 2. Update curved BMW M5 F10 M-View Windshield HUD
            float speedScale = cockpit != null ? Mathf.Max(0.1f, cockpit.speedometerVisualScale) : 1.5f;
            int dispSpeed = Mathf.Clamp(Mathf.RoundToInt(car.SpeedKmh * speedScale), 0, 330);
            int rpmStep = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(600f, 7200f, car.CurrentRpm) * 100f), 0, 100);
            bool shiftFlash = car.CurrentRpm > 6650f && ((int)(Time.time * 13f) & 1) == 0;

            int hudHash = dispSpeed * 10000 + rpmStep * 32 + (gear + 10) * 2 + (shiftFlash ? 1 : 0);
            if (hudTex != null && (hudRenderer == null || hudRenderer.enabled) && (force || hudHash != lastHudHash))
            {
                lastHudHash = hudHash;
                RenderCurvedMViewHudTexture(dispSpeed, gear, rpmStep * 0.01f, shiftFlash);
            }
        }

        private void RenderTellTalesTexture(bool leftBlink, bool rightBlink, bool highBeam)
        {
            System.Array.Clear(tellTalePixels, 0, tellTalePixels.Length);

            Color32 green = new Color32(36, 245, 78, 255);
            Color32 blue = new Color32(35, 145, 255, 255);

            if (leftBlink)
                DrawArrow(tellTalePixels, TellTaleW, TellTaleH, 12, 14, 34, 34, pointingRight: false, green);
            if (rightBlink)
                DrawArrow(tellTalePixels, TellTaleW, TellTaleH, 146, 14, 34, 34, pointingRight: true, green);
            if (highBeam)
                DrawHighBeamIcon(tellTalePixels, TellTaleW, TellTaleH, 74, 16, blue);

            tellTaleTex.SetPixels32(tellTalePixels);
            tellTaleTex.Apply(false, false);
        }

        /// <summary>
        /// Renders the authentic 2012 BMW M5 F10 M-View HUD:
        /// - Smooth anti-aliased curved tachometer arch (translucent teal scale + bright aqua active RPM fill
        ///   + amber pre-redline + crimson redline + pale-lime outer rails &amp; tick notches),
        /// - Parallel curved row of 8 outlined amber->red shift-light trapezoids directly above the arch,
        /// - Large centered pale-mint Gear numeral (1..6 / R),
        /// - Crisp right-aligned digital speed (0..330 km/h) — nothing else!
        /// </summary>
        private void RenderCurvedMViewHudTexture(int speedKmh, int gear, float rpmNorm, bool shiftFlash)
        {
            System.Array.Clear(hudPixels, 0, hudPixels.Length);

            // Polar arch geometry (center below canvas -> graceful wide circular curve across upper half)
            const float cx = 256.0f;
            const float cy = -252.0f;
            const float maxAngRad = 30.8f * Mathf.Deg2Rad;
            const float rMainIn = 386.0f;
            const float rMainOut = 415.0f;
            const float rShiftIn = 422.5f;
            const float rShiftOut = 442.0f;

            // Palette matched directly to real 2012 BMW M5 F10 M-View HUD optical glass
            Color railTopCol     = new Color(0.84f, 0.94f, 0.76f, 0.92f);
            Color railBotCol     = new Color(0.66f, 0.78f, 0.62f, 0.62f);
            Color scaleTealCol   = new Color(0.36f, 0.64f, 0.72f, 0.56f);
            Color activeAquaCol  = new Color(0.64f, 0.90f, 0.90f, 0.88f);
            Color preRedAmber    = new Color(0.95f, 0.66f, 0.14f, 0.86f);
            Color activeAmber    = new Color(1.00f, 0.78f, 0.18f, 0.95f);
            Color redlineCol     = new Color(0.93f, 0.24f, 0.20f, 0.88f);
            Color activeRedCol   = new Color(1.00f, 0.20f, 0.16f, 0.96f);
            Color tickCol        = new Color(0.84f, 0.94f, 0.76f, 0.74f);
            Color shiftOutlineAm = new Color(0.88f, 0.59f, 0.27f, 0.76f);
            Color shiftOutlineRd = new Color(0.88f, 0.30f, 0.26f, 0.82f);

            // Progressive shift-light fill above 4800 RPM (rpmNorm > 0.635)
            float shiftProgress = Mathf.InverseLerp(0.63f, 0.95f, rpmNorm);

            // 1. Render curved tachometer arch + curved upper shift-light boxes analytically per pixel (razor-sharp AA!)
            for (int py = 80; py < HudH; py++)
            {
                float dy = (py + 0.5f) - cy;
                for (int px = 22; px < HudW - 22; px++)
                {
                    float dx = (px + 0.5f) - cx;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r < rMainIn - 2.0f || r > rShiftOut + 2.0f) continue;

                    // Angle from vertical (-maxAngRad on left = 0 RPM, +maxAngRad on right = redline)
                    float ang = Mathf.Atan2(dx, dy);
                    if (Mathf.Abs(ang) > maxAngRad + 0.015f) continue;

                    float u = (ang + maxAngRad) / (2f * maxAngRad); // 0.0 (left) -> 1.0 (right)
                    float edgeAngAA = Mathf.Clamp01((maxAngRad - Mathf.Abs(ang)) * r * 0.85f);
                    if (edgeAngAA <= 0.001f) continue;

                    // --- A. Main Curved Tachometer Arch ---
                    if (r >= rMainIn - 1.5f && r <= rMainOut + 1.5f)
                    {
                        float inBandAA = Mathf.Clamp01(Mathf.Min(r - rMainIn + 0.5f, rMainOut - r + 0.5f)) * edgeAngAA;
                        if (inBandAA > 0.001f)
                        {
                            // Base BMW M tachometer scale band + live glowing RPM fill
                            Color c;
                            bool isLit = u <= rpmNorm;
                            if (u >= 0.90f)
                                c = isLit ? activeRedCol : redlineCol;
                            else if (u >= 0.825f)
                                c = isLit ? activeAmber : preRedAmber;
                            else
                                c = isLit ? activeAquaCol : scaleTealCol;

                            // Subtle radial tick marks dividing the curved arch into 10 intervals
                            float uTick = u * 10.0f;
                            float distToTickPx = Mathf.Abs(uTick - Mathf.Round(uTick)) * (2f * maxAngRad * r / 10.0f);
                            bool isInnerTick = u > 0.03f && u < 0.97f && distToTickPx < 1.35f && r >= rMainIn + 11.5f;
                            if (isInnerTick)
                            {
                                float tCov = Mathf.Clamp01(1.35f - distToTickPx);
                                c = Color.Lerp(c, tickCol, tCov * 0.85f);
                            }

                            // Thin crisp curved top rail (bright pale-lime/white) & bottom rail
                            float topRailDist = Mathf.Abs(r - (rMainOut - 1.4f));
                            if (topRailDist < 2.2f)
                            {
                                float railCov = Mathf.Clamp01(1.8f - topRailDist);
                                c = Color.Lerp(c, railTopCol, railCov);
                            }
                            float botRailDist = Mathf.Abs(r - (rMainIn + 0.8f));
                            if (botRailDist < 1.5f)
                            {
                                float railCov = Mathf.Clamp01(1.25f - botRailDist);
                                c = Color.Lerp(c, railBotCol, railCov * 0.85f);
                            }

                            // Crisp start/end cap border lines
                            float distEndPx = (maxAngRad - Mathf.Abs(ang)) * r;
                            if (distEndPx < 2.1f)
                                c = Color.Lerp(c, railTopCol, Mathf.Clamp01(1.8f - distEndPx));

                            // Subtle crisp white needle marker right at the leading edge of active RPM
                            float leadDistPx = Mathf.Abs(u - rpmNorm) * (2f * maxAngRad * r);
                            if (rpmNorm > 0.02f && leadDistPx < 1.8f)
                                c = Color.Lerp(c, new Color(0.95f, 1.0f, 0.92f, 0.96f), Mathf.Clamp01(1.5f - leadDistPx));

                            c.a *= inBandAA;
                            BlendPixel(hudPixels, HudW, HudH, px, py, c);
                        }
                    }

                    // --- B. Curved Row of 8 Outlined Shift-Light Segments Directly Above the Arch ---
                    if (r >= rShiftIn - 1.5f && r <= rShiftOut + 1.5f)
                    {
                        const int shiftSegs = 8;
                        float segF = u * shiftSegs;
                        int segIdx = Mathf.Clamp(Mathf.FloorToInt(segF), 0, shiftSegs - 1);
                        float segLocal = segF - segIdx; // 0..1 within this curved block

                        float segArcLenPx = (2f * maxAngRad * r) / shiftSegs;
                        float gapPx = 3.2f;
                        float distFromSegEdgePx = Mathf.Min(segLocal, 1f - segLocal) * segArcLenPx - gapPx;
                        float distFromRadialEdgePx = Mathf.Min(r - rShiftIn, rShiftOut - r);

                        float boxSDF = Mathf.Min(distFromSegEdgePx, distFromRadialEdgePx);
                        if (boxSDF > -1.0f)
                        {
                            float insideAA = Mathf.Clamp01(boxSDF + 0.65f) * edgeAngAA;
                            bool isRedSeg = segIdx >= 6;
                            bool isBorder = boxSDF < 2.1f;

                            // Progressively fill shift lights from left to right when pushing high RPM!
                            float segThreshold = (segIdx + 0.35f) / shiftSegs;
                            bool segLit = shiftProgress > segThreshold;

                            Color sc;
                            if (segLit)
                            {
                                if (shiftFlash)
                                    sc = new Color(1.0f, 0.25f, 0.16f, 0.96f);
                                else if (isRedSeg)
                                    sc = new Color(0.98f, 0.22f, 0.18f, 0.92f);
                                else
                                    sc = new Color(0.98f, 0.68f, 0.16f, 0.90f);
                            }
                            else if (isBorder)
                            {
                                sc = isRedSeg ? shiftOutlineRd : shiftOutlineAm;
                            }
                            else
                            {
                                // Very subtle hollow glass tint inside unlit shift-light outline boxes
                                sc = isRedSeg ? new Color(0.65f, 0.16f, 0.14f, 0.10f) : new Color(0.65f, 0.42f, 0.14f, 0.09f);
                            }

                            sc.a *= insideAA;
                            BlendPixel(hudPixels, HudW, HudH, px, py, sc);
                        }
                    }
                }
            }

            // 2. Large Centered Bold Gear Numeral (1..6 or R) — clean BMW HUD typography, NO box, NO "D"!
            Color hudMint = new Color(0.86f, 0.94f, 0.78f, 0.94f);
            char gearChar = gear == -1 ? 'R' : (char)('0' + Mathf.Clamp(gear, 1, 6));
            DrawCleanGlyph(hudPixels, HudW, HudH, 232f, 24f, 48f, 82f, 9.5f, gearChar, hudMint);

            // 3. Right-side Crisp Digital Speed ("0".."330") + subtle lowercase "km/h"
            string spdStr = speedKmh.ToString();
            float spdW = 24f;
            float spdH = 42f;
            float spdPitch = 29f;
            float spdTotalW = (spdStr.Length - 1) * spdPitch + spdW;
            // Right-align digits cleanly next to the "km/h" label so 1, 2, or 3 digits never collide!
            float spdStartX = 398f - spdTotalW;
            for (int k = 0; k < spdStr.Length; k++)
                DrawCleanGlyph(hudPixels, HudW, HudH, spdStartX + k * spdPitch, 26f, spdW, spdH, 5.4f, spdStr[k], hudMint);

            Color32 unitMint = new Color32(214, 232, 198, 210);
            DrawMiniUnitText(hudPixels, HudW, HudH, 408, 27, 2, "km/h", unitMint);

            hudTex.SetPixels32(hudPixels);
            hudTex.Apply(false, false);
        }

        private static void BlendPixel(Color32[] buf, int w, int h, int x, int y, Color src)
        {
            if (x < 0 || x >= w || y < 0 || y >= h || src.a <= 0.002f) return;
            int idx = y * w + x;
            Color32 dst32 = buf[idx];
            float da = dst32.a / 255f;
            float sa = Mathf.Clamp01(src.a);
            float outA = sa + da * (1f - sa);
            if (outA <= 0.0001f) return;

            float inv = 1f / outA;
            float r = (src.r * sa + (dst32.r / 255f) * da * (1f - sa)) * inv;
            float g = (src.g * sa + (dst32.g / 255f) * da * (1f - sa)) * inv;
            float b = (src.b * sa + (dst32.b / 255f) * da * (1f - sa)) * inv;

            buf[idx] = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
        }

        /// <summary>
        /// Draws smooth, anti-aliased modern BMW HUD vector numerals ('0'..'9', 'R') using SDF capsules &amp; arcs.
        /// </summary>
        private static void DrawCleanGlyph(Color32[] buf, int w, int h, float x0, float y0, float gw, float gh, float stroke, char ch, Color col)
        {
            float halfT = stroke * 0.5f;
            int minX = Mathf.Max(0, Mathf.FloorToInt(x0 - stroke));
            int maxX = Mathf.Min(w - 1, Mathf.CeilToInt(x0 + gw + stroke));
            int minY = Mathf.Max(0, Mathf.FloorToInt(y0 - stroke));
            int maxY = Mathf.Min(h - 1, Mathf.CeilToInt(y0 + gh + stroke));

            // Normalized glyph coordinates u in [0,1] (left->right), v in [0,1] (bottom->top)
            float L = 0.14f, R = 0.86f, M = 0.50f;
            float B = 0.08f, T = 0.92f;

            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    Vector2 p = new Vector2(px + 0.5f, py + 0.5f);
                    float d = 1e6f;

                    Vector2 Pt(float u, float v) => new Vector2(x0 + u * gw, y0 + v * gh);

                    switch (ch)
                    {
                        case '0':
                            d = DistRoundedRectOutline(p, Pt(M, 0.5f), gw * 0.36f, gh * 0.42f, gw * 0.28f);
                            break;
                        case '1':
                            // Iconic BMW HUD "1": crisp vertical stem + clean angled top flag (no bottom bar)
                            d = Mathf.Min(
                                DistSegment(p, Pt(0.56f, B), Pt(0.56f, T)),
                                DistSegment(p, Pt(0.56f, T), Pt(0.28f, 0.78f)));
                            break;
                        case '2':
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.72f), gw * 0.35f, gh * 0.20f, -0.05f, 1.05f));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.84f, 0.69f), Pt(L, B)));
                            d = Mathf.Min(d, DistSegment(p, Pt(L, B), Pt(R, B)));
                            break;
                        case '3':
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.72f), gw * 0.34f, gh * 0.20f, -0.50f, 0.92f));
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.29f), gw * 0.35f, gh * 0.21f, -0.92f, 0.50f));
                            break;
                        case '4':
                            d = Mathf.Min(d, DistSegment(p, Pt(0.72f, B), Pt(0.72f, T)));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.72f, T), Pt(0.12f, 0.34f)));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.12f, 0.34f), Pt(0.88f, 0.34f)));
                            break;
                        case '5':
                            d = Mathf.Min(d, DistSegment(p, Pt(0.82f, T), Pt(0.22f, T)));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.22f, T), Pt(0.18f, 0.53f)));
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.32f), gw * 0.36f, gh * 0.24f, -0.92f, 0.78f));
                            break;
                        case '6':
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.31f), gw * 0.36f, gh * 0.23f, -1.0f, 1.0f));
                            d = Mathf.Min(d, DistArc(p, Pt(0.56f, 0.54f), gw * 0.42f, gh * 0.38f, 0.42f, 1.05f));
                            break;
                        case '7':
                            d = Mathf.Min(d, DistSegment(p, Pt(L, T), Pt(R, T)));
                            d = Mathf.Min(d, DistSegment(p, Pt(R, T), Pt(0.36f, B)));
                            break;
                        case '8':
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.72f), gw * 0.32f, gh * 0.20f, -1.0f, 1.0f));
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.29f), gw * 0.36f, gh * 0.22f, -1.0f, 1.0f));
                            break;
                        case '9':
                            d = Mathf.Min(d, DistArc(p, Pt(M, 0.69f), gw * 0.36f, gh * 0.23f, -1.0f, 1.0f));
                            d = Mathf.Min(d, DistArc(p, Pt(0.44f, 0.46f), gw * 0.42f, gh * 0.38f, -0.58f, 0.05f));
                            break;
                        case 'R':
                            d = Mathf.Min(d, DistSegment(p, Pt(0.20f, B), Pt(0.20f, T)));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.20f, T), Pt(0.56f, T)));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.20f, 0.50f), Pt(0.56f, 0.50f)));
                            d = Mathf.Min(d, DistArc(p, Pt(0.56f, 0.71f), gw * 0.28f, gh * 0.21f, -0.50f, 0.50f));
                            d = Mathf.Min(d, DistSegment(p, Pt(0.52f, 0.50f), Pt(0.84f, B)));
                            break;
                    }

                    float aa = Mathf.Clamp01((halfT - d) + 0.65f);
                    if (aa > 0.002f)
                    {
                        Color c = col;
                        c.a *= aa;
                        BlendPixel(buf, w, h, px, py, c);
                    }
                }
            }
        }

        private static float DistSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = Vector2.Dot(ab, ab);
            if (len2 < 1e-5f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }

        private static float DistRoundedRectOutline(Vector2 p, Vector2 center, float hx, float hy, float r)
        {
            Vector2 q = new Vector2(Mathf.Abs(p.x - center.x), Mathf.Abs(p.y - center.y)) - new Vector2(hx - r, hy - r);
            float signed = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
            return Mathf.Abs(signed);
        }

        /// <summary>
        /// Approximate Euclidean distance to an elliptical arc spanning [aStartPi * PI, aEndPi * PI] (0 = +X, 0.5 = +Y).
        /// </summary>
        private static float DistArc(Vector2 p, Vector2 center, float rx, float ry, float aStartPi, float aEndPi)
        {
            float a0 = aStartPi * Mathf.PI;
            float a1 = aEndPi * Mathf.PI;
            float ang = Mathf.Atan2((p.y - center.y) / Mathf.Max(1f, ry), (p.x - center.x) / Mathf.Max(1f, rx));

            float clamped = ang;
            if (a1 - a0 < Mathf.PI * 1.99f)
            {
                // Unwrap angle near [a0, a1]
                float mid = 0.5f * (a0 + a1);
                while (clamped - mid > Mathf.PI) clamped -= 2f * Mathf.PI;
                while (clamped - mid < -Mathf.PI) clamped += 2f * Mathf.PI;
                clamped = Mathf.Clamp(clamped, a0, a1);
            }

            Vector2 closest = new Vector2(center.x + Mathf.Cos(clamped) * rx, center.y + Mathf.Sin(clamped) * ry);
            return Vector2.Distance(p, closest);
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

        private static void DrawArrow(Color32[] buf, int w, int h, int x0, int y0, int aw, int ah, bool pointingRight, Color32 c)
        {
            int midY = ah / 2;
            for (int y = 0; y < ah; y++)
            {
                int dy = Mathf.Abs(y - midY);
                for (int x = 0; x < aw; x++)
                {
                    int lx = pointingRight ? x : (aw - 1 - x);
                    bool inStem = lx < aw / 2 && dy <= ah / 5;
                    bool inHead = lx >= aw / 2 && (aw - 1 - lx) >= dy;
                    if (inStem || inHead)
                        Plot(buf, w, h, x0 + x, y0 + y, c);
                }
            }
        }

        private static void DrawHighBeamIcon(Color32[] buf, int w, int h, int x0, int y0, Color32 c)
        {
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

        private static void DrawMiniUnitText(Color32[] buf, int w, int h, int startX, int yBottom, int scale, string text, Color32 c)
        {
            int cursor = startX;
            for (int ci = 0; ci < text.Length; ci++)
            {
                string[] rows = text[ci] switch
                {
                    'k' => new[] { "10000", "10000", "10010", "10100", "11000", "10100", "10010" },
                    'm' => new[] { "00000", "00000", "11010", "10101", "10101", "10101", "10101" },
                    '/' => new[] { "00001", "00010", "00100", "00100", "01000", "10000", "00000" },
                    'h' => new[] { "10000", "10000", "10110", "11001", "10001", "10001", "10001" },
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
