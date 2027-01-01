using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Feature #9: Physically simulated BMW M5 F10 brake-rotor thermal incandescence (glowing red-orange
    /// drilled discs visible through the spokes after heavy braking) + 4-wheel dynamic snow spray
    /// (front wheel turn/scrub spray + heavy fluffy snowbank powder plumes when digging into zaspy!).
    /// </summary>
    [DefaultExecutionOrder(106)]
    public sealed class BmwBrakeGlowAndSnowFX : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("Brake Rotor Thermal Simulation (-6°C ambient -> 780°C)")]
        public float ambientTempC = -6f;
        public float maxRotorTempC = 780f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [System.NonSerialized] private Material frontRotorMat;
        [System.NonSerialized] private Material rearRotorMat;
        [System.NonSerialized] private float frontRotorTempC = -6f;
        [System.NonSerialized] private float rearRotorTempC = -6f;

        [System.NonSerialized] private Texture2D fluffySnowCloudTex;
        [System.NonSerialized] private Material snowCloudMat;
        [System.NonSerialized] private ParticleSystem frontLeftSpray;
        [System.NonSerialized] private ParticleSystem frontRightSpray;
        [System.NonSerialized] private ParticleSystem leftBankPlume;
        [System.NonSerialized] private ParticleSystem rightBankPlume;
        [System.NonSerialized] private bool initialized;

        public float FrontRotorTempC => frontRotorTempC;
        public float RearRotorTempC => rearRotorTempC;

        private void Start()
        {
            InitializeBrakeAndSnowFx();
        }

        private void OnDestroy()
        {
            if (frontRotorMat != null) Destroy(frontRotorMat);
            if (rearRotorMat != null) Destroy(rearRotorMat);
            if (fluffySnowCloudTex != null) Destroy(fluffySnowCloudTex);
            if (snowCloudMat != null) Destroy(snowCloudMat);
        }

        public void InitializeBrakeAndSnowFx()
        {
            if (initialized && snowCloudMat != null) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            frontRotorTempC = ambientTempC;
            rearRotorTempC = ambientTempC;

            WireBrakeRotorMaterials();
            BuildFrontAndSnowbankParticles();
        }

        private void WireBrakeRotorMaterials()
        {
            var frontRenderers = new List<Renderer>(2);
            var rearRenderers = new List<Renderer>(2);

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (!n.Contains("rotor_")) continue;
                if (n.Contains("rotorlf") || n.Contains("rotorrf"))
                    frontRenderers.Add(r);
                else if (n.Contains("rotorlr") || n.Contains("rotorrr"))
                    rearRenderers.Add(r);
            }

            if (frontRenderers.Count > 0 && frontRenderers[0].sharedMaterial != null)
            {
                frontRotorMat = new Material(frontRenderers[0].sharedMaterial) { name = "BMW_FrontBrakeRotor_Thermal" };
                frontRotorMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                frontRotorMat.EnableKeyword("_EMISSION");
                frontRotorMat.SetColor(EmissionColorId, Color.black);
                for (int i = 0; i < frontRenderers.Count; i++)
                    frontRenderers[i].sharedMaterial = frontRotorMat;
            }

            if (rearRenderers.Count > 0 && rearRenderers[0].sharedMaterial != null)
            {
                rearRotorMat = new Material(rearRenderers[0].sharedMaterial) { name = "BMW_RearBrakeRotor_Thermal" };
                rearRotorMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                rearRotorMat.EnableKeyword("_EMISSION");
                rearRotorMat.SetColor(EmissionColorId, Color.black);
                for (int i = 0; i < rearRenderers.Count; i++)
                    rearRenderers[i].sharedMaterial = rearRotorMat;
            }
        }

        private void BuildFrontAndSnowbankParticles()
        {
            Transform old = transform.Find("BMW_4WheelSnowPlumes");
            if (old != null) Destroy(old.gameObject);

            Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (pShader == null) return;

            fluffySnowCloudTex = BuildWispySnowCloudTexture();
            snowCloudMat = new Material(pShader) { name = "BMW_SnowbankPowderCloud_Mat" };
            snowCloudMat.SetTexture("_BaseMap", fluffySnowCloudTex);
            snowCloudMat.SetColor("_BaseColor", new Color(0.92f, 0.96f, 1.0f, 1.0f));
            snowCloudMat.SetFloat("_Surface", 1f);
            snowCloudMat.SetFloat("_Blend", 0f);
            snowCloudMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            snowCloudMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            snowCloudMat.SetFloat("_ZWrite", 0f);
            snowCloudMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            snowCloudMat.SetOverrideTag("RenderType", "Transparent");
            snowCloudMat.renderQueue = (int)RenderQueue.Transparent - 6;

            var root = new GameObject("BMW_4WheelSnowPlumes");
            root.transform.SetParent(transform, false);

            // Compute wheel-well anchors from actual suspension mounts (fallback to authentic BMW M5 F10 wheelbase)
            Vector3 flPos = new Vector3(-0.82f, 0.24f,  1.38f);
            Vector3 frPos = new Vector3( 0.82f, 0.24f,  1.38f);
            Vector3 lMidPos = new Vector3(-0.92f, 0.34f, 0.10f);
            Vector3 rMidPos = new Vector3( 0.92f, 0.34f, 0.10f);

            if (car != null && car.wheels != null && car.wheels.Length >= 4)
            {
                if (car.wheels[0]?.suspensionMount != null)
                {
                    Vector3 p = transform.InverseTransformPoint(car.wheels[0].suspensionMount.position);
                    flPos = new Vector3(p.x, 0.22f, p.z - 0.24f);
                }
                if (car.wheels[1]?.suspensionMount != null)
                {
                    Vector3 p = transform.InverseTransformPoint(car.wheels[1].suspensionMount.position);
                    frPos = new Vector3(p.x, 0.22f, p.z - 0.24f);
                }
            }

            // 1. Subtle snowy mist roost kicked up behind front wheels during sharp steering / sliding
            frontLeftSpray = CreatePowderEmitter(root.transform, "FrontSnowSpray_L", flPos, new Vector3(-16f, 194f, 0f), 0.26f, 0.56f, 0.48f, 0.92f, 0.24f, 140);
            frontRightSpray = CreatePowderEmitter(root.transform, "FrontSnowSpray_R", frPos, new Vector3(-16f, 166f, 0f), 0.26f, 0.56f, 0.48f, 0.92f, 0.24f, 140);

            // 2. Lush, billowing winter powder plumes when plowing a side of the BMW into a roadside snowbank!
            leftBankPlume = CreatePowderEmitter(root.transform, "SnowbankPowderPlume_L", lMidPos, new Vector3(-34f, 220f, 0f), 0.52f, 1.15f, 0.72f, 1.45f, 0.34f, 220);
            rightBankPlume = CreatePowderEmitter(root.transform, "SnowbankPowderPlume_R", rMidPos, new Vector3(-34f, 140f, 0f), 0.52f, 1.15f, 0.72f, 1.45f, 0.34f, 220);
        }

        private ParticleSystem CreatePowderEmitter(
            Transform parent,
            string emitterName,
            Vector3 localPos,
            Vector3 localEuler,
            float sizeMin,
            float sizeMax,
            float lifeMin,
            float lifeMax,
            float baseAlpha,
            int maxParticles)
        {
            var go = new GameObject(emitterName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 5.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.84f, 0.90f, 0.98f, baseAlpha);
            main.gravityModifier = 0.24f;

            var em = ps.emission;
            em.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 26f;
            shape.radius = 0.14f;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.48f),
                new Keyframe(0.35f, 1.35f),
                new Keyframe(1f, 2.40f)));

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.90f, 0.95f, 1.0f), 0f), new GradientColorKey(new Color(0.68f, 0.78f, 0.92f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.82f, 0.16f), new GradientAlphaKey(0.35f, 0.62f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = grad;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.75f;
            noise.frequency = 0.55f;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = snowCloudMat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            return ps;
        }

        private void Update()
        {
            if (!initialized || snowCloudMat == null)
            {
                initialized = false;
                InitializeBrakeAndSnowFx();
            }
            if (car == null || car.wheels == null || car.wheels.Length < 4) return;

            float dt = Time.deltaTime;
            UpdateBrakeRotorThermalGlow(dt);
            UpdateFrontAndSnowbankPlumes();
        }

        private void UpdateBrakeRotorThermalGlow(float dt)
        {
            // Sum friction power (torque * angular speed) on front and rear axles separately!
            float frontPower = 0f;
            float rearPower = 0f;

            for (int i = 0; i < 4; i++)
            {
                var w = car.wheels[i];
                if (w == null) continue;
                float powerW = w.appliedBrakeTorqueNm * Mathf.Abs(w.angularVel);
                if (w.isFront) frontPower += powerW;
                else rearPower += powerW;
            }

            // Heat build-up calibrated so hard braking from 110+ km/h or consecutive trail-braking bends
            // brings the front BMW M5 compound discs to an unmistakable deep cherry-orange glow (~540-700°C)!
            float airflowCool = 0.055f + car.SpeedKmh * 0.0020f;
            frontRotorTempC = StepRotorTemperature(frontRotorTempC, frontPower * 0.00145f, airflowCool, dt);
            rearRotorTempC = StepRotorTemperature(rearRotorTempC, rearPower * 0.00130f, airflowCool * 0.92f, dt);

            ApplyRotorEmission(frontRotorMat, frontRotorTempC);
            ApplyRotorEmission(rearRotorMat, rearRotorTempC);
        }

        private float StepRotorTemperature(float tempC, float heatRate, float coolRate, float dt)
        {
            float deltaAmbient = Mathf.Max(0f, tempC - ambientTempC);
            float convective = deltaAmbient * coolRate;
            float radiative = Mathf.Pow(deltaAmbient / 750f, 3f) * 34f;
            return Mathf.Clamp(tempC + (heatRate - convective - radiative) * dt, ambientTempC, maxRotorTempC);
        }

        private static void ApplyRotorEmission(Material mat, float tempC)
        {
            if (mat == null) return;
            // Below 290°C: dark cool steel. 290°C -> 740°C: blackbody cherry red -> glowing orange-red!
            float glowT = Mathf.InverseLerp(290f, 740f, tempC);
            if (glowT <= 0.002f)
            {
                mat.SetColor(EmissionColorId, Color.black);
                return;
            }

            float e = glowT * glowT;
            Color incandescence = Color.Lerp(
                new Color(1.05f, 0.06f, 0.008f, 1f),
                new Color(3.60f, 0.72f, 0.06f, 1f),
                glowT) * (0.20f + 0.80f * e);
            mat.SetColor(EmissionColorId, incandescence);
        }

        private void UpdateFrontAndSnowbankPlumes()
        {
            float speedKmh = car.SpeedKmh;
            float speedNorm = Mathf.Clamp01(speedKmh / 95f);

            var fl = car.wheels[0];
            var fr = car.wheels[1];
            var rl = car.wheels[2];
            var rr = car.wheels[3];

            // Front wheel snowy spray when scrubbing / turning / drifting fast through snow
            float flSlip = (fl != null && fl.isGrounded && speedKmh > 12f)
                ? Mathf.Clamp01(Mathf.InverseLerp(6f, 30f, Mathf.Abs(fl.slipAngleRad) * Mathf.Rad2Deg) + fl.snowbankDepth * 0.9f)
                : 0f;
            float frSlip = (fr != null && fr.isGrounded && speedKmh > 12f)
                ? Mathf.Clamp01(Mathf.InverseLerp(6f, 30f, Mathf.Abs(fr.slipAngleRad) * Mathf.Rad2Deg) + fr.snowbankDepth * 0.9f)
                : 0f;

            SetEmitter(frontLeftSpray, flSlip > 0.06f ? Mathf.Lerp(8f, 44f, flSlip * speedNorm) : 0f, Mathf.Lerp(1.6f, 5.2f, speedNorm));
            SetEmitter(frontRightSpray, frSlip > 0.06f ? Mathf.Lerp(8f, 44f, frSlip * speedNorm) : 0f, Mathf.Lerp(1.6f, 5.2f, speedNorm));

            // Lush billowing snowbank powder clouds whenever left or right wheels plow into a roadside snowbank!
            float leftBank = Mathf.Max(fl != null && fl.isGrounded ? fl.snowbankDepth : 0f, rl != null && rl.isGrounded ? rl.snowbankDepth : 0f);
            float rightBank = Mathf.Max(fr != null && fr.isGrounded ? fr.snowbankDepth : 0f, rr != null && rr.isGrounded ? rr.snowbankDepth : 0f);

            float moveFactor = Mathf.Clamp01((speedKmh - 8f) / 48f);
            float lPlume = leftBank > 0.06f ? Mathf.Clamp01(leftBank * 1.15f) * moveFactor : 0f;
            float rPlume = rightBank > 0.06f ? Mathf.Clamp01(rightBank * 1.15f) * moveFactor : 0f;

            SetEmitter(leftBankPlume, lPlume > 0.04f ? Mathf.Lerp(14f, 68f, lPlume) : 0f, Mathf.Lerp(2.4f, 7.6f, speedNorm));
            SetEmitter(rightBankPlume, rPlume > 0.04f ? Mathf.Lerp(14f, 68f, rPlume) : 0f, Mathf.Lerp(2.4f, 7.6f, speedNorm));
        }

        private static void SetEmitter(ParticleSystem ps, float rate, float speed)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
            if (rate > 0.5f)
            {
                var main = ps.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.65f, speed * 1.25f);
            }
        }

        private static Texture2D BuildWispySnowCloudTexture()
        {
            const int S = 64;
            var pixels = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float r2 = nx * nx + ny * ny;
                    // Multi-lobe soft cloud puff (never looks like a hard sharp dot!)
                    float n = Mathf.PerlinNoise(nx * 2.4f + 5.1f, ny * 2.4f + 8.3f);
                    float radial = Mathf.Clamp01(Mathf.Exp(-r2 * 2.65f) - Mathf.Exp(-2.65f));
                    float softAlpha = Mathf.Clamp01(radial * (0.68f + 0.45f * n));
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(softAlpha * 255f), 0, 255);
                    pixels[y * S + x] = new Color32(255, 255, 255, ab);
                }
            }
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "BMW_WispySnowCloud",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }
    }
}
