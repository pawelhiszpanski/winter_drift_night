using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Feature #7: Multi-channel asymmetric Dual-Motor Haptic Vibration (Xbox / PlayStation DualSense / DualShock)
    /// driven by live BMW M5 F10 winter physics telemetry:
    /// - Left Heavy Motor (Low Freq): V8 starter cranking, snowbank plow drag, suspension thuds, exhaust pops, M-DCT shift kicks!
    /// - Right Crisp Motor (High Freq): snow tire carve/drift slip (drops eerily light on Black Ice!), 16 Hz ABS brake shudder, rev-limiter!
    /// Safely zeroes motors on Pause, Unfocus, Disable, or Destroy so pads never get stuck vibrating.
    /// </summary>
    [DefaultExecutionOrder(109)]
    public sealed class BmwGamepadHaptics : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public BmwExhaustEffects exhaustEffects;

        [Range(0f, 1.5f)]
        public float rumbleStrength = 1.0f;

        [System.NonSerialized] private Gamepad lastActivePad;
        [System.NonSerialized] private float smoothLow;
        [System.NonSerialized] private float smoothHigh;
        [System.NonSerialized] private bool motorsActive;

        public bool IsPadConnected => Gamepad.current != null;
        public string ConnectedPadName => Gamepad.current != null ? Gamepad.current.displayName : string.Empty;

        private void Awake()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (exhaustEffects == null) exhaustEffects = GetComponent<BmwExhaustEffects>();
            rumbleStrength = PlayerPrefs.GetFloat("BMW_WinterDrift_Rumble", 1.0f);
        }

        private void OnDisable() => StopAllMotors();
        private void OnDestroy() => StopAllMotors();
        private void OnApplicationPause(bool paused) { if (paused) StopAllMotors(); }
        private void OnApplicationFocus(bool focused) { if (!focused) StopAllMotors(); }

        private void Update()
        {
            var pad = Gamepad.current;
            if (pad == null)
            {
                if (motorsActive) StopAllMotors();
                return;
            }

            lastActivePad = pad;

            if (Time.timeScale < 0.01f || rumbleStrength <= 0.005f || car == null || car.IsFailedOffTrack)
            {
                StopAllMotors();
                return;
            }

            float dt = Time.deltaTime;
            float speedKmh = car.SpeedKmh;
            float speedNorm = Mathf.Clamp01(speedKmh / 110f);
            bool moving = speedKmh > 3.0f;

            float low = 0f;
            float high = 0f;

            // 1. BMW S63 V8 Starter Cranking rhythm (crisp & brief!) + short 0.5s catch-fire punch
            if (car.IsCrankingStarter)
            {
                float crankPulse = 0.40f + 0.60f * Mathf.Abs(Mathf.Sin(Time.time * 15f));
                low += 0.24f * crankPulse;
                high += 0.08f * crankPulse;
            }
            else if (car.EngineRunning)
            {
                // Subtle V8 torque load weight under heavy throttle + brief 0.55s cold-start ignition catch punch!
                float rpmNorm = Mathf.InverseLerp(850f, 7200f, car.CurrentRpm);
                low += car.ThrottleInput * (0.045f + rpmNorm * 0.085f);
                if (car.ColdStartBark01 > 0.86f)
                {
                    float catchT = Mathf.InverseLerp(0.86f, 1.0f, car.ColdStartBark01);
                    low += catchT * 0.38f;
                    high += catchT * 0.12f;
                }

                // Crisp rev-limiter stutter at 7200 RPM
                if (car.IsHittingRevLimiter)
                {
                    float cut = ((int)(Time.time * 24f) & 1) == 0 ? 1f : 0.25f;
                    high += 0.36f * cut;
                    low += 0.16f * cut;
                }

                // M-DCT upshift torque-cut kick
                if (car.IsShiftCutting && car.CurrentRpm > 4000f)
                    low += 0.28f;
            }

            // 2. Exhaust overrun flame pop tactile thump
            if (exhaustEffects == null) exhaustEffects = GetComponent<BmwExhaustEffects>();
            if (exhaustEffects != null && exhaustEffects.ActiveFlamePulse > 0.05f)
            {
                float pop = exhaustEffects.ActiveFlamePulse;
                low += pop * 0.34f;
                high += pop * 0.18f;
            }

            // 3. Snow tire carve & sideways drift scrub (distinctly lightens on Black Ice so you FEEL grip vanish!)
            if (moving && car.RearSlipIntensity > 0.06f)
            {
                float slip = car.RearSlipIntensity;
                float iceDrop = car.IsOnBlackIce ? 0.30f : 1.0f;
                high += slip * (0.14f + 0.32f * speedNorm) * iceDrop;
                low += slip * (0.06f + 0.14f * speedNorm) * iceDrop;

                // Eerie faint high-frequency glassy skate buzz on Black Ice
                if (car.IsOnBlackIce)
                    high += 0.07f * speedNorm;
            }

            // 4. Roadside Snowbank ("Zaspa") deep snow-plow rumble + suspension impact jolt
            if (moving && car.SnowbankImpactIntensity > 0.05f)
            {
                float bank = car.SnowbankImpactIntensity;
                float flutter = 0.78f + 0.22f * Mathf.PerlinNoise(Time.time * 18f, 2.1f);
                low += bank * (0.28f + 0.42f * speedNorm) * flutter;
                high += bank * 0.22f * speedNorm;
            }

            if (car.SuspensionImpactPulse > 0.08f)
            {
                low += car.SuspensionImpactPulse * 0.62f;
                high += car.SuspensionImpactPulse * 0.28f;
            }

            // 5. Crisp 16 Hz winter ABS brake-pedal shudder when braking hard on snow!
            if (car.IsAbsPulsing && speedKmh > 12f)
            {
                float absWave = 0.5f + 0.5f * Mathf.Sin(Time.time * 100f);
                high += 0.28f * absWave;
                low += 0.12f * absWave;
            }

            float targetLow = Mathf.Clamp01(low * rumbleStrength);
            float targetHigh = Mathf.Clamp01(high * rumbleStrength);

            float smoothT = 1f - Mathf.Exp(-24f * dt);
            smoothLow = Mathf.Lerp(smoothLow, targetLow, smoothT);
            smoothHigh = Mathf.Lerp(smoothHigh, targetHigh, smoothT);

            if (smoothLow < 0.004f) smoothLow = 0f;
            if (smoothHigh < 0.004f) smoothHigh = 0f;

            pad.SetMotorSpeeds(smoothLow, smoothHigh);
            motorsActive = smoothLow > 0f || smoothHigh > 0f;
        }

        public void StopAllMotors()
        {
            smoothLow = 0f;
            smoothHigh = 0f;
            motorsActive = false;
            if (Gamepad.current != null)
                Gamepad.current.SetMotorSpeeds(0f, 0f);
            else if (lastActivePad != null)
                lastActivePad.SetMotorSpeeds(0f, 0f);
        }
    }
}
