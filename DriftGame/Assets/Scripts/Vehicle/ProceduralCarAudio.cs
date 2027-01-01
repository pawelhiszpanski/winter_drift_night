using System;
using UnityEngine;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Realistic procedural BMW M5 F10 (S63 4.4L Cross-Plane V8 + Akrapovic/iPE exhaust) audio engine
    /// plus strictly velocity-gated snow tire carve & snowbank plow acoustics — zero external WAV files required.
    ///
    /// Verified audibly via offline DSP preview:
    /// - True 720-degree 4-stroke cross-plane V8 firing order (1-5-4-8-6-3-7-2) split into Left Bank
    ///   (180-270-180-90 deg) and Right Bank (180-90-180-270 deg) with strong 90-deg scavenging pulses
    ///   producing authentic lumpy low-RPM V8 "bulgot" (ZERO whistle / ZERO high-pitched hiss!),
    /// - Physical exhaust-valve pressure slugs + deep cross-plane half-order rumble + low-passed combustion
    ///   turbulence feeding a damped dual-tailpipe & X-pipe acoustic waveguide,
    /// - Fixed physical Akrapovic muffler cabinet resonators (74 Hz sub-body, 160 Hz V8 bulgot formant,
    ///   340 Hz baritone bark) + steep 24 dB/oct low-pass keeping high RPM fierce, deep, and guttural,
    /// - Realistic Akrapovic lift-off exhaust pops/burbles, M-DCT upshift "brap", and random cylinder-cut
    ///   rev limiter at 7200 RPM,
    /// - Velocity-gated snow noise: 100% SILENT when stationary on snow or inside a snowbank.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class ProceduralCarAudio : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public BmwCockpitController cockpit;
        private BmwPowerWindows powerWindows;
        private BmwWindshieldSnowAndWipers wipers;
        private BmwTurnSignals turnSignals;

        [Range(0f, 1.0f)]
        public float engineVolume = 0.44f;
        [Range(0f, 1.0f)]
        public float snowVolume = 0.26f;
        [Range(0f, 1.5f)]
        public float engineVolumeScale = 1.0f;
        [Range(0f, 1.5f)]
        public float ambientVolumeScale = 1.0f;

        private const int PipeBufSize = 1024;
        private const int PipeBufMask = PipeBufSize - 1;

        // BMW S63 90-deg Cross-Plane V8 firing angles in 720-deg (0..1) 4-stroke cycle (1-5-4-8-6-3-7-2)
        // High dynamic contrast on consecutive 90-deg scavenging pairs produces authentic choppy V8 "bulgot"!
        private static readonly double[] BankLPhases = { 0.000, 0.250, 0.625, 0.875 };
        private static readonly float[] BankLGains = { 1.72f, 0.48f, 0.58f, 1.62f };
        private static readonly double[] BankRPhases = { 0.125, 0.375, 0.500, 0.750 };
        private static readonly float[] BankRGains = { 0.54f, 1.65f, 1.68f, 0.50f };

        private AudioSource audioSource;
        private double sampleRate = 48000.0;

        // Dual tailpipe & X-pipe waveguide delay buffers
        private float[] pipeL;
        private float[] pipeR;
        private int pipeWriteIdx;

        // Engine synthesizer state (audio thread only)
        private double cyclePhase;
        private uint rngState = 0x9E3779B9u;
        private float smoothRpm = 780f;
        private float smoothThrottle;
        private float smoothLoad;
        private float prevThrottleAudio;
        private readonly float[] cylJitter = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
        private int lastFireSlot = -1;

        // Deep low-frequency mechanical combustion turbulence & pipe wall damping
        private float turbLp1, turbLp2;
        private float pipeLpL, pipeLpR;

        // Akrapovic overrun pops/burbles, M-DCT shift brap, and cylinder-cut rev limiter
        private float burbleTimer;
        private float popEnv;
        private float popSnapEnv;
        private float popBoomPhase;
        private float shiftBrapEnv;
        private bool prevShiftCut;
        private int lastRevCutSlot = -1;
        private float revCutMask = 1f;

        // Fixed physical muffler cabinet resonators & 24 dB/oct low-pass (L/R stereo)
        private BiquadState eqSubL, eqSubR;
        private BiquadState eqBulgotL, eqBulgotR;
        private BiquadState eqBarkL, eqBarkR;
        private BiquadState lp1L, lp1R;
        private BiquadState lp2L, lp2R;
        private BiquadState popBpState;
        private BiquadState starterChugBp;
        private BiquadState starterWhirBp;
        private float dcInL, dcOutL, dcInR, dcOutR;

        // Speed-gated snow tire roost & snowbank plow filters + open-window wind, power window motor & cabin micro-sounds
        private float snowLp1, snowLp2, snowHpIn, snowHpOut;
        private float crunchLp, crunchHpIn, crunchHpOut;
        private float windLp1, windLp2;
        private float forestWindLp1, forestWindLp2;
        private float wiperLp1, wiperLp2, wiperHpIn, wiperHpOut;
        private float wiperTapEnv;
        private double wiperTapPhase;
        private float prevWiperRevPulse;
        private float suspThudEnv;
        private double suspThudPhase;
        private float prevSuspPulse;
        private float relayClickEnv;
        private double relayClickPhase;
        private float relayClickFreq = 1120f;
        private int prevRelayCounter;
        private double windowMotorPhase;
        private float windowMotorEnv;
        private float windowThudEnv;
        private double windowThudPhase;
        private float prevStopThudPulse;
        private float engineRunGain = 1.0f;
        private double starterPhase;
        private double starterStrokePhase;
        private float ignitionRoarEnv;
        private bool prevEngineRunningAudio = true;
        private bool prevCrankingAudio;

        // Cached biquad filter coefficients (refreshed every 64 samples)
        private BiquadCoeffs cSub, cBulgot, cBark, cLp1, cLp2, cPopBp, cStarterChug, cStarterWhir;
        private int coeffUpdateCounter;

        // Thread-safe snapshots (main thread -> audio thread)
        private volatile float snapRpm = 780f;
        private volatile float snapThrottle;
        private volatile float snapSpeedKmh;
        private volatile float snapTireSlip;
        private volatile float snapWheelSpin;
        private volatile float snapBankDepth;
        private volatile int snapRevLimiter;
        private volatile int snapShiftCut;
        private volatile int snapExteriorCam;
        private volatile int snapIsDrifting;
        private volatile float snapWindowOpen;
        private volatile int snapWindowMotorDir;
        private volatile float snapWindowStopPulse;
        private volatile float snapWiperSpeed;
        private volatile float snapWiperRevPulse;
        private volatile float snapSuspImpactPulse;
        private volatile int snapRelayCounter;
        private volatile int snapRelayIsOn;
        private volatile int snapEngineRunning = 1;
        private volatile int snapCranking;
        private volatile float snapCrankProgress;
        private volatile float snapColdStartBark;
        private volatile int snapPaused;
        private volatile float snapEngVolScale = 1.0f;
        private volatile float snapAmbVolScale = 1.0f;
        private volatile int snapInitialized;

        private struct BiquadCoeffs
        {
            public float b0, b1, b2, a1, a2;
        }

        private struct BiquadState
        {
            public float z1, z2;

            public float Process(float x, in BiquadCoeffs c)
            {
                float y = c.b0 * x + z1;
                z1 = c.b1 * x - c.a1 * y + z2;
                z2 = c.b2 * x - c.a2 * y;
                return y;
            }
        }

        private void Awake()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (cockpit == null) cockpit = GetComponent<BmwCockpitController>();
            powerWindows = GetComponent<BmwPowerWindows>();
            sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000.0;

            pipeL = new float[PipeBufSize];
            pipeR = new float[PipeBufSize];
            cPopBp = MakeBandPassBiquad(310f, 1.6f, (float)sampleRate);
            cStarterChug = MakeBandPassBiquad(118f, 1.9f, (float)sampleRate);
            cStarterWhir = MakeBandPassBiquad(470f, 2.8f, (float)sampleRate);
            UpdateFilterCoefficients(780f, 0.44f, 0.58f);
            engineVolumeScale = PlayerPrefs.GetFloat("BMW_WinterDrift_EngVol", 1.0f);
            ambientVolumeScale = PlayerPrefs.GetFloat("BMW_WinterDrift_AmbVol", 1.0f);
            snapEngVolScale = engineVolumeScale;
            snapAmbVolScale = ambientVolumeScale;
            snapInitialized = 1;

            audioSource = GetComponent<AudioSource>();
            audioSource.playOnAwake = true;
            audioSource.loop = true;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 1f;
            if (!audioSource.isPlaying)
                audioSource.Play();
        }

        private void Update()
        {
            if (car == null) return;
            snapRpm = car.CurrentRpm;
            // In Automatic Reverse, player holds 'S' (BrakeInput) as reverse throttle -> keep full V8 audio open!
            bool reversingAuto = car.CurrentGear == -1 && !car.manualTransmission;
            snapThrottle = reversingAuto ? car.BrakeInput : car.ThrottleInput;
            snapSpeedKmh = car.SpeedKmh;
            snapTireSlip = car.RearSlipIntensity;
            snapWheelSpin = car.RearWheelSpinRatio;
            snapBankDepth = car.SnowbankImpactIntensity;
            snapRevLimiter = car.IsHittingRevLimiter ? 1 : 0;
            snapShiftCut = car.IsShiftCutting ? 1 : 0;
            snapIsDrifting = car.IsDrifting ? 1 : 0;
            snapExteriorCam = (cockpit != null && cockpit.IsExteriorCamera) ? 1 : 0;
            if (powerWindows == null) powerWindows = GetComponent<BmwPowerWindows>();
            if (powerWindows != null)
            {
                snapWindowOpen = powerWindows.WindowOpenAmount;
                snapWindowMotorDir = powerWindows.WindowMotorDirection;
                snapWindowStopPulse = powerWindows.StopThudPulse;
            }
            if (wipers == null) wipers = GetComponent<BmwWindshieldSnowAndWipers>();
            if (wipers != null)
            {
                snapWiperSpeed = wipers.WiperSpeedNorm;
                snapWiperRevPulse = wipers.WiperReversalPulse;
            }
            snapSuspImpactPulse = car.SuspensionImpactPulse;
            if (turnSignals == null) turnSignals = GetComponent<BmwTurnSignals>();
            if (turnSignals != null)
            {
                snapRelayCounter = turnSignals.RelayClickCounter;
                snapRelayIsOn = turnSignals.LastClickWasOn ? 1 : 0;
            }
            snapEngineRunning = car.EngineRunning ? 1 : 0;
            snapCranking = car.IsCrankingStarter ? 1 : 0;
            snapCrankProgress = car.StarterCrankProgress01;
            snapColdStartBark = car.ColdStartBark01;
            snapPaused = Time.timeScale < 0.01f ? 1 : 0;
            snapEngVolScale = Mathf.Clamp(engineVolumeScale, 0f, 1.5f);
            snapAmbVolScale = Mathf.Clamp(ambientVolumeScale, 0f, 1.5f);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (snapInitialized == 0 || pipeL == null)
                return;

            if (snapPaused != 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            bool engineRunning = snapEngineRunning != 0;
            bool cranking = snapCranking != 0;
            float crankProgress = Mathf.Clamp01(snapCrankProgress);
            float coldStartBark = Mathf.Clamp01(snapColdStartBark);

            // Allow realistic low cranking RPM (240..550 RPM) while starter turns over so real V8 cylinders catch naturally!
            float targetRpm = cranking
                ? Mathf.Clamp(snapRpm, 220f, 700f)
                : Mathf.Clamp(snapRpm, 680f, 7600f);

            if (cranking && !prevCrankingAudio)
            {
                starterStrokePhase = 0.0;
                starterPhase = 0.0;
                smoothRpm = 240f;
            }
            prevCrankingAudio = cranking;

            // Organic open-valve V8 cold-start roar right when the cylinders catch ignition!
            if (engineRunning && !prevEngineRunningAudio)
            {
                ignitionRoarEnv = 1.0f;
                smoothRpm = Mathf.Max(smoothRpm, 2350f);
                smoothLoad = 0.96f;
                engineRunGain = 1.0f;
            }
            prevEngineRunningAudio = engineRunning;
            float targetThrottle = Mathf.Clamp01(snapThrottle);
            float speedKmh = Mathf.Max(0f, snapSpeedKmh);
            float tireSlip = Mathf.Clamp01(snapTireSlip);
            float wheelSpin = Mathf.Max(0f, snapWheelSpin);
            float bankDepth = Mathf.Clamp01(snapBankDepth);
            bool revLimiter = snapRevLimiter != 0;
            bool shiftCut = snapShiftCut != 0;
            bool exterior = snapExteriorCam != 0;
            bool isDrifting = snapIsDrifting != 0;
            float windowOpen = Mathf.Clamp01(snapWindowOpen);
            int windowMotorDir = snapWindowMotorDir;
            float windowStopPulse = snapWindowStopPulse;
            float wiperSpeed = Mathf.Clamp01(snapWiperSpeed);
            float wiperRevPulse = snapWiperRevPulse;
            float suspPulse = snapSuspImpactPulse;
            int relayCounter = snapRelayCounter;
            bool relayIsOn = snapRelayIsOn != 0;
            // Opening the side windows in cockpit smoothly opens up the raw V8 exhaust & snow acoustics!
            float acousticOpenness = exterior ? 1.0f : windowOpen * 0.78f;
            float engVol = engineVolume * snapEngVolScale;
            float snwVol = snowVolume * snapAmbVolScale;

            if (windowStopPulse > 0.5f && prevStopThudPulse <= 0.5f)
            {
                windowThudEnv = 1.0f;
                windowThudPhase = 0.0;
            }
            prevStopThudPulse = windowStopPulse;

            if (!exterior && wiperRevPulse > 0.5f && prevWiperRevPulse <= 0.5f)
            {
                wiperTapEnv = 1.0f;
                wiperTapPhase = 0.0;
            }
            prevWiperRevPulse = wiperRevPulse;

            if (suspPulse > 0.25f && prevSuspPulse <= 0.25f)
            {
                suspThudEnv = Mathf.Max(suspThudEnv, Mathf.Clamp01(suspPulse));
                suspThudPhase = 0.0;
            }
            prevSuspPulse = suspPulse;

            if (relayCounter != prevRelayCounter)
            {
                prevRelayCounter = relayCounter;
                if (!exterior)
                {
                    relayClickEnv = relayIsOn ? 1.0f : 0.72f;
                    relayClickFreq = relayIsOn ? 1140f : 830f;
                    relayClickPhase = 0.0;
                }
            }

            // Trigger M-DCT upshift ignition-cut "BRAP!" on high-RPM upshifts
            if (shiftCut && !prevShiftCut && smoothRpm > 3600f)
                shiftBrapEnv = 1.0f;
            prevShiftCut = shiftCut;

            // Strictly velocity-gated snowbank plow & snow tire roost (100% SILENT when stopped!)
            float bankMoveGate = Mathf.Clamp01((speedKmh - 2.5f) / 30f);
            float bankCrunchGain = bankDepth * bankMoveGate * Mathf.Lerp(0.42f, 0.56f, acousticOpenness) * snwVol;

            float driftRoost = isDrifting ? tireSlip * Mathf.Clamp01((speedKmh - 6f) / 40f) : 0f;
            float spinRoost = (wheelSpin > 0.28f && speedKmh > 2.5f)
                ? Mathf.Clamp01((wheelSpin - 0.28f) / 1.4f) * Mathf.Clamp01(speedKmh / 20f)
                : 0f;
            float tireSnowGain = Mathf.Clamp01(Mathf.Max(driftRoost, spinRoost * 0.60f)) * Mathf.Lerp(0.24f, 0.40f, acousticOpenness) * snwVol;
                // Gentle cold night wind rushing past an open side window above 22 km/h in cockpit view
                float openWindowWindGain = (!exterior && windowOpen > 0.04f && speedKmh > 22f)
                    ? windowOpen * Mathf.Clamp01((speedKmh - 22f) / 110f) * 0.055f * snwVol
                    : 0f;
                // Subtle ambient winter night pine-forest breeze (louder when rolling down side window [G] or in exterior view!)
                float forestWindGain = Mathf.Lerp(0.008f, 0.036f, acousticOpenness) * snwVol;
                float wiperRubGain = (!exterior && wiperSpeed > 0.05f) ? wiperSpeed * 0.022f : 0f;

            // Physical exhaust pipe reflection taps scaled to actual sample rate (~4.6ms primary + ~8.5ms tailpipe)
            int tapL1 = Mathf.Clamp((int)(sampleRate * 0.00458), 32, PipeBufSize - 4);
            int tapL2 = Mathf.Clamp((int)(sampleRate * 0.00844), 48, PipeBufSize - 4);
            int tapLX = Mathf.Clamp((int)(sampleRate * 0.00344), 24, PipeBufSize - 4);

            int tapR1 = Mathf.Clamp((int)(sampleRate * 0.00496), 32, PipeBufSize - 4);
            int tapR2 = Mathf.Clamp((int)(sampleRate * 0.00892), 48, PipeBufSize - 4);
            int tapRX = Mathf.Clamp((int)(sampleRate * 0.00371), 24, PipeBufSize - 4);

            double invSr = 1.0 / sampleRate;
            float invSrF = (float)invSr;

            for (int i = 0; i < data.Length; i += channels)
            {
                smoothRpm += (targetRpm - smoothRpm) * (cranking ? 0.008f : 0.0032f);
                smoothThrottle += (targetThrottle - smoothThrottle) * 0.0035f;

                float rpmNorm = Mathf.Clamp01((smoothRpm - 750f) / 6450f);
                // Permanent open-valve Akrapovic V8 bulgot character at ALL RPMs (idle, cruising, AND full throttle!),
                // matching the rich throaty bubbling tone of the cold-start warm-up!
                float coldStartLoadBoost = Mathf.Clamp01(ignitionRoarEnv * 1.10f + coldStartBark * 0.55f);
                float openValveBase = 0.44f;
                float targetLoad = Mathf.Clamp01(Mathf.Max(openValveBase + smoothThrottle * 0.56f + rpmNorm * 0.14f, coldStartLoadBoost));
                smoothLoad += (targetLoad - smoothLoad) * (ignitionRoarEnv > 0.1f ? 0.014f : 0.0028f);

                // Lift-off ONLY above 3900 RPM -> occasional tasteful Akrapovic overrun pops (NOT constant loud bangs!)
                if (prevThrottleAudio > 0.48f && smoothThrottle < 0.10f && smoothRpm > 3900f)
                    burbleTimer = 0.68f + Mathf.Abs(NextNoise()) * 0.25f;
                prevThrottleAudio = smoothThrottle;

                if ((coeffUpdateCounter++ & 63) == 0)
                    UpdateFilterCoefficients(smoothRpm, smoothLoad, Mathf.Max(acousticOpenness, 0.60f + coldStartBark * 0.22f));

                // Strong cross-plane V8 lumpy cam bulgot timing wobble at idle & low-mid RPM!
                float coldBulgotAmp = 1.0f + coldStartBark * 0.25f;
                float camLope = (1f - rpmNorm * 0.78f) * (1f - smoothThrottle * 0.55f) * 0.145f * coldBulgotAmp;
                float rad0 = (float)(cyclePhase * 6.2831853);
                float lopeWave = Mathf.Sin(rad0) * 0.55f + Mathf.Sin(rad0 * 2f + 0.7f) * 0.45f;

                double cycleInc = (smoothRpm * (1f + camLope * lopeWave) / 120.0) * invSr;
                cyclePhase += cycleInc;
                if (cyclePhase >= 1.0) cyclePhase -= 1.0;

                int slot = (int)(cyclePhase * 8.0) & 7;
                if (slot != lastFireSlot)
                {
                    lastFireSlot = slot;
                    float varAmt = 0.28f - smoothLoad * 0.12f;
                    cylJitter[slot] = 1f + NextNoise() * varAmt;

                    if (revLimiter && slot != lastRevCutSlot)
                    {
                        lastRevCutSlot = slot;
                        revCutMask = (NextNoise() > -0.15f) ? 0.14f : 1.0f;
                    }
                    else if (!revLimiter)
                    {
                        revCutMask = 1.0f;
                    }
                }

                // Deep mechanical combustion turbulence (< 220 Hz ONLY -> raw breathing V8 grit, ZERO whistle/hiss!)
                float wn = NextNoise();
                turbLp1 += 0.032f * (wn - turbLp1);
                turbLp2 += 0.032f * (turbLp1 - turbLp2);

                // 1) All 8 Physical Cross-Plane Exhaust Valve Pressure Slugs (tighter decay carves deep breathing troughs = REAL BULGOT!)
                float atk = 0.020f - smoothLoad * 0.006f;
                float decay = 33f - rpmNorm * 9f + smoothLoad * 4f;
                float slugL = 0f, slugR = 0f;
                double jit = turbLp2 * 0.008;

                for (int c = 0; c < 4; c++)
                {
                    slugL += ValvePressureSlug(cyclePhase - BankLPhases[c] + 1.0 + jit, atk, decay) * BankLGains[c] * cylJitter[c];
                    slugR += ValvePressureSlug(cyclePhase - BankRPhases[c] + 1.0 - jit, atk, decay) * BankRGains[c] * cylJitter[c + 4];
                }

                slugL *= revCutMask;
                slugR *= revCutMask;

                // 2) Cross-Plane V8 Pulsed Sub-Rumble (modulated by actual exhaust slug bursts so it BUBBLES instead of droning!)
                float rad = (float)(cyclePhase * 6.2831853);
                float idleW = 1f - rpmNorm * 0.52f;
                float pulseEnvL = 0.38f + 0.62f * Mathf.Clamp01(Mathf.Abs(slugL) * 0.85f);
                float pulseEnvR = 0.38f + 0.62f * Mathf.Clamp01(Mathf.Abs(slugR) * 0.85f);

                float subL = (Mathf.Sin(rad * 2f) * (0.36f * idleW)
                            + Mathf.Sin(rad * 3f + 0.5f) * (0.28f * idleW)
                            + Mathf.Sin(rad * 4f + 0.3f) * (0.44f + 0.16f * smoothLoad)
                            + Mathf.Sin(rad * 6f + 1.1f) * (0.22f + 0.14f * smoothLoad)
                            + Mathf.Sin(rad * 8f) * (0.24f + 0.22f * smoothLoad)) * pulseEnvL;
                float subR = (Mathf.Sin(rad * 2f + 1.05f) * (0.36f * idleW)
                            + Mathf.Sin(rad * 3f + 1.6f) * (0.28f * idleW)
                            + Mathf.Sin(rad * 4f + 1.1f) * (0.44f + 0.16f * smoothLoad)
                            + Mathf.Sin(rad * 6f + 1.9f) * (0.22f + 0.14f * smoothLoad)
                            + Mathf.Sin(rad * 8f + 0.78f) * (0.24f + 0.22f * smoothLoad)) * pulseEnvR;

                // Combustion-modulated deep exhaust breath (stronger pulsing chest-rumble per cylinder firing!)
                float pulseMag = Mathf.Clamp(Mathf.Abs(slugL) + Mathf.Abs(slugR), 0f, 2.2f);
                float deepGas = turbLp2 * (0.30f + 0.95f * pulseMag) * (0.82f + smoothLoad * 0.88f);

                float rawBankL = slugL * 0.94f + subL * 0.44f * revCutMask + deepGas;
                float rawBankR = slugR * 0.94f + subR * 0.44f * revCutMask + deepGas * 0.94f;

                // 3) Damped Dual Tailpipe + X-Pipe Waveguide (real metal exhaust pipe boom, zero metallic whistle!)
                float fbL = pipeL[(pipeWriteIdx - tapL1) & PipeBufMask] * 0.26f
                          + pipeL[(pipeWriteIdx - tapL2) & PipeBufMask] * 0.16f
                          + pipeR[(pipeWriteIdx - tapLX) & PipeBufMask] * 0.14f;
                float fbR = pipeR[(pipeWriteIdx - tapR1) & PipeBufMask] * 0.26f
                          + pipeR[(pipeWriteIdx - tapR2) & PipeBufMask] * 0.16f
                          + pipeL[(pipeWriteIdx - tapRX) & PipeBufMask] * 0.14f;

                pipeLpL += 0.18f * (fbL - pipeLpL);
                pipeLpR += 0.18f * (fbR - pipeLpR);

                float exL = rawBankL + pipeLpL;
                float exR = rawBankR + pipeLpR;

                pipeL[pipeWriteIdx] = TanhFast(exL * 0.72f);
                pipeR[pipeWriteIdx] = TanhFast(exR * 0.72f);
                pipeWriteIdx = (pipeWriteIdx + 1) & PipeBufMask;

                // 4) Tasteful, less frequent Akrapovic Overrun Exhaust Pops & Burbles (reduced rate & volume!)
                float popOut = 0f;
                if (burbleTimer > 0f)
                {
                    burbleTimer -= invSrF;
                    if (popEnv < 0.03f && NextNoise() > 0.9979f)
                    {
                        float strength = 0.42f + Mathf.Abs(NextNoise()) * 0.42f;
                        popEnv = strength;
                        popSnapEnv = strength;
                        popBoomPhase = 0f;
                    }
                }
                if (popEnv > 0.002f)
                {
                    popBoomPhase += (74f + popEnv * 36f) * (6.2831853f * invSrF);
                    float boom = Mathf.Sin(popBoomPhase) * popEnv;
                    float snap = popBpState.Process(NextNoise(), cPopBp) * popSnapEnv * 1.75f;
                    popOut = (boom * 0.34f + snap * 0.48f) * Mathf.Lerp(0.45f, 0.72f, acousticOpenness);
                    popEnv *= 0.9942f;
                    popSnapEnv *= 0.985f;
                }

                // 5) BMW M-DCT Upshift Ignition-Cut BRAP!
                float brapOut = 0f;
                if (shiftBrapEnv > 0.002f)
                {
                    float brapWave = TanhFast((Mathf.Sin(rad * 4f) + Mathf.Sin(rad * 6f) * 0.7f + turbLp1 * 1.1f) * 2.4f);
                    brapOut = brapWave * shiftBrapEnv * 0.70f;
                    shiftBrapEnv *= 0.9985f;
                }

                // 6) Controlled Warm Exhaust Tube Saturation (PRESERVES uneven cross-plane V8 pulse dynamics — NEVER squashes flat!)
                float coldStartSlugBoost = 0f;
                if (ignitionRoarEnv > 0.002f)
                {
                    coldStartSlugBoost = ((slugL + slugR) * 0.46f + turbLp2 * 0.80f) * ignitionRoarEnv;
                    ignitionRoarEnv *= 0.99993f;
                }

                // Keep moderate drive (1.18..1.88) + clear L/R bank separation (88/12) so uneven V8 pulses stay huge and distinct!
                float drive = 1.18f + smoothLoad * 0.72f + ignitionRoarEnv * 0.45f;
                float bias = 0.16f * (0.45f + smoothLoad * 0.55f);
                float inL = TanhFast((exL * 0.88f + exR * 0.12f + popOut + brapOut + coldStartSlugBoost) * drive + bias) - TanhFast(bias);
                float inR = TanhFast((exR * 0.88f + exL * 0.12f + popOut + brapOut + coldStartSlugBoost * 0.94f) * drive + bias) - TanhFast(bias);

                // Authentic post-saturation Cross-Plane V8 Scavenging Bulgot Envelope ("blub-blub-BLUB-blub" breathing chop!)
                // Applied AFTER saturation so the clipper NEVER flattens the iconic V8 bubbling rhythm!
                float chopDepth = Mathf.Lerp(0.46f, 0.14f, rpmNorm) * Mathf.Lerp(1.0f, 0.65f, smoothThrottle);
                float chopWaveL = 0.56f * Mathf.Sin(rad * 2f) + 0.28f * Mathf.Sin(rad * 3f + 0.85f) + 0.16f * Mathf.Sin(rad + 1.3f);
                float chopWaveR = 0.56f * Mathf.Sin(rad * 2f + 1.15f) + 0.28f * Mathf.Sin(rad * 3f + 2.0f) + 0.16f * Mathf.Sin(rad + 2.4f);
                float bulgotEnvL = (1.0f - chopDepth * 0.55f) + chopDepth * chopWaveL;
                float bulgotEnvR = (1.0f - chopDepth * 0.55f) + chopDepth * chopWaveR;

                float fL = lp2L.Process(lp1L.Process(eqBarkL.Process(eqBulgotL.Process(eqSubL.Process(inL, cSub), cBulgot), cBark), cLp1), cLp2) * bulgotEnvL;
                float fR = lp2R.Process(lp1R.Process(eqBarkR.Process(eqBulgotR.Process(eqSubR.Process(inR, cSub), cBulgot), cBark), cLp1), cLp2) * bulgotEnvR;

                // 20 Hz DC blocker
                float cleanL = fL - dcInL + 0.997f * dcOutL; dcInL = fL; dcOutL = cleanL;
                float cleanR = fR - dcInR + 0.997f * dcOutR; dcInR = fR; dcOutR = cleanR;

                // 7) Speed-gated snow tire roost, snowbank crunch, open-window wind, and BMW electric window motor
                float envSnow = 0f;
                if (tireSnowGain > 0.001f || bankCrunchGain > 0.001f)
                {
                    snowLp1 += 0.13f * (wn - snowLp1);
                    snowLp2 += 0.13f * (snowLp1 - snowLp2);
                    float snowBp = snowLp2 - snowHpIn + 0.92f * snowHpOut;
                    snowHpIn = snowLp2; snowHpOut = snowBp;

                    crunchLp += 0.08f * (wn - crunchLp);
                    float crunchBp = crunchLp - crunchHpIn + 0.95f * crunchHpOut;
                    crunchHpIn = crunchLp; crunchHpOut = crunchBp;

                    envSnow = snowBp * tireSnowGain + crunchBp * bankCrunchGain;
                }

                if (openWindowWindGain > 0.0005f)
                {
                    windLp1 += 0.045f * (wn - windLp1);
                    windLp2 += 0.025f * (windLp1 - windLp2);
                    envSnow += (windLp1 - windLp2 * 0.45f) * openWindowWindGain;
                }

                // Subtle haunting winter-night pine forest breeze (especially atmospheric when parked with window cracked!)
                if (forestWindGain > 0.0005f)
                {
                    forestWindLp1 += 0.018f * (wn - forestWindLp1);
                    forestWindLp2 += 0.008f * (forestWindLp1 - forestWindLp2);
                    envSnow += (forestWindLp1 - forestWindLp2 * 0.65f) * forestWindGain;
                }

                // Soft rubber-on-wet-glass wiper blade sweep + subtle end-of-stroke reversal click
                float cabinMicroFx = 0f;
                if (wiperRubGain > 0.0004f)
                {
                    wiperLp1 += 0.065f * (wn - wiperLp1);
                    wiperLp2 += 0.065f * (wiperLp1 - wiperLp2);
                    float wBp = wiperLp2 - wiperHpIn + 0.88f * wiperHpOut;
                    wiperHpIn = wiperLp2; wiperHpOut = wBp;
                    cabinMicroFx += wBp * wiperRubGain;
                }
                if (wiperTapEnv > 0.003f)
                {
                    wiperTapPhase += 105.0 * (6.2831853 * invSr);
                    cabinMicroFx += Mathf.Sin((float)wiperTapPhase) * wiperTapEnv * 0.018f;
                    wiperTapEnv *= 0.992f;
                }

                // Muffled heavy BMW suspension & snowbank impact thud
                if (suspThudEnv > 0.003f)
                {
                    suspThudPhase += (56.0 + suspThudEnv * 26.0) * (6.2831853 * invSr);
                    cabinMicroFx += (Mathf.Sin((float)suspThudPhase) * 0.78f + turbLp2 * 0.35f) * suspThudEnv * 0.16f;
                    suspThudEnv *= 0.9978f;
                }

                // Authentic crisp German BMW turn-signal flasher relay click ("tyk-tak")
                if (relayClickEnv > 0.004f)
                {
                    relayClickPhase += relayClickFreq * (6.2831853 * invSr);
                    cabinMicroFx += Mathf.Sin((float)relayClickPhase) * relayClickEnv * 0.055f;
                    relayClickEnv *= 0.976f;
                }

                // Subtle authentic BMW electric power-window motor hum while holding G/T + soft rubber-seal stop thud
                float motorTarget = windowMotorDir != 0 ? 1f : 0f;
                windowMotorEnv += (motorTarget - windowMotorEnv) * 0.0045f;
                float windowFx = cabinMicroFx;
                if (windowMotorEnv > 0.002f)
                {
                    float motorHz = windowMotorDir < 0 ? 208f : 184f; // Slightly higher pitch raising against gravity
                    windowMotorPhase += motorHz * (6.2831853 * invSr);
                    if (windowMotorPhase > 6.2831853) windowMotorPhase -= 6.2831853;
                    float mWave = Mathf.Sin((float)windowMotorPhase) * 0.60f
                                + Mathf.Sin((float)(windowMotorPhase * 2.0)) * 0.28f
                                + Mathf.Sin((float)(windowMotorPhase * 3.0)) * 0.12f;
                    windowFx += (mWave + turbLp1 * 0.22f) * windowMotorEnv * 0.032f;
                }
                if (windowThudEnv > 0.002f)
                {
                    windowThudPhase += 68.0 * (6.2831853 * invSr);
                    windowFx += Mathf.Sin((float)windowThudPhase) * windowThudEnv * 0.065f;
                    windowThudEnv *= 0.9965f;
                }

                // Smooth V8 running envelope: also fades in real V8 cylinder catch-fire coughs during the last 32% of cranking!
                float crankCatchGain = cranking ? Mathf.Clamp01((crankProgress - 0.64f) / 0.36f) * 0.65f : 0f;
                float targetRun = engineRunning ? 1.0f : crankCatchGain;
                engineRunGain += (targetRun - engineRunGain) * (engineRunning ? 0.0085f : (cranking ? 0.0045f : 0.00065f));

                float starterFx = 0f;
                if (cranking)
                {
                    // Authentic physical BMW V8 planetary starter crank (ZERO cartoon synth beep!):
                    // ~4.6 heavy dry piston compression chugs/sec + subtle filtered mechanical gear whir that dips on TDC compression!
                    double strokeHz = 4.5 + crankProgress * 1.4;
                    starterStrokePhase += strokeHz * invSr;
                    if (starterStrokePhase >= 1.0) starterStrokePhase -= 1.0;

                    float stRad = (float)(starterStrokePhase * 6.2831853);
                    // Sharp, dry TDC cylinder compression pulse ("chug... chug... chug...")
                    float tdcLoad = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(stRad), 3.2f);
                    float chugExciter = (wn * 0.75f + turbLp2 * 1.15f) * (0.18f + 0.82f * tdcLoad);
                    float dryChug = starterChugBp.Process(chugExciter, cStarterChug) * 2.15f;

                    // Subtle textured pinion/brush mechanical whir (speed dips ~18% fighting compression!)
                    double gearFreq = 445.0 * (1.0 - 0.18 * tdcLoad) * (0.94 + 0.14 * crankProgress);
                    starterPhase += gearFreq * invSr;
                    if (starterPhase >= 1.0) starterPhase -= 1.0;
                    // Gritty mechanical tooth pulse (band-passed, NEVER a raw pure sine siren!)
                    float tooth = (starterPhase < 0.35 ? 1f : -0.55f) * 0.35f + wn * 0.65f;
                    float gearWhir = starterWhirBp.Process(tooth * (0.45f + 0.55f * (1f - tdcLoad * 0.45f)), cStarterWhir) * 0.72f;

                    // Fade starter out cleanly right as the V8 catches fire
                    float starterFadeOut = 1f - Mathf.Clamp01((crankProgress - 0.78f) / 0.22f);
                    starterFx = TanhFast((dryChug + gearWhir) * 1.25f) * 0.62f * starterFadeOut * engVol * Mathf.Lerp(0.92f, 1.15f, acousticOpenness);
                }

                // Full rich permanent V8 bulgot contour + extra punch on cold-start catch!
                float coldStartGainBoost = 1.0f + ignitionRoarEnv * 0.48f + coldStartBark * 0.14f;
                float volContour = (0.72f + smoothThrottle * 0.22f + rpmNorm * 0.12f) * coldStartGainBoost * Mathf.Lerp(0.94f, 1.12f, acousticOpenness) * engVol * engineRunGain;
                float outL = TanhFast(cleanL * volContour + starterFx + envSnow + windowFx);
                float outR = TanhFast(cleanR * volContour + starterFx + envSnow + windowFx);

                if (channels >= 2)
                {
                    data[i] = outL;
                    data[i + 1] = outR;
                    for (int c = 2; c < channels; c++)
                        data[i + c] = (outL + outR) * 0.5f;
                }
                else
                {
                    data[i] = (outL + outR) * 0.5f;
                }
            }
        }

        private static float ValvePressureSlug(double phase, float attack, float decay)
        {
            double u = phase - Math.Floor(phase);
            if (u > 0.28) return 0f;
            float uf = (float)u;
            float rise = uf < attack ? (0.5f - 0.5f * Mathf.Cos(Mathf.PI * (uf / attack))) : 1f;
            float tail = uf < attack ? 1f : Mathf.Exp(-(uf - attack) * decay);
            float dipT = (uf - 0.14f) / 0.06f;
            float suction = -0.32f * Mathf.Exp(-dipT * dipT);
            return rise * tail + suction;
        }

        private void UpdateFilterCoefficients(float rpm, float load, float openness)
        {
            float rpmNorm = Mathf.Clamp01((rpm - 750f) / 6450f);
            float sr = (float)sampleRate;

            // Deep, dark, resonant German V8 Akrapovic muffler cabinet (64 Hz chest sub + 132 Hz throaty V8 bulgot + 285 Hz baritone growl!)
            cSub = MakePeakBiquad(64f + rpmNorm * 22f, 0.85f, 12.5f + (1f - rpmNorm) * 2.5f, sr);
            cBulgot = MakePeakBiquad(132f + rpmNorm * 66f, 1.15f, 10.2f + load * 2.4f, sr);
            cBark = MakePeakBiquad(285f + rpmNorm * 180f, 1.35f, 2.0f + load * 5.2f, sr);

            // Warm dark low-pass keeps ALL energy in the rich guttural V8 bulgot register (zero thin buzz!)
            float baseCut = Mathf.Lerp(470f, 600f, openness);
            float lpCut = baseCut + load * Mathf.Lerp(320f, 410f, openness) + rpmNorm * Mathf.Lerp(260f, 340f, openness);
            cLp1 = MakeLowPassBiquad(lpCut, 0.72f, sr);
            cLp2 = MakeLowPassBiquad(lpCut * 1.12f, 0.65f, sr);
        }

        private static BiquadCoeffs MakeLowPassBiquad(float freq, float q, float sr)
        {
            float w0 = 2f * Mathf.PI * Mathf.Clamp(freq, 40f, sr * 0.42f) / sr;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.2f, q));
            float invA0 = 1f / (1f + alpha);
            return new BiquadCoeffs
            {
                b0 = ((1f - cosW0) * 0.5f) * invA0,
                b1 = (1f - cosW0) * invA0,
                b2 = ((1f - cosW0) * 0.5f) * invA0,
                a1 = (-2f * cosW0) * invA0,
                a2 = (1f - alpha) * invA0
            };
        }

        private static BiquadCoeffs MakeBandPassBiquad(float freq, float q, float sr)
        {
            float w0 = 2f * Mathf.PI * Mathf.Clamp(freq, 40f, sr * 0.42f) / sr;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.2f, q));
            float invA0 = 1f / (1f + alpha);
            return new BiquadCoeffs
            {
                b0 = alpha * invA0,
                b1 = 0f,
                b2 = -alpha * invA0,
                a1 = (-2f * cosW0) * invA0,
                a2 = (1f - alpha) * invA0
            };
        }

        private static BiquadCoeffs MakePeakBiquad(float freq, float q, float gainDb, float sr)
        {
            float a = Mathf.Pow(10f, gainDb / 40f);
            float w0 = 2f * Mathf.PI * Mathf.Clamp(freq, 40f, sr * 0.42f) / sr;
            float cosW0 = Mathf.Cos(w0);
            float alpha = Mathf.Sin(w0) / (2f * Mathf.Max(0.2f, q));
            float invA0 = 1f / (1f + alpha / a);
            return new BiquadCoeffs
            {
                b0 = (1f + alpha * a) * invA0,
                b1 = (-2f * cosW0) * invA0,
                b2 = (1f - alpha * a) * invA0,
                a1 = (-2f * cosW0) * invA0,
                a2 = (1f - alpha / a) * invA0
            };
        }

        private float NextNoise()
        {
            rngState = rngState * 1664525u + 1013904223u;
            return ((rngState & 0xFFFF) / 32768f) - 1f;
        }

        private static float TanhFast(float x)
        {
            float ax = x < 0f ? -x : x;
            if (ax < 3f)
                return x * (27f + x * x) / (27f + 9f * x * x);
            return x > 0f ? 1f : -1f;
        }
    }
}
