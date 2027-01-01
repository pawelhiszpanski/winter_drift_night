using System.Collections.Generic;
using DriftGame.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Environment
{
    /// <summary>
    /// Feature #10: Atmospheric nocturnal winter ground mist hovering softly over the snowy forest road
    /// + tasteful toggleable [J] Drift Clipping Zones placed automatically along the sharpest outer-apex
    /// corners of the 2.8 km circuit to reward sweeping the BMW M5's tail close to the snowbank!
    /// </summary>
    [DefaultExecutionOrder(107)]
    public sealed class WinterAtmosphereAndClipZones : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public WinterForestTrack track;
        public bool clippingZonesEnabled = true;

        public string ClipToastText { get; private set; } = string.Empty;
        public float ClipToastTimer { get; private set; }
        public int ClipZonesClearedCount { get; private set; }

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color IdleAmberLed = new Color(1.65f, 0.62f, 0.05f, 1f);
        private static readonly Color ClearedMintLed = new Color(0.25f, 2.35f, 1.35f, 1f);

        private sealed class ClippingZoneRuntime
        {
            public Vector3 startPos;
            public Vector3 endPos;
            public Vector3 midPos;
            public Material ledMat;
            public Light accentLight;
            public float cooldownTimer;
            public float highlightTimer;
        }

        [System.NonSerialized] private GameObject mistRoot;
        [System.NonSerialized] private ParticleSystem groundMistPs;
        [System.NonSerialized] private Texture2D mistTex;
        [System.NonSerialized] private Material mistMat;

        [System.NonSerialized] private GameObject clipZonesRoot;
        [System.NonSerialized] private Material poleMat;
        [System.NonSerialized] private readonly List<ClippingZoneRuntime> zones = new List<ClippingZoneRuntime>(8);
        [System.NonSerialized] private bool initialized;

        private void Start()
        {
            InitializeAtmosphereAndZones();
        }

        private void OnDestroy()
        {
            if (mistTex != null) Destroy(mistTex);
            if (mistMat != null) Destroy(mistMat);
            if (poleMat != null) Destroy(poleMat);
            if (mistRoot != null) Destroy(mistRoot);
            if (clipZonesRoot != null) Destroy(clipZonesRoot);
            for (int i = 0; i < zones.Count; i++)
                if (zones[i].ledMat != null) Destroy(zones[i].ledMat);
            zones.Clear();
        }

        public void InitializeAtmosphereAndZones()
        {
            if (initialized && mistRoot != null) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();
            if (track == null && car != null) track = car.track;
            if (track == null) track = FindFirstObjectByType<WinterForestTrack>();

            BuildDriftingGroundMist();
            BuildOuterApexClippingZones();
        }

        private void BuildDriftingGroundMist()
        {
            var old = GameObject.Find("WinterForest_GroundMist");
            if (old != null) Destroy(old);

            Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (pShader == null) return;

            mistTex = BuildSilkyMistTexture();
            mistMat = new Material(pShader) { name = "WinterGroundMist_Mat" };
            mistMat.SetTexture("_BaseMap", mistTex);
            mistMat.SetColor("_BaseColor", new Color(0.68f, 0.80f, 0.96f, 1.0f));
            mistMat.SetFloat("_Surface", 1f);
            mistMat.SetFloat("_Blend", 0f);
            mistMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mistMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mistMat.SetFloat("_ZWrite", 0f);
            mistMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mistMat.SetOverrideTag("RenderType", "Transparent");
            mistMat.renderQueue = (int)RenderQueue.Transparent - 18;

            mistRoot = new GameObject("WinterForest_GroundMist");
            mistRoot.transform.position = transform.position;

            groundMistPs = mistRoot.AddComponent<ParticleSystem>();
            var main = groundMistPs.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.loop = true;
            main.prewarm = true;
            main.maxParticles = 68;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6.5f, 11.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.85f);
            main.startSize = new ParticleSystem.MinMaxCurve(5.8f, 11.5f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.64f, 0.78f, 0.95f, 0.068f);
            main.gravityModifier = 0f;

            var em = groundMistPs.emission;
            em.rateOverTime = 7.5f;

            var shape = groundMistPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(44f, 1.1f, 54f);

            var vel = groundMistPs.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0.65f, 1.35f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.04f, 0.06f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);

            var colOverLife = groundMistPs.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.64f, 0.78f, 0.96f), 0f), new GradientColorKey(new Color(0.50f, 0.66f, 0.88f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.85f, 0.72f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = grad;

            var psr = mistRoot.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = mistMat;
            psr.renderMode = ParticleSystemRenderMode.Billboard;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
        }

        private void BuildOuterApexClippingZones()
        {
            var old = GameObject.Find("WinterForest_ClippingZones");
            if (old != null) Destroy(old);
            zones.Clear();

            if (track == null) return;
            track.EnsureTrackNodesGenerated();
            var nodes = track.Nodes;
            if (nodes == null || nodes.Count < 60) return;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            poleMat = new Material(urpLit) { name = "DriftClipPole_Mat" };
            poleMat.SetColor("_BaseColor", new Color(0.10f, 0.11f, 0.13f, 1f));
            poleMat.SetFloat("_Smoothness", 0.55f);

            // Compute signed curvature across the loop to automatically find the best sweeping drift corners!
            int n = nodes.Count;
            var candidates = new List<(int idx, float absCurv, float sign)>(n / 4);
            for (int i = 16; i < n - 16; i += 3)
            {
                Vector3 fwdPrev = nodes[(i - 5 + n) % n].Forward;
                Vector3 fwdNext = nodes[(i + 5) % n].Forward;
                float crossY = Vector3.Cross(fwdPrev, fwdNext).y;
                float absC = Mathf.Abs(crossY);
                if (absC > 0.14f)
                    candidates.Add((i, absC, Mathf.Sign(crossY)));
            }

            // Greedily pick up to 7 strongest corners well spaced around the 2.8 km winter road
            candidates.Sort((a, b) => b.absCurv.CompareTo(a.absCurv));
            var selected = new List<(int idx, float sign)>(7);
            for (int c = 0; c < candidates.Count && selected.Count < 7; c++)
            {
                int idx = candidates[c].idx;
                float distAlong = nodes[idx].CumulativeDistance;
                // Keep clear of spawn area (first 120m) so starting grid stays calm & clean
                if (distAlong < 120f || distAlong > track.TotalTrackLength - 120f) continue;

                bool tooClose = false;
                for (int s = 0; s < selected.Count; s++)
                {
                    float d = Mathf.Abs(distAlong - nodes[selected[s].idx].CumulativeDistance);
                    d = Mathf.Min(d, track.TotalTrackLength - d);
                    if (d < 250f) { tooClose = true; break; }
                }
                if (!tooClose)
                    selected.Add((idx, candidates[c].sign));
            }

            clipZonesRoot = new GameObject("WinterForest_ClippingZones");
            clipZonesRoot.SetActive(clippingZonesEnabled);

            for (int z = 0; z < selected.Count; z++)
            {
                int centerIdx = selected[z].idx;
                // Right turn (crossY > 0) -> outside edge is LEFT (-Right); Left turn (crossY < 0) -> outside edge is RIGHT (+Right)
                float outerSide = selected[z].sign > 0f ? -1f : 1f;
                float latOffset = outerSide * (track.roadHalfWidth + 0.35f);

                int idxA = (centerIdx - 2 + n) % n;
                int idxB = (centerIdx + 2) % n;

                Vector3 posA = SampleEdgePosition(idxA, latOffset);
                Vector3 posB = SampleEdgePosition(idxB, latOffset);
                Vector3 mid = (posA + posB) * 0.5f;

                var ledMat = new Material(urpLit) { name = $"ClipZoneLed_{z}" };
                ledMat.SetColor("_BaseColor", new Color(0.28f, 0.14f, 0.04f, 1f));
                ledMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                ledMat.EnableKeyword("_EMISSION");
                ledMat.SetColor(EmissionColorId, IdleAmberLed);

                var zoneGo = new GameObject($"ClippingZone_{z + 1}");
                zoneGo.transform.SetParent(clipZonesRoot.transform, false);

                CreateClipPole(zoneGo.transform, posA, nodes[idxA].Right * (-outerSide), poleMat, ledMat);
                CreateClipPole(zoneGo.transform, posB, nodes[idxB].Right * (-outerSide), poleMat, ledMat);

                // Subtle low snow-edge amber accent light marking the outer clipping apex softly in the dark
                var ltGo = new GameObject("ClipAccentLight");
                ltGo.transform.SetParent(zoneGo.transform, false);
                ltGo.transform.position = mid + Vector3.up * 0.65f;
                var pl = ltGo.AddComponent<Light>();
                pl.type = LightType.Point;
                pl.color = new Color(1.0f, 0.54f, 0.10f);
                pl.intensity = 0.55f;
                pl.range = 3.4f;
                pl.shadows = LightShadows.None;
                ltGo.AddComponent<UniversalAdditionalLightData>();

                zones.Add(new ClippingZoneRuntime
                {
                    startPos = posA,
                    endPos = posB,
                    midPos = mid,
                    ledMat = ledMat,
                    accentLight = pl
                });
            }
        }

        private Vector3 SampleEdgePosition(int nodeIdx, float signedOffset)
        {
            var node = track.Nodes[nodeIdx];
            float h = track.EvaluateCrossSectionHeight(nodeIdx, signedOffset, node.CumulativeDistance);
            return node.Position + node.Right * signedOffset + Vector3.up * h;
        }

        private static void CreateClipPole(Transform parent, Vector3 basePos, Vector3 towardRoadDir, Material darkMat, Material ledMat)
        {
            var poleHolder = new GameObject("ClipMarkerPole");
            poleHolder.transform.SetParent(parent, false);
            poleHolder.transform.position = basePos;
            Vector3 flatLook = Vector3.ProjectOnPlane(towardRoadDir, Vector3.up);
            if (flatLook.sqrMagnitude < 0.001f) flatLook = Vector3.forward;
            poleHolder.transform.rotation = Quaternion.LookRotation(flatLook.normalized, Vector3.up);

            // Sleek dark flexible drift pole
            var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(post.GetComponent<Collider>());
            post.transform.SetParent(poleHolder.transform, false);
            post.transform.localPosition = new Vector3(0f, 0.58f, 0f);
            post.transform.localScale = new Vector3(0.055f, 0.58f, 0.055f);
            var pmr = post.GetComponent<MeshRenderer>();
            pmr.sharedMaterial = darkMat;
            pmr.shadowCastingMode = ShadowCastingMode.Off;

            // Subtle crisp vertical LED accent strip facing the approaching car
            var led = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(led.GetComponent<Collider>());
            led.transform.SetParent(poleHolder.transform, false);
            led.transform.localPosition = new Vector3(0f, 0.86f, 0.032f);
            led.transform.localScale = new Vector3(0.032f, 0.36f, 0.018f);
            var lmr = led.GetComponent<MeshRenderer>();
            lmr.sharedMaterial = ledMat;
            lmr.shadowCastingMode = ShadowCastingMode.Off;
            lmr.receiveShadows = false;
        }

        public void SetClippingZonesEnabled(bool enabledState)
        {
            clippingZonesEnabled = enabledState;
            if (clipZonesRoot != null)
                clipZonesRoot.SetActive(clippingZonesEnabled);
        }

        private void Update()
        {
            if (!initialized || mistRoot == null)
            {
                initialized = false;
                InitializeAtmosphereAndZones();
            }

            float dt = Time.deltaTime;
            if (ClipToastTimer > 0f)
                ClipToastTimer = Mathf.Max(0f, ClipToastTimer - dt);

            var kb = Keyboard.current;
            if (kb != null && kb.jKey.wasPressedThisFrame)
            {
                clippingZonesEnabled = !clippingZonesEnabled;
                if (clipZonesRoot != null) clipZonesRoot.SetActive(clippingZonesEnabled);
                ClipToastText = clippingZonesEnabled
                    ? "STREFY CLIPPING ZONES: WŁĄCZONE  [J]"
                    : "STREFY CLIPPING ZONES: WYŁĄCZONE  [J]";
                ClipToastTimer = 2.2f;
            }

            // Keep low drifting ground mist centered gently ahead of the BMW along the road
            if (mistRoot != null && car != null)
            {
                Vector3 leadPos = car.transform.position + car.transform.forward * 14f;
                mistRoot.transform.position = new Vector3(leadPos.x, car.transform.position.y + 0.65f, leadPos.z);
            }

            if (!clippingZonesEnabled || car == null || car.IsFailedOffTrack || zones.Count == 0) return;

            // Measure proximity of the BMW's REAR BUMPER to each outer-apex Clipping Zone while drifting!
            Vector3 rearBumperPos = car.transform.position - car.transform.forward * 2.35f;
            float absAngle = Mathf.Abs(car.DriftAngleDeg);
            bool validDrift = car.SpeedKmh >= 22f && absAngle >= 15f;

            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                if (z.cooldownTimer > 0f) z.cooldownTimer = Mathf.Max(0f, z.cooldownTimer - dt);

                if (z.highlightTimer > 0f)
                {
                    z.highlightTimer = Mathf.Max(0f, z.highlightTimer - dt);
                    if (z.highlightTimer <= 0f)
                    {
                        if (z.ledMat != null) z.ledMat.SetColor(EmissionColorId, IdleAmberLed);
                        if (z.accentLight != null) z.accentLight.color = new Color(1.0f, 0.54f, 0.10f);
                    }
                }

                if (!validDrift || z.cooldownTimer > 0f) continue;

                // Quick reject before exact segment distance
                if ((rearBumperPos - z.midPos).sqrMagnitude > 85f) continue;

                float distToZone = DistancePointToSegmentXZ(rearBumperPos, z.startPos, z.endPos);
                if (distToZone <= 3.0f)
                {
                    float closeness = Mathf.Clamp01(1f - distToZone / 3.0f);
                    float angleBonus = Mathf.InverseLerp(15f, 52f, absAngle);
                    int pts = Mathf.RoundToInt((300f + 320f * closeness + 180f * angleBonus) / 25f) * 25;
                    string rank = closeness > 0.55f ? "IDEALNIE!" : "BLISKO!";

                    car.AwardClippingZoneBonus(pts);
                    ClipZonesClearedCount++;
                    z.cooldownTimer = 14f;
                    z.highlightTimer = 3.5f;

                    if (z.ledMat != null) z.ledMat.SetColor(EmissionColorId, ClearedMintLed);
                    if (z.accentLight != null) z.accentLight.color = new Color(0.25f, 1.0f, 0.62f);

                    ClipToastText = $"CLIPPING ZONE — {rank}  +{pts} PTS";
                    ClipToastTimer = 2.6f;
                }
            }
        }

        private static float DistancePointToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 p2 = new Vector2(p.x, p.z);
            Vector2 a2 = new Vector2(a.x, a.z);
            Vector2 b2 = new Vector2(b.x, b.z);
            Vector2 ab = b2 - a2;
            float len2 = Vector2.Dot(ab, ab);
            if (len2 < 0.0001f) return Vector2.Distance(p2, a2);
            float t = Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / len2);
            return Vector2.Distance(p2, a2 + ab * t);
        }

        private static Texture2D BuildSilkyMistTexture()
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
                    float wisp = Mathf.PerlinNoise(nx * 1.9f + 2.4f, ny * 1.9f + 6.7f);
                    float falloff = Mathf.Clamp01(Mathf.Exp(-r2 * 2.35f) - Mathf.Exp(-2.35f));
                    float a = Mathf.Clamp01(falloff * (0.62f + 0.48f * wisp));
                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    pixels[y * S + x] = new Color32(255, 255, 255, ab);
                }
            }
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "WinterSilkyMist_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }
    }
}
