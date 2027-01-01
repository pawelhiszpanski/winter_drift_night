using DriftGame.Vehicle;
using UnityEngine;

namespace DriftGame.Environment
{
    /// <summary>
    /// RAVE34-inspired living multi-layer winter blizzard particle rig:
    /// 1) Wide forest snowfall volume reacting dynamically to car speed, lateral drift angle, and shifting forest wind gusts,
    /// 2) Close-range headlight-lit windshield blizzard emitter whipping bright glowing snowflakes directly past the glass & mirrors,
    /// 3) Dynamic particle velocity stretching (round fluffy flakes when parked -> radial/diagonal speed streaks while drifting!).
    /// [Requirement #9: Czasteczki]
    /// </summary>
    public sealed class SnowfallFollowCamera : MonoBehaviour
    {
        public Transform target;
        public Rigidbody targetBody;
        public float forwardLeadSeconds = 0.72f;
        public float heightOffset = 6.2f;
        [Tooltip("0 = Lekki opad, 1 = Normalny, 2 = Gęsta zamieć (live controlled from [ESC] Pause Menu).")]
        public int weatherPreset = 1;
        [HideInInspector] public float highBeamBoost = 0.35f;

        private ParticleSystem mainSnowPs;
        private ParticleSystemRenderer mainSnowRenderer;
        private ParticleSystem closeBlizzardPs;
        private ParticleSystemRenderer closeBlizzardRenderer;
        private BmwSnowDriftController car;
        private float windPhase;

        private void Start()
        {
            if (target != null)
                car = target.GetComponent<BmwSnowDriftController>();
            if (car == null)
                car = FindFirstObjectByType<BmwSnowDriftController>();

            mainSnowPs = GetComponent<ParticleSystem>();
            mainSnowRenderer = GetComponent<ParticleSystemRenderer>();
            UpgradeMainSnowfall();
            CreateCloseWindshieldBlizzard();
        }

        private void UpgradeMainSnowfall()
        {
            if (mainSnowPs == null) return;

            var main = mainSnowPs.main;
            main.maxParticles = 2800;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
            // Delicate, crisp winter snowflakes (no giant glowing bokeh balls intersecting the ground!)
            main.startSize = new ParticleSystem.MinMaxCurve(0.016f, 0.044f);
            main.startColor = new Color(0.90f, 0.94f, 1.0f, 0.68f);
            main.gravityModifier = 0.28f;

            var shape = mainSnowPs.shape;
            shape.scale = new Vector3(26f, 8.0f, 28f);

            var vel = mainSnowPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;

            var noise = mainSnowPs.noise;
            noise.enabled = true;
            noise.strength = 1.45f;
            noise.frequency = 0.52f;
            noise.scrollSpeed = 0.85f;
            noise.octaveCount = 2;

            // Kill snowflakes cleanly the instant they land on the snow road (ZERO shiny half-circles clipping into the ground!)
            var col = mainSnowPs.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Low;
            col.collidesWith = 1; // Default layer (road & forest floor)
            col.lifetimeLoss = 1.0f;
            col.bounce = 0f;

            if (mainSnowRenderer != null)
            {
                mainSnowRenderer.renderMode = ParticleSystemRenderMode.Stretch;
                mainSnowRenderer.velocityScale = 0.020f;
                mainSnowRenderer.lengthScale = 1.10f;
            }
        }

        private void CreateCloseWindshieldBlizzard()
        {
            if (mainSnowRenderer == null) return;

            var closeGo = new GameObject("CloseWindshieldSnow_Blizzard");
            closeGo.transform.SetParent(transform, false);
            closeGo.transform.localPosition = new Vector3(0f, -3.2f, 0f);

            closeBlizzardPs = closeGo.AddComponent<ParticleSystem>();
            var main = closeBlizzardPs.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.loop = true;
            main.prewarm = true;
            main.maxParticles = 1000;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.048f);
            main.startColor = new Color(0.92f, 0.96f, 1.0f, 0.70f);
            main.gravityModifier = 0.22f;

            var em = closeBlizzardPs.emission;
            em.rateOverTime = 280f;

            var shape = closeBlizzardPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(11.5f, 4.5f, 13.5f);
            shape.rotation = new Vector3(90f, 0f, 0f);

            var vel = closeBlizzardPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;

            var noise = closeBlizzardPs.noise;
            noise.enabled = true;
            noise.strength = 1.85f;
            noise.frequency = 0.72f;
            noise.scrollSpeed = 1.15f;
            noise.octaveCount = 2;

            var col = closeBlizzardPs.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.Low;
            col.collidesWith = 1;
            col.lifetimeLoss = 1.0f;
            col.bounce = 0f;

