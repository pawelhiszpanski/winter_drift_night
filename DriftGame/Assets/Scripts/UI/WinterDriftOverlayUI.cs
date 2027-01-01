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
        private bool showPauseMenu;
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
        private ProceduralCarAudio carAudio;
        private BmwFrostAndBankScuffs frostAndScuffs;
        private BmwGamepadHaptics gamepadHaptics;
        private DriftGame.Environment.WinterAtmosphereAndClipZones clipZones;
        private DriftGame.Environment.SnowfallFollowCamera snowfallRig;
        private GUIStyle failureBoxStyle;
        private GUIStyle failureTitleStyle;
        private GUIStyle failureSubStyle;
        private GUIStyle hintStyle;
        private GUIStyle panelStyle;
        private GUIStyle pauseHeaderStyle;
        private GUIStyle pauseSectionStyle;
        private GUIStyle pauseKeyStyle;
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
                carAudio = car.GetComponent<ProceduralCarAudio>();
                frostAndScuffs = car.GetComponent<BmwFrostAndBankScuffs>();
                gamepadHaptics = car.GetComponent<BmwGamepadHaptics>();
                clipZones = car.GetComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
            }
            snowfallRig = FindFirstObjectByType<DriftGame.Environment.SnowfallFollowCamera>();
        }

        private void OnDestroy()
        {
            if (showPauseMenu)
                Time.timeScale = 1f;
        }

        private void SetPauseMenuOpen(bool open)
        {
            showPauseMenu = open;
            Time.timeScale = open ? 0f : 1f;
            if (!open) PlayerPrefs.Save();
        }

        private void Update()
        {
            if (Time.unscaledDeltaTime > 0.0001f)
                smoothedFps = Mathf.Lerp(smoothedFps, 1f / Time.unscaledDeltaTime, 0.08f);

            if (!showPauseMenu && startupHintTimer > 0f)
                startupHintTimer -= Time.deltaTime;

            var kb = Keyboard.current;
            var pad = Gamepad.current;
            if ((kb != null && kb.escapeKey.wasPressedThisFrame) || (pad != null && pad.startButton.wasPressedThisFrame))
                SetPauseMenuOpen(!showPauseMenu);

            if (kb != null && !showPauseMenu)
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

            pauseHeaderStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 21,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            pauseHeaderStyle.normal.textColor = new Color(0.95f, 0.97f, 1.0f);

            pauseSectionStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold
            };
            pauseSectionStyle.normal.textColor = new Color(1.0f, 0.62f, 0.22f);

            pauseKeyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12
            };
            pauseKeyStyle.normal.textColor = new Color(0.84f, 0.89f, 0.96f);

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
                    "W/S/A/D — Drift | P — Zapłon V8 | V/B — Wycieraczki | T/G — Szyby | L — Światła | H/,/. — Kierunki | U — HUD | K — Drift-Look | J — Strefy | ESC — Menu",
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
                if (carAudio == null) carAudio = car.GetComponent<ProceduralCarAudio>();
                if (frostAndScuffs == null) frostAndScuffs = car.GetComponent<BmwFrostAndBankScuffs>();
                if (gamepadHaptics == null) gamepadHaptics = car.GetComponent<BmwGamepadHaptics>();
                if (clipZones == null) clipZones = car.GetComponent<DriftGame.Environment.WinterAtmosphereAndClipZones>();
            }
            if (snowfallRig == null) snowfallRig = FindFirstObjectByType<DriftGame.Environment.SnowfallFollowCamera>();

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

            if (showPauseMenu)
            {
                DrawPauseSettingsMenu();
            }
            else if (showEffectsInspector)
            {
                DrawEffectsInspector();
            }
        }

        private void DrawPauseSettingsMenu()
        {
            // Soft dark dim backdrop over the paused winter forest scene
            Color prevCol = GUI.color;
            GUI.color = new Color(0.01f, 0.02f, 0.05f, 0.62f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = prevCol;

            float w = Mathf.Min(710f, Screen.width - 40f);
            float h = Mathf.Min(610f, Screen.height - 32f);
            Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.04f, 0.06f, 0.10f, 0.96f);
            GUI.Box(r, GUIContent.none, panelStyle);
            GUI.backgroundColor = prevBg;

            GUILayout.BeginArea(new Rect(r.x + 22f, r.y + 16f, r.width - 44f, r.height - 32f));
            GUILayout.Label("BMW M5 F10 WINTER DRIFT  —  MENU PAUZY", pauseHeaderStyle);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();

            // LEFT COLUMN: Live Audio, Steering, Weather & Car Controls
            GUILayout.BeginVertical(GUILayout.Width(r.width * 0.54f - 28f));

            GUILayout.Label("DŹWIĘK I STEROWANIE", pauseSectionStyle);
            if (carAudio != null)
            {
                GUILayout.Label($"Głośność silnika V8: {Mathf.RoundToInt(carAudio.engineVolumeScale * 100f)}%", pauseKeyStyle);
                float newEng = GUILayout.HorizontalSlider(carAudio.engineVolumeScale, 0f, 1.5f);
                if (Mathf.Abs(newEng - carAudio.engineVolumeScale) > 0.001f)
                {
                    carAudio.engineVolumeScale = newEng;
                    PlayerPrefs.SetFloat("BMW_WinterDrift_EngVol", newEng);
                }

                GUILayout.Label($"Głośność otoczenia / śniegu: {Mathf.RoundToInt(carAudio.ambientVolumeScale * 100f)}%", pauseKeyStyle);
                float newAmb = GUILayout.HorizontalSlider(carAudio.ambientVolumeScale, 0f, 1.5f);
                if (Mathf.Abs(newAmb - carAudio.ambientVolumeScale) > 0.001f)
                {
                    carAudio.ambientVolumeScale = newAmb;
                    PlayerPrefs.SetFloat("BMW_WinterDrift_AmbVol", newAmb);
                }
            }

            if (car != null)
            {
                GUILayout.Label($"Czułość kierownicy / gałki: {car.steeringSensitivity:0.00}×", pauseKeyStyle);
                float newSens = GUILayout.HorizontalSlider(car.steeringSensitivity, 0.55f, 1.65f);
                if (Mathf.Abs(newSens - car.steeringSensitivity) > 0.001f)
                {
                    car.steeringSensitivity = newSens;
                    PlayerPrefs.SetFloat("BMW_WinterDrift_SteerSens", newSens);
                }
            }

            if (gamepadHaptics != null)
            {
                string padInfo = gamepadHaptics.IsPadConnected ? gamepadHaptics.ConnectedPadName : "nie wykryto";
                GUILayout.Label($"Wibracje pada ({padInfo}): {Mathf.RoundToInt(gamepadHaptics.rumbleStrength * 100f)}%", pauseKeyStyle);
                float newRumble = GUILayout.HorizontalSlider(gamepadHaptics.rumbleStrength, 0f, 1.5f);
                if (Mathf.Abs(newRumble - gamepadHaptics.rumbleStrength) > 0.001f)
                {
                    gamepadHaptics.rumbleStrength = newRumble;
                    PlayerPrefs.SetFloat("BMW_WinterDrift_Rumble", newRumble);
                }
            }

            GUILayout.Space(8f);
            GUILayout.Label("USTAWIENIA JAZDY I AUTA", pauseSectionStyle);

            if (car != null)
            {
                string transLabel = car.manualTransmission ? "Skrzynia: MANUALNA (Z / X)" : "Skrzynia: AUTOMAT M-DCT";
                if (GUILayout.Button(transLabel, GUILayout.Height(26f)))
                    car.manualTransmission = !car.manualTransmission;

                string ignLabel = car.EngineRunning ? "Zapłon V8: URUCHOMIONY  (Kliknij, aby zgasić)" : "Zapłon V8: WYŁĄCZONY  (Kliknij, aby odpalić)";
                if (GUILayout.Button(ignLabel, GUILayout.Height(26f)))
                {
                    SetPauseMenuOpen(false);
                    car.ToggleEngineIgnition();
                }
            }

            if (cockpit != null)
            {
                string dlLabel = cockpit.driftLookEnabled ? "Kamera Drift Look-to-Apex [K]: WŁĄCZONA" : "Kamera Drift Look-to-Apex [K]: WYŁĄCZONA";
                if (GUILayout.Button(dlLabel, GUILayout.Height(26f)))
                    cockpit.driftLookEnabled = !cockpit.driftLookEnabled;
            }

            if (mViewHud != null)
            {
                string hudLabel = mViewHud.hudVisible ? "Head-Up Display M-View [U]: WŁĄCZONY" : "Head-Up Display M-View [U]: WYŁĄCZONY";
                if (GUILayout.Button(hudLabel, GUILayout.Height(26f)))
                    mViewHud.hudVisible = !mViewHud.hudVisible;
            }

            if (clipZones != null)
            {
                string czLabel = clipZones.clippingZonesEnabled ? "Strefy Clipping Zones [J]: WŁĄCZONE" : "Strefy Clipping Zones [J]: WYŁĄCZONE";
                if (GUILayout.Button(czLabel, GUILayout.Height(26f)))
                    clipZones.SetClippingZonesEnabled(!clipZones.clippingZonesEnabled);
            }

            GUILayout.Space(8f);
            GUILayout.Label("POGODA I ZIMA", pauseSectionStyle);
            if (snowfallRig != null)
            {
                GUILayout.BeginHorizontal();
                string[] wNames = { "Lekki śnieg", "Normalny", "Zamieć" };
                for (int wi = 0; wi < 3; wi++)
                {
                    bool active = snowfallRig.weatherPreset == wi;
                    Color prevB = GUI.backgroundColor;
                    if (active) GUI.backgroundColor = new Color(0.95f, 0.52f, 0.14f, 1f);
                    if (GUILayout.Button(wNames[wi], GUILayout.Height(26f)))
                    {
                        snowfallRig.weatherPreset = wi;
                        if (frostAndScuffs != null)
                            frostAndScuffs.weatherIntensityMultiplier = wi == 0 ? 0.45f : (wi == 2 ? 1.85f : 1.0f);
                    }
                    GUI.backgroundColor = prevB;
                }
                GUILayout.EndHorizontal();
            }

            if (frostAndScuffs != null)
            {
                int frostPct = Mathf.RoundToInt(frostAndScuffs.FrostAmount * 100f);
                if (GUILayout.Button($"Otrzep szron i śnieg z karoserii ({frostPct}%)", GUILayout.Height(26f)))
                    frostAndScuffs.ShakeOffSnow();
            }

            GUILayout.EndVertical();

            GUILayout.Space(18f);

            // RIGHT COLUMN: Clean Controls Cheatsheet
            GUILayout.BeginVertical();
            GUILayout.Label("SKRÓTY KLAWISZOWE", pauseSectionStyle);
            GUILayout.Label("W / S / A / D  —  Gaz / Hamulec / Skręt", pauseKeyStyle);
            GUILayout.Label("Spacja  —  Hamulec ręczny", pauseKeyStyle);
            GUILayout.Label("Lewy Shift  —  Sprzęgło (Clutch Kick)", pauseKeyStyle);
            GUILayout.Label("P  —  Zapłon / Zimny start V8", pauseKeyStyle);
            GUILayout.Label("M  —  Automat / Manual (Z / X biegi)", pauseKeyStyle);
            GUILayout.Label("L  —  Światła (Mijania / Długie / Wył.)", pauseKeyStyle);
            GUILayout.Label("H / , / .  —  Awaryjne / Kierunkowskazy", pauseKeyStyle);
            GUILayout.Label("V / B  —  Tryb / Wyłącz wycieraczki", pauseKeyStyle);
            GUILayout.Label("T / G (trzymaj)  —  Szyby w górę / dół", pauseKeyStyle);
            GUILayout.Label("I  —  Jasność podświetlenia kokpitu", pauseKeyStyle);
            GUILayout.Label("U  —  Włącz / Ukryj M-View HUD", pauseKeyStyle);
            GUILayout.Label("K  —  Kamera Drift Look-to-Apex", pauseKeyStyle);
            GUILayout.Label("J  —  Strefy Clipping Zones", pauseKeyStyle);
            GUILayout.Label("LPM (trzymaj)  —  Rozglądanie myszą", pauseKeyStyle);
            GUILayout.Label("C  —  Kamera (Kokpit / Maska / Zewn.)", pauseKeyStyle);
            GUILayout.Label("TAB  —  Panel wyniku i czasu", pauseKeyStyle);
            GUILayout.Label("R  —  Powrót na drogę  |  F1 — 12 efektów", pauseKeyStyle);
            GUILayout.Space(8f);
            GUILayout.Label("PAD (XBOX / DUALSENSE)", pauseSectionStyle);
            GUILayout.Label("RT / LT  —  Płynny gaz / Hamulec i wsteczny", pauseKeyStyle);
            GUILayout.Label("Lewa / Prawa gałka  —  Skręt / Rozglądanie", pauseKeyStyle);
            GUILayout.Label("A (×) / LB (L1)  —  Ręczny / Clutch Kick", pauseKeyStyle);
            GUILayout.Label("X / RB  —  Bieg niżej / wyżej (Manual)", pauseKeyStyle);
            GUILayout.Label("Y (△) / D-Pad  —  Kamera / Światła i kierunki", pauseKeyStyle);
            GUILayout.Label("L3 / R3 / Start  —  Wycieraczki / V8 / Menu", pauseKeyStyle);
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("WZNÓW JAZDĘ  [ESC]", GUILayout.Height(36f)))
                SetPauseMenuOpen(false);
            if (car != null && GUILayout.Button("POWRÓT NA TRASĘ  [R]", GUILayout.Height(36f), GUILayout.Width(200f)))
            {
                SetPauseMenuOpen(false);
                car.RespawnOnTrack();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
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
