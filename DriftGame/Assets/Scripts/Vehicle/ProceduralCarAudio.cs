using System;
using UnityEngine;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Realistic procedural 8-cylinder cross-plane BMW M5 F10 (S63 4.4L Twin-Turbo V8) audio engine
    /// plus speed-gated snow tire carve & snowbank plow acoustics — zero external audio clips required.
    ///
    /// Acoustic architecture:
    /// - True 720-degree 4-stroke cycle simulating all 8 cylinders on the authentic BMW cross-plane V8
    ///   firing order (1-5-4-8-6-3-7-2), split into Left Bank (180-270-180-90 deg uneven pulse -> iconic
    ///   deep V8 lope/burble!) and Right Bank (180-90-180-270 deg) with stereo exhaust separation,
    /// - Band-limited dual-morph combustion pressure wavetables (warm idle rumble -> aggressive load bark,
    ///   zero harsh aliased sawtooth buzz),
    /// - Short dual-pipe waveguide resonators + 3-stage Biquad EQ (chest-thumping V8 bass body,
    ///   throaty BMW midrange snarl, dynamic cabin/exterior low-pass opening with throttle load),
    /// - Subtle S63 twin-turbo boost spool, lift-off exhaust burbles/pops, M-DCT upshift brap, and
    ///   cylinder-cut rev limiter bounce,
    /// - Velocity-gated snow tire roost & snowbank crunch (100% silent when stopped in snow!).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class ProceduralCarAudio : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public BmwCockpitController cockpit;

        [Range(0f, 1.0f)]
        public float engineVolume = 0.42f;
        [Range(0f, 1.0f)]
        public float snowVolume = 0.28f;

        private const int TableSize = 1024;
        private const int TableMask = TableSize - 1;
        private const int DelayBufferSize = 256;
        private const int DelayMask = DelayBufferSize - 1;

        // BMW S63 Cross-Plane V8 firing angles around the 720-degree (0..1) 4-stroke cycle:
        // Left bank (cyls 1,4,3,2): 0, 180, 450, 630 deg -> uneven 180-270-180-90 deg cross-plane pulse!
        private static readonly float[] BankLPhases = { 0.000f, 0.250f, 0.625f, 0.875f };
        // Right bank (cyls 5,8,6,7): 90, 270, 360, 540 deg -> offset uneven cross-plane pulse!
        private static readonly float[] BankRPhases = { 0.125f, 0.375f, 0.500f, 0.750f };
        // Slight per-cylinder pressure & exhaust runner variance gives living organic V8 character
        private static readonly float[] BankLGains = { 1.04f, 0.94f, 1.06f, 0.96f };
        private static readonly float[] BankRGains = { 0.97f, 1.05f, 0.93f, 1.05f };

        private AudioSource audioSource;
        private double sampleRate = 48000.0;

        // Precomputed band-limited combustion wavetables (zero DC offset, zero aliasing buzz)
        private float[] pulseSmoothTable;
        private float[] pulseBiteTable;

        // Dual exhaust pipe waveguide delay lines
        private float[] delayL;
        private float[] delayR;
        private int delayWriteIdx;

        // Synth state (audio thread only)
        private double crankCyclePhase; // 0..1 = 720 deg (2 crank revs)
        private double turboWhinePhase;
        private uint rngState = 0x5A17C391u;
        private float smoothRpm = 850f;
        private float smoothThrottle;
        private float smoothLoad;
        private float turboBoost;
        private float prevThrottleAudio;
        private float burbleTimer;
        private float burbleEnv;
        private double burbleFreqPhase;
        private float shiftBrapEnv;
        private bool prevShiftCut;
        private int lastRevCutBucket = -1;
        private float revCutMask = 1f;

        // Biquad filter states (L/R stereo)
        private BiquadState bodyEqL, bodyEqR;     // Deep V8 chest bass (~95 Hz)
        private BiquadState barkEqL, barkEqR;     // Throaty BMW V8 midrange (~280-460 Hz)
        private BiquadState cabinLpL, cabinLpR;   // Warm cabin / exterior low-pass
        private float dcPrevInL, dcPrevOutL, dcPrevInR, dcPrevOutR;

        // Snow tire, snowbank & combustion gas turbulence filter states
        private float turbLp;
        private float snowLp1, snowLp2, snowHpPrevIn, snowHpPrevOut;
        private float crunchLp, crunchHpPrevIn, crunchHpPrevOut;
        private float turboLp, turboHpPrevIn, turboHpPrevOut;

        // Cached biquad coefficients (updated every 64 audio samples for negligible CPU cost)
        private BiquadCoeffs bodyCoeffs;
        private BiquadCoeffs barkCoeffs;
        private BiquadCoeffs cabinLpCoeffs;
        private int coeffUpdateCounter;

        // Thread-safe snapshot written on main thread, read on audio thread
        private volatile float snapRpm = 850f;
        private volatile float snapThrottle;
        private volatile float snapSpeedKmh;
        private volatile float snapTireSlip;
        private volatile float snapWheelSpin;
        private volatile float snapBankDepth;
        private volatile int snapRevLimiter;
        private volatile int snapShiftCut;
        private volatile int snapExteriorCam;
        private volatile int snapIsDrifting;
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
            sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000.0;

            BuildCombustionWavetables();
            delayL = new float[DelayBufferSize];
            delayR = new float[DelayBufferSize];
            UpdateFilterCoefficients(850f, 0f, false);
            snapInitialized = 1;

            audioSource = GetComponent<AudioSource>();
            audioSource.playOnAwake = true;
            audioSource.loop = true;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 1f;
            if (!audioSource.isPlaying)
                audioSource.Play();
        }

        private void BuildCombustionWavetables()
        {
            pulseSmoothTable = new float[TableSize];
            pulseBiteTable = new float[TableSize];

            // Build physically modeled exhaust valve blowdown pressure pulses:
            // Smooth rapid exhaust-valve opening -> rounded combustion peak -> exponential blowdown + rarefaction trough.
            float sumSmooth = 0f;
            float sumBite = 0f;

            for (int i = 0; i < TableSize; i++)
            {
                float u = i / (float)TableSize; // 0..1 over full 720-degree cylinder cycle

                // Smooth idle/cruise pulse (rich warm bass, soft upper harmonics)
                float sPos = EvaluateCombustionPulse(u, attackWidth: 0.036f, decayRate: 13.5f, dipCenter: 0.24f, dipAmp: 0.26f);
                // Loaded aggressive M5 V8 bark pulse (faster valve snap + punchy harmonic content, still band-limited!)
                float bPos = EvaluateCombustionPulse(u, attackWidth: 0.020f, decayRate: 19.5f, dipCenter: 0.17f, dipAmp: 0.34f);

                pulseSmoothTable[i] = sPos;
                pulseBiteTable[i] = bPos;
                sumSmooth += sPos;
                sumBite += bPos;
            }

            // Remove DC offset strictly so summing 8 cylinders never biases the speaker cone
            float meanSmooth = sumSmooth / TableSize;
            float meanBite = sumBite / TableSize;
            float peakSmooth = 0.001f;
            float peakBite = 0.001f;

            for (int i = 0; i < TableSize; i++)
            {
                pulseSmoothTable[i] -= meanSmooth;
                pulseBiteTable[i] -= meanBite;
                peakSmooth = Mathf.Max(peakSmooth, Mathf.Abs(pulseSmoothTable[i]));
                peakBite = Mathf.Max(peakBite, Mathf.Abs(pulseBiteTable[i]));
            }

            // Normalize both tables to crisp unity peak
            for (int i = 0; i < TableSize; i++)
            {
                pulseSmoothTable[i] /= peakSmooth;
                pulseBiteTable[i] /= peakBite;
            }
        }

        private static float EvaluateCombustionPulse(float u, float attackWidth, float decayRate, float dipCenter, float dipAmp)
        {
            // Asymmetric smooth combustion pressure wave:
            // Raised-cosine ramp up during valve opening, exponential decay during blowdown, slight suction dip behind pulse.
            float rise = u < attackWidth
                ? 0.5f - 0.5f * Mathf.Cos(Mathf.PI * (u / attackWidth))
                : 1f;
            float decay = u < attackWidth
                ? 1f
                : Mathf.Exp(-(u - attackWidth) * decayRate);
            float mainLobe = rise * decay;

            // Acoustic rarefaction wave following the exhaust slug out of the port
            float d = (u - dipCenter) / 0.11f;
            float rarefaction = -dipAmp * Mathf.Exp(-d * d);

            // Subtle secondary exhaust port reflection
            float d2 = (u - (dipCenter + 0.18f)) / 0.13f;
            float echo = (dipAmp * 0.28f) * Mathf.Exp(-d2 * d2);

            return mainLobe + rarefaction + echo;
        }

        private void Update()
        {
            if (car == null) return;
            snapRpm = car.CurrentRpm;
            snapThrottle = car.ThrottleInput;
            snapSpeedKmh = car.SpeedKmh;
            snapTireSlip = car.RearSlipIntensity;
            snapWheelSpin = car.RearWheelSpinRatio;
            snapBankDepth = car.SnowbankImpactIntensity;
            snapRevLimiter = car.IsHittingRevLimiter ? 1 : 0;
            snapShiftCut = car.IsShiftCutting ? 1 : 0;
            snapIsDrifting = car.IsDrifting ? 1 : 0;
            snapExteriorCam = (cockpit != null && cockpit.IsExteriorCamera) ? 1 : 0;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (snapInitialized == 0 || pulseSmoothTable == null || delayL == null)
                return;

            float targetRpm = Mathf.Clamp(snapRpm, 650f, 7600f);
            float targetThrottle = Mathf.Clamp01(snapThrottle);
            float speedKmh = Mathf.Max(0f, snapSpeedKmh);
            float tireSlip = Mathf.Clamp01(snapTireSlip);
            float wheelSpin = Mathf.Max(0f, snapWheelSpin);
            float bankDepth = Mathf.Clamp01(snapBankDepth);
            bool revLimiter = snapRevLimiter != 0;
            bool shiftCut = snapShiftCut != 0;
            bool exterior = snapExteriorCam != 0;
            bool isDrifting = snapIsDrifting != 0;
            float engVol = engineVolume;
            float snwVol = snowVolume;

            // Detect M-DCT upshift ignition-cut "brap!"
            if (shiftCut && !prevShiftCut && smoothRpm > 3800f)
            {
                shiftBrapEnv = 1.0f;
            }
            prevShiftCut = shiftCut;

            // Strictly velocity-gated snowbank plow & tire snow hiss (100% SILENT when stopped!)
            float bankMoveGate = Mathf.Clamp01((speedKmh - 2.5f) / 30f);
            float bankCrunchGain = bankDepth * bankMoveGate * 0.48f * snwVol;

            float driftRoost = isDrifting ? tireSlip * Mathf.Clamp01((speedKmh - 6f) / 40f) : 0f;
            float spinRoost = wheelSpin > 0.24f ? Mathf.Clamp01((wheelSpin - 0.24f) / 1.4f) * Mathf.Clamp01(speedKmh / 18f + 0.15f) : 0f;
            float tireSnowGain = Mathf.Clamp01(Mathf.Max(driftRoost, spinRoost * 0.65f)) * (exterior ? 0.46f : 0.30f) * snwVol;

            // Delay tap offsets for dual V8 exhaust banks (~2.75ms L and ~3.10ms R -> warm natural dual-pipe timbre!)
            int tapL = Mathf.Clamp((int)(sampleRate * 0.00275), 16, DelayBufferSize - 2);
            int tapR = Mathf.Clamp((int)(sampleRate * 0.00310), 16, DelayBufferSize - 2);

            double invSr = 1.0 / sampleRate;

            for (int i = 0; i < data.Length; i += channels)
            {
                // Smooth control signals per sample (prevents zipper clicks during rapid RPM/throttle jumps)
                smoothRpm += (targetRpm - smoothRpm) * 0.0025f;
                smoothThrottle += (targetThrottle - smoothThrottle) * 0.0035f;

                float rpmNorm = Mathf.Clamp01((smoothRpm - 800f) / 6400f);
                float targetLoad = Mathf.Clamp01(smoothThrottle * 0.85f + rpmNorm * 0.25f);
                smoothLoad += (targetLoad - smoothLoad) * 0.0020f;

                // Simulate S63 Twin-Turbo boost spool & off-throttle overrun burble trigger
                float targetBoost = (smoothThrottle > 0.30f && smoothRpm > 2000f)
                    ? Mathf.Clamp01((smoothThrottle - 0.25f) * 1.35f * Mathf.Clamp01((smoothRpm - 1800f) / 2800f))
                    : 0f;
                float boostRate = targetBoost > turboBoost ? 0.00018f : 0.00045f;
                turboBoost += (targetBoost - turboBoost) * boostRate;

                // Detect throttle lift-off at > 2900 RPM -> trigger brief muffled BMW M5 exhaust burbles!
                if (prevThrottleAudio > 0.32f && smoothThrottle < 0.12f && smoothRpm > 2900f)
                {
                    burbleTimer = 0.65f + (NextWhiteNoise() * 0.20f);
                }
                prevThrottleAudio = smoothThrottle;

                // Update 3-stage Biquad filter coefficients every 64 samples (~750 Hz update rate)
                if ((coeffUpdateCounter++ & 63) == 0)
                {
                    UpdateFilterCoefficients(smoothRpm, smoothLoad, exterior);
                }

                // Subtle natural idle lope (~2.5% crankshaft speed micro-fluctuation at idle)
                float idleLope = (1f - rpmNorm) * (1f - smoothThrottle) * 0.022f;
                float lopeMod = 1f + idleLope * Mathf.Sin((float)(crankCyclePhase * 6.2831853));

                // 4-stroke 720-degree cycle frequency: RPM / 120 Hz
                double cycleInc = (smoothRpm * lopeMod / 120.0) * invSr;
                crankCyclePhase += cycleInc;
                if (crankCyclePhase >= 1.0) crankCyclePhase -= 1.0;

                // Rev-limiter random cylinder ignition cut (sputtering V8 limiter bounce at 7200 RPM!)
                if (revLimiter)
                {
                    int cutBucket = (int)(crankCyclePhase * 8.0);
                    if (cutBucket != lastRevCutBucket)
                    {
                        lastRevCutBucket = cutBucket;
                        revCutMask = (NextWhiteNoise() > -0.15f) ? 0.15f : 1.0f;
                    }
                }
                else
                {
                    revCutMask = 1.0f;
                }

                // Blend smooth rumble wavetable -> aggressive throttle bark wavetable
                float biteMix = Mathf.Clamp01(smoothThrottle * 0.78f + rpmNorm * 0.35f);

                // Synthesize all 8 cylinders across Left & Right cross-plane V8 banks!
                float bankL = 0f;
                float bankR = 0f;
                for (int c = 0; c < 4; c++)
                {
                    bankL += SampleCylinderPulse(crankCyclePhase - BankLPhases[c] + 1.0, biteMix) * BankLGains[c];
                    bankR += SampleCylinderPulse(crankCyclePhase - BankRPhases[c] + 1.0, biteMix) * BankRGains[c];
                }

                bankL *= 0.34f * revCutMask;
                bankR *= 0.34f * revCutMask;

                // Warm low-end cross-plane sub-rumble (2nd & 4th crank order reinforcement for real chest-feel V8 weight)
                float crankRad = (float)(crankCyclePhase * 6.2831853);
                float subCrossPlane =
                    Mathf.Sin(crankRad * 2f) * (0.14f + 0.10f * (1f - rpmNorm))  // 1x crank (deep V8 throbbing lope!)
                    + Mathf.Sin(crankRad * 3f) * (0.11f * (0.5f + smoothLoad))   // 1.5x crank (iconic cross-plane growl!)
                    + Mathf.Sin(crankRad * 4f) * (0.18f + 0.16f * smoothLoad);   // 2x crank (warm low-end foundation)

                bankL += subCrossPlane * 0.42f;
                bankR += subCrossPlane * 0.38f;

                // Combustion-modulated exhaust gas turbulence (eliminates synthetic "organ" smoothness -> raw breathing V8 roar!)
                float white = NextWhiteNoise();
                turbLp += (0.06f + smoothLoad * 0.08f) * (white - turbLp);
                float pulseEnvelope = 0.25f + 0.75f * Mathf.Clamp01(Mathf.Abs(bankL) + Mathf.Abs(bankR));
                float gasRoar = turbLp * pulseEnvelope * (0.22f + smoothLoad * 0.42f);

                // Dual exhaust waveguide resonator (subtle acoustic pipe resonance + H-pipe cross-bleed)
                float pipeL = delayL[(delayWriteIdx - tapL) & DelayMask];
                float pipeR = delayR[(delayWriteIdx - tapR) & DelayMask];

                float exL = bankL + gasRoar + pipeL * 0.28f + pipeR * 0.10f;
                float exR = bankR + gasRoar * 0.92f + pipeR * 0.28f + pipeL * 0.10f;

                delayL[delayWriteIdx] = SoftClip(exL * 0.72f);
                delayR[delayWriteIdx] = SoftClip(exR * 0.72f);
                delayWriteIdx = (delayWriteIdx + 1) & DelayMask;

                // Off-throttle BMW M5 overrun exhaust burbles/pops (deep muffled pops when lifting off gas!)
                float burbleSample = 0f;
                if (burbleTimer > 0f)
                {
                    burbleTimer -= (float)invSr;
                    if (burbleEnv < 0.02f && NextWhiteNoise() > 0.9968f)
                    {
                        burbleEnv = 0.45f + Mathf.Abs(NextWhiteNoise()) * 0.55f;
                    }
                }
                if (burbleEnv > 0.001f)
                {
                    burbleFreqPhase += 135.0 * invSr;
                    if (burbleFreqPhase >= 1.0) burbleFreqPhase -= 1.0;
                    float popWave = Mathf.Sin((float)(burbleFreqPhase * 6.2831853)) * 0.65f + NextWhiteNoise() * 0.35f;
                    burbleSample = popWave * burbleEnv * (exterior ? 0.42f : 0.24f);
                    burbleEnv *= 0.9972f;
                }

                // M-DCT upshift ignition-cut "brap" thump
                float brapSample = 0f;
                if (shiftBrapEnv > 0.002f)
                {
                    brapSample = Mathf.Sin(crankRad * 4f) * shiftBrapEnv * 0.38f;
                    shiftBrapEnv *= 0.9985f;
                }

                // Combine banks with tasteful stereo width + gentle exhaust tube saturation
                float driveGain = 1.05f + smoothLoad * 1.15f;
                float rawL = SoftClip((exL * 0.74f + exR * 0.26f + burbleSample + brapSample) * driveGain);
                float rawR = SoftClip((exR * 0.74f + exL * 0.26f + burbleSample + brapSample) * driveGain);

                // 3-Stage Acoustic EQ: Deep V8 Body -> Throaty BMW Mid-Bark -> Warm Cabin/Exterior Low-Pass
                float eqL = cabinLpL.Process(barkEqL.Process(bodyEqL.Process(rawL, bodyCoeffs), barkCoeffs), cabinLpCoeffs);
                float eqR = cabinLpR.Process(barkEqR.Process(bodyEqR.Process(rawR, bodyCoeffs), barkCoeffs), cabinLpCoeffs);

                // Subtle 20 Hz DC blocker
                float cleanL = eqL - dcPrevInL + 0.997f * dcPrevOutL;
                dcPrevInL = eqL; dcPrevOutL = cleanL;
                float cleanR = eqR - dcPrevInR + 0.997f * dcPrevOutR;
                dcPrevInR = eqR; dcPrevOutR = cleanR;

                // Subtle S63 twin-turbo intake whoosh & faint turbine spool under heavy boost
                float turboSample = 0f;
                if (turboBoost > 0.05f)
                {
                    float turboFreq = 2100f + turboBoost * 2400f + rpmNorm * 900f;
                    turboWhinePhase += turboFreq * invSr;
                    if (turboWhinePhase >= 1.0) turboWhinePhase -= 1.0;

                    // Band-pass filtered intake rush
                    turboLp += 0.22f * (white - turboLp);
                    float turboBp = turboLp - turboHpPrevIn + 0.88f * turboHpPrevOut;
                    turboHpPrevIn = turboLp; turboHpPrevOut = turboBp;

                    float whistle = Mathf.Sin((float)(turboWhinePhase * 6.2831853)) * 0.025f;
                    turboSample = (turboBp * 0.06f + whistle) * turboBoost * (exterior ? 0.85f : 0.45f);
                }

                // Speed-gated snow tire roost & snowbank crunch (guaranteed ZERO noise when stopped!)
                float envNoiseSample = 0f;
                if (tireSnowGain > 0.001f || bankCrunchGain > 0.001f)
                {
                    // Soft band-pass snow tire hiss (~450-1300 Hz — sounds like snow roost, NOT harsh white static!)
                    snowLp1 += 0.14f * (white - snowLp1);
                    snowLp2 += 0.14f * (snowLp1 - snowLp2);
                    float snowBp = snowLp2 - snowHpPrevIn + 0.92f * snowHpPrevOut;
                    snowHpPrevIn = snowLp2; snowHpPrevOut = snowBp;

                    // Deeper muffled snowbank plow crunch (~220-750 Hz)
                    crunchLp += 0.085f * (white - crunchLp);
                    float crunchBp = crunchLp - crunchHpPrevIn + 0.95f * crunchHpPrevOut;
                    crunchHpPrevIn = crunchLp; crunchHpPrevOut = crunchBp;

                    envNoiseSample = snowBp * tireSnowGain + crunchBp * bankCrunchGain;
                }

                // Dynamic volume contour: warm subdued idle, powerful deep roar on throttle & high RPM!
                float engineGain = (0.46f + smoothThrottle * 0.44f + rpmNorm * 0.24f) * (exterior ? 1.08f : 0.92f) * engVol;
                float outL = SoftClip((cleanL + turboSample) * engineGain + envNoiseSample);
                float outR = SoftClip((cleanR + turboSample) * engineGain + envNoiseSample);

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

        private float SampleCylinderPulse(double phase, float biteMix)
        {
            double wrapped = phase - Math.Floor(phase);
            double idxF = wrapped * TableSize;
            int idx0 = ((int)idxF) & TableMask;
            int idx1 = (idx0 + 1) & TableMask;
            float frac = (float)(idxF - (int)idxF);

            float smoothVal = pulseSmoothTable[idx0] + (pulseSmoothTable[idx1] - pulseSmoothTable[idx0]) * frac;
            float biteVal = pulseBiteTable[idx0] + (pulseBiteTable[idx1] - pulseBiteTable[idx0]) * frac;
            return smoothVal + (biteVal - smoothVal) * biteMix;
        }

        private void UpdateFilterCoefficients(float rpm, float load, bool exterior)
        {
            float rpmNorm = Mathf.Clamp01((rpm - 800f) / 6400f);

            // 1) Deep V8 exhaust chest bass (~82-125 Hz)
            float bodyFreq = Mathf.Lerp(82f, 128f, rpmNorm);
            bodyCoeffs = MakePeakingBiquad(bodyFreq, q: 1.05f, gainDb: 5.5f + load * 2.0f, (float)sampleRate);

            // 2) Iconic BMW V8 throaty midrange snarl (~230-460 Hz)
            float barkFreq = Mathf.Lerp(235f, 470f, rpmNorm * 0.7f + load * 0.3f);
            barkCoeffs = MakePeakingBiquad(barkFreq, q: 1.35f, gainDb: 2.5f + load * 5.2f, (float)sampleRate);

            // 3) Warm cabin insulation / exterior exhaust low-pass (opens cleanly under throttle & high RPM!)
            float minCut = exterior ? 560f : 380f;
            float maxCut = exterior ? 2650f : 1680f;
            float lpCut = Mathf.Lerp(minCut, maxCut, Mathf.Clamp01(load * 0.65f + rpmNorm * 0.45f));
            cabinLpCoeffs = MakeLowPassBiquad(lpCut, q: 0.76f, (float)sampleRate);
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

        private static BiquadCoeffs MakePeakingBiquad(float freq, float q, float gainDb, float sr)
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

        private float NextWhiteNoise()
        {
            rngState = rngState * 1664525u + 1013904223u;
            return ((rngState & 0xFFFF) / 32768f) - 1f;
        }

        private static float SoftClip(float x)
        {
            // Fast smooth analog-style saturation (eliminates harsh digital clipping)
            float ax = x < 0f ? -x : x;
            if (ax < 3f)
                return x * (27f + x * x) / (27f + 9f * x * x);
            return x > 0f ? 1f : -1f;
        }
    }
}