            closeBlizzardRenderer = closeGo.GetComponent<ParticleSystemRenderer>();
            closeBlizzardRenderer.sharedMaterial = mainSnowRenderer.sharedMaterial;
            closeBlizzardRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            closeBlizzardRenderer.velocityScale = 0.022f;
            closeBlizzardRenderer.lengthScale = 1.12f;
            closeBlizzardRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                if (Camera.main != null) target = Camera.main.transform;
                else return;
            }

            Vector3 carVel = targetBody != null ? targetBody.linearVelocity : Vector3.zero;
            float speedMs = carVel.magnitude;
            float speedNorm = Mathf.Clamp01(speedMs / 32f);
            float driftIntensity = (car != null && car.IsDrifting) ? Mathf.Clamp01(Mathf.Abs(car.DriftAngleDeg) / 45f) : 0f;

            // Lead snow volume along velocity vector (including sideways drift vector!) so snow ALWAYS fills the view!
            Vector3 lead = speedMs > 1.2f
                ? Vector3.ClampMagnitude(carVel * forwardLeadSeconds, 20f)
                : target.forward * 6.5f;
            transform.position = target.position + lead + Vector3.up * heightOffset;

            // Weather intensity multiplier (0 = Light crisp snow, 1 = Standard night snowfall, 2 = Heavy Blizzard!)
            float wRateMult = weatherPreset == 0 ? 0.42f : (weatherPreset == 2 ? 1.85f : 1.0f);
            float wWindMult = weatherPreset == 0 ? 0.55f : (weatherPreset == 2 ? 1.65f : 1.0f);

            // Organic swirling night forest blizzard wind gusts + drift wake vortex
            windPhase += Time.deltaTime * (0.45f + speedNorm * 0.65f) * wWindMult;
            float gustX = (Mathf.PerlinNoise(windPhase, 1.7f) - 0.5f) * (6.5f + speedNorm * 5.0f) * wWindMult;
            float gustZ = (Mathf.PerlinNoise(3.9f, windPhase * 0.85f) - 0.5f) * (6.5f + speedNorm * 5.0f) * wWindMult;
            float downDraft = (-1.6f - speedNorm * 1.4f) * Mathf.Lerp(0.85f, 1.25f, weatherPreset * 0.5f);

            // Subtle cross-swirl when sliding sideways through snow
            Vector3 swirl = car != null
                ? (-carVel * (0.14f + driftIntensity * 0.16f))
                : Vector3.zero;

            // Headlight high-beam glint subtly brightens close falling snowflakes directly ahead of the BMW!
            if (closeBlizzardPs != null)
            {
                var cMain = closeBlizzardPs.main;
                float flakeBright = Mathf.Lerp(0.84f, 1.0f, highBeamBoost);
                float flakeAlpha = Mathf.Lerp(0.58f, 0.82f, highBeamBoost);
                cMain.startColor = new Color(0.90f * flakeBright, 0.95f * flakeBright, 1.0f, flakeAlpha);
            }

            ApplyDynamicBlizzard(mainSnowPs, mainSnowRenderer, (500f + speedNorm * 580f + driftIntensity * 180f) * wRateMult, gustX + swirl.x, downDraft, gustZ + swirl.z, speedNorm, driftIntensity, 1.0f);
            ApplyDynamicBlizzard(closeBlizzardPs, closeBlizzardRenderer, (250f + speedNorm * 280f + driftIntensity * 140f) * wRateMult, gustX * 1.2f + swirl.x * 1.25f, downDraft * 0.8f, gustZ * 1.2f + swirl.z * 1.25f, speedNorm, driftIntensity, 1.25f);
        }

        private static void ApplyDynamicBlizzard(
            ParticleSystem ps,
            ParticleSystemRenderer psr,
            float rate,
            float vx,
            float vy,
            float vz,
            float speedNorm,
            float driftIntensity,
            float stretchMult)
        {
            if (ps == null) return;

            var em = ps.emission;
            em.rateOverTime = rate;

            var vel = ps.velocityOverLifetime;
            vel.x = vx;
            vel.y = vy;
            vel.z = vz;

            var noise = ps.noise;
            noise.strength = (1.35f + speedNorm * 1.25f + driftIntensity * 1.15f);

            if (psr != null)
            {
                // Round fluffy flakes at 0 km/h -> crisp radial/diagonal RAVE34 streaks when drifting at 70+ km/h!
                psr.velocityScale = Mathf.Lerp(0.012f, 0.082f, speedNorm) * stretchMult;
                psr.lengthScale = Mathf.Lerp(1.05f, 1.55f, speedNorm);
            }
        }
    }
}
