using System;
using DriftGame.Environment;
using DriftGame.Procedural;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Realistic RAVE34-inspired RWD winter snow drift physics controller for the BMW M5 F10:
    /// - 4-corner raycast spring-damper suspension with front & rear anti-roll bars and real weight transfer,
    /// - True Pacejka combined-slip friction circle on low-grip winter snow & icy tire ruts,
    /// - Real simulated driven wheel angular velocity (wheelspin), M Active LSD, S63 V8 torque curve,
    ///   clutch kick [Left Shift], handbrake rear-lock initiation [Space], and drift-smart Auto / Manual [M, Z/X] gearbox,
    /// - Authentic BMW pneumatic-trail self-aligning front caster that NEVER fights turn-in, smoothly catches
    ///   sideways slides when releasing steering, and opens full 56-degree counter-steer lock on demand,
    /// - Progressive roadside snowbanks (zaspy) and high-speed breakthrough off-track failure.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class BmwSnowDriftController : MonoBehaviour
    {
        [Serializable]
        public class WheelAxlePoint
        {
            public string name;
            public Transform suspensionMount;
            public Transform steerPivot;
            public Transform spinPivot;
            public bool isFront;
            public bool isLeft;
            public float tireRadius = 0.34f;

            [HideInInspector] public float currentCompression;
            [HideInInspector] public float spinAngleDeg;
            [HideInInspector] public bool isGrounded;
            [HideInInspector] public float snowbankDepth;
            [HideInInspector] public Vector3 contactPoint;
            [HideInInspector] public float angularVel;       // True wheel angular velocity (rad/s)
            [HideInInspector] public float normalLoad;       // Current dynamic vertical load (N)
            [HideInInspector] public float slipRatioLong;    // Longitudinal slip ratio kappa
            [HideInInspector] public float slipAngleRad;     // Lateral slip angle alpha (rad)
            [HideInInspector] public float relaxedSlipAngleRad; // Transient Pacejka relaxation-length slip angle (rad)
            [HideInInspector] public float appliedBrakeTorqueNm; // Live brake torque for rotor thermal glow simulation
            [HideInInspector] public Vector3 hitNormal;
            [HideInInspector] public float rutIceFactor;
            [HideInInspector] public Vector3 oemHubLocalPos;
            [HideInInspector] public bool hasOemHubPos;
        }

        [Header("Track Reference")]
        public WinterForestTrack track;
        public BmwBlackIceSystem blackIceSystem;

        [Header("Steering & Ignition")]
        [Range(0.5f, 1.8f)]
        public float steeringSensitivity = 1.0f;

        [Header("Wheels (FL, FR, RL, RR)")]
        public WheelAxlePoint[] wheels = new WheelAxlePoint[4];

        [Header("Suspension & Weight Transfer (BMW M5 F10 ~1850 kg)")]
        public float vehicleMass = 1850f;
        public float suspensionRestLength = 0.42f;
        public float suspensionTravel = 0.19f;
        public float suspensionSpring = 34500f;
        public float suspensionDamper = 4000f;
        [Tooltip("Asymmetric compression (bump) damping — softer squat/dive into corners (Atthree/RVP inspired).")]
        public float suspensionBumpDamper = 3200f;
        [Tooltip("Asymmetric extension (rebound) damping (~1.75x stiffer) — planted weight transfer on drift transitions!")]
        public float suspensionReboundDamper = 5600f;
        [Tooltip("Progressive hydraulic/rubber bump-stop stiffness in the top 22% of suspension compression.")]
        public float bumpStopStiffness = 58000f;
        [Tooltip("Tire carcass lateral relaxation length (meters) for silky, non-twitchy slip build-up (TLab inspired).")]
        public float tireRelaxationLength = 0.36f;
        public float frontAntiRoll = 9200f;
        public float rearAntiRoll = 6800f;
        public LayerMask groundMask = ~0;

        [Header("BMW S63 4.4L Twin-Turbo V8 & M-DCT Drivetrain")]
        [Tooltip("Peak engine torque in N*m (BMW M5 F10 ~680-740 N*m tuned for snappy snow wheelspin).")]
        public float peakEngineTorqueNm = 740f;
        public float reverseTorqueNm = 520f;
        public float maxReverseSpeedKmh = 42f;
        public float maxFrontBrakeTorqueNm = 3400f;
        public float maxRearBrakeTorqueNm = 1750f;
        public float handbrakeLockTorqueNm = 4200f;
        public float wheelInertia = 1.35f;
        public float lsdLockStiffness = 32f;
        public float idleRpm = 850f;
        public float redlineRpm = 7200f;
        public bool manualTransmission;

        [Header("Winter Snow Tires & RAVE34 Drift Balance")]
        [Tooltip("Peak winter snow tire lateral friction on front axle (crisp turn-in & counter-steer bite).")]
        public float frontSnowMu = 0.64f;
        [Tooltip("Peak winter snow tire lateral friction on rear axle (playful RWD breakaway on snow).")]
        public float rearSnowMu = 0.53f;
        [Tooltip("Longitudinal winter snow-lug traction for strong 0-150 km/h pull, braking, and carrying speed through drifts.")]
        public float snowLongitudinalMu = 1.08f;
        [Tooltip("Reflected engine flywheel inertia (kg*m^2) so wheels spool smoothly through gears instead of slamming redline instantly.")]
        public float engineFlywheelInertia = 0.24f;
        [Tooltip("Maximum front wheel steering angle during straight/normal turn-in at low speed.")]
        public float maxTurnInAngle = 44f;
        [Tooltip("Full drift counter-steer lock angle so deep 50-65 deg snow slides can be caught smoothly.")]
        public float maxDriftSteerAngle = 56f;
        [Range(0f, 1f)]
        [Tooltip("Natural BMW front caster self-alignment when releasing steering mid-drift (0.92 = balanced lift-off recovery & throttle-steered drift equilibrium).")]
        public float selfAligningCaster = 0.92f;
        [Tooltip("Steering rack turn-in responsiveness.")]
        public float steerTurnInSpeed = 9.5f;
        [Tooltip("Steering rack self-align / counter-steer catch speed.")]
        public float steerCatchSpeed = 13.5f;
        [Tooltip("Gentle progressive yaw-rate stabilizer only at extreme spinout angular velocities (never fights turn-in).")]
        public float extremeYawDampTorque = 1450f;

        [Header("Roadside Snowbanks (Zaspy) & Off-Track Failure")]
        [Tooltip("Progressive snow-plow drag applied when tires enter roadside snowbanks.")]
        public float snowbankQuadraticDrag = 88f;
        public float snowbankLinearResistance = 6200f;
        [Tooltip("Seconds buried stationary in a deep snowbank before triggering stuck failure.")]
        public float stuckInSnowbankTimeout = 1.75f;

        [Header("Visual Feedback & Particles")]
        public ParticleSystem leftRearSnowSpray;
        public ParticleSystem rightRearSnowSpray;
        public Light[] brakeLights;
        public Light[] reverseLights;
        [Tooltip("Main rear taillight lens/bulb material that brightens deep red when pressing S (brake).")]
        public Material taillightEmissiveMat;
        [Tooltip("Long 3rd center stop-light strip at the top of the rear window (OFF when driving, bright red on S).")]
        public Material thirdBrakeLightMat;
        [Tooltip("Dedicated white reverse-light strip in the BMW trunk taillights (OFF normally, crisp white in R).")]
        public Material reverseLightMat;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color IdleTaillightEmission = new Color(0.28f, 0.0f, 0.0025f, 1f);
        private static readonly Color ActiveBrakeEmission = new Color(0.78f, 0.0f, 0.0065f, 1f);
        private static readonly Color ActiveThirdBrakeEmission = new Color(0.90f, 0.0f, 0.0075f, 1f);
        private static readonly Color ActiveReverseEmission = new Color(2.45f, 2.60f, 2.85f, 1f);

        // Authentic BMW M5 F10 6-gear drift-tuned ratios (1st: ~61, 2nd: ~103, 3rd: ~152, 6th: ~330 km/h)
        private static readonly float[] GearRatios = { 4.60f, 2.82f, 1.92f, 1.42f, 1.10f, 0.88f };
        private static readonly float[] GearMinUpshiftKmh = { 24f, 60f, 100f, 138f, 175f, 999f };
        private const float FinalDriveRatio = 3.15f;
        private const float ReverseGearRatio = 3.35f;
        private const float DrivetrainEfficiency = 0.88f;

        // Live telemetry read by cockpit gauges, steering wheel, audio, and overlay UI
        public float SpeedKmh { get; private set; }
        public float ForwardSpeedMs { get; private set; }
        public float LateralSpeedMs { get; private set; }
        public float CurrentRpm { get; private set; } = 850f;
        public int CurrentGear { get; private set; } = 1; // -1 = R, 1..6 = forward gears
        public float NormalizedSteer { get; private set; } // -1..+1 relative to maxDriftSteerAngle
        public float EffectiveSteerAngleDeg { get; private set; }
        public float RawSteerInput { get; private set; }
        public float DriftAngleDeg { get; private set; }
        public bool IsDrifting { get; private set; }
        public bool IsHittingRevLimiter { get; private set; }
        public bool IsShiftCutting => shiftTorqueCutTimer > 0f;
        public float RearSlipIntensity { get; private set; }
        public float RearWheelSpinRatio { get; private set; }
        public float SnowbankImpactIntensity { get; private set; }
        public float TotalDistanceMeters { get; private set; }
        public float DriftScore { get; private set; }
        public float CurrentComboPoints { get; private set; }
        public float DriftComboMultiplier { get; private set; } = 1f;
        public float RunElapsedSeconds { get; private set; }
        public bool RunTimerActive { get; private set; }
        public float TrackProgress01 { get; private set; }
        public float BestLapSeconds { get; private set; }
        public float BestDriftScore { get; private set; }
        public string LapBannerText { get; private set; } = string.Empty;
        public float LapBannerTimer { get; private set; }
        public float SuspensionImpactPulse { get; private set; }
        public bool IsFailedOffTrack { get; private set; }
        public string FailureReason { get; private set; } = string.Empty;
        public bool EngineRunning { get; private set; } = true;
        public bool IsCrankingStarter { get; private set; }
        /// <summary>0..1 progress through the 0.62s starter crank so audio catches fire organically on the final compression stroke.</summary>
        public float StarterCrankProgress01 { get; private set; }
        /// <summary>1.0 right at V8 cold-start ignition catch, tapering through the open-valve cold-start bark &amp; fast-idle bulgot.</summary>
        public float ColdStartBark01 { get; private set; }
        public bool IsOnBlackIce { get; private set; }
        public bool IsAbsPulsing { get; private set; }
        public bool IsUsingAnalogGamepad { get; private set; }
        /// <summary>0..1 animated BMW M5 F10 needle sweep pulse on ignition ON (0 -> 1 -> 0).</summary>
        public float GaugeSweep01 { get; private set; }
        public float ThrottleInput { get; private set; }
        public float BrakeInput { get; private set; }
        public bool HandbrakeActive { get; private set; }
        public bool ClutchPressed { get; private set; }
        public string ModeNotificationText { get; private set; } = string.Empty;
        public float ModeNotificationTimer { get; private set; }

        private Rigidbody rb;
        private int lastTrackNodeHint = -1;
        private Vector3 lastDistanceSamplePos;
        private float stuckInBankTimer;
        private float offTrackGraceTimer;
        private float gearShiftCooldown;
        private float shiftTorqueCutTimer;
        private float downshiftShiftLockTimer;
        private float clutchKickBoostTimer;
        private bool wasClutchPressed;
        private float prevMaxBankDepth;
        private float prevFrontCompression;
        private float driftSustainSeconds;
        private float comboGraceTimer;
        private float prevTrackDistAlong;
        private bool hasTrackDistSample;
        private float cumulativeLapDist;
        private float brakeLightBlend;
        private float reverseLightBlend;
        private float reverseEngageHoldTimer;
        private float revLimiterHoldTimer;
        private float smoothedManualSteer;
        private float engineFlywheelRpm = 850f;
        private float starterCrankTimer;
        private float coldStartWarmupTimer;
        private float gaugeSweepTimer = 0.88f; // Play iconic BMW M5 gauge needle sweep on first start!
        private float engineOffRemindCooldown;
        private float staticRideCompression;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.mass = vehicleMass;
            // Minimal artificial damping so the BMW has authentic mass inertia, weight transfer, and snappy Scandinavian flicks!
            rb.linearDamping = 0.012f;
            rb.angularDamping = 0.06f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            // Realistic BMW M5 F10 center of mass (slightly front-biased 52/48, 0.44m CG height for tactile dive/squat/roll)
            rb.centerOfMass = new Vector3(0f, 0.44f, 0.08f);

            if (track == null)
                track = FindFirstObjectByType<WinterForestTrack>();
            if (blackIceSystem == null)
                blackIceSystem = FindFirstObjectByType<BmwBlackIceSystem>();

            steeringSensitivity = PlayerPrefs.GetFloat("BMW_WinterDrift_SteerSens", 1.0f);

            // Calibrate suspension mounts for 1G static sag so the BMW sits at 100% EXACT OEM model ride height
            // and the wheels NEVER clip upward into the fenders on flat ground or under heavy braking!
            staticRideCompression = Mathf.Clamp((vehicleMass * 9.81f * 0.25f) / Mathf.Max(1000f, suspensionSpring), 0.04f, suspensionTravel * 0.82f);
            if (wheels != null)
            {
                for (int i = 0; i < wheels.Length; i++)
                {
                    var w = wheels[i];
                    if (w == null) continue;
                    if (w.steerPivot != null)
                    {
                        w.oemHubLocalPos = w.steerPivot.localPosition;
                        w.hasOemHubPos = true;
                    }
                    if (w.suspensionMount != null)
                    {
                        // Pre-offset suspension ray origin down by static 1G sag so at OEM ride height compression == staticSag!
                        w.suspensionMount.localPosition -= Vector3.up * staticRideCompression;
                    }
                    w.currentCompression = staticRideCompression;
                }
            }

            // Keep rear brake & reverse light ground spill compact and realistic right behind the bumper!
            if (brakeLights != null)
            {
                for (int i = 0; i < brakeLights.Length; i++)
                {
                    if (brakeLights[i] == null) continue;
                    brakeLights[i].range = 3.6f;
                    brakeLights[i].spotAngle = 92f;
                    brakeLights[i].innerSpotAngle = 42f;
                }
            }
            if (reverseLights != null)
            {
                for (int i = 0; i < reverseLights.Length; i++)
                {
                    if (reverseLights[i] == null) continue;
                    reverseLights[i].range = 5.2f;
                    reverseLights[i].spotAngle = 86f;
                    reverseLights[i].innerSpotAngle = 38f;
                }
            }

            // Enhance rear snow-powder roost emitters so drifts & snowbank splashes throw lively billowy snow plumes!
            ConfigureEnhancedSnowSpray(leftRearSnowSpray);
            ConfigureEnhancedSnowSpray(rightRearSnowSpray);

            lastDistanceSamplePos = transform.position;
            engineFlywheelRpm = idleRpm;
            CurrentRpm = idleRpm;
            BestLapSeconds = PlayerPrefs.GetFloat("BMW_WinterDrift_BestLap", 0f);
            BestDriftScore = PlayerPrefs.GetFloat("BMW_WinterDrift_BestScore", 0f);
        }

        private static void ConfigureEnhancedSnowSpray(ParticleSystem ps)
        {
            if (ps == null) return;
            var main = ps.main;
            main.maxParticles = 420;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.50f, 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.92f);
            // Soft misty translucent powder (NOT bright solid white circles over the road!)
            main.startColor = new Color(0.84f, 0.90f, 0.98f, 0.24f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 1.45f;
            noise.frequency = 0.65f;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0.00001f) return; // Cleanly paused when [ESC] Pause Menu is open!

            if (ModeNotificationTimer > 0f)
                ModeNotificationTimer = Mathf.Max(0f, ModeNotificationTimer - dt);
            if (LapBannerTimer > 0f)
                LapBannerTimer = Mathf.Max(0f, LapBannerTimer - dt);
            if (SuspensionImpactPulse > 0f)
                SuspensionImpactPulse = Mathf.Max(0f, SuspensionImpactPulse - dt * 5.5f);
            if (engineOffRemindCooldown > 0f)
                engineOffRemindCooldown = Mathf.Max(0f, engineOffRemindCooldown - dt);

            UpdateEngineIgnitionAndSweep(dt);
            ReadPlayerInput(dt);
            UpdateWheelVisuals(dt);
            UpdateParticlesAndBrakeLights(dt);
            UpdateDistanceAndDriftScoring(dt);
        }

        public void ToggleEngineIgnition()
        {
            if (EngineRunning || IsCrankingStarter)
            {
                EngineRunning = false;
                IsCrankingStarter = false;
                starterCrankTimer = 0f;
                coldStartWarmupTimer = 0f;
                ModeNotificationText = "ZAPŁON V8: WYŁĄCZONY  [P]";
                ModeNotificationTimer = 2.4f;
            }
            else
            {
                IsCrankingStarter = true;
                starterCrankTimer = 0.62f;
                gaugeSweepTimer = 0.92f;
                ColdStartBark01 = 0f;
                ModeNotificationText = "ZIMNY START S63 V8...  [P]";
                ModeNotificationTimer = 2.6f;
            }
        }

        private void UpdateEngineIgnitionAndSweep(float dt)
        {
            if (gaugeSweepTimer > 0f)
            {
                gaugeSweepTimer = Mathf.Max(0f, gaugeSweepTimer - dt);
                float p = 1f - (gaugeSweepTimer / 0.92f);
                GaugeSweep01 = Mathf.Sin(Mathf.Clamp01(p) * Mathf.PI);
            }
            else
            {
                GaugeSweep01 = 0f;
            }

            if (IsCrankingStarter)
            {
                starterCrankTimer -= dt;
                StarterCrankProgress01 = Mathf.Clamp01(1f - starterCrankTimer / 0.62f);
                // Realistic cranking RPM rises slightly on final stroke as cylinders begin catching fire
                float crankRpm = Mathf.Lerp(260f, 520f, StarterCrankProgress01 * StarterCrankProgress01);
                engineFlywheelRpm = Mathf.Lerp(engineFlywheelRpm, crankRpm, 1f - Mathf.Exp(-16f * dt));
                CurrentRpm = engineFlywheelRpm;
                ColdStartBark01 = 0f;
                if (starterCrankTimer <= 0f)
                {
                    IsCrankingStarter = false;
                    StarterCrankProgress01 = 0f;
                    EngineRunning = true;
                    coldStartWarmupTimer = 4.5f;
                    ColdStartBark01 = 1.0f;
                    // Authentic frosty -6°C BMW M5 S63 open-valve cold-start roar bark (~2450 RPM -> 1380 -> 850 RPM)!
                    engineFlywheelRpm = 2450f;
                    CurrentRpm = 2450f;
                }
            }
            else if (coldStartWarmupTimer > 0f)
            {
                StarterCrankProgress01 = 0f;
                coldStartWarmupTimer = Mathf.Max(0f, coldStartWarmupTimer - dt);
                ColdStartBark01 = Mathf.Clamp01(coldStartWarmupTimer / 4.5f);
            }
            else
            {
                StarterCrankProgress01 = 0f;
                ColdStartBark01 = 0f;
            }
        }

        private void FixedUpdate()
        {
            SimulateVehiclePhysics(Time.fixedDeltaTime);
        }

        private void ReadPlayerInput(float dt)
        {
            float rawThrottle = 0f;
            float rawBrake = 0f;
            float rawSteer = 0f;
            bool handbrake = false;
            bool clutch = false;
            bool resetPressed = false;
            bool shiftUpPressed = false;
            bool shiftDownPressed = false;
            bool toggleTransPressed = false;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) rawThrottle += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) rawBrake += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) rawSteer -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) rawSteer += 1f;
                handbrake = kb.spaceKey.isPressed;
                clutch = kb.leftShiftKey.isPressed;
                resetPressed = kb.rKey.wasPressedThisFrame || (IsFailedOffTrack && kb.enterKey.wasPressedThisFrame);
                toggleTransPressed = kb.mKey.wasPressedThisFrame;
                shiftUpPressed = kb.xKey.wasPressedThisFrame;
                shiftDownPressed = kb.zKey.wasPressedThisFrame;
                if (kb.pKey.wasPressedThisFrame)
                    ToggleEngineIgnition();
            }

            bool usingPadSteer = false;
            var pad = Gamepad.current;
            if (pad != null)
            {
                // Progressive analog triggers with fine deadzone for buttery mid-drift throttle & trail-brake feathering!
                float padGas = Mathf.InverseLerp(0.03f, 0.98f, pad.rightTrigger.ReadValue());
                float padBrake = Mathf.InverseLerp(0.03f, 0.98f, pad.leftTrigger.ReadValue());
                if (padGas > 0f) rawThrottle = Mathf.Max(rawThrottle, Mathf.Pow(padGas, 1.30f));
                if (padBrake > 0f) rawBrake = Mathf.Max(rawBrake, Mathf.Pow(padBrake, 1.25f));

                // Progressive sim-racer non-linear analog stick steering curve (crisp center precision + full 56-deg lock!)
                float stickX = pad.leftStick.x.ReadValue();
                float absStick = Mathf.Abs(stickX);
                if (absStick > 0.08f)
                {
                    float norm = Mathf.InverseLerp(0.08f, 0.98f, absStick);
                    float curved = 0.42f * norm + 0.58f * Mathf.Pow(norm, 2.2f);
                    rawSteer = Mathf.Sign(stickX) * Mathf.Clamp01(curved);
                    usingPadSteer = true;
                }

                handbrake |= pad.buttonSouth.isPressed;
                clutch |= pad.leftShoulder.isPressed;
                resetPressed |= pad.selectButton.wasPressedThisFrame || (IsFailedOffTrack && (pad.buttonNorth.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame));
                shiftUpPressed |= pad.rightShoulder.wasPressedThisFrame;
                shiftDownPressed |= pad.buttonWest.wasPressedThisFrame;
                if (pad.rightStickButton.wasPressedThisFrame)
                    ToggleEngineIgnition();
            }
            IsUsingAnalogGamepad = usingPadSteer;

            if (toggleTransPressed)
            {
                manualTransmission = !manualTransmission;
                ModeNotificationText = manualTransmission
                    ? "SKRZYNIA: MANUAL (Z — redukcja, X — bieg wyżej, Shift — sprzęgło)"
                    : "SKRZYNIA: AUTOMAT M-DCT (Drift Hold + Shift Clutch Kick)";
                ModeNotificationTimer = 3.2f;
            }

            if (resetPressed)
            {
                RespawnOnTrack();
                return;
            }

            if (IsFailedOffTrack)
            {
                ThrottleInput = 0f;
                BrakeInput = 1f;
                HandbrakeActive = true;
                ClutchPressed = false;
                RawSteerInput = 0f;
                EffectiveSteerAngleDeg = Mathf.MoveTowards(EffectiveSteerAngleDeg, 0f, dt * 120f);
                NormalizedSteer = Mathf.Clamp(EffectiveSteerAngleDeg / Mathf.Max(1f, maxDriftSteerAngle), -1f, 1f);
                return;
            }

            // Manual gear shifting (when Manual mode active)
            if (manualTransmission && gearShiftCooldown <= 0f)
            {
                if (shiftUpPressed && CurrentGear < GearRatios.Length)
                {
                    CurrentGear = CurrentGear == -1 ? 1 : CurrentGear + 1;
                    gearShiftCooldown = 0.14f;
                    shiftTorqueCutTimer = 0.07f;
                }
                else if (shiftDownPressed && CurrentGear > -1)
                {
                    if (CurrentGear == 1 && ForwardSpeedMs < 2.0f)
                        CurrentGear = -1;
                    else if (CurrentGear > 1)
                    {
                        CurrentGear--;
                        gearShiftCooldown = 0.14f;
                        shiftTorqueCutTimer = 0.06f;
                        // Authentic RWD downshift shift-lock pulse: briefly breaks rear snow traction on corner entry!
                        if (SpeedKmh > 22f && ThrottleInput < 0.35f)
                            downshiftShiftLockTimer = 0.28f;
                    }
                }
            }

            // Clutch-kick detection: releasing Left Shift while holding high RPM dumps flywheel momentum into rear snow tires!
            if (wasClutchPressed && !clutch && rawThrottle > 0.35f && engineFlywheelRpm > 4600f && CurrentGear > 0)
            {
                clutchKickBoostTimer = 0.24f;
            }
            wasClutchPressed = clutch;

            if (!EngineRunning && !IsCrankingStarter && rawThrottle > 0.25f && engineOffRemindCooldown <= 0f)
            {
                ModeNotificationText = "SILNIK WYŁĄCZONY — NACIŚNIJ [P], ABY ODPALIĆ V8";
                ModeNotificationTimer = 2.2f;
                engineOffRemindCooldown = 2.5f;
            }

            ThrottleInput = EngineRunning ? Mathf.Clamp01(rawThrottle) : 0f;
            BrakeInput = Mathf.Clamp01(rawBrake);
            HandbrakeActive = handbrake;
            ClutchPressed = clutch;
            RawSteerInput = Mathf.Clamp(rawSteer, -1f, 1f);

            // Analog gamepad thumbstick tracks directly & crisply; digital A/D keys use smooth anti-jerk ramp!
            float sens = Mathf.Clamp(steeringSensitivity, 0.5f, 1.8f);
            if (usingPadSteer)
            {
                float analogRate = 22f * Mathf.Lerp(0.85f, 1.25f, Mathf.InverseLerp(0.5f, 1.8f, sens));
                smoothedManualSteer = Mathf.Lerp(smoothedManualSteer, RawSteerInput, 1f - Mathf.Exp(-analogRate * dt));
            }
            else
            {
                float rampRate = (Mathf.Abs(RawSteerInput) > 0.05f ? 11.5f : 14.5f) * sens;
                smoothedManualSteer = Mathf.MoveTowards(smoothedManualSteer, RawSteerInput, rampRate * dt);
            }

            UpdateDriftSteeringRack(dt);
        }

        private void UpdateDriftSteeringRack(float dt)
        {
            Vector3 localVel = transform.InverseTransformDirection(rb.linearVelocity);
            float planarSpeed = new Vector2(localVel.x, localVel.z).magnitude;

            // Speed-sensitive turn-in angle when driving straight so 140 km/h straights stay planted,
            // while counter-steer lock ALWAYS stays wide open up to maxDriftSteerAngle (56 deg)!
            float speedFactor = Mathf.Clamp01(SpeedKmh / 160f);
            float turnInLimit = Mathf.Lerp(maxTurnInAngle, 25f, speedFactor * 0.85f);

            // Compute signed velocity slip angle:
            // Right drift -> nose turned right (+yaw) -> velocity points left (-X) -> velocitySlipDeg < 0 (needs negative/left counter-steer).
            // Left drift  -> nose turned left (-yaw)  -> velocity points right (+X) -> velocitySlipDeg > 0 (needs positive/right counter-steer).
            float velocitySlipDeg = 0f;
            float slidePresence = 0f;
            if (planarSpeed > 2.4f && localVel.z > 0.6f)
            {
                velocitySlipDeg = Mathf.Atan2(localVel.x, localVel.z) * Mathf.Rad2Deg;
                slidePresence = ProceduralNoise.SmoothRange(3.5f, 14f, Mathf.Abs(velocitySlipDeg));
            }

            float targetSteerDeg;
            float rackSpeed = steerTurnInSpeed;

            if (slidePresence < 0.02f)
            {
                // Straight / low-slip driving: pure direct player steering
                targetSteerDeg = smoothedManualSteer * turnInLimit;
            }
            else
            {
                // Determine whether player is initiating/deepening the slide, releasing steering, or counter-steering:
                // Same sign as velocitySlipDeg = COUNTER-STEERING; opposite sign = TURNING INTO / DEEPENING THE DRIFT.
                float alignmentDot = smoothedManualSteer * Mathf.Sign(velocitySlipDeg);
                float casterAngle = Mathf.Clamp(velocitySlipDeg * selfAligningCaster, -maxDriftSteerAngle, maxDriftSteerAngle);

                if (alignmentDot < -0.08f)
                {
                    // Player is actively turning INTO the drift -> NEVER fight turn-in!
                    // Keep full crisp turn-in bite so initiating or deepening a slide feels effortless & immediate!
                    float turnInWeight = Mathf.Clamp01(-alignmentDot);
                    float manualIntoTurn = smoothedManualSteer * Mathf.Max(turnInLimit, 34f);
                    targetSteerDeg = Mathf.Lerp(casterAngle * 0.45f, manualIntoTurn, turnInWeight);
                    rackSpeed = steerTurnInSpeed * 1.15f;
                }
                else if (alignmentDot > 0.08f)
                {
                    // Player is actively COUNTER-STEERING -> unlock FULL 56-degree drift steering lock to catch big angles or transition!
                    float counterBoost = smoothedManualSteer * 26f;
                    targetSteerDeg = Mathf.Clamp(casterAngle + counterBoost, -maxDriftSteerAngle, maxDriftSteerAngle);
                    rackSpeed = steerCatchSpeed;
                }
                else
                {
                    // Player released A/D mid-drift -> real BMW front pneumatic-trail caster tracks the slide cleanly
                    // so you can surf & steer the whole corner with throttle modulation (W)!
                    targetSteerDeg = casterAngle;
                    rackSpeed = steerCatchSpeed * 0.92f;
                }
            }

            EffectiveSteerAngleDeg = Mathf.Lerp(EffectiveSteerAngleDeg, targetSteerDeg, 1f - Mathf.Exp(-rackSpeed * dt));
            NormalizedSteer = Mathf.Clamp(EffectiveSteerAngleDeg / Mathf.Max(1f, maxDriftSteerAngle), -1f, 1f);
        }

        private void SimulateVehiclePhysics(float dt)
        {
            gearShiftCooldown = Mathf.Max(0f, gearShiftCooldown - dt);
            shiftTorqueCutTimer = Mathf.Max(0f, shiftTorqueCutTimer - dt);
            downshiftShiftLockTimer = Mathf.Max(0f, downshiftShiftLockTimer - dt);
            clutchKickBoostTimer = Mathf.Max(0f, clutchKickBoostTimer - dt);

            Vector3 vel = rb.linearVelocity;
            Vector3 localVel = transform.InverseTransformDirection(vel);
            ForwardSpeedMs = localVel.z;
            LateralSpeedMs = localVel.x;
            SpeedKmh = vel.magnitude * 3.6f;

            // Compute drift angle
            float planarSpeed = new Vector2(localVel.x, localVel.z).magnitude;
            if (planarSpeed > 2.2f && localVel.z > 0.4f)
                DriftAngleDeg = Mathf.Atan2(localVel.x, localVel.z) * Mathf.Rad2Deg;
            else
                DriftAngleDeg = Mathf.Lerp(DriftAngleDeg, 0f, dt * 8f);

            // Query snow road & snowbank state
            WinterForestTrack.RoadQueryResult roadSample = default;
            bool hasTrack = track != null;
            if (hasTrack)
            {
                roadSample = track.QueryRoad(transform.position, lastTrackNodeHint);
                lastTrackNodeHint = roadSample.ClosestIndex;
            }

            // 1. Suspension raycasts & normal load computation
            int groundedCount = 0;
            float maxWheelBankDepth = 0f;
            float maxPerWheelSuspensionForce = vehicleMass * 9.81f * 2.25f;

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelAxlePoint w = wheels[i];
                if (w == null || w.suspensionMount == null) continue;

                float maxRayDist = suspensionRestLength + suspensionTravel + w.tireRadius;
                Vector3 rayOrigin = w.suspensionMount.position;
                Vector3 rayDir = -transform.up;

                if (Physics.Raycast(rayOrigin, rayDir, out RaycastHit hit, maxRayDist, groundMask, QueryTriggerInteraction.Ignore))
                {
                    w.isGrounded = true;
                    w.contactPoint = hit.point;
                    w.hitNormal = hit.normal;
                    groundedCount++;

                    float springLen = Mathf.Clamp(hit.distance - w.tireRadius, suspensionRestLength - suspensionTravel, suspensionRestLength + suspensionTravel);
                    float compression = suspensionRestLength - springLen;
                    w.currentCompression = compression;

                    Vector3 mountVel = rb.GetPointVelocity(rayOrigin);
                    float compressionVel = -Vector3.Dot(mountVel, hit.normal);

                    // Authentic BMW M5 EDC asymmetric valving: softer Bump (squat/dive) vs 1.75x firmer Rebound (planted transitions!)
                    float damperRate = compressionVel >= 0f ? suspensionBumpDamper : suspensionReboundDamper;
                    float bumpStopForce = 0f;
                    float bumpThreshold = suspensionTravel * 0.78f;
                    if (compression > bumpThreshold)
                    {
                        float over = Mathf.Clamp01((compression - bumpThreshold) / Mathf.Max(0.01f, suspensionTravel - bumpThreshold));
                        bumpStopForce = over * over * over * bumpStopStiffness * (suspensionTravel - bumpThreshold);
                    }

                    float normalForce = Mathf.Clamp(compression * suspensionSpring + compressionVel * damperRate + bumpStopForce, 0f, maxPerWheelSuspensionForce);
                    w.normalLoad = normalForce;

                    if (hasTrack)
                    {
                        var wSample = track.QueryRoad(hit.point, lastTrackNodeHint);
                        w.snowbankDepth = wSample.SnowbankPenetration;
                        w.rutIceFactor = wSample.IcyRutFactor;
                    }
                    else
                    {
                        w.snowbankDepth = 0f;
                        w.rutIceFactor = 0.5f;
                    }
                    if (w.snowbankDepth > maxWheelBankDepth) maxWheelBankDepth = w.snowbankDepth;
                }
                else
                {
                    w.isGrounded = false;
                    w.normalLoad = 0f;
                    w.snowbankDepth = 0f;
                    w.rutIceFactor = 0.5f;
                    w.currentCompression = Mathf.Lerp(w.currentCompression, -suspensionTravel, dt * 12f);
                }
            }

            // 2. Front & Rear Anti-Roll Bars (transfers lateral load realistically while preventing rollover!)
            ApplyAntiRollBar(0, 1, frontAntiRoll, maxPerWheelSuspensionForce);
            ApplyAntiRollBar(2, 3, rearAntiRoll, maxPerWheelSuspensionForce);

            // Apply final vertical suspension forces & detect crisp chassis/snowbank impact thuds for cabin audio
            float avgFrontComp = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelAxlePoint w = wheels[i];
                if (w != null && w.isGrounded && w.suspensionMount != null)
                {
                    rb.AddForceAtPosition(w.hitNormal * w.normalLoad, w.suspensionMount.position, ForceMode.Force);
                    if (w.isFront) avgFrontComp += w.currentCompression * 0.5f;
                }
            }

            float bankJump = maxWheelBankDepth - prevMaxBankDepth;
            float compJump = avgFrontComp - prevFrontCompression;
            if ((bankJump > 0.07f && SpeedKmh > 12f) || (compJump > 0.032f && SpeedKmh > 16f))
            {
                float hitStrength = Mathf.Clamp01(Mathf.Max(bankJump * 3.8f, compJump * 16f) * Mathf.Clamp01(SpeedKmh / 55f));
                if (hitStrength > SuspensionImpactPulse)
                    SuspensionImpactPulse = hitStrength;
            }
            prevMaxBankDepth = maxWheelBankDepth;
            prevFrontCompression = avgFrontComp;

            // 3. Auto / Manual M-DCT Gearbox & Reverse Engagement
            bool holdingBrakeAlone = BrakeInput > 0.1f && ThrottleInput < 0.05f;
            if (!manualTransmission)
            {
                if (CurrentGear != -1)
                {
                    if (holdingBrakeAlone && ForwardSpeedMs < 0.45f)
                    {
                        reverseEngageHoldTimer += dt;
                        if (reverseEngageHoldTimer >= 0.16f)
                            CurrentGear = -1;
                    }
                    else
                    {
                        reverseEngageHoldTimer = 0f;
                    }
                }
                else
                {
                    reverseEngageHoldTimer = 0f;
                    if (ThrottleInput > 0.1f && ForwardSpeedMs > -0.65f)
                        CurrentGear = 1;
                }
            }
            else
            {
                reverseEngageHoldTimer = 0f;
            }

            bool wantsReverse = CurrentGear == -1 && (manualTransmission ? ThrottleInput > 0.05f : holdingBrakeAlone);
            bool brakingFromReverse = CurrentGear == -1 && !manualTransmission && ThrottleInput > 0.05f && ForwardSpeedMs < -0.35f;
            float reverseInput = manualTransmission ? ThrottleInput : BrakeInput;

            // Update automatic drift-smart shifting based on wheel-coupled RPM & drift state
            UpdateDrivetrainAndRpm(dt, wantsReverse, reverseInput);

            // Compute wheel drive torque delivered to the rear axle (split 50/50 + M Active LSD)
            float totalRearDriveTorque = ComputeRearAxleDriveTorque(wantsReverse, reverseInput);

            // Effective reflected drivetrain inertia per driven rear wheel: I_eff = I_wheel + 0.5 * I_engine * G^2
            // This prevents 1st/2nd gear from instantly slamming redline in 0.03s and gives smooth, authentic V8 spool!
            float currentGearRatio = CurrentGear == -1
                ? ReverseGearRatio
                : GearRatios[Mathf.Clamp(CurrentGear - 1, 0, GearRatios.Length - 1)];
            float totalDriveRatio = currentGearRatio * FinalDriveRatio;
            float drivenWheelInertia = (!ClutchPressed && !HandbrakeActive && CurrentGear != 0)
                ? wheelInertia + 0.5f * engineFlywheelInertia * totalDriveRatio * totalDriveRatio
                : wheelInertia;

            // Keyboard-friendly BMW M-MDM straight-line launch assist:
            // When accelerating DEAD STRAIGHT (not steering & not drifting), keep rear wheelspin in the optimal
            // snow-digging window so holding 'W' rockets briskly through 1st->2nd->3rd instead of spinning in place.
            // The INSTANT you steer or kick the tail out, 100% raw unfiltered RWD wheelspin is unlocked!
            bool straightLineLaunchAssist = !wantsReverse && CurrentGear > 0 && !ClutchPressed && !HandbrakeActive
                && clutchKickBoostTimer <= 0f
                && Mathf.Abs(RawSteerInput) < 0.12f
                && Mathf.Abs(DriftAngleDeg) < 6.5f;

            // BMW Auto-Hold static brake: when parked with no drive pedal pressed, hold car & all 4 wheels dead still
            // on gentle slopes or crowned snow (releases instantaneously the frame W or S is pressed!)
            bool hasDriveRequest = (!wantsReverse && CurrentGear > 0 && ThrottleInput > 0.02f && !ClutchPressed && !HandbrakeActive)
                                || (wantsReverse && reverseInput > 0.02f && !ClutchPressed && !HandbrakeActive);
            bool parkedAutoHold = groundedCount >= 2 && !hasDriveRequest && SpeedKmh < 2.2f && !IsFailedOffTrack;

            // 4. Pacejka Combined-Slip Winter Snow Tire Model + 4x Wheel-Spin Sub-Stepping + Black Ice Grip Drop
            float sumRearSpinRatio = 0f;
            float sumRearLatSlip = 0f;
            int rearGrounded = 0;
            float maxBlackIceFrame = 0f;
            bool absPulsedFrame = false;

            if (blackIceSystem == null)
                blackIceSystem = FindFirstObjectByType<BmwBlackIceSystem>();

            float reverseSpeedLimiter = 1f - ProceduralNoise.SmoothRange(maxReverseSpeedKmh - 8f, maxReverseSpeedKmh, SpeedKmh);

            for (int i = 0; i < wheels.Length; i++)
            {
                WheelAxlePoint w = wheels[i];
                if (w == null) continue;

                float activeWheelInertia = w.isFront ? wheelInertia : drivenWheelInertia;

                if (!w.isGrounded)
                {
                    // Airborne wheel coasts or spins freely under engine torque
                    if (!w.isFront && !HandbrakeActive && !ClutchPressed)
                        w.angularVel += (totalRearDriveTorque * 0.5f / activeWheelInertia) * dt;
                    w.angularVel *= (1f - 2.5f * dt);
                    w.slipRatioLong = 0f;
                    w.slipAngleRad = 0f;
                    w.relaxedSlipAngleRad = 0f;
                    w.appliedBrakeTorqueNm = 0f;
                    continue;
                }

                Quaternion wheelRot = w.isFront
                    ? transform.rotation * Quaternion.Euler(0f, EffectiveSteerAngleDeg, 0f)
                    : transform.rotation;

                Vector3 wheelFwd = Vector3.ProjectOnPlane(wheelRot * Vector3.forward, w.hitNormal).normalized;
                Vector3 wheelRight = Vector3.ProjectOnPlane(wheelRot * Vector3.right, w.hitNormal).normalized;
                Vector3 pointVel = rb.GetPointVelocity(w.contactPoint);

                float vLong = Vector3.Dot(pointVel, wheelFwd);
                float vLat = Vector3.Dot(pointVel, wheelRight);

                // Anisotropic winter snow tire friction ellipse + authentic Trail Braking weight-transfer bite:
                // Lightly tapping 'S' while steering loads the front snow tires (+13% front turn-in bite) and
                // unloads the rear (-13% rear lateral grip) so Scandinavian flicks & corner entry rotation feel effortless!
                float trailBrakeFactor = (!wantsReverse && BrakeInput > 0.05f && ForwardSpeedMs > 3.2f && Mathf.Abs(RawSteerInput) > 0.12f)
                    ? Mathf.Clamp01(BrakeInput * 1.45f) * Mathf.Clamp01(SpeedKmh / 40f)
                    : 0f;
                float trailMod = w.isFront ? (1f + trailBrakeFactor * 0.14f) : (1f - trailBrakeFactor * 0.14f);

                float blackIce = blackIceSystem != null ? blackIceSystem.QueryBlackIceAt(w.contactPoint) : 0f;
                if (blackIce > maxBlackIceFrame) maxBlackIceFrame = blackIce;

                float surfaceMod = Mathf.Lerp(1.03f, 0.86f, w.rutIceFactor)
                                   * Mathf.Lerp(1.0f, 0.66f, Mathf.Clamp01(w.snowbankDepth));
                float muLat = (w.isFront ? frontSnowMu : rearSnowMu) * surfaceMod * trailMod * Mathf.Lerp(1.0f, 0.72f, blackIce);
                float muLong = snowLongitudinalMu * surfaceMod * Mathf.Lerp(1.0f, 0.78f, blackIce);
                float maxLatFriction = muLat * w.normalLoad;
                float maxLongFriction = muLong * w.normalLoad;

                // Determine wheel-specific drive, engine braking, shift-lock & service brake torques
                float driveTorque = 0f;
                if (!w.isFront)
                {
                    driveTorque = totalRearDriveTorque * 0.5f;
                    if (wantsReverse) driveTorque *= reverseSpeedLimiter;

                    // Authentic S63 V8 off-throttle compression engine braking & downshift shift-lock on rear axle!
                    if (!wantsReverse && CurrentGear > 0 && !ClutchPressed && !HandbrakeActive && ThrottleInput < 0.08f && vLong > 2.5f)
                    {
                        float rpmFrac = Mathf.InverseLerp(idleRpm, redlineRpm, CurrentRpm);
                        float engineBrakeNm = (125f + rpmFrac * 260f) * currentGearRatio * 0.32f;
                        // Extra shift-lock compression impulse right after downshifting into a turn -> crisp RWD entry slide!
                        if (downshiftShiftLockTimer > 0f && Mathf.Abs(RawSteerInput) > 0.10f)
                            engineBrakeNm += 760f * Mathf.Clamp01(downshiftShiftLockTimer / 0.28f);
                        driveTorque -= engineBrakeNm * 0.5f;
                    }
                }

                float serviceBrakeInput = 0f;
                if (!wantsReverse && BrakeInput > 0.01f && (manualTransmission || CurrentGear != -1 || ForwardSpeedMs > 0.25f))
                    serviceBrakeInput = BrakeInput;
                else if (brakingFromReverse)
                    serviceBrakeInput = ThrottleInput;

                float brakeTorque = serviceBrakeInput * (w.isFront ? maxFrontBrakeTorqueNm : maxRearBrakeTorqueNm);
                bool lockRearHandbrake = !w.isFront && HandbrakeActive;

                // Simple winter ABS modulation on front wheels so you keep trail-brake steering authority!
                if (w.isFront && serviceBrakeInput > 0.2f && Mathf.Abs(vLong) > 3.0f)
                {
                    float targetAbsOmega = (vLong / w.tireRadius) * 0.84f;
                    if (Mathf.Sign(w.angularVel) == Mathf.Sign(vLong) && Mathf.Abs(w.angularVel) < Mathf.Abs(targetAbsOmega))
                    {
                        brakeTorque *= 0.25f;
                        absPulsedFrame = true;
                    }
                }
                w.appliedBrakeTorqueNm = brakeTorque + (lockRearHandbrake ? handbrakeLockTorqueNm * 0.35f : 0f);

                // Transient lateral slip angle with physical Tire Relaxation Length (~0.36 m carcass compliance):
                // eliminates harsh single-frame steering snaps while keeping rapid turn-in silky & predictable!
                float absLongRef = Mathf.Max(1.6f, Mathf.Abs(vLong));
                float rawAlpha = Mathf.Atan2(vLat, absLongRef);
                if (parkedAutoHold)
                {
                    w.relaxedSlipAngleRad = 0f;
                }
                else
                {
                    float relaxRate = (Mathf.Abs(vLong) + 3.5f) / Mathf.Max(0.08f, tireRelaxationLength);
                    w.relaxedSlipAngleRad = Mathf.Lerp(w.relaxedSlipAngleRad, rawAlpha, 1f - Mathf.Exp(-relaxRate * dt));
                }
                float alpha = w.relaxedSlipAngleRad;
                w.slipAngleRad = alpha;

                float peakAlphaTan = w.isFront ? 0.168f : 0.148f; // ~9.5 deg front, ~8.4 deg rear on snow
                float sy = Mathf.Tan(Mathf.Clamp(alpha, -1.35f, 1.35f)) / peakAlphaTan;

                // Sub-step wheel spin + Pacejka combined-slip tire force (4 sub-steps = rock-solid zero oscillation!)
                const int subSteps = 4;
                float subDt = dt / subSteps;
                float accumLongForce = 0f;
                float accumLatForce = 0f;

                for (int s = 0; s < subSteps; s++)
                {
                    if (lockRearHandbrake)
                    {
                        w.angularVel = Mathf.MoveTowards(w.angularVel, 0f, (handbrakeLockTorqueNm / wheelInertia) * subDt);
                    }

                    // Longitudinal slip ratio kappa
                    float wheelSurfaceSpeed = w.angularVel * w.tireRadius;
                    float longDenom = Mathf.Max(Mathf.Abs(vLong), 2.5f);
                    float kappa = Mathf.Clamp((wheelSurfaceSpeed - vLong) / longDenom, -2.5f, 4.0f);
                    float sx = kappa / 0.18f; // Peak snow longitudinal slip ~18%

                    float combinedSlip = Mathf.Sqrt(sx * sx + sy * sy);
                    float fLong = 0f;
                    float fLat = 0f;

                    if (combinedSlip > 0.0005f)
                    {
                        float normGrip = EvaluateSnowPacejka(combinedSlip, w.isFront);
                        // Winter snow paddle bite keeps longitudinal drive strong PAST peak slip (> 1.0),
                        // while smoothly approaching 0 at zero slip so un-driven front wheels NEVER chatter/spin when parked!
                        float longGrip = combinedSlip > 1.0f
                            ? Mathf.Max(normGrip, w.isFront ? 0.80f : 0.78f)
                            : normGrip;
                        fLong = maxLongFriction * longGrip * (sx / combinedSlip);
                        fLat = -maxLatFriction * normGrip * (sy / combinedSlip);
                    }

                    // Extra handbrake rear-slide release: locked snow tires plow straight & drop lateral resistance sharply
                    if (lockRearHandbrake)
                    {
                        fLat *= 0.24f;
                        fLong -= Mathf.Sign(vLong) * Mathf.Min(Mathf.Abs(vLong) * 900f, maxLongFriction * 0.65f);
                    }

                    // Integrate wheel angular velocity from drive torque minus tire road reaction & brakes
                    if (!lockRearHandbrake)
                    {
                        float effDriveTorque = driveTorque;
                        // M-MDM straight-line traction assist: modulates excess 1st/2nd wheelspin ONLY when driving straight!
                        if (!w.isFront && straightLineLaunchAssist && kappa > 0.28f && effDriveTorque > 0f)
                        {
                            float excessSlip = Mathf.Clamp01((kappa - 0.28f) / 0.35f);
                            effDriveTorque *= Mathf.Lerp(1.0f, 0.28f, excessSlip);
                        }

                        float roadReactionTorque = fLong * w.tireRadius;
                        float rollingDragTorque = w.angularVel * 0.85f;
                        float netTorque = effDriveTorque - roadReactionTorque - rollingDragTorque;

                        w.angularVel += (netTorque / activeWheelInertia) * subDt;

                        if (brakeTorque > 0.1f)
                        {
                            float maxBrakeDelta = (brakeTorque / wheelInertia) * subDt;
                            if (Mathf.Abs(w.angularVel) <= maxBrakeDelta)
                                w.angularVel = 0f;
                            else
                                w.angularVel -= Mathf.Sign(w.angularVel) * maxBrakeDelta;
                        }

                        // Clamp wheel spin to physical redline ceiling of current gear (or free coast)
                        float maxWheelOmega = ComputeMaxGearWheelOmega(wantsReverse);
                        w.angularVel = Mathf.Clamp(w.angularVel, -maxWheelOmega, maxWheelOmega);
                    }

                    accumLongForce += fLong;
                    accumLatForce += fLat;
                    w.slipRatioLong = kappa;
                }

                // Keep un-driven front wheels smoothly locked to true ground rolling speed when not braking
                // (prevents any sub-step spin jitter on front hubs while parked or crawling!)
                if (w.isFront && serviceBrakeInput < 0.02f)
                {
                    float groundOmega = Mathf.Abs(vLong) < 0.06f ? 0f : (vLong / w.tireRadius);
                    w.angularVel = Mathf.Lerp(w.angularVel, groundOmega, 1f - Mathf.Exp(-32f * dt));
                    if (Mathf.Abs(w.angularVel) < 0.08f && Mathf.Abs(vLong) < 0.06f)
                        w.angularVel = 0f;
                }

                float finalLongForce = accumLongForce / subSteps;
                float finalLatForce = accumLatForce / subSteps;

                // Realistic winter snow rolling resistance (~0.016 * normalLoad, ~300 N total instead of huge velocity-linear drag!)
                float rollDrag = Mathf.Sign(vLong) * Mathf.Min(Mathf.Abs(vLong) * 80f, w.normalLoad * 0.016f) + vLong * 3.0f;
                finalLongForce -= rollDrag;

                // Low-speed static parking hold (BOTH longitudinal & lateral!) so car sits dead still when parked on slopes/snow
                float speedBlend = Mathf.Clamp01(pointVel.magnitude / 1.9f);
                float staticHoldLat = -vLat * (vehicleMass * 1.8f);
                finalLatForce = Mathf.Lerp(staticHoldLat, finalLatForce, speedBlend);

                if (parkedAutoHold)
                {
                    float staticHoldLong = -vLong * (vehicleMass * 2.4f);
                    finalLongForce = Mathf.Lerp(staticHoldLong, finalLongForce, Mathf.Clamp01(SpeedKmh / 2.2f));
                    finalLatForce = -vLat * (vehicleMass * 2.4f);
                    w.angularVel = Mathf.MoveTowards(w.angularVel, 0f, 40f * dt);
                }

                // Snowbank individual wheel drag (pulls/cushions whichever wheel enters a snowbank)
                if (w.snowbankDepth > 0.01f)
                {
                    float bankClamped = Mathf.Clamp(w.snowbankDepth, 0f, 1.35f);
                    Vector3 wheelSnowDrag = -pointVel * (bankClamped * snowbankLinearResistance * 0.25f)
                                            - pointVel * (pointVel.magnitude * bankClamped * snowbankQuadraticDrag * 0.25f);
                    rb.AddForceAtPosition(wheelSnowDrag, w.contactPoint, ForceMode.Force);
                }

                Vector3 tireForce = wheelFwd * finalLongForce + wheelRight * finalLatForce;
                // Realistic roll-center height (36% from contact patch toward CG) -> tactile BMW body roll without tipping!
                Vector3 forceAppPoint = Vector3.Lerp(w.contactPoint, transform.TransformPoint(rb.centerOfMass), 0.36f);
                rb.AddForceAtPosition(tireForce, forceAppPoint, ForceMode.Force);

                if (!w.isFront)
                {
                    rearGrounded++;
                    sumRearSpinRatio += Mathf.Abs(w.slipRatioLong);
                    sumRearLatSlip += Mathf.Abs(alpha);
                }
            }

            // 5. M Active Limited-Slip Differential (LSD): locks left & right rear wheels together during power slides!
            if (wheels.Length >= 4 && wheels[2] != null && wheels[3] != null)
            {
                float omegaDiff = wheels[2].angularVel - wheels[3].angularVel;
                float lsdTransfer = omegaDiff * Mathf.Clamp01(lsdLockStiffness * dt);
                wheels[2].angularVel -= lsdTransfer * 0.5f;
                wheels[3].angularVel += lsdTransfer * 0.5f;
            }

            // 5b. Complete static zero-creep lock when Auto-Hold has brought the car to a full stop
            if (parkedAutoHold && vel.magnitude < 0.22f && rb.angularVelocity.magnitude < 0.12f)
            {
                float dampFactor = Mathf.Exp(-18f * dt);
                Vector3 v = rb.linearVelocity;
                v.x *= dampFactor;
                v.z *= dampFactor;
                if (new Vector2(v.x, v.z).magnitude < 0.03f)
                {
                    v.x = 0f;
                    v.z = 0f;
                }
                rb.linearVelocity = v;
                rb.angularVelocity *= dampFactor;
                if (rb.angularVelocity.magnitude < 0.02f)
                    rb.angularVelocity = Vector3.zero;

                for (int i = 0; i < wheels.Length; i++)
                {
                    if (wheels[i] != null && Mathf.Abs(wheels[i].angularVel) < 0.4f)
                        wheels[i].angularVel = 0f;
                }
            }

            // 6. Aerodynamic drag + subtle nonlinear spin-rate guard (ZERO turn-in fight, natural weighty drift feel!)
            rb.AddForce(-vel * (vel.magnitude * 0.36f), ForceMode.Force);

            if (groundedCount >= 2)
            {
                Vector3 localAngVel = transform.InverseTransformDirection(rb.angularVelocity);
                float absYawRate = Mathf.Abs(localAngVel.y);

                // Crisp trail-braking nose-dive pitch couple & subtle Scandinavian flick entry yaw rotation
                if (!wantsReverse && BrakeInput > 0.08f && ForwardSpeedMs > 3.5f)
                {
                    // Tactile nose-dive pitching moment under braking
                    rb.AddRelativeTorque(BrakeInput * 1950f * Mathf.Clamp01(SpeedKmh / 45f), 0f, 0f, ForceMode.Force);
                    if (Mathf.Abs(RawSteerInput) > 0.15f && Mathf.Abs(DriftAngleDeg) < 30f)
                    {
                        float trailYaw = RawSteerInput * BrakeInput * 1850f * Mathf.Clamp01(SpeedKmh / 55f);
                        rb.AddRelativeTorque(0f, trailYaw, 0f, ForceMode.Force);
                    }
                }

                // Crisp handbrake initiation torque when pulling Space while steering into a corner
                if (HandbrakeActive && Mathf.Abs(RawSteerInput) > 0.1f && SpeedKmh > 16f && ForwardSpeedMs > 2.5f)
                {
                    float hbYawBoost = RawSteerInput * 2900f * Mathf.Clamp01(SpeedKmh / 65f) * (1f - ProceduralNoise.SmoothRange(28f, 52f, Mathf.Abs(DriftAngleDeg)));
                    rb.AddRelativeTorque(0f, hbYawBoost, 0f, ForceMode.Force);
                }

                // Gentle progressive yaw-rate stabilizer ONLY when yaw velocity gets dangerously fast (> 1.15 rad/s)
                // so flicks & turn-in feel razor-sharp while keyboard taps don't cause instant uncontrollable 720 spins!
                float excessYaw = Mathf.Max(0f, absYawRate - 1.15f);
                if (excessYaw > 0.001f)
                {
                    float angleFactor = 1f + ProceduralNoise.SmoothRange(48f, 75f, Mathf.Abs(DriftAngleDeg)) * 1.1f;
                    float stabTorque = -Mathf.Sign(localAngVel.y) * excessYaw * extremeYawDampTorque * angleFactor;
                    rb.AddRelativeTorque(0f, stabTorque, 0f, ForceMode.Force);
                }
            }

            // 7. Evaluate roadside snowbank deceleration & RAVE34-style off-track failure
            SnowbankImpactIntensity = Mathf.Clamp01(maxWheelBankDepth);
            if (hasTrack && !IsFailedOffTrack)
            {
                float centerBank = roadSample.SnowbankPenetration;
                if (centerBank > 0.05f)
                {
                    float bellyFactor = Mathf.Clamp(centerBank, 0f, 1.4f);
                    Vector3 plowDrag = -vel * (bellyFactor * snowbankLinearResistance * 0.45f + vel.magnitude * bellyFactor * snowbankQuadraticDrag * 0.55f);
                    rb.AddForce(plowDrag, ForceMode.Force);
                }

                if (roadSample.IsBeyondSnowbankCrest)
                {
                    offTrackGraceTimer += dt;
                    if (offTrackGraceTimer > 0.42f)
                    {
                        TriggerOffTrackFailure("PRZEBIŁEŚ ZASPĘ — WYPADŁEŚ W LAS");
                    }
                }
                else
                {
                    offTrackGraceTimer = Mathf.Max(0f, offTrackGraceTimer - dt * 2f);
                }

                if (maxWheelBankDepth > 0.72f && SpeedKmh < 3.5f && ThrottleInput < 0.2f)
                {
                    stuckInBankTimer += dt;
                    if (stuckInBankTimer >= stuckInSnowbankTimeout)
                    {
                        TriggerOffTrackFailure("UTKNĄŁEŚ W ZASPIE ŚNIEŻNEJ");
                    }
                }
                else if (SpeedKmh > 6f || maxWheelBankDepth < 0.45f)
                {
                    stuckInBankTimer = 0f;
                }
            }

            // 8. Live drift, black-ice, ABS & wheelspin telemetry
            IsOnBlackIce = maxBlackIceFrame > 0.22f;
            IsAbsPulsing = absPulsedFrame;
            IsDrifting = groundedCount >= 2 && SpeedKmh > 18f && Mathf.Abs(DriftAngleDeg) > 10f && !IsFailedOffTrack;
            float avgSpin = rearGrounded > 0 ? sumRearSpinRatio / rearGrounded : 0f;
            float avgLatSlipDeg = rearGrounded > 0 ? (sumRearLatSlip / rearGrounded) * Mathf.Rad2Deg : 0f;
            RearWheelSpinRatio = avgSpin;

            float driftVisual = Mathf.InverseLerp(8f, 45f, Mathf.Abs(DriftAngleDeg));
            float spinVisual = Mathf.InverseLerp(0.18f, 1.35f, avgSpin);
            float slipVisual = Mathf.InverseLerp(10f, 38f, avgLatSlipDeg);
            RearSlipIntensity = groundedCount >= 2
                ? Mathf.Clamp01(Mathf.Max(driftVisual * 0.85f, Mathf.Max(spinVisual * 0.90f, slipVisual * 0.75f)) + SnowbankImpactIntensity * 0.55f)
                : 0f;
        }

        private void ApplyAntiRollBar(int leftIdx, int rightIdx, float stiffness, float maxLoad)
        {
            if (wheels.Length <= rightIdx) return;
            WheelAxlePoint wl = wheels[leftIdx];
            WheelAxlePoint wr = wheels[rightIdx];
            if (wl == null || wr == null) return;

            float travelL = wl.isGrounded ? wl.currentCompression : -suspensionTravel;
            float travelR = wr.isGrounded ? wr.currentCompression : -suspensionTravel;
            float antiRollForce = (travelL - travelR) * stiffness;

            if (wl.isGrounded)
                wl.normalLoad = Mathf.Clamp(wl.normalLoad + antiRollForce, 0f, maxLoad);
            if (wr.isGrounded)
                wr.normalLoad = Mathf.Clamp(wr.normalLoad - antiRollForce, 0f, maxLoad);
        }

        private static float EvaluateSnowPacejka(float normalizedSlip, bool isFront)
        {
            // Magic Formula snow tire curve:
            // - Rises smoothly to peak 1.0 at normalizedSlip = 1.0,
            // - Drops off progressively past peak (stronger drop-off on rear so RWD wheelspin breaks traction crisply!)
            float b = isFront ? 1.15f : 1.20f;
            float c = isFront ? 1.44f : 1.66f;
            float e = isFront ? -0.35f : -0.22f;
            float bx = b * normalizedSlip;
            float raw = Mathf.Sin(c * Mathf.Atan(bx - e * (bx - Mathf.Atan(bx))));
            float floorGrip = isFront ? 0.76f : 0.58f;
            return normalizedSlip > 1.2f ? Mathf.Max(raw, floorGrip) : Mathf.Clamp01(raw);
        }

        private void UpdateDrivetrainAndRpm(float dt, bool wantsReverse, float reverseInput)
        {
            if (!EngineRunning)
            {
                if (!IsCrankingStarter)
                {
                    engineFlywheelRpm = Mathf.Lerp(engineFlywheelRpm, 0f, 1f - Mathf.Exp(-6.5f * dt));
                    if (engineFlywheelRpm < 15f) engineFlywheelRpm = 0f;
                    CurrentRpm = engineFlywheelRpm;
                }
                IsHittingRevLimiter = false;
                return;
            }

            // Frosty -6°C cold-start fast-idle settle (1420 -> 850 RPM over 4.6 seconds)
            float activeIdleRpm = idleRpm + Mathf.Clamp01(coldStartWarmupTimer / 4.6f) * 560f;

            float activeRatio = CurrentGear == -1
                ? ReverseGearRatio
                : GearRatios[Mathf.Clamp(CurrentGear - 1, 0, GearRatios.Length - 1)];
            float totalRatio = activeRatio * FinalDriveRatio;

            // Measure average rear driven wheel RPM
            float rearWheelOmega = 0f;
            int rearCount = 0;
            for (int i = 2; i < wheels.Length && i < 4; i++)
            {
                if (wheels[i] != null)
                {
                    rearWheelOmega += Mathf.Abs(wheels[i].angularVel);
                    rearCount++;
                }
            }
            if (rearCount > 0) rearWheelOmega /= rearCount;

            float wheelCoupledRpm = (rearWheelOmega * 60f / (2f * Mathf.PI)) * totalRatio;

            // Free-rev when clutch is pressed, handbrake is pulled, or during shift
            float activeThrottle = CurrentGear == -1 ? (wantsReverse ? reverseInput : 0f) : ThrottleInput;
            if (ClutchPressed || HandbrakeActive)
            {
                float targetFreeRpm = activeThrottle > 0.05f
                    ? Mathf.Lerp(activeIdleRpm + 800f, redlineRpm, activeThrottle)
                    : activeIdleRpm + Mathf.Sin(Time.time * 5.2f) * 20f;
                float revRate = activeThrottle > 0.05f ? 11f : 4.5f;
                engineFlywheelRpm = Mathf.Lerp(engineFlywheelRpm, targetFreeRpm, 1f - Mathf.Exp(-revRate * dt));
            }
            else
            {
                // Realistic M-DCT clutch engagement at launch (< 2400 RPM) and crisp lock-up above launch
                float launchSlipRpm = activeThrottle > 0.05f ? Mathf.Lerp(activeIdleRpm, 2800f, activeThrottle) : activeIdleRpm;
                float targetEngineRpm = Mathf.Max(wheelCoupledRpm, launchSlipRpm);
                if (SpeedKmh < 1.5f && activeThrottle < 0.05f)
                    targetEngineRpm = activeIdleRpm + Mathf.Sin(Time.time * 5.5f) * 22f;

                float trackRate = targetEngineRpm > engineFlywheelRpm ? 16f : (coldStartWarmupTimer > 3.6f ? 2.4f : 10f);
                engineFlywheelRpm = Mathf.Lerp(engineFlywheelRpm, Mathf.Clamp(targetEngineRpm, activeIdleRpm, redlineRpm + 140f), 1f - Mathf.Exp(-trackRate * dt));
            }

            // Rev-limiter bounce near 7200 RPM (authentic BMW M5 V8 sound & tach bounce!)
            IsHittingRevLimiter = engineFlywheelRpm >= redlineRpm - 70f && activeThrottle > 0.3f;
            if (IsHittingRevLimiter)
            {
                revLimiterHoldTimer += dt;
                float bounce = Mathf.Sin(Time.time * 68f) * 140f;
                CurrentRpm = Mathf.Clamp(redlineRpm - 95f + bounce, idleRpm, redlineRpm);
            }
            else
            {
                revLimiterHoldTimer = 0f;
                CurrentRpm = Mathf.Clamp(engineFlywheelRpm, idleRpm, redlineRpm);
            }

            // Drift-Smart Automatic M-DCT Shifting:
            // - Accelerates smoothly 1 -> 2 -> 3 -> 4 -> 5 -> 6 without EVER getting trapped bouncing in 1st gear!
            // - Holds gear slightly longer during sideways drifts so V8 torque stays right in the powerband!
            if (!manualTransmission && CurrentGear > 0 && gearShiftCooldown <= 0f && !ClutchPressed)
            {
                float roadSpeedRpm = (Mathf.Max(0f, ForwardSpeedMs) / 0.34f) * (60f / (2f * Mathf.PI)) * totalRatio;
                float minSpeedForUpshift = GearMinUpshiftKmh[Mathf.Clamp(CurrentGear - 1, 0, GearMinUpshiftKmh.Length - 1)];

                bool shouldUpshift = CurrentGear < GearRatios.Length && ThrottleInput > 0.1f && !HandbrakeActive && (
                    (!IsDrifting && CurrentRpm > 6550f && SpeedKmh >= minSpeedForUpshift)
                    || (!IsDrifting && revLimiterHoldTimer > 0.35f)
                    || (IsDrifting && CurrentRpm > 6950f && SpeedKmh >= minSpeedForUpshift * 1.25f)
                );

                // Downshift: kick down briskly when slowing into a bend so 2nd/3rd gear V8 torque is immediately ready!
                float downshiftRpm = ThrottleInput > 0.45f ? 3500f : 2650f;
                bool shouldDownshift = CurrentGear > 1 && roadSpeedRpm < downshiftRpm && CurrentRpm < downshiftRpm + 500f;

                if (shouldUpshift)
                {
                    CurrentGear++;
                    gearShiftCooldown = 0.28f;
                    shiftTorqueCutTimer = 0.06f;
                    revLimiterHoldTimer = 0f;
                }
                else if (shouldDownshift)
                {
                    CurrentGear--;
                    gearShiftCooldown = 0.26f;
                    shiftTorqueCutTimer = 0.05f;
                    revLimiterHoldTimer = 0f;
                    if (SpeedKmh > 25f && ThrottleInput < 0.25f && Mathf.Abs(RawSteerInput) > 0.15f)
                        downshiftShiftLockTimer = 0.22f;
                    // Crisp M-DCT rev-match blip on downshift!
                    engineFlywheelRpm = Mathf.Min(redlineRpm - 400f, engineFlywheelRpm + 950f);
                }
            }
        }

        private float ComputeRearAxleDriveTorque(bool wantsReverse, float reverseInput)
        {
            if (!EngineRunning || ClutchPressed || HandbrakeActive || shiftTorqueCutTimer > 0f || IsFailedOffTrack)
                return 0f;

            // S63 4.4L Twin-Turbo V8 broad flat torque plateau (strong from 1800 RPM right to 6900 RPM)
            float rpmNorm = Mathf.InverseLerp(idleRpm, redlineRpm, CurrentRpm);
            float torqueCurve = 0.72f + 0.28f * Mathf.Sin(Mathf.Clamp01(rpmNorm * 1.18f) * Mathf.PI * 0.72f);

            // Soft rev-limiter taper near 7200 RPM (NEVER stalls torque to zero/deadlock!)
            if (engineFlywheelRpm > redlineRpm - 180f)
            {
                float overT = Mathf.InverseLerp(redlineRpm - 180f, redlineRpm + 120f, engineFlywheelRpm);
                torqueCurve *= Mathf.Lerp(1.0f, 0.38f, overT);
            }

            if (wantsReverse)
            {
                return -reverseInput * reverseTorqueNm * torqueCurve * ReverseGearRatio * FinalDriveRatio * DrivetrainEfficiency;
            }

            if (CurrentGear <= 0 || ThrottleInput <= 0.01f)
                return 0f;

            float gearRatio = GearRatios[Mathf.Clamp(CurrentGear - 1, 0, GearRatios.Length - 1)];
            // Extra burst of flywheel inertia right after a Left Shift clutch kick!
            float kickMultiplier = clutchKickBoostTimer > 0f ? 1.55f : 1.0f;
            return ThrottleInput * peakEngineTorqueNm * torqueCurve * kickMultiplier * gearRatio * FinalDriveRatio * DrivetrainEfficiency;
        }

        private float ComputeMaxGearWheelOmega(bool wantsReverse)
        {
            float ratio = wantsReverse
                ? ReverseGearRatio
                : GearRatios[Mathf.Clamp(CurrentGear - 1, 0, GearRatios.Length - 1)];
            float totalRatio = Mathf.Max(1.0f, ratio * FinalDriveRatio);
            float gearCeilingOmega = (redlineRpm * 1.06f * 2f * Mathf.PI / 60f) / totalRatio;
            // Never clamp below current free-rolling road speed (e.g. coasting downhill or downshifting fast)
            float roadOmega = Mathf.Abs(ForwardSpeedMs) / 0.34f + 8f;
            return Mathf.Max(gearCeilingOmega, roadOmega);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (IsFailedOffTrack) return;

            if (collision.gameObject.name.Contains("Tree") || collision.relativeVelocity.magnitude > 11.5f)
            {
                if (collision.contacts.Length > 0 && collision.contacts[0].normal.y < 0.55f)
                {
                    TriggerOffTrackFailure("UDERZENIE W DRZEWO POZA TRASĄ");
                }
            }
        }

        public void AwardClippingZoneBonus(float bonusPoints)
        {
            if (IsFailedOffTrack || bonusPoints <= 0f) return;
            DriftScore += bonusPoints;
            CurrentComboPoints += bonusPoints;
            comboGraceTimer = Mathf.Max(comboGraceTimer, 2.4f);
            DriftComboMultiplier = Mathf.Clamp(DriftComboMultiplier + 0.35f, 1.0f, 5.0f);
            if (DriftScore > BestDriftScore)
            {
                BestDriftScore = DriftScore;
                PlayerPrefs.SetFloat("BMW_WinterDrift_BestScore", BestDriftScore);
            }
        }

        public void TriggerOffTrackFailure(string reason)
        {
            if (IsFailedOffTrack) return;
            IsFailedOffTrack = true;
            FailureReason = reason;
            CurrentComboPoints = 0f;
        }

        public void RespawnOnTrack()
        {
            IsFailedOffTrack = false;
            FailureReason = string.Empty;
            stuckInBankTimer = 0f;
            offTrackGraceTimer = 0f;
            CurrentComboPoints = 0f;
            DriftScore = 0f;
            DriftComboMultiplier = 1f;
            driftSustainSeconds = 0f;
            comboGraceTimer = 0f;
            RunElapsedSeconds = 0f;
            RunTimerActive = false;
            cumulativeLapDist = 0f;
            hasTrackDistSample = false;
            TrackProgress01 = 0f;

            if (track != null)
            {
                int nodeIdx = lastTrackNodeHint >= 0 ? lastTrackNodeHint : 0;
                track.GetSpawnPose(nodeIdx, out Vector3 spawnPos, out Quaternion spawnRot);
                rb.position = spawnPos;
                rb.rotation = spawnRot;
                transform.SetPositionAndRotation(spawnPos, spawnRot);
            }
            else
            {
                transform.position += Vector3.up * 0.5f;
            }

            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            EffectiveSteerAngleDeg = 0f;
            NormalizedSteer = 0f;
            smoothedManualSteer = 0f;
            DriftAngleDeg = 0f;
            CurrentGear = 1;
            EngineRunning = true;
            IsCrankingStarter = false;
            starterCrankTimer = 0f;
            reverseEngageHoldTimer = 0f;
            engineFlywheelRpm = idleRpm;
            CurrentRpm = idleRpm;

            if (wheels != null)
            {
                for (int i = 0; i < wheels.Length; i++)
                {
                    if (wheels[i] != null)
                    {
                        wheels[i].angularVel = 0f;
                        wheels[i].slipRatioLong = 0f;
                        wheels[i].slipAngleRad = 0f;
                        wheels[i].relaxedSlipAngleRad = 0f;
                        wheels[i].appliedBrakeTorqueNm = 0f;
                    }
                }
            }
        }

        private void UpdateWheelVisuals(float dt)
        {
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelAxlePoint w = wheels[i];
                if (w == null) continue;

                if (w.steerPivot != null)
                {
                    float steer = w.isFront ? EffectiveSteerAngleDeg : 0f;
                    Vector3 baseHubPos = w.hasOemHubPos
                        ? w.oemHubLocalPos
                        : (w.suspensionMount != null ? w.suspensionMount.localPosition - Vector3.up * (suspensionRestLength - staticRideCompression) : w.steerPivot.localPosition);

                    // Visual wheel travel strictly relative to OEM 1G static ride height:
                    // 0.000m at rest (exact OEM model arch gap!), max +2.0cm sporty upward tuck under hard braking (ZERO fender clipping!),
                    // and up to -6.5cm clean downward droop over crests!
                    float deltaTravelY = Mathf.Clamp(w.currentCompression - staticRideCompression, -0.065f, 0.020f);
                    w.steerPivot.localPosition = baseHubPos + Vector3.up * deltaTravelY;
                    w.steerPivot.localRotation = Quaternion.Euler(0f, steer, 0f);
                }

                if (w.spinPivot != null)
                {
                    // True simulated wheel angular velocity: visually spins fast under wheelspin & freezes dead still when parked!
                    if (Mathf.Abs(w.angularVel) > 0.04f)
                    {
                        float angularDegPerSec = w.angularVel * Mathf.Rad2Deg;
                        w.spinAngleDeg = Mathf.Repeat(w.spinAngleDeg + angularDegPerSec * dt, 360f);
                        w.spinPivot.localRotation = Quaternion.Euler(w.spinAngleDeg, 0f, 0f);
                    }
                }
            }
        }

        private void UpdateParticlesAndBrakeLights(float dt)
        {
            float emissionRate = (RearSlipIntensity > 0.08f && (SpeedKmh > 4f || RearWheelSpinRatio > 0.30f))
                ? Mathf.Lerp(18f, 165f, RearSlipIntensity) + SnowbankImpactIntensity * (SpeedKmh > 8f ? 90f : 0f)
                : 0f;

            float spraySpeed = Mathf.Lerp(2.8f, 9.5f, Mathf.Clamp01(SpeedKmh / 95f + RearWheelSpinRatio * 0.45f));
            SetSprayState(leftRearSnowSpray, emissionRate, spraySpeed);
            SetSprayState(rightRearSnowSpray, emissionRate, spraySpeed);

            // Brake lights + 3rd top LED bar:
            // - Idle / normal night driving: dimmed sleek dark ruby red (3rd bar OFF).
            // - Braking on 'S' (forward or stopping) or braking out of reverse on 'W': rich deep ruby red (no orange blowout!) + 3rd LED bar ON.
            // White reverse lights:
            // - ON whenever transmission is in Reverse (CurrentGear == -1).
            bool reversing = CurrentGear == -1;
            bool braking = (!reversing && BrakeInput > 0.05f)
                || (reversing && !manualTransmission && ThrottleInput > 0.05f && ForwardSpeedMs < -0.35f)
                || (reversing && manualTransmission && BrakeInput > 0.05f)
                || IsFailedOffTrack;

            brakeLightBlend = Mathf.MoveTowards(brakeLightBlend, braking ? 1f : 0f, dt * 18f);
            reverseLightBlend = Mathf.MoveTowards(reverseLightBlend, reversing ? 1f : 0f, dt * 16f);

            if (brakeLights != null)
            {
                // Very subtle, compact red snow spill behind the bumper (NO blinding floodlight!)
                float targetIntensity = Mathf.Lerp(0.04f, 0.42f, brakeLightBlend);
                for (int i = 0; i < brakeLights.Length; i++)
                {
                    if (brakeLights[i] != null)
                        brakeLights[i].intensity = targetIntensity;
                }
            }

            if (reverseLights != null)
            {
                // Compact, subtle cool-white backup spill on the snow behind the trunk
                float targetRevIntensity = Mathf.Lerp(0f, 0.85f, reverseLightBlend);
                for (int i = 0; i < reverseLights.Length; i++)
                {
                    if (reverseLights[i] != null)
                        reverseLights[i].intensity = targetRevIntensity;
                }
            }

            if (taillightEmissiveMat != null)
            {
                taillightEmissiveMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                taillightEmissiveMat.EnableKeyword("_EMISSION");
                taillightEmissiveMat.SetColor(EmissionColorId, Color.Lerp(IdleTaillightEmission, ActiveBrakeEmission, brakeLightBlend));
            }

            if (thirdBrakeLightMat != null)
            {
                thirdBrakeLightMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                thirdBrakeLightMat.EnableKeyword("_EMISSION");
                thirdBrakeLightMat.SetColor(EmissionColorId, Color.Lerp(Color.black, ActiveThirdBrakeEmission, brakeLightBlend));
            }

            if (reverseLightMat != null)
            {
                reverseLightMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                reverseLightMat.EnableKeyword("_EMISSION");
                reverseLightMat.SetColor(EmissionColorId, Color.Lerp(Color.black, ActiveReverseEmission, reverseLightBlend));
            }
        }

        private void OnDisable()
        {
            if (taillightEmissiveMat != null)
                taillightEmissiveMat.SetColor(EmissionColorId, IdleTaillightEmission);
            if (thirdBrakeLightMat != null)
                thirdBrakeLightMat.SetColor(EmissionColorId, Color.black);
            if (reverseLightMat != null)
                reverseLightMat.SetColor(EmissionColorId, Color.black);
        }

        private static void SetSprayState(ParticleSystem ps, float rate, float speed)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.65f, speed * 1.25f);
        }

        private void UpdateDistanceAndDriftScoring(float dt)
        {
            if (IsFailedOffTrack)
            {
                RunTimerActive = false;
                return;
            }

            float stepDist = Vector3.Distance(transform.position, lastDistanceSamplePos);
            if (stepDist > 0.05f && stepDist < 25f)
            {
                TotalDistanceMeters += stepDist;
                lastDistanceSamplePos = transform.position;
                if (!RunTimerActive && SpeedKmh > 5f)
                    RunTimerActive = true;
            }
            else if (stepDist >= 25f)
            {
                lastDistanceSamplePos = transform.position;
            }

            if (RunTimerActive)
                RunElapsedSeconds += dt;

            // Track circuit progress & lap completion timing along the closed 2.8 km forest loop
            if (track != null && track.TotalTrackLength > 100f)
            {
                var q = track.QueryRoad(transform.position, lastTrackNodeHint);
                float currAlong = q.DistanceAlongTrack;
                float totalLen = track.TotalTrackLength;

                if (hasTrackDistSample)
                {
                    float deltaAlong = currAlong - prevTrackDistAlong;
                    if (deltaAlong < -totalLen * 0.5f) deltaAlong += totalLen;
                    else if (deltaAlong > totalLen * 0.5f) deltaAlong -= totalLen;

                    if (Mathf.Abs(deltaAlong) < 40f)
                        cumulativeLapDist = Mathf.Max(0f, cumulativeLapDist + deltaAlong);

                    TrackProgress01 = Mathf.Clamp01(cumulativeLapDist / totalLen);

                    if (cumulativeLapDist >= totalLen && RunTimerActive && RunElapsedSeconds > 20f)
                    {
                        float finishedLap = RunElapsedSeconds;
                        bool newBestLap = BestLapSeconds <= 0.1f || finishedLap < BestLapSeconds;
                        if (newBestLap)
                        {
                            BestLapSeconds = finishedLap;
                            PlayerPrefs.SetFloat("BMW_WinterDrift_BestLap", BestLapSeconds);
                            PlayerPrefs.Save();
                        }

                        int mins = Mathf.FloorToInt(finishedLap / 60f);
                        float secs = finishedLap - mins * 60f;
                        LapBannerText = newBestLap
                            ? $"OKRĄŻENIE UKOŃCZONE: {mins:00}:{secs:00.0}  —  NOWY REKORD!"
                            : $"OKRĄŻENIE UKOŃCZONE: {mins:00}:{secs:00.0}";
                        LapBannerTimer = 5.5f;

                        cumulativeLapDist = 0f;
                        RunElapsedSeconds = 0f;
                        TrackProgress01 = 0f;
                    }
                }
                prevTrackDistAlong = currAlong;
                hasTrackDistSample = true;
            }

            // Drift combo multiplier (1.0x -> 5.0x) with 1.8s transition grace period so smooth S-bend switches chain combos!
            if (IsDrifting && SnowbankImpactIntensity < 0.85f)
            {
                driftSustainSeconds += dt;
                comboGraceTimer = 1.85f;
                DriftComboMultiplier = Mathf.Clamp(1.0f + driftSustainSeconds * 0.42f, 1.0f, 5.0f);

                float angleFactor = Mathf.InverseLerp(10f, 55f, Mathf.Abs(DriftAngleDeg));
                float speedFactor = Mathf.InverseLerp(18f, 125f, SpeedKmh);
                float pts = (110f + 420f * angleFactor) * (0.45f + 0.85f * speedFactor) * DriftComboMultiplier * dt;
                CurrentComboPoints += pts;
                DriftScore += pts;

                if (DriftScore > BestDriftScore)
                {
                    BestDriftScore = DriftScore;
                    PlayerPrefs.SetFloat("BMW_WinterDrift_BestScore", BestDriftScore);
                }
            }
            else if (comboGraceTimer > 0f)
            {
                comboGraceTimer -= dt;
                if (comboGraceTimer <= 0f)
                {
                    CurrentComboPoints = 0f;
                    DriftComboMultiplier = 1f;
                    driftSustainSeconds = 0f;
                    PlayerPrefs.Save();
                }
            }
        }
    }
}
