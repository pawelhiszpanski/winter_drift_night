using UnityEngine;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Lightweight procedural synthesizer producing a muffled cockpit BMW M5 V8 rumble
    /// plus snow-tire hiss & snowbank crunch — requires zero external audio files.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class ProceduralCarAudio : MonoBehaviour
    {
        public BmwSnowDriftController car;
        [Range(0f, 0.5f)]
        public float masterVolume = 0.17f;

        private AudioSource audioSource;
        private double phase1;
        private double phase2;
        private double subPhase;
        private uint rngState = 0x12345678u;
        private float lowPassEngine;
        private float lowPassSnow;
        private double sampleRate = 48000.0;

        // Snapshot shared cleanly from main thread to audio thread
        private volatile float snapRpm = 850f;
        private volatile float snapThrottle;
        private volatile float snapSnowSlip;
        private volatile float snapBankCrunch;

        private void Awake()
        {
            if (car == null) car = GetComponent<BmwSnowDriftController>();
            sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000.0;

            audioSource = GetComponent<AudioSource>();
            audioSource.playOnAwake = true;
            audioSource.loop = true;
            audioSource.spatialBlend = 0f; // Inside muffled cabin
            if (!audioSource.isPlaying)
                audioSource.Play();
        }

        private void Update()
        {
            if (car == null) return;
            snapRpm = car.CurrentRpm;
            snapThrottle = car.ThrottleInput;
            snapSnowSlip = car.RearSlipIntensity;
            snapBankCrunch = car.SnowbankImpactIntensity;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            double rpm = snapRpm;
            float throttle = snapThrottle;
            float slip = snapSnowSlip;
            float crunch = snapBankCrunch;
            float vol = masterVolume;

            // V8 firing frequency = (RPM / 60) * 4 cylinders per rev
            double baseFreq = (rpm / 60.0) * 2.0;
            double inc1 = baseFreq / sampleRate;
            double inc2 = (baseFreq * 2.005) / sampleRate;
            double incSub = (baseFreq * 0.5) / sampleRate;

            for (int i = 0; i < data.Length; i += channels)
            {
                phase1 += inc1;
                if (phase1 >= 1.0) phase1 -= 1.0;
                phase2 += inc2;
                if (phase2 >= 1.0) phase2 -= 1.0;
                subPhase += incSub;
                if (subPhase >= 1.0) subPhase -= 1.0;

                // Warm V8 cross-plane pulse + sub harmonic, muffled by BMW cabin insulation
                float s1 = Mathf.Sin((float)(phase1 * 6.2831853));
                float s2 = Mathf.Sin((float)(phase2 * 6.2831853));
                float saw = (float)(phase1 * 2.0 - 1.0);
                float sub = Mathf.Sin((float)(subPhase * 6.2831853));

                float rawEngine = (s1 * 0.48f + s2 * 0.32f + saw * (0.14f + throttle * 0.22f) + sub * 0.34f);
                rawEngine = (float)System.Math.Tanh(rawEngine * (1.2f + throttle * 1.1f));
                lowPassEngine += 0.085f * (rawEngine - lowPassEngine);

                // White noise filtered into snowy tire hiss & deep snowbank crunch
                rngState = rngState * 1664525u + 1013904223u;
                float white = ((rngState & 0xFFFF) / 32768f) - 1f;
                float cutoff = Mathf.Lerp(0.06f, 0.22f, crunch);
                lowPassSnow += cutoff * (white - lowPassSnow);
                float snowSample = lowPassSnow * (slip * 0.42f + crunch * 0.85f);

                float sample = (lowPassEngine * (0.55f + throttle * 0.45f) + snowSample) * vol;
                for (int c = 0; c < channels; c++)
                {
                    data[i + c] = sample;
                }
            }
        }
    }
}
