# Drift Master — BMW M5 F10 Winter Night Forest Drift

Zimowa, nocna gra o drifcie BMW M5 F10 po zaśnieżonej leśnej drodze w klimacie **RAVE34** (widok z dokładnego kokpitu, mroźna noc, gęsty ośnieżony las, zaspy na poboczach, porzucone zasypane auta przy drodze).

## Technologia i środowisko
- **Silnik:** Unity **6.3 LTS (`6000.3.31f1`)**, renderer **Universal Render Pipeline (URP / Forward+)**, Input System (`UnityEngine.InputSystem`, `activeInputHandler: 1`).
- **Scena główna:** `DriftGame/Assets/Scenes/WinterDriftNight.unity`
- **Generator sceny (1 kliknięcie w Unity):** górne menu **`DriftGame → 1. Build Winter Night BMW Drift Scene`** (`DriftGame/Assets/Editor/WinterDriftSceneBuilder.cs`).
- **Wydajność:** zoptymalizowane pod 60 FPS nawet na zintegrowanej karcie Intel UHD (`FrameRateLimiter.cs` blokuje 60 FPS, skompresowane tekstury lasu `512px`, `LODGroup`, naprzemienne odświeżanie lusterek planarnych). Na mocniejszej dedykowanej karcie GPU (RTX/RX) można łatwo podnieść rozdzielczości cieni, lusterek i zagęszczenie lasu.

---

## Jak uruchomić na nowym komputerze
1. Zainstaluj **Unity Hub** i edytor **Unity `6000.3.31f1` (6.3 LTS)**.
2. Sklonuj repozytorium:
   ```powershell
   git clone https://github.com/pawelhiszpanski/drift_master.git
   ```
3. W **Unity Hub** wybierz **Projects → Add → Add project from disk** i wskaż folder `drift_master/DriftGame` *(pierwsze uruchomienie odbuduje lokalny cache `Library/` w 1–2 minuty)*.
4. W Unity otwórz **`Assets → Scenes → WinterDriftNight`** i naciśnij **Play (▶)**.

### Sterowanie
- **`W / S / A / D`** (lub strzałki) — jazda, hamulec/wsteczny, skręt i kontra w drifcie
- **`Spacja`** — hamulec ręczny
- **`R`** (lub **`Enter`** po porażce) — powrót na drogę
- **`C`** — zmiana kamery (Kokpit / Maska / Kamera zza auta)
- **`Q / E`** — szybkie zerknięcie na boki z kokpitu, **`[ / ]`** — regulacja wysokości fotela
- **`L`** — światła reflektorów BMW + stożki wolumetryczne
- **`F1`** — panel podglądu i przełączania na żywo wszystkich **12 technik graficznych** + licznik FPS

---

## 12 zaimplementowanych technik graficznych (kluczowy wymóg projektu)

| # | Technika | Implementacja w projekcie |
|---|---|---|
| 1 | **Szum proceduralny** | `Assets/Scripts/Procedural/ProceduralNoise.cs` (Perlin, fBm, Ridged Multifractal, `SmoothRange`) — krzywizna 2,8 km leśnej pętli, zaspy, mapy PBR, nocne chmury oraz iskrzące kryształki śniegu i szum mgły w shaderach HLSL. |
| 2 | **Mapowanie wypukłości (Bump/Normal)** | `ProceduralTextureFactory.cs` + `stitches_nrm.png` + mapy normalnych drzew z `.glb` — koleiny śnieżne, kora, skóra Nappa i szwy kierownicy BMW. |
| 3 | **Mapa chropowatości (Roughness/Smoothness)** | Kanał alfa `SnowRoad_AlbedoSmoothness.png` (gładkie, wyślizgane lodowe koleiny vs matowy puch zasp) oraz materiały PBR wnętrza BMW (matowa deska vs satynowa skóra). |
| 4 | **Okluzja otoczenia (AO)** | Wypalona mapa AO w `SnowRoad_AO_SSS.png` + włączone `ScreenSpaceAmbientOcclusion` (SSAO) w `Assets/Settings/PC_Renderer.asset`. |
| 5 | **Niebo HDR** | Zmiennoprzecinkowa panorama `RGBAHalf` (`Assets/Generated/WinterNight_HDR_Panorama.asset`, `Skybox/Panoramic`) + `ReflectionProbe` na aucie. |
| 6 | **Miękkie cienie (Soft Shadows)** | Włączone `Soft Shadows` na `PC_RPAsset`, świetle księżyca oraz reflektorze BMW. |
| 7 | **Odbicia planarne** | `Assets/Scripts/Rendering/PlanarReflectionSystem.cs` + `Assets/Shaders/PlanarMirrorUnlit.shader` — działające w czasie rzeczywistym lusterko wsteczne i lewe boczne w kokpicie BMW (z projekcją Object-Space niezależną od UV) + odbicie planarne na oblodzonych koleinach drogi (`_PlanarReflectionTex` z macierzą ukośnego cięcia). |
| 8 | **Rozpraszanie podpowierzchniowe (SSS)** | `Assets/Shaders/WinterSnowSSS.shader` (śnieg i zaspy) oraz `Assets/Shaders/WinterFoliageCutoutSSS.shader` (gałęzie świerków z proceduralnymi czapami śniegu) — pełna obsługa URP 17.3 Forward+ (`_CLUSTER_LIGHT_LOOP`). |
| 9 | **Cząsteczki (Particles)** | `SnowfallFollowCamera.cs` (opad śniegu podążający przed maską) + tumany śniegu spod tylnych kół zależne od poślizgu i wjeżdżania w zaspy. |
| 10 | **Światło wolumetryczne** | `Assets/Shaders/VolumetricLightBeam.shader` — stożki ksenonów BMW i przydrożnych latarni z animowanym szumem 3D mgły i miękkim przecięciem głębi (`SampleSceneDepth`). |
| 11 | **Rozmycie ruchu (Motion Blur)** | `MotionBlur` w `Assets/Generated/WinterNightVolumeProfile.asset` w trybie **`CameraAndObjects`** + wektory ruchu obiektu na kokpicie BMW, dzięki czemu las rozmazuje się przy dużej prędkości, a **zegary BMW pozostają w 100% ostre**. |
| 12 | **Korekcja kolorów (Color Grading)** | `WinterNightVolumeProfile.asset`: `Tonemapping` (ACES), `ColorAdjustments`, zimny `WhiteBalance`, `SplitToning` (chłodne cienie vs ciepłe zegary/latarnie), `Bloom` (`threshold = 1.42`) i `Vignette`. |

