using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// RAVE34-inspired dynamic windshield snow & frost accumulation with animated 3D BMW Aerotwin wipers:
    /// - Projects a live 128x64 snow accumulation mask onto the BMW M5 F10 front windshield mesh
    ///   (plus light wind-blown snow droplets on the left & right side windows),
    /// - Accumulates organic snow crystals faster at high speed, during deep snow drifts, and on snowbank impacts,
    /// - Sweeps two 3D animated wiper blades fitted mathematically to the curved windshield surface, physically
    ///   erasing accumulated snow along their exact sweep arcs in real time!
    /// - Press [V] to cycle wiper modes: Intermittent (default) -> Low -> High -> Off.
    /// </summary>
    public sealed class BmwWindshieldSnowAndWipers : MonoBehaviour
    {
        public enum WiperMode
        {
            Intermittent = 0,
            Low = 1,
            High = 2,
            Off = 3
        }

        public BmwSnowDriftController car;
        public WiperMode currentMode = WiperMode.Intermittent;

        [Header("Snow Accumulation Tuning")]
        [Tooltip("Base snowfall accumulation rate on the windshield when parked.")]
        public float baseAccumulationRate = 0.022f;
        [Tooltip("Additional accumulation rate at 100 km/h driving into the blizzard.")]
        public float speedAccumulationBoost = 0.062f;

        private const int MaskW = 256;
        private const int MaskH = 128;

        private Texture2D snowMaskTex;
        private byte[] maskBytes;
        private float[] maskFloat;
        private float[] flakeSeed;

        private Material frontGlassMat;
        private readonly List<Material> sideGlassMats = new List<Material>(2);
        private Renderer[] wiperRenderers;

        // Real-world 2012 BMW M5 F10 tandem wiper proportions (650mm driver / 450mm passenger blade):
        // - Driver blade (pivot u=0.048, len=0.502, 2..83.5 deg): tracks parallel to the 84-deg tilted BMW A-pillar
        //   leaving a slim ~4.5% left snowy margin and clearing a tall, wide forward view!
        // - Passenger blade (pivot u=0.540, len=0.455, 2..122 deg): shifted right with expanded reach up under
        //   the rear-view mirror and far across the passenger side, leaving the classic top-center V-notch & upper-right corner!
        private const float GlassAspectV = 0.52f;
        private static readonly Vector2 LeftPivotUV = new Vector2(0.048f, -0.080f);
        private static readonly Vector2 RightPivotUV = new Vector2(0.540f, -0.080f);
        private const float LeftBladeLenUV = 0.502f;
        private const float RightBladeLenUV = 0.455f;
        private const float LeftBladeInnerUV = 0.020f;
        private const float RightBladeInnerUV = 0.020f;
        private const float LeftStartDeg = 2f;
        private const float LeftEndDeg = 83.5f;
        private const float RightStartDeg = 2f;
        private const float RightEndDeg = 122f;

        // 3D animated wiper transforms fitted onto the windshield surface
        private Transform leftWiperPivot;
        private Transform rightWiperPivot;
        private Quaternion leftWiperBaseRot;
        private Quaternion rightWiperBaseRot;

        // Wiper sweep state (0 = parked at cowl, 1 = full upright sweep)
        private float wiperT;
        private float prevWiperT;
        private int wiperDir = 1; // +1 sweeping up, -1 returning down, 0 resting
        private float intermittentPauseTimer = 2.6f;
        private float streakScroll;
        private float maskUploadTimer;
        private bool maskDirty = true;

        public string WiperToastText { get; private set; } = string.Empty;
        public float WiperToastTimer { get; private set; }
        public Renderer[] WiperRenderers => wiperRenderers;
        public float WiperSpeedNorm { get; private set; }
        public float WiperReversalPulse { get; private set; }

        private static readonly int SnowMaskTexId = Shader.PropertyToID("_SnowMaskTex");
        private static readonly int GlassOriginOsId = Shader.PropertyToID("_GlassOriginOS");
        private static readonly int GlassRightOsId = Shader.PropertyToID("_GlassRightOS");
        private static readonly int GlassUpOsId = Shader.PropertyToID("_GlassUpOS");
        private static readonly int IsSideWindowId = Shader.PropertyToID("_IsSideWindow");
        private static readonly int SideSnowAmountId = Shader.PropertyToID("_SideSnowAmount");
        private static readonly int StreakOffsetId = Shader.PropertyToID("_StreakOffset");
        private static readonly int SpeedNormId = Shader.PropertyToID("_SpeedNorm");
        private static readonly int LeftWiperParamsId = Shader.PropertyToID("_LeftWiperParams");
        private static readonly int RightWiperParamsId = Shader.PropertyToID("_RightWiperParams");
        private static readonly int WiperStreakStrengthId = Shader.PropertyToID("_WiperStreakStrength");

        private float wiperStreakVisibility = 0.58f;

        private void Start()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Shader snowGlassShader = Shader.Find("DriftGame/WindshieldSnowGlass");
            if (snowGlassShader == null)
            {
                Debug.LogWarning("[BMW Winter Drift] Nie znaleziono shadera DriftGame/WindshieldSnowGlass.");
                enabled = false;
                return;
            }

            InitSnowMaskTexture();
            SetupWindshieldAndSideGlass(snowGlassShader);
        }

        private void InitSnowMaskTexture()
        {
            snowMaskTex = new Texture2D(MaskW, MaskH, TextureFormat.R8, mipChain: false, linear: true)
            {
                name = "BMW_WindshieldSnowMask",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            maskBytes = new byte[MaskW * MaskH];
            maskFloat = new float[MaskW * MaskH];
            flakeSeed = new float[MaskW * MaskH];

            // Precompute organic spatial flake variation + rich characteristic unwiped snowy corners & wiper ridge
            for (int y = 0; y < MaskH; y++)
            {
                float v = (y + 0.5f) / MaskH;
                for (int x = 0; x < MaskW; x++)
                {
                    float u = (x + 0.5f) / MaskW;
                    int idx = y * MaskW + x;

                    float n = Mathf.PerlinNoise(u * 13.5f + 3.1f, v * 7.8f + 7.4f) * 0.62f
                            + Mathf.PerlinNoise(u * 32.0f + 11.2f, v * 18.0f + 1.9f) * 0.38f;
                    flakeSeed[idx] = 0.55f + n * 0.90f;

                    float sweepCov = EvaluateAnyWiperArcCoverage(u, v);
                    float ridgeBand = EvaluateWiperEdgeRidge(u, v);

                    // Unwiped corners, top-center V-triangle behind mirror, and left A-pillar margin start
                    // distinctly coated in winter snow; the pushed outer wiper arc gets a crisp snow/slush rim;
                    // the wiped driver/passenger viewing arcs stay crystal clear with light fresh droplets!
                    float unwipedSnow = Mathf.Clamp01(0.68f + n * 0.28f);
                    float wipedClear = 0.05f + n * 0.07f;
                    float initVal = Mathf.Lerp(unwipedSnow, wipedClear, sweepCov);
                    initVal = Mathf.Clamp01(initVal + ridgeBand * (0.28f + n * 0.16f));

                    maskFloat[idx] = initVal;
                    maskBytes[idx] = (byte)Mathf.Clamp(Mathf.RoundToInt(initVal * 255f), 0, 255);
                }
            }

            snowMaskTex.SetPixelData(maskBytes, 0);
            snowMaskTex.Apply(false, false);
        }

        private void SetupWindshieldAndSideGlass(Shader snowGlassShader)
        {
            Renderer frontGlass = null;
            var sideGlasses = new List<Renderer>(2);

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("cockpit_glassf_window"))
                    frontGlass = r;
                else if (n.Contains("cockpit_glasslf_window") || n.Contains("cockpit_glassrf_window"))
                    sideGlasses.Add(r);
            }

            if (frontGlass != null)
            {
                frontGlassMat = new Material(snowGlassShader) { name = "BMW_WindshieldSnow_Mat" };
                frontGlassMat.SetTexture(SnowMaskTexId, snowMaskTex);
                frontGlassMat.SetFloat(IsSideWindowId, 0f);
                frontGlassMat.SetVector(LeftWiperParamsId, new Vector4(LeftPivotUV.x, LeftPivotUV.y, LeftBladeLenUV, LeftEndDeg * Mathf.Deg2Rad));
                frontGlassMat.SetVector(RightWiperParamsId, new Vector4(RightPivotUV.x, RightPivotUV.y, RightBladeLenUV, RightEndDeg * Mathf.Deg2Rad));
                frontGlassMat.SetFloat(WiperStreakStrengthId, wiperStreakVisibility);
                ConfigureGlassObjectSpaceProjection(frontGlass, frontGlassMat, isSideWindow: false);
                frontGlass.sharedMaterial = frontGlassMat;

                BuildFitted3DWipers(frontGlass);
            }

            if (sideGlasses.Count > 0)
            {
                foreach (var sg in sideGlasses)
                {
                    var instMat = new Material(snowGlassShader) { name = $"BMW_SideWindowSnow_{sg.gameObject.name}" };
                    instMat.SetFloat(IsSideWindowId, 1f);
                    instMat.SetFloat(SideSnowAmountId, 0.52f);
                    ConfigureGlassObjectSpaceProjection(sg, instMat, isSideWindow: true);
                    sg.sharedMaterial = instMat;
                    sideGlassMats.Add(instMat);
                }
            }
        }

        private void ConfigureGlassObjectSpaceProjection(Renderer glassRenderer, Material mat, bool isSideWindow)
        {
            var mf = glassRenderer.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Transform carT = transform;
            Transform gT = glassRenderer.transform;

            // Project car-space X (width) or Z (for side windows) and car-space Y (height) into glass object space
            Vector3 horizontalCarAxis = isSideWindow ? carT.forward : carT.right;
            Vector3 rightOS = gT.InverseTransformDirection(horizontalCarAxis).normalized;
            Vector3 upOS = gT.InverseTransformDirection(carT.up).normalized;

            Vector3[] verts = mf.sharedMesh.vertices;
            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;

            for (int i = 0; i < verts.Length; i++)
            {
                float u = Vector3.Dot(verts[i], rightOS);
                float v = Vector3.Dot(verts[i], upOS);
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }

            float width = Mathf.Max(0.05f, maxU - minU);
            float height = Mathf.Max(0.05f, maxV - minV);
            Vector3 originOS = rightOS * minU + upOS * minV;

            mat.SetVector(GlassOriginOsId, new Vector4(originOS.x, originOS.y, originOS.z, 1f));
            mat.SetVector(GlassRightOsId, rightOS / width);
            mat.SetVector(GlassUpOsId, upOS / height);
        }

        private void BuildFitted3DWipers(Renderer frontGlass)
        {
            var mf = frontGlass.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Transform carT = transform;
            Transform gT = frontGlass.transform;
            Vector3[] verts = mf.sharedMesh.vertices;

            // Measure exact front windshield geometry in car-local space
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float bottomZSum = 0f, topZSum = 0f;
            int bottomCount = 0, topCount = 0;

            var localPts = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 lp = carT.InverseTransformPoint(gT.TransformPoint(verts[i]));
                localPts[i] = lp;
                if (lp.x < minX) minX = lp.x;
                if (lp.x > maxX) maxX = lp.x;
                if (lp.y < minY) minY = lp.y;
                if (lp.y > maxY) maxY = lp.y;
            }

            float spanX = Mathf.Max(0.5f, maxX - minX);
            float spanY = Mathf.Max(0.25f, maxY - minY);

            for (int i = 0; i < localPts.Length; i++)
            {
                float vNorm = (localPts[i].y - minY) / spanY;
                if (vNorm < 0.14f) { bottomZSum += localPts[i].z; bottomCount++; }
                else if (vNorm > 0.86f) { topZSum += localPts[i].z; topCount++; }
            }

            float bottomZ = bottomCount > 0 ? bottomZSum / bottomCount : 1.05f;
            float topZ = topCount > 0 ? topZSum / topCount : 0.35f;

            // Compute windshield plane tangent-up vector and outward surface normal in car-local space
            Vector3 glassUpDir = new Vector3(0f, spanY, topZ - bottomZ).normalized;
            Vector3 glassOutNormal = Vector3.Cross(Vector3.right, glassUpDir).normalized;
            if (glassOutNormal.y < 0f) glassOutNormal = -glassOutNormal;

            // Dark satin matte-black BMW Aerotwin wiper material
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            var wiperMat = new Material(urpLit) { name = "BMW_WiperBlade_Mat" };
            wiperMat.SetColor("_BaseColor", new Color(0.045f, 0.048f, 0.055f, 1f));
            wiperMat.SetFloat("_Smoothness", 0.28f);
            wiperMat.SetShaderPassEnabled("MotionVectors", true);

            var wipersRoot = new GameObject("BMW_WindshieldWipers");
            wipersRoot.transform.SetParent(carT, false);
            wipersRoot.layer = carT.gameObject.layer;

            var rends = new List<Renderer>(6);

            // Compute exact forward (+Z) clearance over the windshield's convex center bulge WITHOUT lifting wipers upward into the glass!
            float maxCenterZ = bottomZ;
            for (int i = 0; i < localPts.Length; i++)
            {
                float vNorm = (localPts[i].y - minY) / spanY;
                if (vNorm < 0.18f && localPts[i].z > maxCenterZ)
                    maxCenterZ = localPts[i].z;
            }
            float cowlZ = maxCenterZ + 0.018f;

            // Tuck BOTH wiper pivots cleanly down at the bottom cowl edge (below the visible dashboard rim)
            // so parked blades sit discreetly at the very bottom of the windshield, NEVER floating in mid-glass!
            Vector3 leftPivotLocal = new Vector3(
                Mathf.Lerp(minX, maxX, LeftPivotUV.x),
                minY - 0.022f,
                cowlZ);

            Vector3 rightPivotLocal = new Vector3(
                Mathf.Lerp(minX, maxX, RightPivotUV.x),
                minY - 0.022f,
                cowlZ);

            // Align pivot Z axis along outward glass normal so rotating around local Z sweeps flat across the windshield!
            Quaternion baseAlign = Quaternion.LookRotation(glassOutNormal, glassUpDir);

            // Match 3D wiper blade lengths 1:1 with the UV sweep radii so rubber tips trace the exact snow ridge!
            float leftLenMeters = Mathf.Clamp(spanX * LeftBladeLenUV, 0.50f, 0.76f);
            float rightLenMeters = Mathf.Clamp(spanX * RightBladeLenUV, 0.46f, 0.70f);

            leftWiperPivot = CreateSingleWiperAssembly(wipersRoot.transform, "DriverWiperPivot", leftPivotLocal, baseAlign, leftLenMeters, wiperMat, rends);
            rightWiperPivot = CreateSingleWiperAssembly(wipersRoot.transform, "PassengerWiperPivot", rightPivotLocal, baseAlign, rightLenMeters, wiperMat, rends);

            leftWiperBaseRot = leftWiperPivot.localRotation;
            rightWiperBaseRot = rightWiperPivot.localRotation;
            wiperRenderers = rends.ToArray();

            ApplyWiperBladeTransforms(0f);
        }

        private static Transform CreateSingleWiperAssembly(
            Transform parent,
            string pivotName,
            Vector3 localPos,
            Quaternion baseRot,
            float totalLength,
            Material mat,
            List<Renderer> rendsOut)
        {
            var pivot = new GameObject(pivotName);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = localPos;
            pivot.transform.localRotation = baseRot;
            pivot.layer = parent.gameObject.layer;

            // Pivot nut cap
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "PivotCap";
            Destroy(cap.GetComponent<Collider>());
            cap.transform.SetParent(pivot.transform, false);
            cap.transform.localPosition = Vector3.zero;
            cap.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            cap.transform.localScale = new Vector3(0.026f, 0.012f, 0.026f);
            ConfigureWiperPart(cap, mat, rendsOut);

            // Sleek low-profile BMW wiper arm extending along local +X (parked flat at bottom cowl)
            float armLen = totalLength * 0.52f;
            var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            arm.name = "WiperArm";
            Destroy(arm.GetComponent<Collider>());
            arm.transform.SetParent(pivot.transform, false);
            arm.transform.localPosition = new Vector3(armLen * 0.5f, 0.005f, 0.004f);
            arm.transform.localScale = new Vector3(armLen, 0.0075f, 0.006f);
            ConfigureWiperPart(arm, mat, rendsOut);

            // Slim Aerotwin rubber blade hugging the windshield surface
            float bladeLen = totalLength * 0.80f;
            var blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blade.name = "AerotwinBlade";
            Destroy(blade.GetComponent<Collider>());
            blade.transform.SetParent(pivot.transform, false);
            blade.transform.localPosition = new Vector3(totalLength * 0.58f, 0.007f, -0.002f);
            blade.transform.localScale = new Vector3(bladeLen, 0.009f, 0.008f);
            ConfigureWiperPart(blade, mat, rendsOut);

            return pivot.transform;
        }

        private static void ConfigureWiperPart(GameObject go, Material mat, List<Renderer> rendsOut)
        {
            go.layer = go.transform.parent.gameObject.layer;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            rendsOut.Add(mr);
        }

        private void EnsureSnowMaskReady()
        {
            int expected = MaskW * MaskH;
            if (snowMaskTex != null && maskFloat != null && maskFloat.Length == expected
                && maskBytes != null && maskBytes.Length == expected
                && flakeSeed != null && flakeSeed.Length == expected)
                return;

            if (snowMaskTex != null) Destroy(snowMaskTex);
            InitSnowMaskTexture();
            if (frontGlassMat != null)
                frontGlassMat.SetTexture(SnowMaskTexId, snowMaskTex);
        }

        private WiperMode lastActiveMode = WiperMode.Intermittent;

        private void Update()
        {
            EnsureSnowMaskReady();
            float dt = Time.deltaTime;
            if (WiperToastTimer > 0f)
                WiperToastTimer = Mathf.Max(0f, WiperToastTimer - dt);

            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool pressOffToggle = kb != null && kb.bKey.wasPressedThisFrame;
            bool pressCycle = (kb != null && kb.vKey.wasPressedThisFrame) || (pad != null && pad.leftStickButton.wasPressedThisFrame);

            if (Time.timeScale > 0.01f)
            {
                // [B] Instant one-press Wipers OFF / ON toggle!
                if (pressOffToggle)
                {
                    if (currentMode != WiperMode.Off)
                    {
                        lastActiveMode = currentMode;
                        currentMode = WiperMode.Off;
                        WiperToastText = "WYCIERACZKI: WYŁĄCZONE (B — włącz / V — tryb)";
                    }
                    else
                    {
                        currentMode = lastActiveMode == WiperMode.Off ? WiperMode.Intermittent : lastActiveMode;
                        intermittentPauseTimer = 0.05f;
                        if (wiperDir == 0) wiperDir = 1;
                        WiperToastText = GetModeToastText(currentMode);
                    }
                    WiperToastTimer = 2.6f;
                }
                // [V] or Pad L3: Cycle wiper modes: Off -> Intermittent -> Low -> High -> Off
                else if (pressCycle)
                {
                    currentMode = currentMode switch
                    {
                        WiperMode.Off => WiperMode.Intermittent,
                        WiperMode.Intermittent => WiperMode.Low,
                        WiperMode.Low => WiperMode.High,
                        _ => WiperMode.Off
                    };
                    if (currentMode != WiperMode.Off)
                    {
                        lastActiveMode = currentMode;
                        intermittentPauseTimer = 0.05f; // Immediate responsive sweep when toggling ON!
                        if (wiperDir == 0) wiperDir = 1;
                    }
                    WiperToastText = GetModeToastText(currentMode);
                    WiperToastTimer = 2.6f;
                }
            }

            float speedKmh = car != null ? car.SpeedKmh : 0f;
            float fwdSpeedKmh = car != null ? Mathf.Max(0f, car.ForwardSpeedMs * 3.6f) : 0f;
            float speedNorm = Mathf.Clamp01(fwdSpeedKmh / 115f);
            float snowbankBoost = car != null ? car.SnowbankImpactIntensity * (speedKmh > 10f ? 0.42f : 0f) : 0f;
            float driftSprayBoost = (car != null && car.IsDrifting) ? car.RearSlipIntensity * 0.06f : 0f;

            // Droplets stay 100% stationary when parked — wind only streams them backward once actually driving!
            float moveGate = Mathf.Clamp01((fwdSpeedKmh - 5f) / 28f);
            streakScroll += dt * (moveGate * moveGate * (0.35f + speedNorm * 1.45f));
            wiperStreakVisibility = Mathf.Lerp(wiperStreakVisibility, 0.36f, 1f - Mathf.Exp(-0.35f * dt));
            if (frontGlassMat != null)
            {
                frontGlassMat.SetFloat(StreakOffsetId, streakScroll);
                frontGlassMat.SetFloat(SpeedNormId, speedNorm);
                frontGlassMat.SetFloat(WiperStreakStrengthId, wiperStreakVisibility);
            }
            for (int i = 0; i < sideGlassMats.Count; i++)
            {
                if (sideGlassMats[i] != null)
                {
                    sideGlassMats[i].SetFloat(StreakOffsetId, streakScroll);
                    sideGlassMats[i].SetFloat(SpeedNormId, speedNorm);
                }
            }

            // 1. Deposit falling blizzard snow onto windshield mask
            float accumDelta = (baseAccumulationRate + speedNorm * speedAccumulationBoost + snowbankBoost + driftSprayBoost) * dt;
            if (accumDelta > 0.00001f)
            {
                for (int i = 0; i < maskFloat.Length; i++)
                {
                    float next = maskFloat[i] + accumDelta * flakeSeed[i];
                    if (next > 0.98f) next = 0.98f;
                    maskFloat[i] = next;
                }
                maskDirty = true;
            }

            // 2. Step wiper motor & physically wipe snow mask along swept arcs
            prevWiperT = wiperT;
            int prevDir = wiperDir;
            StepWiperMotor(dt, speedNorm, snowbankBoost);
            ApplyWiperBladeTransforms(wiperT);

            // Expose live blade sweep velocity & stroke-reversal pulse for subtle cockpit wiper rubber audio!
            float deltaT = Mathf.Abs(wiperT - prevWiperT);
            float instantSpeed = dt > 0.0001f ? Mathf.Clamp01((deltaT / dt) / 2.2f) : 0f;
            WiperSpeedNorm = Mathf.Lerp(WiperSpeedNorm, instantSpeed, 1f - Mathf.Exp(-20f * dt));
            if (WiperReversalPulse > 0f)
                WiperReversalPulse = Mathf.Max(0f, WiperReversalPulse - dt * 10f);
            if (prevDir != 0 && wiperDir != prevDir)
                WiperReversalPulse = 1f;

            if (deltaT > 0.0005f)
            {
                WipeSnowMaskBetween(prevWiperT, wiperT);
                wiperStreakVisibility = Mathf.Min(0.82f, wiperStreakVisibility + Mathf.Abs(wiperT - prevWiperT) * 0.45f);
                maskDirty = true;
            }

            // 3. Upload R8 mask texture at ~30 Hz (ultra-lightweight 8 KB upload -> zero frame stutter!)
            maskUploadTimer += dt;
            if (maskDirty && maskUploadTimer >= 0.032f)
            {
                maskUploadTimer = 0f;
                maskDirty = false;
                for (int i = 0; i < maskFloat.Length; i++)
                    maskBytes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(maskFloat[i] * 255f), 0, 255);
                snowMaskTex.SetPixelData(maskBytes, 0);
                snowMaskTex.Apply(false, false);
            }
        }

        private static string GetModeToastText(WiperMode mode)
        {
            return mode switch
            {
                WiperMode.Intermittent => "WYCIERACZKI: PRZERYWANE (AUTO)  [B — wyłącz]",
                WiperMode.Low => "WYCIERACZKI: CIĄGŁE (WOLNE)  [B — wyłącz]",
                WiperMode.High => "WYCIERACZKI: SZYBKIE (ZAMIEĆ)  [B — wyłącz]",
                _ => "WYCIERACZKI: WYŁĄCZONE  [B/V — włącz]"
            };
        }

        private void StepWiperMotor(float dt, float speedNorm, float snowbankBoost)
        {
            if (currentMode == WiperMode.Off)
            {
                // Return blades cleanly to parked cowl position
                if (wiperT > 0.001f)
                {
                    wiperT = Mathf.Max(0f, wiperT - 1.45f * dt);
                    wiperDir = wiperT > 0.001f ? -1 : 0;
                }
                else
                {
                    wiperT = 0f;
                    wiperDir = 0;
                }
                return;
            }

            if (wiperDir == 0)
            {
                // Pause between intermittent sweeps (speeds up automatically in heavy snowbank splash!)
                float pauseDecay = 1f + speedNorm * 0.85f + snowbankBoost * 4f;
                intermittentPauseTimer -= dt * pauseDecay;
                if (intermittentPauseTimer <= 0f)
                    wiperDir = 1;
                return;
            }

            float sweepRate = currentMode switch
            {
                WiperMode.High => 2.55f,
                WiperMode.Low => 1.65f,
                _ => 1.55f
            };

            wiperT += wiperDir * sweepRate * dt;
            if (wiperT >= 1f)
            {
                wiperT = 1f;
                wiperDir = -1;
            }
            else if (wiperT <= 0f)
            {
                wiperT = 0f;
                if (currentMode == WiperMode.Intermittent)
                {
                    wiperDir = 0;
                    intermittentPauseTimer = 4.2f;
                }
                else
                {
                    wiperDir = 1;
                }
            }
        }

        private void ApplyWiperBladeTransforms(float linearT)
        {
            // Smooth ease-in-out motor curve so blades accelerate & decelerate like real BMW wipers
            float eased = linearT * linearT * (3f - 2f * linearT);

            // Parked flat at bottom cowl (3 deg), sweeping smoothly up to 85 deg (driver) / 80 deg (passenger)
            // leaving an authentic unwiped snowy strip along the A-pillar, top rim, and upper corners!
            if (leftWiperPivot != null)
                leftWiperPivot.localRotation = leftWiperBaseRot * Quaternion.AngleAxis(Mathf.Lerp(LeftStartDeg, LeftEndDeg, eased), Vector3.forward);
            if (rightWiperPivot != null)
                rightWiperPivot.localRotation = rightWiperBaseRot * Quaternion.AngleAxis(Mathf.Lerp(RightStartDeg, RightEndDeg, eased), Vector3.forward);
        }

        private void WipeSnowMaskBetween(float t0, float t1)
        {
            float e0 = t0 * t0 * (3f - 2f * t0);
            float e1 = t1 * t1 * (3f - 2f * t1);

            float aMin = Mathf.Min(e0, e1);
            float aMax = Mathf.Max(e0, e1);

            float leftAngMin = Mathf.Lerp(LeftStartDeg, LeftEndDeg, aMin) * Mathf.Deg2Rad;
            float leftAngMax = Mathf.Lerp(LeftStartDeg, LeftEndDeg, aMax) * Mathf.Deg2Rad;
            float rightAngMin = Mathf.Lerp(RightStartDeg, RightEndDeg, aMin) * Mathf.Deg2Rad;
            float rightAngMax = Mathf.Lerp(RightStartDeg, RightEndDeg, aMax) * Mathf.Deg2Rad;

            const float angPad = 0.032f;

            int totalLen = maskFloat.Length;
            for (int y = 0; y < MaskH; y++)
            {
                float v = (y + 0.5f) / MaskH;
                int row = y * MaskW;
                for (int x = 0; x < MaskW; x++)
                {
                    int idx = row + x;
                    if (idx >= totalLen) return;
                    float u = (x + 0.5f) / MaskW;
                    float wL = EvaluateBladeSweepSoft(u, v, LeftPivotUV, LeftBladeInnerUV, LeftBladeLenUV, leftAngMin - angPad, leftAngMax + angPad);
                    float wR = EvaluateBladeSweepSoft(u, v, RightPivotUV, RightBladeInnerUV, RightBladeLenUV, rightAngMin - angPad, rightAngMax + angPad);
                    float wipeStrength = Mathf.Max(wL, wR);
                    if (wipeStrength > 0.001f)
                    {
                        // Clean crisp wipe inside the swept arc
                        maskFloat[idx] *= Mathf.Lerp(1f, 0.025f, wipeStrength);
                    }
                    else if (EvaluateAnyWiperArcCoverage(u, v) < 0.20f)
                    {
                        // Wiper tips push a thin ridge of wet snow/slush strictly outside the union of both swept arcs!
                        float ridgeL = EvaluateBladeTipRidge(u, v, LeftPivotUV, LeftBladeLenUV, leftAngMin, leftAngMax, true, LeftEndDeg * Mathf.Deg2Rad);
                        float ridgeR = EvaluateBladeTipRidge(u, v, RightPivotUV, RightBladeLenUV, rightAngMin, rightAngMax, false, RightEndDeg * Mathf.Deg2Rad);
                        float ridge = Mathf.Max(ridgeL, ridgeR);
                        if (ridge > 0.001f)
                            maskFloat[idx] = Mathf.Min(0.99f, maskFloat[idx] + ridge * 0.055f);
                    }
                }
            }
        }

        private static float EvaluateBladeSweepSoft(
            float u, float v, Vector2 pivot, float rMin, float rMax, float angMinRad, float angMaxRad)
        {
            // Aspect-correct distance for BMW M5 F10 windshield (slantHeight / width = 0.52)
            float dx = (u - pivot.x);
            float dy = (v - pivot.y) * GlassAspectV;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r < rMin - 0.015f || r > rMax + 0.016f) return 0f;

            float ang = Mathf.Atan2(dy, dx);
            if (ang < angMinRad - 0.03f || ang > angMaxRad + 0.03f) return 0f;

            // Crisp 1.8% wiper rubber edge so the semicircular swept arc is unmistakably sharp yet smooth!
            float rIn = Mathf.Clamp01((r - (rMin - 0.012f)) / 0.018f);
            float rOut = Mathf.Clamp01(((rMax + 0.012f) - r) / 0.020f);
            float aIn = Mathf.Clamp01((ang - (angMinRad - 0.024f)) / 0.030f);
            float aOut = Mathf.Clamp01(((angMaxRad + 0.024f) - ang) / 0.030f);
            return rIn * rOut * aIn * aOut;
        }

        private static float EvaluateBladeTipRidge(
            float u, float v, Vector2 pivot, float rMax, float angMinRad, float angMaxRad, bool includeStopRidge, float endAngRad)
        {
            float dx = u - pivot.x;
            float dy = (v - pivot.y) * GlassAspectV;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float ang = Mathf.Atan2(dy, dx);

            // Outer semicircular slush ridge just past blade tip (rMax .. rMax + 0.026)
            float outerRidge = 0f;
            if (r >= rMax && r <= rMax + 0.026f && ang >= angMinRad - 0.02f && ang <= angMaxRad + 0.02f)
            {
                float d = (r - (rMax + 0.010f)) / 0.014f;
                outerRidge = Mathf.Clamp01(1f - d * d);
            }

            // Left vertical snow bank pushed against the upright driver wiper stop line along the A-pillar
            float stopRidge = 0f;
            if (includeStopRidge && angMaxRad >= endAngRad - 0.06f && r >= 0.02f && r <= rMax + 0.014f)
            {
                float dAng = (ang - (endAngRad + 0.022f)) / 0.026f;
                if (Mathf.Abs(dAng) < 1f)
                    stopRidge = Mathf.Clamp01(1f - dAng * dAng);
            }

            return Mathf.Max(outerRidge, stopRidge);
        }

        private static float EvaluateWiperEdgeRidge(float u, float v)
        {
            float cov = EvaluateAnyWiperArcCoverage(u, v);
            if (cov > 0.20f) return 0f;

            float rL = EvaluateBladeTipRidge(u, v, LeftPivotUV, LeftBladeLenUV, LeftStartDeg * Mathf.Deg2Rad, LeftEndDeg * Mathf.Deg2Rad, true, LeftEndDeg * Mathf.Deg2Rad);
            float rR = EvaluateBladeTipRidge(u, v, RightPivotUV, RightBladeLenUV, RightStartDeg * Mathf.Deg2Rad, RightEndDeg * Mathf.Deg2Rad, false, RightEndDeg * Mathf.Deg2Rad);
            return Mathf.Max(rL, rR);
        }

        private static float EvaluateAnyWiperArcCoverage(float u, float v)
        {
            float wL = EvaluateBladeSweepSoft(u, v, LeftPivotUV, LeftBladeInnerUV, LeftBladeLenUV, LeftStartDeg * Mathf.Deg2Rad, LeftEndDeg * Mathf.Deg2Rad);
            float wR = EvaluateBladeSweepSoft(u, v, RightPivotUV, RightBladeInnerUV, RightBladeLenUV, RightStartDeg * Mathf.Deg2Rad, RightEndDeg * Mathf.Deg2Rad);
            return Mathf.Max(wL, wR);
        }

        private void OnDestroy()
        {
            if (snowMaskTex != null) Destroy(snowMaskTex);
            if (frontGlassMat != null) Destroy(frontGlassMat);
            for (int i = 0; i < sideGlassMats.Count; i++)
            {
                if (sideGlassMats[i] != null) Destroy(sideGlassMats[i]);
            }
            sideGlassMats.Clear();
        }
    }
}
