using System;
using DriftGame.Environment;
using DriftGame.Procedural;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Simcade RWD winter drift physics controller tailored for the BMW M5 F10 on snowy forest roads.
    /// Uses 4-corner raycast spring-damper suspension, progressive Pacejka-inspired snow tire brush grip
    /// with natural front caster self-aligning counter-steer, 6-speed gearbox + V8 RPM model,
    /// progressive roadside snowbank (zaspa) braking/cushioning, and high-speed snowbank breakthrough
    /// triggering a RAVE34-style off-track failure state.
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
        }

        [Header("Track Reference")]
        public WinterForestTrack track;

        [Header("Wheels (FL, FR, RL, RR)")]
        public WheelAxlePoint[] wheels = new WheelAxlePoint[4];

        [Header("Suspension (BMW M5 F10 ~1850 kg)")]
        public float vehicleMass = 1850f;
        public float suspensionRestLength = 0.42f;
        public float suspensionTravel = 0.19f;
        public float springStiffness = 38000f;
        public float damperStiffness = 4700f;
        public LayerMask groundMask = ~0;

        [Header("Engine & 6-Speed M-DCT Drivetrain")]
        public float peakEngineForce = 18200f;
        public float reverseForce = 9500f;
        public float maxReverseSpeedKmh = 40f;
        public float serviceBrakeForce = 21000f;
        public float maxSpeedKmh = 185f;
        public float idleRpm = 850f;
        public float redlineRpm = 7200f;

        [Header("Snow RWD Drift Handling")]
        public float maxSteerAngle = 39f;
        [Range(0f, 0.85f)]
        public float counterSteerAssist = 0.54f;
        public float steerResponseSpeed = 8.5f;
        public float frontSnowGrip = 7.8f;
        public float rearSnowGrip = 6.9f;
        [Tooltip("How easily rear RWD throttle breaks traction on snow for long controllable slides.")]
        public float throttleRearSlipFactor = 0.46f;
        public float handbrakeRearGripMultiplier = 0.28f;
        public float yawDampingTorque = 2400f;

        [Header("Roadside Snowbanks (Zaspy) & Off-Track Failure")]
        [Tooltip("Progressive snow-plow drag applied when tires enter roadside snowbanks.")]
        public float snowbankQuadraticDrag = 95f;
        public float snowbankLinearResistance = 6800f;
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
        private static readonly Color IdleTaillightEmission = new Color(0.14f, 0.0f, 0.0015f, 1f);
        private static readonly Color ActiveBrakeEmission = new Color(0.62f, 0.0f, 0.0055f, 1f);
        private static readonly Color ActiveThirdBrakeEmission = new Color(0.75f, 0.0f, 0.0065f, 1f);
        private static readonly Color ActiveReverseEmission = new Color(2.65f, 2.80f, 3.05f, 1f);
        private float brakeLightBlend;
        private float reverseLightBlend;
        private float reverseEngageHoldTimer;

        // Live telemetry read by cockpit gauges, steering wheel, audio, and RAVE34 HUD
        public float SpeedKmh { get; private set; }
        public float ForwardSpeedMs { get; private set; }
        public float CurrentRpm { get; private set; } = 850f;
        public int CurrentGear { get; private set; } = 1; // -1 = R, 1..6 = forward gears
        public float NormalizedSteer { get; private set; } // -1..+1 (including counter-steer)
        public float EffectiveSteerAngleDeg { get; private set; }
        public float DriftAngleDeg { get; private set; }
        public bool IsDrifting { get; private set; }
        public float RearSlipIntensity { get; private set; }
        public float SnowbankImpactIntensity { get; private set; }
        public float TotalDistanceMeters { get; private set; }
        public float DriftScore { get; private set; }
        public float CurrentComboPoints { get; private set; }
        public bool IsFailedOffTrack { get; private set; }
        public string FailureReason { get; private set; } = string.Empty;
        public float ThrottleInput { get; private set; }
        public float BrakeInput { get; private set; }
        public bool HandbrakeActive { get; private set; }

        private Rigidbody rb;
        private int lastTrackNodeHint = -1;
        private Vector3 lastDistanceSamplePos;
        private float stuckInBankTimer;
        private float offTrackGraceTimer;
        private float gearShiftCooldown;

        private static readonly float[] GearSpeedTopsKmh = { 44f, 74f, 106f, 138f, 166f, 198f };

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.mass = vehicleMass;
            rb.linearDamping = 0.04f;
            rb.angularDamping = 1.35f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.centerOfMass = new Vector3(0f, 0.24f, 0.04f);

            if (track == null)
                track = FindFirstObjectByType<WinterForestTrack>();

            lastDistanceSamplePos = transform.position;
        }

        private void Update()
        {
            ReadPlayerInput();
            UpdateGearboxAndRpm(Time.deltaTime);
            UpdateWheelVisuals(Time.deltaTime);
            UpdateParticlesAndBrakeLights();
            UpdateDistanceAndDriftScoring(Time.deltaTime);
        }

        private void FixedUpdate()
        {
            SimulateVehiclePhysics(Time.fixedDeltaTime);
        }

        private void ReadPlayerInput()
        {
            float rawThrottle = 0f;
            float rawBrake = 0f;
            float rawSteer = 0f;
            bool handbrake = false;
            bool resetPressed = false;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) rawThrottle += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) rawBrake += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) rawSteer -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) rawSteer += 1f;
                handbrake = kb.spaceKey.isPressed;
                resetPressed = kb.rKey.wasPressedThisFrame || (IsFailedOffTrack && kb.enterKey.wasPressedThisFrame);
            }

            var pad = Gamepad.current;
            if (pad != null)
            {
                rawThrottle = Mathf.Max(rawThrottle, pad.rightTrigger.ReadValue());
                rawBrake = Mathf.Max(rawBrake, pad.leftTrigger.ReadValue());
                float stickX = pad.leftStick.x.ReadValue();
                if (Mathf.Abs(stickX) > 0.08f) rawSteer = stickX;
                handbrake |= pad.buttonSouth.isPressed;
                resetPressed |= pad.buttonNorth.wasPressedThisFrame || (IsFailedOffTrack && pad.startButton.wasPressedThisFrame);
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
                NormalizedSteer = Mathf.MoveTowards(NormalizedSteer, 0f, Time.deltaTime * 4f);
                return;
            }

            ThrottleInput = Mathf.Clamp01(rawThrottle);
            BrakeInput = Mathf.Clamp01(rawBrake);
            HandbrakeActive = handbrake;

            // Speed-sensitive steering + natural BMW front caster counter-steer assist during slides
            Vector3 localVel = transform.InverseTransformDirection(rb.linearVelocity);
            float planarSpeed = new Vector2(localVel.x, localVel.z).magnitude;
            float targetManualAngle = rawSteer * maxSteerAngle * Mathf.Lerp(1f, 0.68f, Mathf.Clamp01(SpeedKmh / 150f));

            float casterAlignAngle = 0f;
            if (planarSpeed > 3.2f && localVel.z > 1.5f)
            {
                float velocitySlipDeg = Mathf.Atan2(localVel.x, localVel.z) * Mathf.Rad2Deg;
                casterAlignAngle = Mathf.Clamp(velocitySlipDeg * counterSteerAssist, -maxSteerAngle, maxSteerAngle);
            }

            // Blend player steer input with self-aligning caster torque so counter-steering feels fluid
            float combinedTargetDeg = Mathf.Clamp(targetManualAngle + casterAlignAngle * (1f - Mathf.Abs(rawSteer) * 0.35f), -maxSteerAngle, maxSteerAngle);
            EffectiveSteerAngleDeg = Mathf.Lerp(EffectiveSteerAngleDeg, combinedTargetDeg, 1f - Mathf.Exp(-steerResponseSpeed * Time.deltaTime));
            NormalizedSteer = Mathf.Clamp(EffectiveSteerAngleDeg / Mathf.Max(1f, maxSteerAngle), -1f, 1f);
        }

        private void SimulateVehiclePhysics(float dt)
        {
            Vector3 vel = rb.linearVelocity;
            Vector3 localVel = transform.InverseTransformDirection(vel);
            ForwardSpeedMs = localVel.z;
            SpeedKmh = vel.magnitude * 3.6f;

            // Compute drift angle
            float planarSpeed = new Vector2(localVel.x, localVel.z).magnitude;
            if (planarSpeed > 2.5f && localVel.z > 0.5f)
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

            int groundedCount = 0;
            float maxWheelBankDepth = 0f;

            // Determine drive/brake direction (brief natural brake-hold before engaging Reverse when coming to a stop)
            bool holdingBrakeAlone = BrakeInput > 0.1f && ThrottleInput < 0.05f;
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

            bool wantsReverse = CurrentGear == -1 && holdingBrakeAlone;
            bool brakingFromReverse = CurrentGear == -1 && ThrottleInput > 0.05f && ForwardSpeedMs < -0.35f;

            // Normalized [1..0] top-speed taper (using SmoothRange [0..1], NOT Unity Mathf.SmoothStep!)
            float speedLimiter = 1f - ProceduralNoise.SmoothRange(maxSpeedKmh - 15f, maxSpeedKmh, SpeedKmh);
            float reverseSpeedLimiter = 1f - ProceduralNoise.SmoothRange(maxReverseSpeedKmh - 8f, maxReverseSpeedKmh, SpeedKmh);
            float maxPerWheelSuspensionForce = vehicleMass * 9.81f * 2.15f;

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
                    groundedCount++;

                    float springLen = Mathf.Clamp(hit.distance - w.tireRadius, suspensionRestLength - suspensionTravel, suspensionRestLength + suspensionTravel);
                    float compression = suspensionRestLength - springLen;
                    w.currentCompression = compression;

                    // True rigidbody vertical velocity along surface normal (zero mesh-triangle finite-difference spikes!)
                    Vector3 mountVel = rb.GetPointVelocity(rayOrigin);
                    float compressionVel = -Vector3.Dot(mountVel, hit.normal);

                    float normalForce = Mathf.Clamp(compression * springStiffness + compressionVel * damperStiffness, 0f, maxPerWheelSuspensionForce);
                    Vector3 suspensionForce = hit.normal * normalForce;
                    rb.AddForceAtPosition(suspensionForce, rayOrigin, ForceMode.Force);

                    // Query snowbank depth at this specific wheel
                    float wheelBank = 0f;
                    float wheelRutIce = 0.5f;
                    if (hasTrack)
                    {
                        var wSample = track.QueryRoad(hit.point, lastTrackNodeHint);
                        wheelBank = wSample.SnowbankPenetration;
                        wheelRutIce = wSample.IcyRutFactor;
                    }
                    w.snowbankDepth = wheelBank;
                    if (wheelBank > maxWheelBankDepth) maxWheelBankDepth = wheelBank;

                    // Wheel local basis
                    Quaternion wheelRot = w.isFront
                        ? transform.rotation * Quaternion.Euler(0f, EffectiveSteerAngleDeg, 0f)
                        : transform.rotation;

                    Vector3 wheelFwd = Vector3.ProjectOnPlane(wheelRot * Vector3.forward, hit.normal).normalized;
                    Vector3 wheelRight = Vector3.ProjectOnPlane(wheelRot * Vector3.right, hit.normal).normalized;
                    Vector3 pointVel = rb.GetPointVelocity(hit.point);

                    float vLong = Vector3.Dot(pointVel, wheelFwd);
                    float vLat = Vector3.Dot(pointVel, wheelRight);

                    // Subtle surface grip modulation (icy ruts are slightly slicker laterally, snowbanks are mushy)
                    float surfaceGripMod = Mathf.Lerp(1.04f, 0.90f, wheelRutIce) * Mathf.Lerp(1f, 0.72f, Mathf.Clamp01(wheelBank));

                    // Longitudinal traction & braking
                    float longForce = 0f;
                    if (!w.isFront)
                    {
                        // RWD drive on rear axle
                        if (wantsReverse)
                        {
                            longForce -= BrakeInput * reverseForce * 0.5f * reverseSpeedLimiter;
                        }
                        else if (ThrottleInput > 0.01f && !HandbrakeActive && !brakingFromReverse)
                        {
                            // Torque curve peaks strongly in low/mid gears so initiating drifts is snappy
                            float gearTorqueBoost = CurrentGear <= 2 ? 1.22f : (CurrentGear <= 4 ? 1.06f : 0.92f);
                            longForce += ThrottleInput * peakEngineForce * 0.5f * gearTorqueBoost * speedLimiter;
                        }
                    }

                    // Service brakes (65% front / 35% rear bias) when braking from forward OR braking out of reverse
                    if (!wantsReverse && BrakeInput > 0.01f)
                    {
                        float bias = w.isFront ? 0.325f : 0.175f;
                        longForce -= Mathf.Sign(vLong) * Mathf.Min(Mathf.Abs(vLong) * 2800f, BrakeInput * serviceBrakeForce * bias);
                    }
                    else if (brakingFromReverse)
                    {
                        float bias = w.isFront ? 0.325f : 0.175f;
                        longForce -= Mathf.Sign(vLong) * Mathf.Min(Mathf.Abs(vLong) * 2800f, ThrottleInput * serviceBrakeForce * bias);
                    }

                    // Handbrake locks rear axle
                    if (!w.isFront && HandbrakeActive)
                    {
                        longForce -= Mathf.Clamp(vLong * 2200f, -6500f, 6500f);
                    }

                    // Natural snow rolling resistance
                    longForce -= vLong * 95f;

                    // Progressive Pacejka-inspired snow lateral tire force
                    float absLong = Mathf.Max(1.6f, Mathf.Abs(vLong));
                    float slipRatioLat = Mathf.Atan2(vLat, absLong); // radians
                    float baseGrip = w.isFront ? frontSnowGrip : rearSnowGrip;

                    if (!w.isFront)
                    {
                        // RWD power-oversteer: heavy throttle smoothly breaks rear snow grip into a controllable drift
                        float throttleBreak = 1f - ThrottleInput * throttleRearSlipFactor;
                        if (HandbrakeActive)
                            throttleBreak *= handbrakeRearGripMultiplier;
                        baseGrip *= throttleBreak;
                    }

                    // Smooth saturation curve so the car slides progressively instead of snapping violently
                    float normalizedLatCurve = (float)Math.Sin(1.38 * Math.Atan(2.35 * slipRatioLat));
                    float maxLateralForce = normalForce * (baseGrip / 6.8f) * surfaceGripMod;

                    // Low-speed static parking damping so car doesn't creep sideways when stopped on banked snow
                    float lowSpeedBlend = Mathf.Clamp01(pointVel.magnitude / 2.2f);
                    float lowSpeedHold = -vLat * vehicleMass * 1.8f;
                    float highSpeedTireLat = -normalizedLatCurve * maxLateralForce;
                    float latForce = Mathf.Lerp(lowSpeedHold, highSpeedTireLat, lowSpeedBlend);

                    // Snowbank individual wheel drag (pulls/cushions the side that dips into a snowbank)
                    if (wheelBank > 0.01f)
                    {
                        float bankClamped = Mathf.Clamp(wheelBank, 0f, 1.35f);
                        Vector3 wheelSnowDrag = -pointVel * (bankClamped * snowbankLinearResistance * 0.25f)
                                                - pointVel * (pointVel.magnitude * bankClamped * snowbankQuadraticDrag * 0.25f);
                        rb.AddForceAtPosition(wheelSnowDrag, hit.point, ForceMode.Force);
                    }

                    Vector3 tireForce = wheelFwd * longForce + wheelRight * latForce;
                    // Apply lateral/drive force slightly closer to CoM height to prevent unrealistic rollover on snow
                    Vector3 forceAppPoint = Vector3.Lerp(hit.point, transform.TransformPoint(rb.centerOfMass), 0.58f);
                    rb.AddForceAtPosition(tireForce, forceAppPoint, ForceMode.Force);
                }
                else
                {
                    w.isGrounded = false;
                    w.snowbankDepth = 0f;
                    w.currentCompression = Mathf.Lerp(w.currentCompression, -suspensionTravel, dt * 12f);
                }
            }

            // Aerodynamic drag + yaw stability damping so drifts transition cleanly without endless helicopter spins
            rb.AddForce(-vel * (vel.magnitude * 0.42f), ForceMode.Force);
            if (groundedCount >= 2)
            {
                Vector3 localAngVel = transform.InverseTransformDirection(rb.angularVelocity);
                float extraSpinDamp = Mathf.Abs(DriftAngleDeg) > 52f ? 2.4f : 1f;
                rb.AddRelativeTorque(0f, -localAngVel.y * yawDampingTorque * extraSpinDamp, 0f, ForceMode.Force);
            }

            // Evaluate roadside snowbank deceleration & RAVE34-style breakthrough failure
            SnowbankImpactIntensity = Mathf.Clamp01(maxWheelBankDepth);
            if (hasTrack && !IsFailedOffTrack)
            {
                float centerBank = roadSample.SnowbankPenetration;
                if (centerBank > 0.05f)
                {
                    // Extra body belly-pan snow-plow braking when chassis sinks into deep snowbank
                    float bellyFactor = Mathf.Clamp(centerBank, 0f, 1.4f);
                    Vector3 plowDrag = -vel * (bellyFactor * snowbankLinearResistance * 0.45f + vel.magnitude * bellyFactor * snowbankQuadraticDrag * 0.55f);
                    rb.AddForce(plowDrag, ForceMode.Force);
                }

                // Case A: High-speed breakthrough completely past the roadside snowbank into the forest!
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

                // Case B: Bogged down & halted deep inside a roadside snowbank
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

            // Drift telemetry & rear wheel slip intensity
            IsDrifting = groundedCount >= 2 && SpeedKmh > 22f && Mathf.Abs(DriftAngleDeg) > 11f && !IsFailedOffTrack;
            float driftFactor = Mathf.InverseLerp(8f, 42f, Mathf.Abs(DriftAngleDeg));
            RearSlipIntensity = groundedCount >= 2
                ? Mathf.Clamp01(driftFactor * 0.75f + (ThrottleInput > 0.5f && SpeedKmh > 8f ? ThrottleInput * 0.45f : 0f) + SnowbankImpactIntensity * 0.65f)
                : 0f;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (IsFailedOffTrack) return;

            // Hitting a forest pine trunk after sliding into/over the snowbank triggers RAVE34-style crash failure
            if (collision.gameObject.name.Contains("Tree") || collision.relativeVelocity.magnitude > 11.5f)
            {
                if (collision.contacts.Length > 0 && collision.contacts[0].normal.y < 0.55f)
                {
                    TriggerOffTrackFailure("UDERZENIE W DRZEWO POZA TRASĄ");
                }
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
            DriftAngleDeg = 0f;
            CurrentGear = 1;
            reverseEngageHoldTimer = 0f;
            CurrentRpm = idleRpm;
        }

        private void UpdateGearboxAndRpm(float dt)
        {
            gearShiftCooldown = Mathf.Max(0f, gearShiftCooldown - dt);

            if (CurrentGear > 0 && gearShiftCooldown <= 0f)
            {
                float topForGear = GearSpeedTopsKmh[Mathf.Clamp(CurrentGear - 1, 0, GearSpeedTopsKmh.Length - 1)];
                float downThreshold = CurrentGear > 1 ? GearSpeedTopsKmh[CurrentGear - 2] * 0.72f : 0f;

                if (SpeedKmh > topForGear * 0.92f && CurrentGear < 6)
                {
                    CurrentGear++;
                    gearShiftCooldown = 0.24f;
                }
                else if (SpeedKmh < downThreshold && CurrentGear > 1)
                {
                    CurrentGear--;
                    gearShiftCooldown = 0.20f;
                }
            }

            float gearTop = CurrentGear == -1
                ? 42f
                : GearSpeedTopsKmh[Mathf.Clamp(CurrentGear - 1, 0, GearSpeedTopsKmh.Length - 1)];
            float gearBottom = CurrentGear <= 1 ? 0f : GearSpeedTopsKmh[CurrentGear - 2] * 0.55f;

            float speedRatio = Mathf.InverseLerp(gearBottom, gearTop, SpeedKmh);
            float wheelSlipRpmBoost = ThrottleInput > 0.05f
                ? (HandbrakeActive
                    ? ThrottleInput * 3600f
                    : ThrottleInput * (IsDrifting ? 1550f : 800f))
                : 0f;

            float targetRpm = Mathf.Clamp(
                Mathf.Lerp(idleRpm + 350f, redlineRpm - 180f, speedRatio) + wheelSlipRpmBoost,
                idleRpm,
                redlineRpm);

            if (SpeedKmh < 1.5f && ThrottleInput < 0.05f)
                targetRpm = idleRpm + Mathf.Sin(Time.time * 5.5f) * 22f;

            CurrentRpm = Mathf.Lerp(CurrentRpm, targetRpm, 1f - Mathf.Exp(-10f * dt));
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
                    // Wheel hub sits suspensionRestLength BELOW the upper strut suspensionMount!
                    Vector3 hubRestPos = w.suspensionMount != null
                        ? w.suspensionMount.localPosition - Vector3.up * suspensionRestLength
                        : w.steerPivot.localPosition;
                    w.steerPivot.localPosition = hubRestPos + Vector3.up * Mathf.Clamp(w.currentCompression, -suspensionTravel, suspensionTravel);
                    w.steerPivot.localRotation = Quaternion.Euler(0f, steer, 0f);
                }

                if (w.spinPivot != null)
                {
                    float wheelLinearSpeed = ForwardSpeedMs;
                    if (!w.isFront && ThrottleInput > 0.25f && !HandbrakeActive && !IsFailedOffTrack)
                    {
                        // Visual rear-wheel snow wheelspin during RWD power slides
                        wheelLinearSpeed += ThrottleInput * (4.5f + RearSlipIntensity * 11f);
                    }
                    else if (!w.isFront && HandbrakeActive)
                    {
                        wheelLinearSpeed *= 0.1f;
                    }

                    float angularDegPerSec = (wheelLinearSpeed / Mathf.Max(0.15f, w.tireRadius)) * Mathf.Rad2Deg;
                    w.spinAngleDeg = Mathf.Repeat(w.spinAngleDeg + angularDegPerSec * dt, 360f);
                    w.spinPivot.localRotation = Quaternion.Euler(w.spinAngleDeg, 0f, 0f);
                }
            }
        }

        private void UpdateParticlesAndBrakeLights()
        {
            float emissionRate = (RearSlipIntensity > 0.12f && SpeedKmh > 6f)
                ? Mathf.Lerp(8f, 65f, RearSlipIntensity)
                : 0f;

            SetSprayRate(leftRearSnowSpray, emissionRate);
            SetSprayRate(rightRearSnowSpray, emissionRate);

            // Brake lights + 3rd top LED bar:
            // - Idle / normal night driving: dimmed sleek dark ruby red (3rd bar OFF).
            // - Braking on 'S' (forward or stopping) or braking out of reverse on 'W': rich deep ruby red (no orange blowout!) + 3rd LED bar ON.
            // White reverse lights:
            // - ON whenever transmission is in Reverse (CurrentGear == -1).
            bool reversing = CurrentGear == -1;
            bool braking = (!reversing && BrakeInput > 0.05f)
                || (reversing && ThrottleInput > 0.05f && ForwardSpeedMs < -0.35f)
                || IsFailedOffTrack;

            brakeLightBlend = Mathf.MoveTowards(brakeLightBlend, braking ? 1f : 0f, Time.deltaTime * 18f);
            reverseLightBlend = Mathf.MoveTowards(reverseLightBlend, reversing ? 1f : 0f, Time.deltaTime * 16f);

            if (brakeLights != null)
            {
                // Dimmed moody crimson spill when cruising/idle; deeper ruby glow when braking
                float targetIntensity = Mathf.Lerp(0.10f, 1.80f, brakeLightBlend);
                for (int i = 0; i < brakeLights.Length; i++)
                {
                    if (brakeLights[i] != null)
                        brakeLights[i].intensity = targetIntensity;
                }
            }

            if (reverseLights != null)
            {
                float targetRevIntensity = Mathf.Lerp(0f, 8.5f, reverseLightBlend);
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

        private static void SetSprayRate(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
        }

        private void UpdateDistanceAndDriftScoring(float dt)
        {
            if (IsFailedOffTrack) return;

            float stepDist = Vector3.Distance(transform.position, lastDistanceSamplePos);
            if (stepDist > 0.05f && stepDist < 25f)
            {
                TotalDistanceMeters += stepDist;
                lastDistanceSamplePos = transform.position;
            }
            else if (stepDist >= 25f)
            {
                lastDistanceSamplePos = transform.position;
            }

            if (IsDrifting && SnowbankImpactIntensity < 0.85f)
            {
                float angleFactor = Mathf.InverseLerp(11f, 52f, Mathf.Abs(DriftAngleDeg));
                float speedFactor = Mathf.InverseLerp(20f, 125f, SpeedKmh);
                float pts = (85f + 340f * angleFactor) * (0.45f + 0.85f * speedFactor) * dt;
                CurrentComboPoints += pts;
                DriftScore += pts;
            }
            else if (CurrentComboPoints > 0f && Mathf.Abs(DriftAngleDeg) < 8f)
            {
                CurrentComboPoints = 0f;
            }
        }
    }
}