---

## Co już zrobiliśmy i naprawiliśmy
1. **Model BMW M5 F10 (`Assets/Models/BMW_M5_F10/BMW_M5_F10.fbx`):**
   - Automatyczne wyrównanie do osi `+Z`, podpięcie 4 kół z piastami (`SteerPivot`/`SpinPivot`), tarczami i zaciskami hamulcowymi dokładnie w nadkolach.
   - Zrigowana kierownica obracająca się wokół pochylonej kolumny, działające wskazówki prędkościomierza i obrotomierza, działające 2 lusterka planarne, przezroczyste szyby.
   - Wyostrzenie tarcz zegarów z `512×512` do **`2048×2048`** (`BMW_Gauges_Sharp2K.png`, bez mipmap, bez `FXAA`, wyłączona odbijająca szybka przed zegarami) oraz skierowanie świateł stopu jako reflektory `Spot` do tyłu (usunięto czerwone przebijanie do kabiny przy hamowaniu).
2. **Fizyka RWD Winter Drift i zaspy (`BmwSnowDriftController.cs`, `WinterForestTrack.cs`, `ProceduralCarAudio.cs`):**
   - 4-punktowe zawieszenie raycastowe, progresywny model ślizgania na śniegu z naturalną kontrą przedniej osi (`counterSteerAssist`), 6-biegowa skrzynia + proceduralny dźwięk V8 i szumu śniegu.
   - Droga osadzona na gruncie (`y ≈ 0..1.5 m`) z metrowymi zaspami 3D na skraju drogi, które progresywnie wyhamowują auto przy zahaczeniu, a przy dużej prędkości pozwalają przebić zaspę i wylecieć w las (wywołując ekran porażki w stylu RAVE34 z `[R]` do resetu).
3. **Prawdziwe modele `.glb` lasu i zasypanych aut (`raw_models/snow/` → `Assets/Editor/GlbModelExtractor.cs`):**
   - Zintegrowano: `spruce_tree.glb` (drzewa hero pierwszego planu z `LODGroup`), 5 wariantów z `low_poly_winter_tree_pack.glb` (gęsty las), krzaki i suche drzewa z `snow_trees_pack_lowpoly.glb` oraz `abandoned_snow_carraw.glb` (zredukowane klasteryzacją 3D z 500 tys. do ~28 tys. trójkątów, 6 zasypanych aut na poboczach, pierwsze ~60 m po starcie).

## Pomysły na kolejne etapy (do zrobienia dalej)
- Minimalistyczny HUD w stylu RAVE34 (prędkość i bieg w lewym dolnym rogu, punkty driftu / combo / dystans u góry, licznik FPS).
- Ekran iDrive / telefon na desce ze strzałką najbliższego zakrętu.
- Dłonie kierowcy na kierownicy, wycieraczki / szron na szybie, dyndająca zawieszka pod lusterkiem.
- Dalsze strojenie czucia driftu i jakości grafiki (zwłaszcza jeśli drugi komputer ma dedykowane GPU).
