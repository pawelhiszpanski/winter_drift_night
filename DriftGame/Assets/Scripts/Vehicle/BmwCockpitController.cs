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
        public float maxSpeedSweepDeg = 252f;
        public float maxTachGaugeRpm = 8000f;
        public float maxTachSweepDeg = 246f;
        public Vector3 needleLocalAxis = Vector3.forward;

        [Header("Cameras (0 = Cockpit, 1 = Hood, 2 = Chase)")]
        public Camera mainCamera;
        public Transform cockpitEyeAnchor;
        public Transform hoodCamAnchor;
        public Transform chaseCamTarget;

        [Header("Headlights & Volumetrics")]
        public Light[] headlights;
        public GameObject[] volumetricHeadlightCones;

        private Quaternion steeringBaseLocalRot;
        private Quaternion speedNeedleBaseLocalRot;
        private Quaternion tachNeedleBaseLocalRot;

        private int cameraMode; // 0 = Cockpit (default), 1 = Hood, 2 = Chase
        private Vector3 headOffset;
        private float headLookYaw;
        private float headRoll;
        private float lastForwardSpeed;
        private Vector3 seatUserAdjust;
        private Vector3 chaseSmoothVel;
        private bool headlightsEnabled = true;

        private void Start()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (mainCamera == null) mainCamera = Camera.main;

            if (steeringWheelPivot != null) steeringBaseLocalRot = steeringWheelPivot.localRotation;
            if (speedNeedlePivot != null) speedNeedleBaseLocalRot = speedNeedlePivot.localRotation;
            if (tachNeedlePivot != null) tachNeedleBaseLocalRot = tachNeedlePivot.localRotation;
        }

        private void LateUpdate()
        {
            if (car == null) return;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            HandleShortcuts(dt);
            UpdateSteeringAndNeedles();
            UpdateCameraRig(dt);
        }

        private void HandleShortcuts(float dt)
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.cKey.wasPressedThisFrame)
            {
                cameraMode = (cameraMode + 1) % 3;
            }

            if (kb.lKey.wasPressedThisFrame)
            {
                headlightsEnabled = !headlightsEnabled;
                if (headlights != null)
                {
                    foreach (var l in headlights)
                        if (l != null) l.enabled = headlightsEnabled;
                }
                if (volumetricHeadlightCones != null)
                {
                    foreach (var cone in volumetricHeadlightCones)
                        if (cone != null) cone.SetActive(headlightsEnabled);
                }
            }

            // Optional fine seat adjustment inside cockpit: [ / ] height, ; / ' fore-aft
            if (cameraMode == 0)
            {
                if (kb.rightBracketKey.isPressed) seatUserAdjust.y = Mathf.Clamp(seatUserAdjust.y + 0.08f * dt, -0.08f, 0.10f);
                if (kb.leftBracketKey.isPressed) seatUserAdjust.y = Mathf.Clamp(seatUserAdjust.y - 0.08f * dt, -0.08f, 0.10f);
            }
        }

        private void UpdateSteeringAndNeedles()
        {
            if (steeringWheelPivot != null)
            {
                float wheelAngle = -car.NormalizedSteer * maxSteeringWheelVisualDeg;
                steeringWheelPivot.localRotation = steeringBaseLocalRot * Quaternion.AngleAxis(wheelAngle, steeringLocalAxis);
            }

            if (speedNeedlePivot != null)
            {
                float speedT = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(10f, maxSpeedGaugeKmh));
                float sweep = -speedT * maxSpeedSweepDeg;
                speedNeedlePivot.localRotation = speedNeedleBaseLocalRot * Quaternion.AngleAxis(sweep, needleLocalAxis);
            }

            if (tachNeedlePivot != null)
            {
                float rpmT = Mathf.Clamp01(car.CurrentRpm / Mathf.Max(1000f, maxTachGaugeRpm));
                float sweep = -rpmT * maxTachSweepDeg;
                tachNeedlePivot.localRotation = tachNeedleBaseLocalRot * Quaternion.AngleAxis(sweep, needleLocalAxis);
            }
        }

        private void UpdateCameraRig(float dt)
        {
            if (mainCamera == null) return;

            if (cameraMode == 0 && cockpitEyeAnchor != null)
            {
                // Longitudinal G-force nod & off-road snowbank vibration (kept rock-steady on normal road so gauges never blur!)
                float accelLong = Mathf.Clamp((car.ForwardSpeedMs - lastForwardSpeed) / dt, -14f, 14f);
                lastForwardSpeed = car.ForwardSpeedMs;

                float snowJitter = 0f;
                if (car.SnowbankImpactIntensity > 0.16f && car.SpeedKmh > 8f)
                {
                    snowJitter = (Mathf.PerlinNoise(Time.time * 20f, 1.3f) - 0.5f) * 0.018f * car.SnowbankImpactIntensity;
                }

                Vector3 targetOffset = new Vector3(
                    Mathf.Clamp(-car.DriftAngleDeg * 0.00045f, -0.024f, 0.024f),
                    snowJitter,
                    Mathf.Clamp(-accelLong * 0.0011f, -0.016f, 0.015f)
                );
                headOffset = Vector3.Lerp(headOffset, targetOffset, 1f - Mathf.Exp(-11f * dt));

                // Subtle natural driver glance toward drift direction + manual Q/E peek
                float manualPeek = 0f;
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.qKey.isPressed) manualPeek -= 34f;
                    if (kb.eKey.isPressed) manualPeek += 34f;
                }

                float driftGlance = car.IsDrifting ? Mathf.Clamp(car.DriftAngleDeg * 0.20f, -9f, 9f) : 0f;
                headLookYaw = Mathf.Lerp(headLookYaw, driftGlance + manualPeek, 1f - Mathf.Exp(-7.5f * dt));
                headRoll = Mathf.Lerp(headRoll, Mathf.Clamp(-car.DriftAngleDeg * 0.04f, -1.8f, 1.8f), 1f - Mathf.Exp(-8f * dt));

                mainCamera.transform.position = cockpitEyeAnchor.TransformPoint(headOffset + seatUserAdjust);
                mainCamera.transform.rotation = cockpitEyeAnchor.rotation * Quaternion.Euler(3.4f, headLookYaw, headRoll);
                // Keep cockpit FOV steady at 59 deg so gauges stay large, crisp, and legible at all speeds!
                mainCamera.fieldOfView = 59f;
            }
            else if (cameraMode == 1 && hoodCamAnchor != null)
            {
                mainCamera.transform.SetPositionAndRotation(hoodCamAnchor.position, hoodCamAnchor.rotation);
                mainCamera.fieldOfView = 66f;
            }
            else
            {
                // Smooth drift chase camera
                Vector3 velDir = car.GetComponent<Rigidbody>().linearVelocity;
                Vector3 lookFwd = velDir.sqrMagnitude > 9f
                    ? Vector3.Slerp(transform.forward, velDir.normalized, 0.42f).normalized
                    : transform.forward;

                Vector3 desiredPos = transform.position - lookFwd * 5.6f + Vector3.up * 2.05f;
                mainCamera.transform.position = Vector3.SmoothDamp(mainCamera.transform.position, desiredPos, ref chaseSmoothVel, 0.085f);
                mainCamera.transform.rotation = Quaternion.Slerp(
                    mainCamera.transform.rotation,
                    Quaternion.LookRotation((transform.position + Vector3.up * 0.9f) - mainCamera.transform.position, Vector3.up),
                    1f - Mathf.Exp(-12f * dt));
                mainCamera.fieldOfView = 65f;
            }
        }
    }
}
