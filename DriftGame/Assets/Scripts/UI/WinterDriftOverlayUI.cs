using DriftGame.Rendering;
using DriftGame.Vehicle;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.UI
{
    /// <summary>
    /// Minimalist overlay keeping the cockpit view pure and uncluttered by default:
    /// 1) RAVE34-style failure screen when the BMW breaks through a snowbank off-road or gets buried,
    /// 2) Brief auto-fading controls hint on launch,
    /// 3) Optional [F1] live inspector panel letting the user verify & toggle all 12 graphics effects.
    /// </summary>
    public sealed class WinterDriftOverlayUI : MonoBehaviour
    {
        public BmwSnowDriftController car;
        public PlanarReflectionSystem planarSystem;
        public Volume globalVolume;
        public Material snowRoadMaterial;
        public ParticleSystem snowfallParticles;
        public GameObject[] volumetricBeamsRoot;
        public Light moonDirectionalLight;

        private bool showEffectsInspector;
        private bool showRunHud = true;
        private float startupHintTimer = 9.5f;
        private float smoothedFps = 60f;

        // Live toggle states for the 12 required graphics techniques
        private bool fxSparkleNoise = true;
        private bool fxBumpMapping = true;
        private bool fxRoughnessMap = true;
        private bool fxAmbientOcclusion = true;
        private bool fxHdrSky = true;
        private bool fxSoftShadows = true;
        private bool fxPlanarReflections = true;
        private bool fxSubsurfaceScattering = true;
        private bool fxParticles = true;
        private bool fxVolumetricLight = true;
        private bool fxMotionBlur = true;
        private bool fxColorGrading = true;

        private Material cachedSkybox;
        private BmwWindshieldSnowAndWipers wipers;
        private BmwPowerWindows powerWindows;
        private BmwCockpitController cockpit;
        private BmwTurnSignals turnSignals;
        private BmwMViewHudAndCluster mViewHud;
        private DriftGame.Environment.WinterAtmosphereAndClipZones clipZones;
        private GUIStyle failureBoxStyle;
        private GUIStyle failureTitleStyle;
        private GUIStyle failureSubStyle;
        private GUIStyle hintStyle;
        private GUIStyle panelStyle;
        private GUIStyle runHudTitleStyle;
        private GUIStyle runHudValueStyle;
        private GUIStyle runHudComboStyle;
        private GUIStyle lapBannerStyle;

        private void Start()
        {
            cachedSkybox = RenderSettings.skybox;
            if (car != null)
            {
                wipers = car.GetComponent<BmwWindshieldSnowAndWipers>();
                powerWindows = car.GetComponent<BmwPowerWindows>();
                cockpit = car.GetComponent<BmwCockpitController>();
                turnSignals = car.GetComponent<BmwTurnSignals>();
                mViewHud = car.GetComponent<BmwMViewHudAndCluster>();
                clipZones = car.GetComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
            }
        }

        private void Update()
        {
            if (Time.unscaledDeltaTime > 0.0001f)
                smoothedFps = Mathf.Lerp(smoothedFps, 1f / Time.unscaledDeltaTime, 0.08f);

            if (startupHintTimer > 0f)
                startupHintTimer -= Time.deltaTime;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f1Key.wasPressedThisFrame)
                    showEffectsInspector = !showEffectsInspector;
                if (kb.tabKey.wasPressedThisFrame)
                    showRunHud = !showRunHud;
            }
        }

        private void EnsureStyles()
        {
            if (failureBoxStyle != null) return;

            failureBoxStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(24, 24, 20, 20)
            };

            failureTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 26,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            failureTitleStyle.normal.textColor = new Color(0.96f, 0.34f, 0.28f);

            failureSubStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleCenter
            };
            failureSubStyle.normal.textColor = new Color(0.88f, 0.92f, 0.98f);

            hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.UpperCenter
            };
            hintStyle.normal.textColor = new Color(0.82f, 0.88f, 0.96f, 0.85f);

            panelStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(12, 12, 10, 10)
            };

            runHudTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperRight
            };
            runHudTitleStyle.normal.textColor = new Color(0.72f, 0.78f, 0.88f, 0.82f);

            runHudValueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperRight
            };
            runHudValueStyle.normal.textColor = new Color(0.96f, 0.98f, 1.0f, 0.94f);

            runHudComboStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperRight
            };
            runHudComboStyle.normal.textColor = new Color(1.0f, 0.56f, 0.14f, 0.96f);

            lapBannerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            lapBannerStyle.normal.textColor = new Color(1.0f, 0.82f, 0.34f, 0.98f);
        }

        private void OnGUI()
        {
            EnsureStyles();

            // Auto-fading startup controls hint
            if (startupHintTimer > 0f && (car == null || !car.IsFailedOffTrack))
            {
                float alpha = Mathf.Clamp01(startupHintTimer / 2f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.Label(
                    new Rect(0f, 14f, Screen.width, 28f),
                    "W/S/A/D — Drift | V/B — Wycieraczki | T/G — Szyby | L — Światła | H/,/. — Kierunki | U — HUD | K — Drift-Look | J — Clipping Zones | TAB — Wynik | C — Kamera",
                    hintStyle);
                GUI.color = prev;
            }

            if (car != null)
            {
                if (wipers == null) wipers = car.GetComponent<BmwWindshieldSnowAndWipers>();
                if (powerWindows == null) powerWindows = car.GetComponent<BmwPowerWindows>();
                if (cockpit == null) cockpit = car.GetComponent<BmwCockpitController>();
                if (turnSignals == null) turnSignals = car.GetComponent<BmwTurnSignals>();
                if (mViewHud == null) mViewHud = car.GetComponent<BmwMViewHudAndCluster>();
                if (clipZones == null) clipZones = car.GetComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
            }

            // Brief minimalist toast for any cockpit toggle
            string toastText = null;
            float toastTimer = 0f;
            void ConsiderToast(string txt, float tmr)
            {
                if (!string.IsNullOrEmpty(txt) && tmr > toastTimer)
                {
                    toastText = txt;
                    toastTimer = tmr;
                }
            }
            if (car != null) ConsiderToast(car.ModeNotificationText, car.ModeNotificationTimer);
            if (wipers != null) ConsiderToast(wipers.WiperToastText, wipers.WiperToastTimer);
            if (powerWindows != null) ConsiderToast(powerWindows.WindowToastText, powerWindows.WindowToastTimer);
            if (cockpit != null)
            {
                ConsiderToast(cockpit.HeadlightToastText, cockpit.HeadlightToastTimer);
                ConsiderToast(cockpit.DriftLookToastText, cockpit.DriftLookToastTimer);
            }
            if (turnSignals != null) ConsiderToast(turnSignals.SignalToastText, turnSignals.SignalToastTimer);
            if (mViewHud != null) ConsiderToast(mViewHud.HudToastText, mViewHud.HudToastTimer);
            if (clipZones != null) ConsiderToast(clipZones.ClipToastText, clipZones.ClipToastTimer);

            if (!string.IsNullOrEmpty(toastText) && toastTimer > 0f && (car == null || !car.IsFailedOffTrack))
            {
                float alpha = Mathf.Clamp01(toastTimer / 0.8f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 0.92f, 0.72f, alpha);
                GUI.Label(new Rect(0f, 44f, Screen.width, 26f), toastText, hintStyle);
                GUI.color = prev;
            }

            // Lap completion / New Record celebration banner
            if (car != null && car.LapBannerTimer > 0f && !car.IsFailedOffTrack)
            {
                float alpha = Mathf.Clamp01(car.LapBannerTimer / 1.0f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                GUI.Label(new Rect(0f, 76f, Screen.width, 34f), car.LapBannerText, lapBannerStyle);
                GUI.color = prev;
            }

            // Optional minimalist Drift Score & Lap Time HUD in top-right (toggleable cleanly anytime with [TAB]!)
            if (showRunHud && car != null && !car.IsFailedOffTrack)
            {
                DrawDriftAndLapRunHud();
            }

            // Minimalist gear badge in bottom-left ONLY when Manual mode is enabled
            if (car != null && car.manualTransmission && !car.IsFailedOffTrack)
            {
                string gearStr = car.CurrentGear == -1 ? "R" : $"M{car.CurrentGear}";
                Rect gRect = new Rect(22f, Screen.height - 54f, 64f, 34f);
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.72f);
                GUI.Box(gRect, GUIContent.none, panelStyle);
                GUI.backgroundColor = prevBg;
                GUI.Label(gRect, gearStr, failureSubStyle);
            }

            // RAVE34-style off-track / snowbank breakthrough failure banner
            if (car != null && car.IsFailedOffTrack)
            {
                float w = 500f;
                float h = 150f;
                Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.42f, w, h);

                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.92f);
                GUI.Box(r, GUIContent.none, failureBoxStyle);
                GUI.backgroundColor = prevBg;

                GUI.Label(new Rect(r.x, r.y + 22f, r.width, 38f), "PORAŻKA — KONIEC JAZDY", failureTitleStyle);
                GUI.Label(new Rect(r.x, r.y + 64f, r.width, 28f), car.FailureReason, failureSubStyle);
                GUI.Label(new Rect(r.x, r.y + 100f, r.width, 28f), "Naciśnij [R] lub [Enter], aby wrócić na leśną drogę", failureSubStyle);
            }

            if (showEffectsInspector)
            {
                DrawEffectsInspector();
            }
        }

        private void DrawDriftAndLapRunHud()
        {
            bool hasCombo = car.CurrentComboPoints > 15f;
            float boxW = 216f;
            float boxH = hasCombo ? 126f : 102f;
            Rect r = new Rect(Screen.width - boxW - 18f, 46f, boxW, boxH);

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.03f, 0.05f, 0.09f, 0.62f);
            GUI.Box(r, GUIContent.none, panelStyle);
            GUI.backgroundColor = prevBg;

            float x = r.x + 10f;
            float w = r.width - 20f;

            int mins = Mathf.FloorToInt(car.RunElapsedSeconds / 60f);
            float secs = car.RunElapsedSeconds - mins * 60f;
            int progPct = Mathf.RoundToInt(car.TrackProgress01 * 100f);

            string bestLapStr = car.BestLapSeconds > 0.1f
                ? $"  |  BEST {Mathf.FloorToInt(car.BestLapSeconds / 60f):00}:{(car.BestLapSeconds % 60f):00.0}"
                : string.Empty;
            GUI.Label(new Rect(x, r.y + 8f, w, 16f), $"ODCINEK {progPct}%{bestLapStr}  [TAB]", runHudTitleStyle);
            GUI.Label(new Rect(x, r.y + 22f, w, 24f), $"{mins:00}:{secs:00.0}", runHudValueStyle);

            string bestScoreStr = car.BestDriftScore >= 100f ? $"  |  REKORD {car.BestDriftScore:N0}" : string.Empty;
            GUI.Label(new Rect(x, r.y + 52f, w, 16f), $"DRIFT{bestScoreStr}", runHudTitleStyle);
            GUI.Label(new Rect(x, r.y + 66f, w, 24f), $"{car.DriftScore:N0} PTS", runHudValueStyle);

            if (hasCombo)
            {
                GUI.Label(new Rect(x, r.y + 94f, w, 22f), $"+{car.CurrentComboPoints:N0}  ×{car.DriftComboMultiplier:0.0}", runHudComboStyle);
            }
        }

        private void DrawEffectsInspector()
        {
            Rect rect = new Rect(16f, 16f, 330f, 415f);
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.05f, 0.08f, 0.12f, 0.90f);
            GUI.Box(rect, GUIContent.none, panelStyle);
            GUI.backgroundColor = prevBg;

            GUILayout.BeginArea(new Rect(rect.x + 12f, rect.y + 10f, rect.width - 24f, rect.height - 20f));
            GUILayout.Label($"<b>BMW M5 F10 Winter Drift — {smoothedFps:0} FPS</b>", new GUIStyle(GUI.skin.label) { richText = true });
            GUILayout.Label("Podgląd 12 technik graficznych [F1 ukrywa]:");
            GUILayout.Space(4f);

            bool n1 = GUILayout.Toggle(fxSparkleNoise, "1. Szum proceduralny (trasa + kryształki)");
            if (n1 != fxSparkleNoise) { fxSparkleNoise = n1; if (snowRoadMaterial != null) snowRoadMaterial.SetFloat("_SparkleStrength", n1 ? 0.55f : 0f); }

            bool n2 = GUILayout.Toggle(fxBumpMapping, "2. Mapowanie wypukłości (Normal Map)");
            if (n2 != fxBumpMapping) { fxBumpMapping = n2; if (snowRoadMaterial != null) snowRoadMaterial.SetFloat("_BumpScale", n2 ? 1.15f : 0f); }

            bool n3 = GUILayout.Toggle(fxRoughnessMap, "3. Mapa chropowatości (lód vs puch)");
            if (n3 != fxRoughnessMap) { fxRoughnessMap = n3; if (snowRoadMaterial != null) snowRoadMaterial.SetFloat("_Smoothness", n3 ? 1.0f : 0.15f); }

            bool n4 = GUILayout.Toggle(fxAmbientOcclusion, "4. Okluzja otoczenia (AO + SSAO)");
            if (n4 != fxAmbientOcclusion) { fxAmbientOcclusion = n4; if (snowRoadMaterial != null) snowRoadMaterial.SetFloat("_OcclusionStrength", n4 ? 0.85f : 0f); }

            bool n5 = GUILayout.Toggle(fxHdrSky, "5. Niebo HDR (Panorama RGBAHalf + IBL)");
            if (n5 != fxHdrSky) { fxHdrSky = n5; RenderSettings.skybox = n5 ? cachedSkybox : null; DynamicGI.UpdateEnvironment(); }

            bool n6 = GUILayout.Toggle(fxSoftShadows, "6. Miękkie cienie (Soft Shadows)");
            if (n6 != fxSoftShadows) { fxSoftShadows = n6; if (moonDirectionalLight != null) moonDirectionalLight.shadows = n6 ? LightShadows.Soft : LightShadows.None; }

            bool n7 = GUILayout.Toggle(fxPlanarReflections, "7. Odbicia planarne (lusterka + koleiny)");
            if (n7 != fxPlanarReflections) { fxPlanarReflections = n7; if (planarSystem != null) planarSystem.planarReflectionsEnabled = n7; }

            bool n8 = GUILayout.Toggle(fxSubsurfaceScattering, "8. Rozpraszanie podpowierzchniowe (SSS)");
            if (n8 != fxSubsurfaceScattering) { fxSubsurfaceScattering = n8; if (snowRoadMaterial != null) snowRoadMaterial.SetFloat("_SSSStrength", n8 ? 1.15f : 0f); }

            bool n9 = GUILayout.Toggle(fxParticles, "9. Cząsteczki (opad śniegu + pył spod kół)");
            if (n9 != fxParticles)
            {
                fxParticles = n9;
                if (snowfallParticles != null)
                {
                    if (n9) snowfallParticles.Play(); else snowfallParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }

            bool n10 = GUILayout.Toggle(fxVolumetricLight, "10. Światło wolumetryczne (reflektory + latarnie)");
            if (n10 != fxVolumetricLight)
            {
                fxVolumetricLight = n10;
                if (volumetricBeamsRoot != null)
                {
                    foreach (var go in volumetricBeamsRoot)
                        if (go != null) go.SetActive(n10);
                }
            }

            bool n11 = GUILayout.Toggle(fxMotionBlur, "11. Rozmycie ruchu (Motion Blur)");
            if (n11 != fxMotionBlur && globalVolume != null && globalVolume.profile.TryGet(out MotionBlur mb))
            {
                fxMotionBlur = n11;
                mb.active = n11;
            }

            bool n12 = GUILayout.Toggle(fxColorGrading, "12. Korekcja kolorów (ACES + Split Toning)");
            if (n12 != fxColorGrading && globalVolume != null)
            {
                fxColorGrading = n12;
                if (globalVolume.profile.TryGet(out Tonemapping tm)) tm.active = n12;
                if (globalVolume.profile.TryGet(out SplitToning st)) st.active = n12;
                if (globalVolume.profile.TryGet(out ColorAdjustments ca)) ca.active = n12;
            }

            GUILayout.EndArea();
        }
    }
}
