using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Animates the BMW M5 F10 interior cockpit elements:
    /// - 3D steering wheel rotation around its true tilted steering column pivot,
    /// - 3D speedometer & tachometer needles,
    /// - Subtle physical driver head inertia, snowbank jolt, and drift apex look-ahead,
    /// - Headlight + volumetric beam toggle [L] and camera view toggle [C].
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class BmwCockpitController : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("Cockpit Moving Parts")]
        public Transform steeringWheelPivot;
        public Transform speedNeedlePivot;
        public Transform tachNeedlePivot;

        [Header("Steering & Gauge Calibration")]
        [Tooltip("Visual steering wheel lock-to-lock half rotation in degrees.")]
        public float maxSteeringWheelVisualDeg = 380f;
        public Vector3 steeringLocalAxis = Vector3.forward;

        public float maxSpeedGaugeKmh = 330f;
        [Tooltip("Visual scale multiplier for displayed speedometer needle (1.5x makes 100 km/h read 150 km/h on the 330 km/h dial).")]
        public float speedometerVisualScale = 1.5f;
        public float maxSpeedSweepDeg = 240f;
        public float maxTachGaugeRpm = 8000f;
        public float maxTachSweepDeg = 240f;
        public Vector3 needleLocalAxis = Vector3.forward;

        [Header("Mouse Free-Look (Hold Left Mouse Button)")]
        public float mouseLookSensitivity = 0.24f;
        public float mouseLookReturnSpeed = 7.5f;

        [Header("Cameras (0 = Cockpit, 1 = Hood, 2 = Chase)")]
        public Camera mainCamera;
        public Transform cockpitEyeAnchor;
        public Transform hoodCamAnchor;
        public Transform chaseCamTarget;

        [Header("Headlights & Volumetrics")]
        public Light[] headlights;
        public GameObject[] volumetricHeadlightCones;

        [Header("Cockpit Drift Look-to-Apex (NeckFX) [K]")]
        public bool driftLookEnabled = true;

        private Quaternion steeringBaseLocalRot;
        private Quaternion speedNeedleBaseLocalRot;
        private Quaternion tachNeedleBaseLocalRot;

        private float displayedSpeedKmh;
        private float displayedRpm;

        private int cameraMode; // 0 = Cockpit (default), 1 = Hood, 2 = Chase
        public bool IsExteriorCamera => cameraMode != 0;
        private Vector3 headOffset;
        private Vector3 headOffsetVel;
        private float headLookYaw;
        private float headRoll;
        private float headRollVel;
        private float lastDriftAngleDeg;
        private float smoothedDriftTransitionRate;
        private float smoothedAccelLat;
        private float lastLateralSpeed;
        private float chaseTransitionRoll;
        private float mouseLookYaw;
        private float mouseLookPitch;
        private bool isMouseLooking;
        private float lastForwardSpeed;
        private float smoothedAccelLong;
        private Vector3 seatUserAdjust;
        private Vector3 chaseSmoothVel;
        private Vector3 chaseLookDir = Vector3.forward;
        private bool chaseLookInitialized;
        private int headlightMode; // 0 = Low Beam (Mijania), 1 = High Beam (Długie), 2 = Off
        private Quaternion[] baseHeadlightRots;
        private float[] baseHeadlightIntensities;
        private float[] baseHeadlightRanges;
        private float[] baseHeadlightSpotAngles;
        private float[] baseHeadlightInnerAngles;
        private Vector3[] baseConeScales;

        public int HeadlightMode => headlightMode;
        public bool IsHighBeamActive => headlightMode == 1;
        public string HeadlightToastText { get; private set; } = string.Empty;
        public float HeadlightToastTimer { get; private set; }
        public string DriftLookToastText { get; private set; } = string.Empty;
        public float DriftLookToastTimer { get; private set; }

        private Rigidbody carRb;
        private BmwWindshieldSnowAndWipers windshieldWipers;
        private BmwInteriorLighting interiorLighting;
        private BmwMirrorAirFreshener mirrorAirFreshener;
        private BmwPowerWindows powerWindows;
        private BmwSnowTireTracks snowTireTracks;
        private BmwTurnSignals turnSignals;
        private BmwMViewHudAndCluster mViewHud;
        private BmwExhaustEffects exhaustEffects;
        private BmwBrakeGlowAndSnowFX brakeGlowAndSnowFx;
        private DriftGame.Environment.WinterAtmosphereAndClipZones atmosphereAndClipZones;
        private DriftGame.Environment.BmwBlackIceSystem blackIceSystem;
        private BmwFrostAndBankScuffs frostAndBankScuffs;
        private BmwGamepadHaptics gamepadHaptics;
        private DriftGame.Environment.SnowfallFollowCamera snowfallRig;
        private Renderer[] noMotionCockpitRenderers;
        private int lastAppliedCameraMode = -1;

        private void Start()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();
            carRb = car != null ? car.GetComponent<Rigidbody>() : GetComponent<Rigidbody>();
            if (mainCamera == null) mainCamera = Camera.main;

            if (steeringWheelPivot != null) steeringBaseLocalRot = steeringWheelPivot.localRotation;
            if (speedNeedlePivot != null) speedNeedleBaseLocalRot = speedNeedlePivot.localRotation;
            if (tachNeedlePivot != null) tachNeedleBaseLocalRot = tachNeedlePivot.localRotation;

            if (car != null)
            {
                displayedSpeedKmh = car.SpeedKmh;
                displayedRpm = car.CurrentRpm;
            }

            // Auto-attach dynamic RAVE34 windshield snow & animated 3D wipers (works immediately without scene rebuild!)
            windshieldWipers = GetComponent<BmwWindshieldSnowAndWipers>();
            if (windshieldWipers == null)
            {
                windshieldWipers = gameObject.AddComponent<BmwWindshieldSnowAndWipers>();
                windshieldWipers.car = car;
            }

            // Auto-attach full BMW M5 F10 night interior illumination (buttons, climate LCD, classic amber cabin glow!)
            interiorLighting = GetComponent<BmwInteriorLighting>();
            if (interiorLighting == null)
            {
                interiorLighting = gameObject.AddComponent<BmwInteriorLighting>();
            }
            interiorLighting.InitializeInteriorLighting();

            // Auto-attach physically swinging 3D pine-tree air freshener under rear-view mirror (RAVE34 style!)
            mirrorAirFreshener = GetComponent<BmwMirrorAirFreshener>();
            if (mirrorAirFreshener == null)
            {
                mirrorAirFreshener = gameObject.AddComponent<BmwMirrorAirFreshener>();
                mirrorAirFreshener.car = car;
            }
            mirrorAirFreshener.InitializeAirFreshener();

            // Auto-attach hold [G]/[T] interactive BMW power front side windows (slides cleanly into door beltline!)
            powerWindows = GetComponent<BmwPowerWindows>();
            if (powerWindows == null)
            {
                powerWindows = gameObject.AddComponent<BmwPowerWindows>();
            }
            powerWindows.InitializePowerWindows();

            // Auto-attach real-time persistent 4-wheel snow tire tracks on road & snowbanks!
            snowTireTracks = GetComponent<BmwSnowTireTracks>();
            if (snowTireTracks == null)
            {
                snowTireTracks = gameObject.AddComponent<BmwSnowTireTracks>();
                snowTireTracks.car = car;
            }
            snowTireTracks.InitializeTireTracks();

            // Auto-attach BMW turn signals & hazard lights ([H] / [,] / [.])
            turnSignals = GetComponent<BmwTurnSignals>();
            if (turnSignals == null)
            {
                turnSignals = gameObject.AddComponent<BmwTurnSignals>();
                turnSignals.car = car;
            }
            turnSignals.InitializeTurnSignals();

            // Auto-attach BMW M-View Windshield Head-Up Display [U] & Live Center Cluster OLED
            mViewHud = GetComponent<BmwMViewHudAndCluster>();
            if (mViewHud == null)
            {
                mViewHud = gameObject.AddComponent<BmwMViewHudAndCluster>();
                mViewHud.car = car;
                mViewHud.cockpit = this;
                mViewHud.turnSignals = turnSignals;
            }
            mViewHud.InitializeHudAndCluster();

            // Auto-attach cold -6°C quad exhaust overrun flame flashes
            exhaustEffects = GetComponent<BmwExhaustEffects>();
            if (exhaustEffects == null)
            {
                exhaustEffects = gameObject.AddComponent<BmwExhaustEffects>();
                exhaustEffects.car = car;
            }
            exhaustEffects.InitializeExhaustEffects();

            // Auto-attach Feature #9: heated glowing brake rotors + 4-wheel & snowbank powder plumes
            brakeGlowAndSnowFx = GetComponent<BmwBrakeGlowAndSnowFX>();
            if (brakeGlowAndSnowFx == null)
            {
                brakeGlowAndSnowFx = gameObject.AddComponent<BmwBrakeGlowAndSnowFX>();
                brakeGlowAndSnowFx.car = car;
            }
            brakeGlowAndSnowFx.InitializeBrakeAndSnowFx();

            // Auto-attach Feature #10: low drifting winter ground mist + [J] Drift Clipping Zones
            atmosphereAndClipZones = GetComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
            if (atmosphereAndClipZones == null)
            {
                atmosphereAndClipZones = gameObject.AddComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
                atmosphereAndClipZones.car = car;
                atmosphereAndClipZones.track = car != null ? car.track : null;
            }
            atmosphereAndClipZones.InitializeAtmosphereAndZones();

            // Auto-attach Feature #6: slippery glazed Black Ice patches on selected sweeping bends
            blackIceSystem = GetComponent<DriftGame.Environment.BmwBlackIceSystem>();
            if (blackIceSystem == null)
            {
                blackIceSystem = gameObject.AddComponent<DriftGame.Environment.BmwBlackIceSystem>();
                blackIceSystem.track = car != null ? car.track : null;
            }
            blackIceSystem.InitializeBlackIce();
            if (car != null) car.blackIceSystem = blackIceSystem;

            // Auto-attach Feature #10: progressive winter frost on hood/bumpers + snowbank impact scuff dents
            frostAndBankScuffs = GetComponent<BmwFrostAndBankScuffs>();
            if (frostAndBankScuffs == null)
            {
                frostAndBankScuffs = gameObject.AddComponent<BmwFrostAndBankScuffs>();
                frostAndBankScuffs.car = car;
            }
            frostAndBankScuffs.InitializeFrostAndScuffs();

            // Auto-attach Feature #7: Xbox / PlayStation DualSense dual-motor haptic rumble
            gamepadHaptics = GetComponent<BmwGamepadHaptics>();
            if (gamepadHaptics == null)
            {
                gamepadHaptics = gameObject.AddComponent<BmwGamepadHaptics>();
                gamepadHaptics.car = car;
                gamepadHaptics.exhaustEffects = exhaustEffects;
            }

            snowfallRig = FindFirstObjectByType<DriftGame.Environment.SnowfallFollowCamera>();

            CacheBaseHeadlightSettings();
            ApplyHeadlightMode();

            // Upgrade all roadside streetlamps to natural misty atmospheric halos (removes streaky cones without rebuild!)
            DriftGame.Environment.StreetlampAtmosphereUpgrader.ApplyToSceneStreetlamps();

            CollectNoMotionCockpitRenderers();
            EnsureCockpitGaugeEmission();
            ApplyMotionVectorModesForCamera(force: true);
        }

        private void CollectNoMotionCockpitRenderers()
        {
            var list = new System.Collections.Generic.List<Renderer>(16);
            void AddHierarchy(Transform root)
            {
                if (root == null) return;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (!list.Contains(r)) list.Add(r);
                }
            }

            AddHierarchy(steeringWheelPivot);
            AddHierarchy(speedNeedlePivot);
            AddHierarchy(tachNeedlePivot);

            // Fallback name match in case scene wasn't rebuilt yet
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if ((n.Contains("steering_wheel") || n.Contains("gauge_needle") || n.Contains("speed_min_plastic") || n.Contains("tach_min_plastic"))
                    && !list.Contains(r))
                {
                    list.Add(r);
                }
            }

            noMotionCockpitRenderers = list.ToArray();
        }

        private void EnsureCockpitGaugeEmission()
        {
            // Runtime safeguard:
            // 1) Guarantee URP _EMISSION stays enabled on backlit BMW dials, needles, CarPlay, and rear lights,
            // 2) Enable the URP "MotionVectors" pass on opaque car materials so ForceNoMotion/Object modes
            //    always overwrite camera motion vectors (ZERO smear on steering wheel, mirrors, and gauges!).
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;

                    bool isTransparent = m.HasProperty("_Surface") && m.GetFloat("_Surface") > 0.5f;
                    if (!isTransparent)
                    {
                        m.SetShaderPassEnabled("MotionVectors", true);
                    }

                    string n = m.name.ToLowerInvariant();
                    if (n.Contains("gauge_emissive") || n.Contains("gauge_needle") || n.Contains("carplay")
                        || n.Contains("taillight_running_brake") || n.Contains("third_brake_light") || n.Contains("reverse_light_active"))
                    {
                        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                        m.EnableKeyword("_EMISSION");
                    }
                    else if (n.Contains("digital_gauge"))
                    {
                        m.DisableKeyword("_EMISSION");
                        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                    }
                }
            }
        }

        private void ApplyMotionVectorModesForCamera(bool force = false)
        {
            if (!force && lastAppliedCameraMode == cameraMode) return;
            lastAppliedCameraMode = cameraMode;

            if (noMotionCockpitRenderers == null) return;

            // In Cockpit view, rapid steering wheel rotation right in front of bright gauges & snow produces
            // huge object motion vectors that URP Motion Blur smears as stippled dots across the wheel rim.
            // ForceNoMotion writes exact (0,0) motion vectors so the spinning wheel & needles stay razor sharp!
            var mode = (cameraMode == 0)
                ? MotionVectorGenerationMode.ForceNoMotion
                : MotionVectorGenerationMode.Object;

            for (int i = 0; i < noMotionCockpitRenderers.Length; i++)
            {
                if (noMotionCockpitRenderers[i] != null)
                    noMotionCockpitRenderers[i].motionVectorGenerationMode = mode;
            }

            // Keep 3D animated wipers crisp (zero stippled motion-blur smear!) in Cockpit view too
            if (windshieldWipers != null && windshieldWipers.WiperRenderers != null)
            {
                var wRends = windshieldWipers.WiperRenderers;
                for (int i = 0; i < wRends.Length; i++)
                {
                    if (wRends[i] != null)
                        wRends[i].motionVectorGenerationMode = mode;
                }
            }

            if (interiorLighting != null && interiorLighting.ClimateLcdRenderer != null)
                interiorLighting.ClimateLcdRenderer.motionVectorGenerationMode = mode;

            if (mViewHud != null)
            {
                if (mViewHud.ClusterRenderer != null) mViewHud.ClusterRenderer.motionVectorGenerationMode = mode;
                if (mViewHud.HudRenderer != null) mViewHud.HudRenderer.motionVectorGenerationMode = mode;
            }

            if (mirrorAirFreshener != null && mirrorAirFreshener.Renderers != null)
            {
                var afRends = mirrorAirFreshener.Renderers;
                for (int i = 0; i < afRends.Length; i++)
                {
                    if (afRends[i] != null)
                        afRends[i].motionVectorGenerationMode = mode;
                }
            }
        }

        private void LateUpdate()
        {
            if (car == null || Time.deltaTime <= 0.00001f) return;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            if (snowfallRig != null)
                snowfallRig.highBeamBoost = IsHighBeamActive ? 1.0f : (headlightMode == 0 ? 0.35f : 0.0f);

            HandleShortcuts(dt);
            UpdateMouseLook(dt);
            UpdateSteeringAndNeedles(dt);
            UpdateCameraRig(dt);
        }

        private void CacheBaseHeadlightSettings()
        {
            if (headlights != null && headlights.Length > 0)
            {
                int n = headlights.Length;
                baseHeadlightRots = new Quaternion[n];
                baseHeadlightIntensities = new float[n];
                baseHeadlightRanges = new float[n];
                baseHeadlightSpotAngles = new float[n];
                baseHeadlightInnerAngles = new float[n];
                for (int i = 0; i < n; i++)
                {
                    if (headlights[i] == null) continue;
                    baseHeadlightRots[i] = headlights[i].transform.localRotation;
                    baseHeadlightIntensities[i] = headlights[i].intensity;
                    baseHeadlightRanges[i] = headlights[i].range;
                    baseHeadlightSpotAngles[i] = headlights[i].spotAngle;
                    baseHeadlightInnerAngles[i] = headlights[i].innerSpotAngle;
                }
            }

            if (volumetricHeadlightCones != null && volumetricHeadlightCones.Length > 0)
            {
                baseConeScales = new Vector3[volumetricHeadlightCones.Length];
                for (int i = 0; i < volumetricHeadlightCones.Length; i++)
                {
                    if (volumetricHeadlightCones[i] != null)
                        baseConeScales[i] = volumetricHeadlightCones[i].transform.localScale;
                }
            }
        }

        private void ApplyHeadlightMode()
        {
            bool lightsOn = headlightMode != 2;
            bool highBeam = headlightMode == 1;

            if (headlights != null && baseHeadlightIntensities != null)
            {
                for (int i = 0; i < headlights.Length; i++)
                {
                    Light l = headlights[i];
                    if (l == null) continue;
                    l.enabled = lightsOn;
                    if (!lightsOn) continue;

                    if (highBeam)
                    {
                        // BMW Xenon High Beams ("Długie"): tilt +2.6 deg higher, +68% power, +46m forest throw!
                        l.transform.localRotation = baseHeadlightRots[i] * Quaternion.Euler(-2.6f, 0f, 0f);
                        l.intensity = baseHeadlightIntensities[i] * 1.68f;
                        l.range = baseHeadlightRanges[i] + 46f;
                        l.spotAngle = Mathf.Min(78f, baseHeadlightSpotAngles[i] + 8f);
                        l.innerSpotAngle = Mathf.Min(56f, baseHeadlightInnerAngles[i] + 15f);
                    }
                    else
                    {
                        l.transform.localRotation = baseHeadlightRots[i];
                        l.intensity = baseHeadlightIntensities[i];
                        l.range = baseHeadlightRanges[i];
                        l.spotAngle = baseHeadlightSpotAngles[i];
                        l.innerSpotAngle = baseHeadlightInnerAngles[i];
                    }
                }
            }

            if (volumetricHeadlightCones != null && baseConeScales != null)
            {
                for (int i = 0; i < volumetricHeadlightCones.Length; i++)
                {
                    GameObject cone = volumetricHeadlightCones[i];
                    if (cone == null) continue;
                    cone.SetActive(lightsOn);
                    if (lightsOn)
                    {
                        Vector3 s = baseConeScales[i];
                        cone.transform.localScale = highBeam ? new Vector3(s.x * 1.12f, s.y * 1.12f, s.z * 1.38f) : s;
                    }
                }
            }
        }

        private void HandleShortcuts(float dt)
        {
            if (HeadlightToastTimer > 0f)
                HeadlightToastTimer = Mathf.Max(0f, HeadlightToastTimer - dt);
            if (DriftLookToastTimer > 0f)
                DriftLookToastTimer = Mathf.Max(0f, DriftLookToastTimer - dt);

            var kb = Keyboard.current;
            var pad = Gamepad.current;

            bool toggleDriftLook = kb != null && kb.kKey.wasPressedThisFrame;
            bool switchCam = (kb != null && kb.cKey.wasPressedThisFrame)
                || (pad != null && (car == null || !car.IsFailedOffTrack) && pad.buttonNorth.wasPressedThisFrame);
            bool cycleLights = (kb != null && kb.lKey.wasPressedThisFrame)
                || (pad != null && pad.dpad.up.wasPressedThisFrame);

            if (toggleDriftLook)
            {
                driftLookEnabled = !driftLookEnabled;
                DriftLookToastText = driftLookEnabled
                    ? "KAMERA DRIFT LOOK-TO-APEX: WŁĄCZONA  [K]"
                    : "KAMERA DRIFT LOOK-TO-APEX: WYŁĄCZONA  [K]";
                DriftLookToastTimer = 2.2f;
            }

            if (switchCam)
            {
                cameraMode = (cameraMode + 1) % 3;
                mouseLookYaw = 0f;
                mouseLookPitch = 0f;
                if (cameraMode == 2)
                {
                    chaseLookInitialized = false;
                    chaseSmoothVel = Vector3.zero;
                }
                ApplyMotionVectorModesForCamera();
            }

            if (cycleLights)
            {
                headlightMode = (headlightMode + 1) % 3;
                ApplyHeadlightMode();
                HeadlightToastText = headlightMode switch
                {
                    0 => "ŚWIATŁA: MIJANIA  [L]",
                    1 => "ŚWIATŁA: DROGOWE (DŁUGIE)  [L]",
                    _ => "ŚWIATŁA: WYŁĄCZONE  [L]"
                };
                HeadlightToastTimer = 2.2f;
            }

            // Optional fine seat adjustment inside cockpit: [ / ] height
            if (cameraMode == 0 && kb != null)
            {
                if (kb.rightBracketKey.isPressed) seatUserAdjust.y = Mathf.Clamp(seatUserAdjust.y + 0.08f * dt, -0.08f, 0.10f);
                if (kb.leftBracketKey.isPressed) seatUserAdjust.y = Mathf.Clamp(seatUserAdjust.y - 0.08f * dt, -0.08f, 0.10f);
            }
        }

        private void UpdateMouseLook(float dt)
        {
            var mouse = Mouse.current;
            var pad = Gamepad.current;
            Vector2 rightStick = pad != null ? pad.rightStick.ReadValue() : Vector2.zero;
            bool padLooking = rightStick.sqrMagnitude > 0.022f; // 0.15 radial deadzone
            isMouseLooking = (mouse != null && mouse.leftButton.isPressed) || padLooking;

            if (mouse != null && mouse.leftButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                mouseLookYaw += delta.x * mouseLookSensitivity;
                mouseLookPitch -= delta.y * mouseLookSensitivity;

                if (cameraMode == 0)
                {
                    mouseLookYaw = Mathf.Clamp(mouseLookYaw, -105f, 105f);
                    mouseLookPitch = Mathf.Clamp(mouseLookPitch, -28f, 34f);
                }
                else if (cameraMode == 1)
                {
                    mouseLookYaw = Mathf.Clamp(mouseLookYaw, -95f, 95f);
                    mouseLookPitch = Mathf.Clamp(mouseLookPitch, -22f, 30f);
                }
                else
                {
                    mouseLookYaw = Mathf.Repeat(mouseLookYaw + 180f, 360f) - 180f;
                    mouseLookPitch = Mathf.Clamp(mouseLookPitch, -8f, 44f);
                }
            }
            else if (padLooking)
            {
                // Smooth proportional right-stick look in cockpit / exterior orbit (returns cleanly when released!)
                float targetYaw = cameraMode == 2 ? rightStick.x * 165f : rightStick.x * 95f;
                float targetPitch = cameraMode == 2 ? Mathf.Clamp(-rightStick.y * 28f, -6f, 36f) : Mathf.Clamp(-rightStick.y * 24f, -22f, 28f);
                float stickLerp = 1f - Mathf.Exp(-10.5f * dt);
                mouseLookYaw = Mathf.Lerp(mouseLookYaw, targetYaw, stickLerp);
                mouseLookPitch = Mathf.Lerp(mouseLookPitch, targetPitch, stickLerp);
            }
            else
            {
                // Smoothly return head / exterior orbit back to default position when LMB & Right Stick are released!
                float returnLerp = 1f - Mathf.Exp(-mouseLookReturnSpeed * dt);
                mouseLookYaw = Mathf.Lerp(mouseLookYaw, 0f, returnLerp);
                mouseLookPitch = Mathf.Lerp(mouseLookPitch, 0f, returnLerp);
                if (Mathf.Abs(mouseLookYaw) < 0.04f) mouseLookYaw = 0f;
                if (Mathf.Abs(mouseLookPitch) < 0.04f) mouseLookPitch = 0f;
            }
        }

        private void UpdateSteeringAndNeedles(float dt)
        {
            if (steeringWheelPivot != null)
            {
                // Full 450-degree BMW drift rack lock visually mirrors fast self-aligning counter-steer!
                float visualLockDeg = Mathf.Max(maxSteeringWheelVisualDeg, 450f);
                float wheelAngle = -car.NormalizedSteer * visualLockDeg;
                steeringWheelPivot.localRotation = steeringBaseLocalRot * Quaternion.AngleAxis(wheelAngle, steeringLocalAxis);
            }

            float needleSmooth = 1f - Mathf.Exp(-16f * dt);
            displayedSpeedKmh = Mathf.Lerp(displayedSpeedKmh, car.SpeedKmh, needleSmooth);
            displayedRpm = Mathf.Lerp(displayedRpm, car.CurrentRpm, needleSmooth);

            // Authentic BMW M5 F10 ignition needle Gauge Sweep (0 -> max -> 0 on startup / [P] ignition!)
            float sweepOverride = car.GaugeSweep01;

            if (speedNeedlePivot != null)
            {
                float scaledKmh = displayedSpeedKmh * Mathf.Max(0.1f, speedometerVisualScale);
                float speedT = Mathf.Max(Mathf.Clamp01(scaledKmh / Mathf.Max(10f, maxSpeedGaugeKmh)), sweepOverride);
                float sweep = -speedT * maxSpeedSweepDeg;
                speedNeedlePivot.localRotation = speedNeedleBaseLocalRot * Quaternion.AngleAxis(sweep, needleLocalAxis);
            }

            if (tachNeedlePivot != null)
            {
                float rpmT = Mathf.Max(Mathf.Clamp01(displayedRpm / Mathf.Max(1000f, maxTachGaugeRpm)), sweepOverride);
                float sweep = -rpmT * maxTachSweepDeg;
                tachNeedlePivot.localRotation = tachNeedleBaseLocalRot * Quaternion.AngleAxis(sweep, needleLocalAxis);
            }
        }

        private void UpdateCameraRig(float dt)
        {
            if (mainCamera == null) return;

            // Track real lateral G-forces & drift left<->right transition whip velocity (for RAVE34 visceral head swing!)
            float rawAccelLong = Mathf.Clamp((car.ForwardSpeedMs - lastForwardSpeed) / dt, -14f, 14f);
            lastForwardSpeed = car.ForwardSpeedMs;
            smoothedAccelLong = Mathf.Lerp(smoothedAccelLong, rawAccelLong, 1f - Mathf.Exp(-6.5f * dt));

            float rawAccelLat = Mathf.Clamp((car.LateralSpeedMs - lastLateralSpeed) / dt, -16f, 16f);
            lastLateralSpeed = car.LateralSpeedMs;
            smoothedAccelLat = Mathf.Lerp(smoothedAccelLat, rawAccelLat, 1f - Mathf.Exp(-7.5f * dt));

            float rawDriftRate = Mathf.Clamp((car.DriftAngleDeg - lastDriftAngleDeg) / dt, -180f, 180f);
            lastDriftAngleDeg = car.DriftAngleDeg;
            smoothedDriftTransitionRate = Mathf.Lerp(smoothedDriftTransitionRate, rawDriftRate, 1f - Mathf.Exp(-8.5f * dt));

            if (cameraMode == 0 && cockpitEyeAnchor != null)
            {
                float snowJitter = 0f;
                if (car.SnowbankImpactIntensity > 0.14f && car.SpeedKmh > 8f)
                {
                    snowJitter = (Mathf.PerlinNoise(Time.time * 22f, 1.3f) - 0.5f) * 0.022f * car.SnowbankImpactIntensity;
                }

                // Spring-damped lateral driver head sway + whip during left<->right drift transitions!
                float transitionKickX = Mathf.Clamp(-smoothedDriftTransitionRate * 0.00032f - smoothedAccelLat * 0.0022f, -0.036f, 0.036f);
                float driftOffsetX = Mathf.Clamp(-car.DriftAngleDeg * 0.00072f + transitionKickX, -0.056f, 0.056f);
                Vector3 targetOffset = new Vector3(
                    driftOffsetX,
                    snowJitter,
                    Mathf.Clamp(-smoothedAccelLong * 0.0014f, -0.020f, 0.018f)
                );
                headOffset = Vector3.SmoothDamp(headOffset, targetOffset, ref headOffsetVel, 0.095f);

                // RAVE34-style dynamic drift apex swing (smoothly swings across the windshield on transitions!) + Q/E manual peek
                float manualPeek = 0f;
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.qKey.isPressed) manualPeek -= 34f;
                    if (kb.eKey.isPressed) manualPeek += 34f;
                }

                // Feature #8: Enhanced Assetto-Corsa / RAVE34 NeckFX "Look-to-Apex + Drift Vector" cockpit head tracking ([K] toggles!)
                float targetGlance = 0f;
                if (driftLookEnabled && !isMouseLooking && car.ForwardSpeedMs > 1.8f)
                {
                    float speedWeight = Mathf.Clamp01((car.SpeedKmh - 10f) / 36f);
                    // 1) Look naturally along actual sideways drift travel vector through the windshield!
                    float driftVectorLook = car.DriftAngleDeg * 0.56f + smoothedDriftTransitionRate * 0.032f;
                    // 2) Anticipatory steering look-to-apex on corner entry before the rear steps out
                    float apexSteerLook = car.NormalizedSteer * 7.5f * speedWeight;
                    // Blend smoothly: steering anticipation dominates straight, drift-vector dominates during slides
                    float driftBlend = Mathf.Clamp01(Mathf.Abs(car.DriftAngleDeg) / 16f);
                    targetGlance = Mathf.Clamp(Mathf.Lerp(apexSteerLook, driftVectorLook, driftBlend) * speedWeight, -28.0f, 28.0f);
                }

                float lookRate = Mathf.Abs(targetGlance + manualPeek) > Mathf.Abs(headLookYaw) ? 7.6f : 5.0f;
                headLookYaw = Mathf.Lerp(headLookYaw, targetGlance + manualPeek, 1f - Mathf.Exp(-lookRate * dt));

                // Tactile RAVE34 horizon tilt (roll) reacting to sideways G-force AND left<->right transition whip!
                float targetRoll = Mathf.Clamp(
                    -car.DriftAngleDeg * 0.075f - smoothedDriftTransitionRate * 0.026f - smoothedAccelLat * 0.14f,
                    -5.2f, 5.2f);
                headRoll = Mathf.SmoothDamp(headRoll, targetRoll, ref headRollVel, 0.11f);
                float pitchNod = Mathf.Clamp(-smoothedAccelLong * 0.10f, -1.1f, 1.3f);

                mainCamera.transform.position = cockpitEyeAnchor.TransformPoint(headOffset + seatUserAdjust);
                mainCamera.transform.rotation = cockpitEyeAnchor.rotation * Quaternion.Euler(
                    3.4f + pitchNod + mouseLookPitch,
                    headLookYaw + mouseLookYaw,
                    headRoll);
                // Keep cockpit FOV steady at 59 deg so gauges stay large, crisp, and legible at all speeds!
                mainCamera.fieldOfView = 59f;
            }
            else if (cameraMode == 1 && hoodCamAnchor != null)
            {
                mainCamera.transform.SetPositionAndRotation(
                    hoodCamAnchor.position,
                    hoodCamAnchor.rotation * Quaternion.Euler(mouseLookPitch, mouseLookYaw, 0f));
                mainCamera.fieldOfView = 66f;
            }
            else
            {
                // Smooth drift chase camera — strictly horizontal XZ look direction + optional 360-deg LMB orbit + transition whip!
                Vector3 carFwdFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                if (carFwdFlat.sqrMagnitude < 0.0001f) carFwdFlat = Vector3.forward;
                carFwdFlat.Normalize();

                Vector3 targetLookFwd = carFwdFlat;
                if (carRb != null)
                {
                    Vector3 velFlat = Vector3.ProjectOnPlane(carRb.linearVelocity, Vector3.up);
                    // Lean chase camera nicely into drift velocity when moving FORWARD so big sideways angles look dramatic!
                    if (car.ForwardSpeedMs > 2.8f && velFlat.sqrMagnitude > 8f)
                    {
                        Vector3 velDirFlat = velFlat.normalized;
                        if (Vector3.Dot(carFwdFlat, velDirFlat) > 0.15f)
                        {
                            targetLookFwd = Vector3.Slerp(carFwdFlat, velDirFlat, 0.58f).normalized;
                        }
                    }
                }

                if (!chaseLookInitialized)
                {
                    chaseLookDir = targetLookFwd;
                    chaseLookInitialized = true;
                }
                else
                {
                    chaseLookDir = Vector3.Slerp(chaseLookDir, targetLookFwd, 1f - Mathf.Exp(-7.2f * dt)).normalized;
                }

                Vector3 lookTarget = transform.position + Vector3.up * 0.9f;
                Vector3 desiredPos;

                bool hasOrbitOffset = Mathf.Abs(mouseLookYaw) > 0.02f || Mathf.Abs(mouseLookPitch) > 0.02f;
                if (hasOrbitOffset)
                {
                    Vector3 orbitedFwd = Quaternion.AngleAxis(mouseLookYaw, Vector3.up) * chaseLookDir;
                    Vector3 rightAxis = Vector3.Cross(Vector3.up, orbitedFwd).normalized;
                    float elevDeg = Mathf.Clamp(11.0f + mouseLookPitch, 3.0f, 54.0f);
                    Vector3 camDirFromCar = Quaternion.AngleAxis(elevDeg, rightAxis) * (-orbitedFwd);
                    desiredPos = lookTarget + camDirFromCar * 5.76f;
                }
                else
                {
                    // Subtle lateral whip swing during left<->right drift transitions
                    Vector3 chaseRight = Vector3.Cross(Vector3.up, chaseLookDir).normalized;
                    float whipSideOffset = Mathf.Clamp(-smoothedDriftTransitionRate * 0.0045f, -0.42f, 0.42f);
                    desiredPos = transform.position - chaseLookDir * 5.65f + chaseRight * whipSideOffset + Vector3.up * 2.02f;
                }

                float smoothTime = isMouseLooking ? 0.025f : 0.085f;
                mainCamera.transform.position = Vector3.SmoothDamp(mainCamera.transform.position, desiredPos, ref chaseSmoothVel, smoothTime);
                Vector3 toCar = lookTarget - mainCamera.transform.position;
                if (toCar.sqrMagnitude > 0.001f)
                {
                    float targetChaseRoll = isMouseLooking
                        ? 0f
                        : Mathf.Clamp(-smoothedDriftTransitionRate * 0.016f - car.DriftAngleDeg * 0.025f, -2.4f, 2.4f);
                    chaseTransitionRoll = Mathf.Lerp(chaseTransitionRoll, targetChaseRoll, 1f - Mathf.Exp(-6.5f * dt));

                    float rotSpeed = isMouseLooking ? 28f : 12f;
                    Quaternion targetRot = Quaternion.LookRotation(toCar, Vector3.up) * Quaternion.Euler(0f, 0f, chaseTransitionRoll);
                    mainCamera.transform.rotation = Quaternion.Slerp(
                        mainCamera.transform.rotation,
                        targetRot,
                        1f - Mathf.Exp(-rotSpeed * dt));
                }
                mainCamera.fieldOfView = 65f;
            }
        }
    }
}
