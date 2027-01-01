using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Realistic cold-weather (-6°C) quad exhaust condensation steam plumes and subtle Akrapovic
    /// high-RPM lift-off / M-DCT shift-cut exhaust flame flashes mounted cleanly at all 4 BMW M5 F10 tailpipes!
    /// </summary>
    [DefaultExecutionOrder(103)]
    public sealed class BmwExhaustEffects : MonoBehaviour
    {
        public BmwSnowDriftController car;

        private readonly List<ParticleSystem> steamSystems = new List<ParticleSystem>(4);
        private readonly List<Transform> flameCones = new List<Transform>(4);
        private readonly List<Renderer> flameRenderers = new List<Renderer>(4);

        private Texture2D softSteamTex;
        private Material steamMat;
        private Material flameMat;
        private Light backfireFlashLight;

        private float prevThrottle;
        private bool prevShiftCut;
        private float popWindowTimer;
        private float popCooldown;
        private float flameTimer;
        private float flameDuration;
        private int activeFlameMask;
        private bool initialized;

        private void Start()
        {
            InitializeExhaustEffects();
        }

        private void OnDestroy()
        {
            if (softSteamTex != null) Destroy(softSteamTex);
            if (steamMat != null) Destroy(steamMat);
            if (flameMat != null) Destroy(flameMat);
        }

        public void InitializeExhaustEffects()
        {
            if (initialized) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Vector3[] tipPositions = FindFourExhaustTipsLocal();

            softSteamTex = BuildSoftSteamPuffTexture();
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) return;

            steamMat = new Material(particleShader) { name = "BMW_ColdExhaustSteam_Mat" };
            steamMat.SetTexture("_BaseMap", softSteamTex);
            steamMat.SetColor("_BaseColor", new Color(0.86f, 0.90f, 0.96f, 0.24f));
            steamMat.SetFloat("_Surface", 1f);
            steamMat.SetFloat("_Blend", 0f);
            steamMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            steamMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            steamMat.SetFloat("_ZWrite", 0f);
            steamMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            steamMat.SetOverrideTag("RenderType", "Transparent");
            steamMat.renderQueue = (int)RenderQueue.Transparent - 5;

            flameMat = new Material(particleShader) { name = "BMW_ExhaustFlameFlash_Mat" };
            flameMat.SetColor("_BaseColor", new Color(2.4f, 0.88f, 0.18f, 0.90f));
            flameMat.SetFloat("_Surface", 1f);
            flameMat.SetFloat("_Blend", 2f); // Additive
            flameMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            flameMat.SetFloat("_DstBlend", (float)BlendMode.One);
            flameMat.SetFloat("_ZWrite", 0f);
            flameMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            flameMat.SetOverrideTag("RenderType", "Transparent");
            flameMat.renderQueue = (int)RenderQueue.Transparent + 5;

            var root = new GameObject("BMW_QuadExhaustFX");
            root.transform.SetParent(transform, false);

            for (int i = 0; i < tipPositions.Length; i++)
            {
                Vector3 tipPos = tipPositions[i];

                // 1. Cold -6°C condensation vapor plume emitter
                var psGo = new GameObject($"ExhaustSteam_{i}");
                psGo.transform.SetParent(root.transform, false);
                psGo.transform.localPosition = tipPos;
                psGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // Emit rearward (-Z)

                var ps = psGo.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 60;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.35f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
                main.startColor = new Color(0.88f, 0.92f, 0.98f, 0.22f);
                main.gravityModifier = -0.16f; // Warm exhaust vapor gently rises in freezing -6°C air!

                var em = ps.emission;
                em.rateOverTime = 14f;

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 11f;
                shape.radius = 0.025f;

                var sizeOverLife = ps.sizeOverLifetime;
                sizeOverLife.enabled = true;
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.55f),
                    new Keyframe(0.45f, 1.75f),
                    new Keyframe(1f, 3.10f)));

                var colOverLife = ps.colorOverLifetime;
                colOverLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.82f, 0.88f, 0.96f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.14f), new GradientAlphaKey(0.32f, 0.58f), new GradientAlphaKey(0f, 1f) });
                colOverLife.color = grad;

                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.35f;
                noise.frequency = 0.85f;

                var psr = psGo.GetComponent<ParticleSystemRenderer>();
                psr.sharedMaterial = steamMat;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;
                steamSystems.Add(ps);

                // 2. Brief Akrapovic overrun flame flash cone (hidden except during 50-85ms backfire pops!)
                var flameGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                flameGo.name = $"ExhaustFlame_{i}";
                Destroy(flameGo.GetComponent<Collider>());
                flameGo.transform.SetParent(root.transform, false);
                flameGo.transform.localPosition = tipPos + new Vector3(0f, 0f, -0.09f);
                flameGo.transform.localScale = new Vector3(0.055f, 0.055f, 0.24f);
                var fmr = flameGo.GetComponent<MeshRenderer>();
                fmr.sharedMaterial = flameMat;
                fmr.shadowCastingMode = ShadowCastingMode.Off;
                fmr.receiveShadows = false;
                fmr.enabled = false;
                flameCones.Add(flameGo.transform);
                flameRenderers.Add(fmr);
            }

            // Localized rear warm orange glow bounce when an exhaust pop flashes!
            var flGo = new GameObject("ExhaustBackfireFlashLight");
            flGo.transform.SetParent(root.transform, false);
            flGo.transform.localPosition = new Vector3(0f, tipPositions[0].y + 0.05f, tipPositions[0].z - 0.18f);
            backfireFlashLight = flGo.AddComponent<Light>();
            backfireFlashLight.type = LightType.Point;
            backfireFlashLight.color = new Color(1.0f, 0.48f, 0.10f);
            backfireFlashLight.intensity = 0f;
            backfireFlashLight.range = 3.6f;
            backfireFlashLight.shadows = LightShadows.None;
            backfireFlashLight.enabled = false;
            flGo.AddComponent<UniversalAdditionalLightData>();
        }

        private Vector3[] FindFourExhaustTipsLocal()
        {
            Renderer leftChrome = null, rightChrome = null;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("exhaustla_chrome")) leftChrome = r;
                else if (n.Contains("exhaustra_chrome")) rightChrome = r;
            }

            Vector3[] tips = new Vector3[4];
            if (leftChrome != null)
            {
                Bounds b = leftChrome.bounds;
                Vector3 minL = transform.InverseTransformPoint(b.min);
                Vector3 maxL = transform.InverseTransformPoint(b.max);
                float x0 = Mathf.Min(minL.x, maxL.x);
                float x1 = Mathf.Max(minL.x, maxL.x);
                float yC = (minL.y + maxL.y) * 0.5f;
                float zBack = Mathf.Min(minL.z, maxL.z) - 0.01f;
                tips[0] = new Vector3(Mathf.Lerp(x0, x1, 0.24f), yC, zBack);
                tips[1] = new Vector3(Mathf.Lerp(x0, x1, 0.76f), yC, zBack);
            }
            else
            {
                tips[0] = new Vector3(-0.555f, 0.33f, -2.49f);
                tips[1] = new Vector3(-0.465f, 0.33f, -2.49f);
            }

            if (rightChrome != null)
            {
                Bounds b = rightChrome.bounds;
                Vector3 minL = transform.InverseTransformPoint(b.min);
                Vector3 maxL = transform.InverseTransformPoint(b.max);
                float x0 = Mathf.Min(minL.x, maxL.x);
                float x1 = Mathf.Max(minL.x, maxL.x);
                float yC = (minL.y + maxL.y) * 0.5f;
                float zBack = Mathf.Min(minL.z, maxL.z) - 0.01f;
                tips[2] = new Vector3(Mathf.Lerp(x0, x1, 0.24f), yC, zBack);
                tips[3] = new Vector3(Mathf.Lerp(x0, x1, 0.76f), yC, zBack);
            }
            else
            {
                tips[2] = new Vector3(0.465f, 0.33f, -2.49f);
                tips[3] = new Vector3(0.555f, 0.33f, -2.49f);
            }
            return tips;
        }

        private void Update()
        {
            if (!initialized || car == null) return;
            float dt = Time.deltaTime;

            float rpmNorm = Mathf.InverseLerp(800f, 7200f, car.CurrentRpm);
            bool reversingAuto = car.CurrentGear == -1 && !car.manualTransmission;
            float thr = reversingAuto ? car.BrakeInput : car.ThrottleInput;
            float speedNorm = Mathf.Clamp01(car.SpeedKmh / 100f);

            // 1. Update cold-weather (-6°C) condensation steam plumes
            float emitRate = Mathf.Lerp(12f, 28f, rpmNorm * 0.65f + thr * 0.35f) * Mathf.Lerp(1.0f, 0.65f, speedNorm);
            float exitSpeed = Mathf.Lerp(0.95f, 6.8f, rpmNorm * 0.55f + thr * 0.45f);
            float steamAlpha = Mathf.Lerp(0.24f, 0.13f, speedNorm * 0.75f);

            for (int i = 0; i < steamSystems.Count; i++)
            {
                var ps = steamSystems[i];
                if (ps == null) continue;
                var em = ps.emission;
                em.rateOverTime = emitRate;
                var main = ps.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(exitSpeed * 0.75f, exitSpeed * 1.20f);
                main.startColor = new Color(0.88f, 0.92f, 0.98f, steamAlpha);
            }

            // 2. Trigger subtle Akrapovic exhaust flame pops on high-RPM lift-off or M-DCT upshift cut!
            if (prevThrottle > 0.36f && thr < 0.12f && car.CurrentRpm > 3400f)
            {
                popWindowTimer = 0.95f;
                popCooldown = 0.04f;
            }
            prevThrottle = thr;

            bool shiftCut = car.IsShiftCutting;
            if (shiftCut && !prevShiftCut && car.CurrentRpm > 4500f)
            {
                TriggerFlamePop(0.075f, 0xF); // Quick crisp all-4-tip M-DCT upshift brap flash!
            }
            prevShiftCut = shiftCut;

            if (popWindowTimer > 0f)
            {
                popWindowTimer -= dt;
                popCooldown -= dt;
                if (popCooldown <= 0f && flameTimer <= 0f && car.CurrentRpm > 2600f)
                {
                    int mask = (Random.value > 0.5f) ? 0x3 : 0xC; // Alternate left/right bank pops!
                    if (Random.value > 0.72f) mask = 0xF;
                    TriggerFlamePop(Random.Range(0.045f, 0.080f), mask);
                    popCooldown = Random.Range(0.14f, 0.32f);
                }
            }

            // Animate brief flame flash & rear snow glow bounce
            if (flameTimer > 0f)
            {
                flameTimer = Mathf.Max(0f, flameTimer - dt);
                float t = flameDuration > 0.001f ? Mathf.Clamp01(flameTimer / flameDuration) : 0f;
                float flicker = t * (0.75f + 0.25f * Mathf.Sin(Time.time * 180f));

                for (int i = 0; i < flameRenderers.Count; i++)
                {
                    bool on = ((activeFlameMask & (1 << i)) != 0) && t > 0.05f;
                    if (flameRenderers[i] != null) flameRenderers[i].enabled = on;
                    if (on && flameCones[i] != null)
                        flameCones[i].localScale = new Vector3(0.045f * (0.6f + 0.4f * flicker), 0.045f * (0.6f + 0.4f * flicker), 0.14f + 0.18f * flicker);
                }

                if (backfireFlashLight != null)
                {
                    backfireFlashLight.enabled = t > 0.05f;
                    backfireFlashLight.intensity = 3.2f * flicker;
                }
            }
            else if (backfireFlashLight != null && backfireFlashLight.enabled)
            {
                backfireFlashLight.enabled = false;
                backfireFlashLight.intensity = 0f;
                for (int i = 0; i < flameRenderers.Count; i++)
                    if (flameRenderers[i] != null) flameRenderers[i].enabled = false;
            }
        }

        private void TriggerFlamePop(float duration, int tipMask)
        {
            flameDuration = duration;
            flameTimer = duration;
            activeFlameMask = tipMask;
        }

        private static Texture2D BuildSoftSteamPuffTexture()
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
                    float a = Mathf.Clamp01(Mathf.Exp(-r2 * 3.4f) - Mathf.Exp(-3.4f));
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    pixels[y * S + x] = new Color32(255, 255, 255, ab);
                }
            }
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "BMW_SoftSteamPuff",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }
    }
}
