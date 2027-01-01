using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Crisp localized Akrapovic high-RPM lift-off / M-DCT shift-cut exhaust flame pops mounted
    /// cleanly inside all 4 BMW M5 F10 tailpipes with per-side (left/right) localized warm flash lights.
    /// </summary>
    [DefaultExecutionOrder(103)]
    public sealed class BmwExhaustEffects : MonoBehaviour
    {
        public BmwSnowDriftController car;

        private readonly List<Transform> flameCones = new List<Transform>(4);
        private readonly List<Renderer> flameRenderers = new List<Renderer>(4);

        private Material flameMat;
        private Light leftBackfireLight;
        private Light rightBackfireLight;

        private float prevThrottle;
        private bool prevShiftCut;
        private float popWindowTimer;
        private float popCooldown;
        private float flameTimer;
        private float flameDuration;
        private int activeFlameMask;
        private bool initialized;

        public float ActiveFlamePulse { get; private set; }

        private void Start()
        {
            InitializeExhaustEffects();
        }

        private void OnDestroy()
        {
            if (flameMat != null) Destroy(flameMat);
        }

        public void InitializeExhaustEffects()
        {
            if (initialized) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Vector3[] tipPositions = FindFourExhaustTipsLocal();

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (particleShader == null) return;

            flameMat = new Material(particleShader) { name = "BMW_ExhaustFlameFlash_Mat" };
            flameMat.SetColor("_BaseColor", new Color(2.5f, 0.92f, 0.22f, 0.92f));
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

                // Compact crisp Akrapovic overrun flame cone tucked tightly inside each tailpipe exit
                var flameGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                flameGo.name = $"ExhaustFlame_{i}";
                Destroy(flameGo.GetComponent<Collider>());
                flameGo.transform.SetParent(root.transform, false);
                flameGo.transform.localPosition = tipPos + new Vector3(0f, 0f, -0.055f);
                flameGo.transform.localScale = new Vector3(0.032f, 0.032f, 0.13f);
                var fmr = flameGo.GetComponent<MeshRenderer>();
                fmr.sharedMaterial = flameMat;
                fmr.shadowCastingMode = ShadowCastingMode.Off;
                fmr.receiveShadows = false;
                fmr.enabled = false;
                flameCones.Add(flameGo.transform);
                flameRenderers.Add(fmr);
            }

            // Two small localized per-side flash lights right behind the LEFT and RIGHT dual pipes
            // (never lighting the center of the rear bumper/diffuser!)
            Vector3 leftPairPos = (tipPositions[0] + tipPositions[1]) * 0.5f + new Vector3(0f, -0.02f, -0.10f);
            Vector3 rightPairPos = (tipPositions[2] + tipPositions[3]) * 0.5f + new Vector3(0f, -0.02f, -0.10f);
            leftBackfireLight = CreateLocalizedBackfireLight(root.transform, "ExhaustBackfireLight_L", leftPairPos);
            rightBackfireLight = CreateLocalizedBackfireLight(root.transform, "ExhaustBackfireLight_R", rightPairPos);
        }

        private static Light CreateLocalizedBackfireLight(Transform parent, string lightName, Vector3 localPos)
        {
            var flGo = new GameObject(lightName);
            flGo.transform.SetParent(parent, false);
            flGo.transform.localPosition = localPos;
            var light = flGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1.0f, 0.50f, 0.12f);
            light.intensity = 0f;
            light.range = 1.35f;
            light.shadows = LightShadows.None;
            light.enabled = false;
            flGo.AddComponent<UniversalAdditionalLightData>();
            return light;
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
                float zBack = Mathf.Min(minL.z, maxL.z) - 0.005f;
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
                float zBack = Mathf.Min(minL.z, maxL.z) - 0.005f;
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

            bool reversingAuto = car.CurrentGear == -1 && !car.manualTransmission;
            float thr = reversingAuto ? car.BrakeInput : car.ThrottleInput;

            // Trigger crisp Akrapovic exhaust flame pops on high-RPM lift-off or M-DCT upshift cut
            if (prevThrottle > 0.36f && thr < 0.12f && car.CurrentRpm > 3400f)
            {
                popWindowTimer = 0.90f;
                popCooldown = 0.04f;
            }
            prevThrottle = thr;

            bool shiftCut = car.IsShiftCutting;
            if (shiftCut && !prevShiftCut && car.CurrentRpm > 4500f)
            {
                TriggerFlamePop(0.068f, 0xF); // Quick crisp all-4-tip M-DCT upshift brap flash
            }
            prevShiftCut = shiftCut;

            if (popWindowTimer > 0f)
            {
                popWindowTimer -= dt;
                popCooldown -= dt;
                if (popCooldown <= 0f && flameTimer <= 0f && car.CurrentRpm > 2600f)
                {
                    int mask = (Random.value > 0.5f) ? 0x3 : 0xC; // Alternate left/right dual pipes
                    if (Random.value > 0.74f) mask = 0xF;
                    TriggerFlamePop(Random.Range(0.040f, 0.072f), mask);
                    popCooldown = Random.Range(0.15f, 0.32f);
                }
            }

            // Animate brief tight flame flash + per-side localized glow bounce right behind the popping pipes
            if (flameTimer > 0f)
            {
                flameTimer = Mathf.Max(0f, flameTimer - dt);
                float t = flameDuration > 0.001f ? Mathf.Clamp01(flameTimer / flameDuration) : 0f;
                ActiveFlamePulse = t;
                float flicker = t * (0.78f + 0.22f * Mathf.Sin(Time.time * 185f));
                bool activeNow = t > 0.06f;

                for (int i = 0; i < flameRenderers.Count; i++)
                {
                    bool on = ((activeFlameMask & (1 << i)) != 0) && activeNow;
                    if (flameRenderers[i] != null) flameRenderers[i].enabled = on;
                    if (on && flameCones[i] != null)
                        flameCones[i].localScale = new Vector3(0.030f * (0.65f + 0.35f * flicker), 0.030f * (0.65f + 0.35f * flicker), 0.085f + 0.095f * flicker);
                }

                bool leftFiring = activeNow && ((activeFlameMask & 0x3) != 0);
                bool rightFiring = activeNow && ((activeFlameMask & 0xC) != 0);

                if (leftBackfireLight != null)
                {
                    leftBackfireLight.enabled = leftFiring;
                    leftBackfireLight.intensity = leftFiring ? 0.78f * flicker : 0f;
                }
                if (rightBackfireLight != null)
                {
                    rightBackfireLight.enabled = rightFiring;
                    rightBackfireLight.intensity = rightFiring ? 0.78f * flicker : 0f;
                }
            }
            else if ((leftBackfireLight != null && leftBackfireLight.enabled) || (rightBackfireLight != null && rightBackfireLight.enabled))
            {
                ActiveFlamePulse = 0f;
                if (leftBackfireLight != null) { leftBackfireLight.enabled = false; leftBackfireLight.intensity = 0f; }
                if (rightBackfireLight != null) { rightBackfireLight.enabled = false; rightBackfireLight.intensity = 0f; }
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
    }
}
