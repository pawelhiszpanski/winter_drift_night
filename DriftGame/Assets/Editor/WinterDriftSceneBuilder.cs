using System.Collections.Generic;
using System.IO;
using DriftGame.Core;
using DriftGame.Environment;
using DriftGame.Procedural;
using DriftGame.Rendering;
using DriftGame.UI;
using DriftGame.Vehicle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Editor
{
    /// <summary>
    /// One-click automated scene builder creating the complete playable Winter Night BMW M5 F10
    /// Forest Drift scene with all 12 required graphics techniques pre-configured and optimized
    /// for Intel UHD Graphics in Unity 6.3 LTS URP.
    /// </summary>
    public static class WinterDriftSceneBuilder
    {
        private const string GeneratedFolder = "Assets/Generated";
        private const string CarMaterialsFolder = "Assets/Generated/BMW_Materials";
        private const string BmwFbxPath = "Assets/Models/BMW_M5_F10/BMW_M5_F10.fbx";
        private const string BmwTexFolder = "Assets/Models/BMW_M5_F10/Textures";
        private const string OutputScenePath = "Assets/Scenes/WinterDriftNight.unity";

        [MenuItem("DriftGame/1. Build Winter Night BMW Drift Scene", priority = 1)]
        public static void BuildCompleteWinterDriftScene()
        {
            try
            {
                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Przygotowywanie folderów i importerów modelu BMW...", 0.08f);
                EnsureFolders();
                ConfigureBmwImporters();

                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Generowanie proceduralnych map PBR i nocnego nieba HDR...", 0.22f);
                GeneratedAssets assets = GenerateAllProceduralAssets();

                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Tworzenie nowej sceny nocnego lasu...", 0.38f);
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                ConfigureUrpPipelineForLaptop();

                // 1. Lighting, HDR Skybox, Soft Shadows & Global Post-Processing Volume
                Vector3 moonDir = new Vector3(-0.38f, 0.34f, 0.86f).normalized;
                Light moonLight = CreateMoonDirectionalLight(moonDir);
                ConfigureEnvironmentAndHdrSky(assets.NightHdrSkyboxMat, moonLight);
                Volume globalVolume = CreateGlobalPostProcessingVolume();

                // 2. Procedural 2.8 km Winter Road, Sculpted 3D Snowbanks (Zaspy), Forest, Posts & Streetlamps
                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Generowanie zaśnieżonej trasy, zasp i lasu świerkowego...", 0.56f);
                var volumetricObjects = new List<GameObject>();
                WinterForestTrack track = BuildWinterTrackAndForest(assets, volumetricObjects);

                // 3. BMW M5 F10 Vehicle, RWD Snow Drift Physics, Cockpit Rig, Headlights & Mirrors
                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Konfiguracja BMW M5 F10, kokpitu, lusterek i fizyki driftu...", 0.78f);
                BmwBuildResult bmw = BuildBmwVehicle(track, assets, volumetricObjects);

                // 4. Falling Snow Particle System & Planar Reflection Manager & Overlay UI
                EditorUtility.DisplayProgressBar("BMW Winter Drift Builder", "Dodawanie śniegu, odbić planarnych i interfejsu...", 0.90f);
                ParticleSystem snowfall = CreateAmbientSnowfall(bmw.CarController.transform, bmw.Rigidbody, assets.SnowParticleMat);

                var systemsGo = new GameObject("DriftGame_Systems");
                systemsGo.AddComponent<FrameRateLimiter>();

                var planar = systemsGo.AddComponent<PlanarReflectionSystem>();
                planar.mainCamera = bmw.MainCamera;
                planar.carTransform = bmw.CarController.transform;
                planar.centerMirrorCamera = bmw.CenterMirrorCam;
                planar.centerMirrorPlane = bmw.CenterMirrorAnchor;
                planar.leftMirrorCamera = bmw.LeftMirrorCam;
                planar.leftMirrorPlane = bmw.LeftMirrorAnchor;
                planar.roadPlanarCamera = bmw.RoadPlanarCam;
                planar.snowRoadMaterial = assets.SnowRoadMat;
                planar.centerMirrorMaterial = assets.CenterMirrorMat;
                planar.leftMirrorMaterial = assets.LeftMirrorMat;
                planar.roadPlanarIntensity = 0.42f;

                var ui = systemsGo.AddComponent<WinterDriftOverlayUI>();
                ui.car = bmw.CarController;
                ui.planarSystem = planar;
                ui.globalVolume = globalVolume;
                ui.snowRoadMaterial = assets.SnowRoadMat;
                ui.snowfallParticles = snowfall;
                ui.volumetricBeamsRoot = volumetricObjects.ToArray();
                ui.moonDirectionalLight = moonLight;

                // Realtime / Baked Reflection Probe on the car for crisp HDR sky glint on hood & glass
                CreateCarEnvironmentProbe(bmw.CarController.transform);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, OutputScenePath);
                RegisterSceneInBuildSettings(OutputScenePath);
                AssetDatabase.SaveAssets();

                Selection.activeGameObject = bmw.CarController.gameObject;
                if (SceneView.lastActiveSceneView != null)
                {
                    SceneView.lastActiveSceneView.LookAt(
                        bmw.CarController.transform.position + Vector3.up * 1.1f,
                        Quaternion.LookRotation(bmw.CarController.transform.forward - Vector3.up * 0.18f),
                        6.5f);
                }

                Debug.Log("[BMW Winter Drift] Scena 'WinterDriftNight' zbudowana pomyślnie! Naciśnij PLAY, aby jechać.");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private struct GeneratedAssets
        {
            public Material SnowRoadMat;
            public Material PineFoliageMat;
            public Material PineBarkMat;
            public Material VolumetricHeadlightMat;
            public Material VolumetricLampMat;
            public Material CenterMirrorMat;
            public Material LeftMirrorMat;
            public Material SnowParticleMat;
            public Material NightHdrSkyboxMat;
            public Material PostWhiteMat;
            public Material PostRedReflectorMat;
            public Material LampPoleMat;
            public Material LampBulbEmissiveMat;
            public Texture2D LeatherMicroNormal;
            public Texture2D SharpGauges2K;
            public Mesh VolumetricConeMesh;

            // Real extracted & optimized GLB winter nature & roadside props
            public Mesh HeroSpruceBarkMesh;
            public Mesh HeroSpruceFoliageMesh;
            public Material HeroSpruceBarkMat;
            public Material HeroSpruceFoliageMat;

            public Mesh[] WinterPackTreeMeshes;
            public Material WinterPackFoliageMat;

            public Mesh SnowBushMesh;
            public Material SnowBushMat;
            public Mesh DeadWinterTreeMesh;
            public Material DeadWinterTreeMat;

            public Mesh AbandonedSnowCarMesh;
            public Material AbandonedSnowCarMat;
        }

        private struct BmwBuildResult
        {
            public BmwSnowDriftController CarController;
            public Rigidbody Rigidbody;
            public Camera MainCamera;
            public Camera CenterMirrorCam;
            public Transform CenterMirrorAnchor;
            public Camera LeftMirrorCam;
            public Transform LeftMirrorAnchor;
            public Camera RoadPlanarCam;
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
            if (!AssetDatabase.IsValidFolder(GeneratedFolder)) AssetDatabase.CreateFolder("Assets", "Generated");
            if (!AssetDatabase.IsValidFolder(CarMaterialsFolder)) AssetDatabase.CreateFolder(GeneratedFolder, "BMW_Materials");
        }

        private static void ConfigureBmwImporters()
        {
            AssetDatabase.Refresh();

            string stitchesPath = $"{BmwTexFolder}/stitches_nrm.png";
            if (AssetImporter.GetAtPath(stitchesPath) is TextureImporter stitchImp && stitchImp.textureType != TextureImporterType.NormalMap)
            {
                stitchImp.textureType = TextureImporterType.NormalMap;
                stitchImp.SaveAndReimport();
            }

            // Ensure interior_lod0.png is readable & crisp so we can generate the 2048x2048 sharpened gauge cluster texture
            string interiorPath = $"{BmwTexFolder}/interior_lod0.png";
            if (AssetImporter.GetAtPath(interiorPath) is TextureImporter intImp)
            {
                bool intDirty = false;
                if (!intImp.isReadable) { intImp.isReadable = true; intDirty = true; }
                if (intImp.textureCompression != TextureImporterCompression.Uncompressed) { intImp.textureCompression = TextureImporterCompression.Uncompressed; intDirty = true; }
                if (intImp.anisoLevel < 16) { intImp.anisoLevel = 16; intDirty = true; }
                if (intDirty) intImp.SaveAndReimport();
            }

            if (AssetImporter.GetAtPath(BmwFbxPath) is ModelImporter modelImp)
            {
                bool dirty = false;
                if (!modelImp.isReadable) { modelImp.isReadable = true; dirty = true; }
                if (modelImp.animationType != ModelImporterAnimationType.None) { modelImp.animationType = ModelImporterAnimationType.None; dirty = true; }
                if (dirty) modelImp.SaveAndReimport();
            }
        }

        private static void ConfigureUrpPipelineForLaptop()
        {
            var urp = UniversalRenderPipeline.asset;
            if (urp == null) return;

            urp.supportsHDR = true;
            urp.supportsCameraDepthTexture = true;
            urp.shadowDistance = 68f;
            urp.shadowCascadeCount = 2; // 2 cascades instead of 4 saves huge shadow draw calls on Intel UHD!
            urp.msaaSampleCount = 2;
            EditorUtility.SetDirty(urp);

            // Tune SSAO on PC_Renderer for crisp cockpit occlusion at half-resolution (Intel UHD sweet spot)
            var pcRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>("Assets/Settings/PC_Renderer.asset");
            if (pcRenderer != null)
            {
                foreach (var feature in pcRenderer.rendererFeatures)
                {
                    if (feature != null && feature.name.Contains("AmbientOcclusion"))
                    {
                        feature.SetActive(true);
                        var so = new SerializedObject(feature);
                        var settings = so.FindProperty("m_Settings");
                        if (settings != null)
                        {
                            var downsample = settings.FindPropertyRelative("Downsample");
                            var intensity = settings.FindPropertyRelative("Intensity");
                            var radius = settings.FindPropertyRelative("Radius");
                            if (downsample != null) downsample.boolValue = true;
                            if (intensity != null) intensity.floatValue = 0.72f;
                            if (radius != null) radius.floatValue = 0.34f;
                            so.ApplyModifiedPropertiesWithoutUndo();
                        }
                        EditorUtility.SetDirty(feature);
                    }
                }
                EditorUtility.SetDirty(pcRenderer);
            }
        }

        private static GeneratedAssets GenerateAllProceduralAssets()
        {
            var roadSet = ProceduralTextureFactory.CreateSnowRoadPbrSet(512);
            Texture2D roadAlbedo = SavePngTexture(roadSet.AlbedoSmoothness, $"{GeneratedFolder}/SnowRoad_AlbedoSmoothness.png", isNormal: false, sRGB: true);
            Texture2D roadNormal = SavePngTexture(roadSet.NormalMap, $"{GeneratedFolder}/SnowRoad_Normal.png", isNormal: true, sRGB: false);
            Texture2D roadAoSss = SavePngTexture(roadSet.OcclusionMap, $"{GeneratedFolder}/SnowRoad_AO_SSS.png", isNormal: false, sRGB: false);

            Texture2D leatherNrmRaw = ProceduralTextureFactory.CreateLeatherMicroNormalMap(256);
            Texture2D leatherNormal = SavePngTexture(leatherNrmRaw, $"{GeneratedFolder}/BMW_LeatherMicroNormal.png", isNormal: true, sRGB: false);

            // Generate 2048x2048 Bicubic + Unsharp-Mask high-clarity BMW M5 F10 gauge dial texture (no mipmap blur!)
            Texture2D rawInteriorTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/interior_lod0.png");
            Texture2D sharpGaugesRaw = ProceduralTextureFactory.CreateSharpenedBmwGaugeTexture(rawInteriorTex, 2048);
            Texture2D sharpGauges2K = sharpGaugesRaw != null
                ? SaveCrispUiOrGaugeTexture(sharpGaugesRaw, $"{GeneratedFolder}/BMW_Gauges_Sharp2K.png")
                : rawInteriorTex;

            Texture2D snowSpriteRaw = ProceduralTextureFactory.CreateSnowParticleSprite(64);
            Texture2D snowSprite = SavePngTexture(snowSpriteRaw, $"{GeneratedFolder}/SnowParticle_SoftBokeh.png", isNormal: false, sRGB: true, alphaIsTransparency: true);

            // True RGBAHalf HDR Night Sky asset
            Vector3 moonDir = new Vector3(-0.38f, 0.34f, 0.86f).normalized;
            Texture2D hdrSkyTex = ProceduralTextureFactory.CreateNightWinterHdrSky(1024, 512, moonDir);
            string hdrSkyPath = $"{GeneratedFolder}/WinterNight_HDR_Panorama.asset";
            CreateOrReplaceAsset(hdrSkyTex, hdrSkyPath);

            Shader snowSssShader = Shader.Find("DriftGame/WinterSnowSSS");
            Shader volBeamShader = Shader.Find("DriftGame/VolumetricLightBeam");
            Shader mirrorShader = Shader.Find("DriftGame/PlanarMirrorUnlit");
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader skyPano = Shader.Find("Skybox/Panoramic");
            Shader particleUnlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");

            // Snow Road + Snowbanks SSS PBR Material
            var roadMat = new Material(snowSssShader) { name = "SnowRoad_SSS" };
            roadMat.SetTexture("_BaseMap", roadAlbedo);
            roadMat.SetTexture("_BumpMap", roadNormal);
            roadMat.SetFloat("_BumpScale", 1.18f);
            roadMat.SetTexture("_OcclusionMap", roadAoSss);
            roadMat.SetFloat("_OcclusionStrength", 0.88f);
            roadMat.SetFloat("_Smoothness", 1.0f);
            roadMat.SetColor("_SSSColor", new Color(0.30f, 0.56f, 0.88f, 1f));
            roadMat.SetFloat("_SSSStrength", 1.15f);
            roadMat.SetFloat("_SparkleStrength", 0.55f);
            roadMat.SetFloat("_PlanarReflectionIntensity", 0.42f);
            roadMat.enableInstancing = true;
            CreateOrReplaceAsset(roadMat, $"{GeneratedFolder}/SnowRoad_SSS.mat");

            // Snow-laden Spruce Foliage SSS Material
            var foliageMat = new Material(snowSssShader) { name = "SnowPineFoliage_SSS" };
            foliageMat.SetTexture("_BaseMap", roadAlbedo);
            foliageMat.SetTextureScale("_BaseMap", new Vector2(2.5f, 2.5f));
            foliageMat.SetColor("_BaseColor", new Color(0.46f, 0.56f, 0.54f, 1f));
            foliageMat.SetTexture("_BumpMap", roadNormal);
            foliageMat.SetFloat("_BumpScale", 0.85f);
            foliageMat.SetTexture("_OcclusionMap", roadAoSss);
            foliageMat.SetFloat("_Smoothness", 0.22f);
            foliageMat.SetColor("_SSSColor", new Color(0.24f, 0.62f, 0.52f, 1f));
            foliageMat.SetFloat("_SSSStrength", 1.45f);
            foliageMat.SetFloat("_SparkleStrength", 0.25f);
            foliageMat.SetFloat("_PlanarReflectionIntensity", 0f);
            foliageMat.enableInstancing = true;
            CreateOrReplaceAsset(foliageMat, $"{GeneratedFolder}/SnowPineFoliage_SSS.mat");

            // Pine Bark Material
            var barkMat = new Material(urpLit) { name = "PineBark_PBR" };
            barkMat.SetColor("_BaseColor", new Color(0.16f, 0.12f, 0.10f, 1f));
            barkMat.SetTexture("_BumpMap", roadNormal);
            barkMat.EnableKeyword("_NORMALMAP");
            barkMat.SetFloat("_BumpScale", 1.3f);
            barkMat.SetFloat("_Smoothness", 0.15f);
            barkMat.enableInstancing = true;
            CreateOrReplaceAsset(barkMat, $"{GeneratedFolder}/PineBark_PBR.mat");

            // Volumetric Headlight & Streetlamp Beam Materials
            var volHeadMat = new Material(volBeamShader) { name = "VolumetricHeadlight" };
            volHeadMat.SetColor("_BeamColor", new Color(0.95f, 1.12f, 1.45f, 0.20f));
            volHeadMat.SetFloat("_Intensity", 1.05f);
            volHeadMat.SetFloat("_FresnelPower", 2.1f);
            volHeadMat.SetFloat("_DepthFade", 1.6f);
            volHeadMat.SetFloat("_NearCameraFade", 1.4f);
            CreateOrReplaceAsset(volHeadMat, $"{GeneratedFolder}/VolumetricHeadlight.mat");

            var volLampMat = new Material(volBeamShader) { name = "VolumetricStreetlamp" };
            volLampMat.SetColor("_BeamColor", new Color(1.25f, 0.96f, 0.64f, 0.16f));
            volLampMat.SetFloat("_Intensity", 0.95f);
            volLampMat.SetFloat("_FresnelPower", 1.9f);
            volLampMat.SetFloat("_DepthFade", 2.2f);
            volLampMat.SetFloat("_NearCameraFade", 2.0f);
            volLampMat.enableInstancing = true;
            CreateOrReplaceAsset(volLampMat, $"{GeneratedFolder}/VolumetricStreetlamp.mat");

            // Planar Mirror Materials
            var centerMirrorMat = new Material(mirrorShader) { name = "CenterMirror_Planar" };
            CreateOrReplaceAsset(centerMirrorMat, $"{GeneratedFolder}/CenterMirror_Planar.mat");

            var leftMirrorMat = new Material(mirrorShader) { name = "LeftMirror_Planar" };
            CreateOrReplaceAsset(leftMirrorMat, $"{GeneratedFolder}/LeftMirror_Planar.mat");

            // Snow Particle Material
            var snowPartMat = new Material(particleUnlit) { name = "SnowParticle_Mat" };
            snowPartMat.SetTexture("_BaseMap", snowSprite);
            snowPartMat.SetColor("_BaseColor", new Color(0.86f, 0.91f, 1.0f, 0.72f));
            ConfigureMaterialTransparent(snowPartMat);
            CreateOrReplaceAsset(snowPartMat, $"{GeneratedFolder}/SnowParticle_Mat.mat");

            // HDR Panoramic Skybox Material
            var skyMat = new Material(skyPano) { name = "WinterNight_HDR_Skybox" };
            skyMat.SetTexture("_MainTex", hdrSkyTex);
            skyMat.SetColor("_Tint", new Color(0.45f, 0.50f, 0.58f, 1f));
            skyMat.SetFloat("_Exposure", 0.85f);
            CreateOrReplaceAsset(skyMat, $"{GeneratedFolder}/WinterNight_HDR_Skybox.mat");

            // Roadside Posts & Streetlamp Materials
            var postWhite = new Material(urpLit) { name = "PostWhite_PBR", enableInstancing = true };
            postWhite.SetColor("_BaseColor", new Color(0.85f, 0.87f, 0.90f, 1f));
            postWhite.SetFloat("_Smoothness", 0.45f);
            CreateOrReplaceAsset(postWhite, $"{GeneratedFolder}/PostWhite_PBR.mat");

            var postRed = new Material(urpLit) { name = "PostRedReflector_PBR", enableInstancing = true };
            postRed.SetColor("_BaseColor", new Color(0.95f, 0.14f, 0.10f, 1f));
            postRed.EnableKeyword("_EMISSION");
            postRed.SetColor("_EmissionColor", new Color(1.65f, 0.22f, 0.12f, 1f));
            postRed.SetFloat("_Smoothness", 0.85f);
            CreateOrReplaceAsset(postRed, $"{GeneratedFolder}/PostRedReflector_PBR.mat");

            var poleMat = new Material(urpLit) { name = "StreetlampPole_PBR", enableInstancing = true };
            poleMat.SetColor("_BaseColor", new Color(0.22f, 0.24f, 0.27f, 1f));
            poleMat.SetFloat("_Metallic", 0.7f);
            poleMat.SetFloat("_Smoothness", 0.45f);
            CreateOrReplaceAsset(poleMat, $"{GeneratedFolder}/StreetlampPole_PBR.mat");

            var bulbMat = new Material(urpLit) { name = "StreetlampBulb_HDR", enableInstancing = true };
            bulbMat.SetColor("_BaseColor", new Color(1f, 0.85f, 0.65f, 1f));
            bulbMat.EnableKeyword("_EMISSION");
            bulbMat.SetColor("_EmissionColor", new Color(4.2f, 3.1f, 1.9f, 1f));
            CreateOrReplaceAsset(bulbMat, $"{GeneratedFolder}/StreetlampBulb_HDR.mat");

            Mesh coneMesh = BuildVolumetricConeMesh(22, 0.11f, 4.2f, 24f);
            CreateOrReplaceAsset(coneMesh, $"{GeneratedFolder}/VolumetricConeMesh.asset");

            var result = new GeneratedAssets
            {
                SnowRoadMat = roadMat,
                PineFoliageMat = foliageMat,
                PineBarkMat = barkMat,
                VolumetricHeadlightMat = volHeadMat,
                VolumetricLampMat = volLampMat,
                CenterMirrorMat = centerMirrorMat,
                LeftMirrorMat = leftMirrorMat,
                SnowParticleMat = snowPartMat,
                NightHdrSkyboxMat = skyMat,
                PostWhiteMat = postWhite,
                PostRedReflectorMat = postRed,
                LampPoleMat = poleMat,
                LampBulbEmissiveMat = bulbMat,
                LeatherMicroNormal = leatherNormal,
                SharpGauges2K = sharpGauges2K,
                VolumetricConeMesh = coneMesh
            };

            ExtractAndOptimizeSnowGlbAssets(ref result);
            AssetDatabase.SaveAssets();
            return result;
        }

        private static Light CreateMoonDirectionalLight(Vector3 moonDirection)
        {
            var go = new GameObject("Moon_DirectionalLight");
            go.transform.rotation = Quaternion.LookRotation(-moonDirection, Vector3.up);

            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(0.58f, 0.72f, 0.95f);
            light.intensity = 0.24f;
            light.shadows = LightShadows.Soft; // [Requirement #6: Miekkie cienie]
            light.shadowStrength = 0.82f;

            var urpLight = go.AddComponent<UniversalAdditionalLightData>();
            urpLight.usePipelineSettings = true;
            return light;
        }

        private static void ConfigureEnvironmentAndHdrSky(Material hdrSkybox, Light moonLight)
        {
            RenderSettings.skybox = hdrSkybox;
            RenderSettings.sun = moonLight;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.038f, 0.055f, 0.092f);
            RenderSettings.ambientEquatorColor = new Color(0.025f, 0.036f, 0.060f);
            RenderSettings.ambientGroundColor = new Color(0.015f, 0.020f, 0.032f);

            // Deep winter night mist blending distant trees seamlessly like RAVE34
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.016f, 0.024f, 0.040f, 1f);
            RenderSettings.fogDensity = 0.0185f;
        }

        private static Volume CreateGlobalPostProcessingVolume()
        {
            string profilePath = $"{GeneratedFolder}/WinterNightVolumeProfile.asset";
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "WinterNightVolumeProfile";
            CreateOrReplaceAsset(profile, profilePath);

            // [Requirement #12: Korekcja kolorow — ACES Tonemapping + ColorAdjustments + WhiteBalance + SplitToning]
            var tonemapping = AddSavedVolumeOverride<Tonemapping>(profile);
            tonemapping.mode.overrideState = true;
            tonemapping.mode.value = TonemappingMode.ACES;

            var colorAdj = AddSavedVolumeOverride<ColorAdjustments>(profile);
            colorAdj.postExposure.overrideState = true;
            colorAdj.postExposure.value = 0.26f;
            colorAdj.contrast.overrideState = true;
            colorAdj.contrast.value = 17f;
            colorAdj.saturation.overrideState = true;
            colorAdj.saturation.value = -7f;

            var wb = AddSavedVolumeOverride<WhiteBalance>(profile);
            wb.temperature.overrideState = true;
            wb.temperature.value = -13f;
            wb.tint.overrideState = true;
            wb.tint.value = 2f;

            var split = AddSavedVolumeOverride<SplitToning>(profile);
            split.shadows.overrideState = true;
            split.shadows.value = new Color(0.39f, 0.47f, 0.62f, 1f); // Cold arctic night shadows
            split.highlights.overrideState = true;
            split.highlights.value = new Color(0.95f, 0.86f, 0.72f, 1f); // Warm headlights & BMW amber gauges
            split.balance.overrideState = true;
            split.balance.value = -14f;

            var bloom = AddSavedVolumeOverride<Bloom>(profile);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.42f; // High threshold so crisp gauge numbers never smear with bloom!
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.52f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.68f;
            bloom.downscale.overrideState = true;
            bloom.downscale.value = BloomDownscaleMode.Half;

            // [Requirement #11: Rozmycie ruchu — CameraAndObjects so moving BMW cockpit gauges have ZERO motion blur!]
            var mb = AddSavedVolumeOverride<MotionBlur>(profile);
            mb.mode.overrideState = true;
            mb.mode.value = MotionBlurMode.CameraAndObjects;
            mb.quality.overrideState = true;
            mb.quality.value = MotionBlurQuality.Medium;
            mb.intensity.overrideState = true;
            mb.intensity.value = 0.34f;
            mb.clamp.overrideState = true;
            mb.clamp.value = 0.05f;

            var vignette = AddSavedVolumeOverride<Vignette>(profile);
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0.25f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.42f;

            foreach (var comp in profile.components)
            {
                if (comp != null) EditorUtility.SetDirty(comp);
            }
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var volGo = new GameObject("GlobalVolume_WinterPostFX");
            volGo.layer = 0; // Default layer (included in Camera volumeLayerMask)
            var volume = volGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1f;
            volume.weight = 1f;
            volume.sharedProfile = profile;
            return volume;
        }

        private static T AddSavedVolumeOverride<T>(VolumeProfile profile) where T : VolumeComponent
        {
            T comp = profile.Add<T>(overrides: false);
            comp.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(comp, profile);
            return comp;
        }

        private static WinterForestTrack BuildWinterTrackAndForest(GeneratedAssets assets, List<GameObject> volumetricObjects)
        {
            var trackRoot = new GameObject("WinterForestTrack");
            var track = trackRoot.AddComponent<WinterForestTrack>();
            track.GenerateSplineNodes();

            // Build continuous 3D road + sculpted roadside snowbanks (zaspy) + snowy forest floor mesh
            Mesh roadMesh = GenerateRoadAndSnowbanksMesh(track);
            CreateOrReplaceAsset(roadMesh, $"{GeneratedFolder}/WinterRoadAndSnowbanksMesh.asset");

            var roadGo = new GameObject("SnowRoad_And_Zaspy");
            roadGo.transform.SetParent(trackRoot.transform, false);
            roadGo.isStatic = true;
            var mf = roadGo.AddComponent<MeshFilter>();
            mf.sharedMesh = roadMesh;
            var mr = roadGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = assets.SnowRoadMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            var mc = roadGo.AddComponent<MeshCollider>();
            mc.sharedMesh = roadMesh;

            // Seamless ground-level snowy terrain plane meeting the road verge right at y = 0 (no floating track!)
            var floorGo = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floorGo.name = "DeepForestSnowFloor";
            floorGo.transform.SetParent(trackRoot.transform, false);
            floorGo.transform.position = new Vector3(0f, -0.02f, 0f);
            floorGo.transform.localScale = new Vector3(220f, 1f, 220f);
            var floorMr = floorGo.GetComponent<MeshRenderer>();
            floorMr.sharedMaterial = assets.SnowRoadMat;
            var floorMc = floorGo.GetComponent<MeshCollider>();
            if (floorMc != null) floorMc.enabled = true;

            // Populate realistic multi-tier winter forest + roadside snow-buried abandoned cars from raw_models/snow!
            AssetDatabase.StartAssetEditing();
            try
            {
                PopulateRealisticWinterForestAndProps(track, trackRoot.transform, assets);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            var postsParent = new GameObject("RoadsideReflectorPosts");
            postsParent.transform.SetParent(trackRoot.transform, false);

            var lampsParent = new GameObject("WinterStreetlamps");
            lampsParent.transform.SetParent(trackRoot.transform, false);

            var nodes = track.Nodes;
            int nodeCount = nodes.Count;

            // Place red/white roadside reflector posts (co ~26m) right at the inner edge of the snowbanks (like RAVE34!)
            var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh boxMesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(tempCube);
            for (int i = 0; i < nodeCount; i += 8)
            {
                var n = nodes[i];
                for (int side = -1; side <= 1; side += 2)
                {
                    float postOff = side * (track.roadHalfWidth + 0.55f);
                    float h = track.EvaluateCrossSectionHeight(i, postOff, n.CumulativeDistance);
                    Vector3 basePos = n.Position + n.Right * postOff + Vector3.up * h;

                    var post = new GameObject($"ReflectorPost_{i}_{(side < 0 ? "L" : "R")}");
                    post.transform.SetParent(postsParent.transform, false);
                    post.transform.position = basePos + Vector3.up * 0.48f;
                    post.transform.rotation = Quaternion.LookRotation(n.Forward, Vector3.up);
                    post.transform.localScale = new Vector3(0.11f, 1.05f, 0.05f);
                    post.isStatic = true;
                    post.AddComponent<MeshFilter>().sharedMesh = boxMesh;
                    var postMr = post.AddComponent<MeshRenderer>();
                    postMr.sharedMaterial = assets.PostWhiteMat;
                    postMr.shadowCastingMode = ShadowCastingMode.Off;

                    var refl = new GameObject("ReflectorStrip");
                    refl.transform.SetParent(post.transform, false);
                    refl.transform.localPosition = new Vector3(0f, 0.24f, 0f);
                    refl.transform.localScale = new Vector3(1.06f, 0.20f, 1.12f);
                    refl.isStatic = true;
                    refl.AddComponent<MeshFilter>().sharedMesh = boxMesh;
                    var reflMr = refl.AddComponent<MeshRenderer>();
                    reflMr.sharedMaterial = assets.PostRedReflectorMat;
                    reflMr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            // Place atmospheric winter forest streetlamps (~20 around the circuit) with volumetric fog cones!
            int lampStride = Mathf.Max(24, nodeCount / 20);
            for (int i = 10; i < nodeCount; i += lampStride)
            {
                var n = nodes[i];
                int side = ((i / lampStride) % 2 == 0) ? 1 : -1;
                float poleOff = side * (track.snowbankPeakOffset + 0.9f);
                float h = track.EvaluateCrossSectionHeight(i, poleOff, n.CumulativeDistance);
                Vector3 poleBase = n.Position + n.Right * poleOff + Vector3.up * h;

                var lampRoot = new GameObject($"ForestStreetlamp_{i}");
                lampRoot.transform.SetParent(lampsParent.transform, false);
                lampRoot.transform.position = poleBase;
                lampRoot.transform.rotation = Quaternion.LookRotation(-n.Right * side, Vector3.up);

                var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pole.name = "Pole";
                Object.DestroyImmediate(pole.GetComponent<Collider>());
                pole.transform.SetParent(lampRoot.transform, false);
                pole.transform.localPosition = new Vector3(0f, 3.3f, 0f);
                pole.transform.localScale = new Vector3(0.16f, 3.3f, 0.16f);
                pole.GetComponent<MeshRenderer>().sharedMaterial = assets.LampPoleMat;

                var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
                arm.name = "Arm";
                Object.DestroyImmediate(arm.GetComponent<Collider>());
                arm.transform.SetParent(lampRoot.transform, false);
                arm.transform.localPosition = new Vector3(0f, 6.45f, 0.95f);
                arm.transform.localScale = new Vector3(0.11f, 0.11f, 2.0f);
                arm.GetComponent<MeshRenderer>().sharedMaterial = assets.LampPoleMat;

                var head = GameObject.CreatePrimitive(PrimitiveType.Cube);
                head.name = "LampFixture";
                Object.DestroyImmediate(head.GetComponent<Collider>());
                head.transform.SetParent(lampRoot.transform, false);
                head.transform.localPosition = new Vector3(0f, 6.38f, 1.85f);
                head.transform.localScale = new Vector3(0.32f, 0.08f, 0.52f);
                head.GetComponent<MeshRenderer>().sharedMaterial = assets.LampBulbEmissiveMat;

                // Warm winter streetlamp Spot Light
                var spotGo = new GameObject("StreetlampSpotLight");
                spotGo.transform.SetParent(lampRoot.transform, false);
                spotGo.transform.localPosition = new Vector3(0f, 6.30f, 1.85f);
                spotGo.transform.localRotation = Quaternion.Euler(78f, 0f, 0f);
                var spot = spotGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(1.0f, 0.80f, 0.56f);
                spot.intensity = 58f;
                spot.range = 21f;
                spot.spotAngle = 92f;
                spot.innerSpotAngle = 42f;
                spot.shadows = LightShadows.None; // Keeps laptop FPS locked at 60 while headlights & moon cast soft shadows!
                spotGo.AddComponent<UniversalAdditionalLightData>();

                // Volumetric Streetlamp Fog Cone [Requirement #10]
                var coneGo = new GameObject("StreetlampVolumetricCone");
                coneGo.transform.SetParent(spotGo.transform, false);
                coneGo.transform.localPosition = Vector3.zero;
                coneGo.transform.localRotation = Quaternion.identity;
                coneGo.transform.localScale = new Vector3(1.15f, 1.15f, 0.36f);
                coneGo.AddComponent<MeshFilter>().sharedMesh = assets.VolumetricConeMesh;
                var coneMr = coneGo.AddComponent<MeshRenderer>();
                coneMr.sharedMaterial = assets.VolumetricLampMat;
                coneMr.shadowCastingMode = ShadowCastingMode.Off;
                coneMr.receiveShadows = false;
                volumetricObjects.Add(coneGo);
            }

            return track;
        }

        private static Mesh GenerateRoadAndSnowbanksMesh(WinterForestTrack track)
        {
            var nodes = track.Nodes;
            int ringCount = nodes.Count;

            // Cross-section lateral offsets (dense around road edges & snowbank peaks for crisp sculpted zaspy!)
            float rw = track.roadHalfWidth;
            float pk = track.snowbankPeakOffset;
            float bt = track.snowbankBreakthroughOffset;
            float mw = track.totalMeshHalfWidth;

            float[] crossOffsets =
            {
                -mw, -22.0f, -16.0f, -11.0f, -bt - 1.1f, -bt, -pk - 0.55f, -pk, -rw - 0.70f, -rw, -rw + 0.45f,
                -2.1f, -1.25f, -0.55f, 0f, 0.55f, 1.25f, 2.1f,
                rw - 0.45f, rw, rw + 0.70f, pk, pk + 0.55f, bt, bt + 1.1f, 11.0f, 16.0f, 22.0f, mw
            };

            int cols = crossOffsets.Length;
            int rows = ringCount + 1; // +1 seam ring for closed loop UV continuity

            var vertices = new Vector3[rows * cols];
            var uvs = new Vector2[rows * cols];
            var triangles = new int[ringCount * (cols - 1) * 6];

            for (int r = 0; r < rows; r++)
            {
                int nodeIdx = r % ringCount;
                var node = nodes[nodeIdx];
                float alongDist = (r == ringCount) ? track.TotalTrackLength : node.CumulativeDistance;
                float vCoord = alongDist * 0.11f;

                for (int c = 0; c < cols; c++)
                {
                    float lat = crossOffsets[c];
                    float localH = track.EvaluateCrossSectionHeight(nodeIdx, lat, alongDist);

                    Vector3 worldPt = node.Position + node.Right * lat + Vector3.up * localH;
                    int vIdx = r * cols + c;
                    vertices[vIdx] = worldPt;

                    // Map plowed road + inner snowbanks [-pk..+pk] into [0..1] U so tire ruts align perfectly with road lanes
                    float uCoord;
                    if (Mathf.Abs(lat) <= pk)
                        uCoord = Mathf.InverseLerp(-pk, pk, lat);
                    else
                        uCoord = (lat < 0f) ? -(Mathf.Abs(lat) - pk) * 0.12f : 1f + (lat - pk) * 0.12f;

                    uvs[vIdx] = new Vector2(uCoord, vCoord);
                }
            }

            int t = 0;
            for (int r = 0; r < ringCount; r++)
            {
                int row0 = r * cols;
                int row1 = (r + 1) * cols;
                for (int c = 0; c < cols - 1; c++)
                {
                    int a = row0 + c;
                    int b = row1 + c;
                    int d = row0 + c + 1;
                    int e = row1 + c + 1;

                    triangles[t++] = a;
                    triangles[t++] = b;
                    triangles[t++] = d;

                    triangles[t++] = d;
                    triangles[t++] = b;
                    triangles[t++] = e;
                }
            }

            var mesh = new Mesh
            {
                name = "WinterRoadAndSnowbanksMesh",
                indexFormat = IndexFormat.UInt32
            };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static BmwBuildResult BuildBmwVehicle(WinterForestTrack track, GeneratedAssets assets, List<GameObject> volumetricObjects)
        {
            var carRoot = new GameObject("BMW_M5_F10_Player");
            carRoot.layer = 2; // Ignore Raycast layer so wheel suspension rays NEVER hit the car's own chassis!
            var rb = carRoot.AddComponent<Rigidbody>();
            var driftCtrl = carRoot.AddComponent<BmwSnowDriftController>();
            driftCtrl.track = track;
            driftCtrl.groundMask = ~(1 << 2);

            var cockpitCtrl = carRoot.AddComponent<BmwCockpitController>();
            cockpitCtrl.car = driftCtrl;

            var audioSource = carRoot.AddComponent<AudioSource>();
            var carAudio = carRoot.AddComponent<ProceduralCarAudio>();
            carAudio.car = driftCtrl;

            // Instantiate BMW M5 F10 FBX under CarVisualRoot
            var visualRoot = new GameObject("CarVisualRoot");
            visualRoot.transform.SetParent(carRoot.transform, false);

            GameObject bmwAsset = AssetDatabase.LoadAssetAtPath<GameObject>(BmwFbxPath);
            GameObject bmwInstance;
            if (bmwAsset != null)
            {
                bmwInstance = (GameObject)PrefabUtility.InstantiatePrefab(bmwAsset, visualRoot.transform);
                PrefabUtility.UnpackPrefabInstance(bmwInstance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            }
            else
            {
                bmwInstance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bmwInstance.transform.SetParent(visualRoot.transform, false);
            }
            bmwInstance.name = "BMW_M5_F10_Model";

            // 1. Auto-align BMW forward direction (+Z) using headlights vs driver seat bounds
            Renderer[] allRenderers = bmwInstance.GetComponentsInChildren<Renderer>(true);
            Bounds headlightBounds = default;
            bool hasHeadlight = false;
            Bounds seatLBounds = default;
            bool hasSeatL = false;

            foreach (var r in allRenderers)
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("headlight"))
                {
                    if (!hasHeadlight) { headlightBounds = r.bounds; hasHeadlight = true; }
                    else headlightBounds.Encapsulate(r.bounds);
                }
                else if (n.Contains("seatl"))
                {
                    if (!hasSeatL) { seatLBounds = r.bounds; hasSeatL = true; }
                    else seatLBounds.Encapsulate(r.bounds);
                }
            }

            if (hasHeadlight && hasSeatL)
            {
                Vector3 rawForward = headlightBounds.center - seatLBounds.center;
                rawForward.y = 0f;
                if (rawForward.sqrMagnitude > 0.01f)
                {
                    // Snap to exact 90-degree cardinal axis so driver-side seat offset doesn't skew car symmetry!
                    float rawAngle = Vector3.SignedAngle(rawForward.normalized, Vector3.forward, Vector3.up);
                    float yawFix = Mathf.Round(rawAngle / 90f) * 90f;
                    bmwInstance.transform.Rotate(0f, yawFix, 0f, Space.World);
                }
            }

            // 2. Center X/Z and place tire bottoms cleanly at y = 0 in carRoot space
            allRenderers = bmwInstance.GetComponentsInChildren<Renderer>(true);
            Bounds fullCarBounds = allRenderers[0].bounds;
            float lowestWheelY = float.MaxValue;
            foreach (var r in allRenderers)
            {
                fullCarBounds.Encapsulate(r.bounds);
                if (r.gameObject.name.ToLowerInvariant().Contains("wheel_tire"))
                {
                    if (r.bounds.min.y < lowestWheelY) lowestWheelY = r.bounds.min.y;
                }
            }
            if (lowestWheelY == float.MaxValue) lowestWheelY = fullCarBounds.min.y;

            bmwInstance.transform.position += new Vector3(-fullCarBounds.center.x, -lowestWheelY, -fullCarBounds.center.z);

            // 3. Upgrade all BMW M5 F10 materials to crisp URP PBR + glowing amber night gauges + transparent glass + planar mirrors
            Renderer centerMirrorRenderer = null;
            Renderer leftMirrorRenderer = null;
            UpgradeBmwMaterialsToUrp(bmwInstance, assets, out centerMirrorRenderer, out leftMirrorRenderer);

            // 4. Rig the 4 Wheels with proper centered SteerPivot & SpinPivot + Raycast Suspension Mounts
            RigFourWheels(carRoot.transform, visualRoot.transform, bmwInstance.transform, driftCtrl);

            // 5. Rig the Steering Wheel around its true tilted steering column axis
            cockpitCtrl.steeringWheelPivot = RigSteeringWheelPivot(visualRoot.transform, bmwInstance.transform, out Bounds steeringRimBounds);

            // 6. Rig the Speedometer & Tachometer 3D Needles around their dial hubs
            cockpitCtrl.speedNeedlePivot = RigGaugeNeedlePivot(visualRoot.transform, bmwInstance.transform, "speed_min_gauge_needle", "SpeedNeedlePivot");
            cockpitCtrl.tachNeedlePivot = RigGaugeNeedlePivot(visualRoot.transform, bmwInstance.transform, "tach_min_gauge_needle", "TachNeedlePivot");

            // 7. Chassis BoxCollider with low-friction PhysicsMaterial so climbing snowbanks cushions smoothly without snagging
            var lowFrictionMat = new PhysicsMaterial("BmwChassisSnowSlide")
            {
                dynamicFriction = 0.06f,
                staticFriction = 0.06f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            CreateOrReplaceAsset(lowFrictionMat, $"{GeneratedFolder}/BmwChassisSnowSlide.physicMaterial");

            var boxCol = carRoot.AddComponent<BoxCollider>();
            boxCol.center = new Vector3(0f, 0.82f, 0.02f);
            boxCol.size = new Vector3(1.80f, 0.74f, 4.58f);
            boxCol.sharedMaterial = lowFrictionMat;

            // 8. Cockpit Driver Camera + Hood Camera + Planar Mirror Cameras
            var cockpitEyeGo = new GameObject("CockpitEyeAnchor");
            cockpitEyeGo.transform.SetParent(carRoot.transform, false);
            Vector3 steerLocal = cockpitCtrl.steeringWheelPivot != null
                ? carRoot.transform.InverseTransformPoint(cockpitCtrl.steeringWheelPivot.position)
                : new Vector3(-0.398f, 0.89f, 0.28f);

            // Framed right at driver's eye level for crisp, high-visibility BMW M5 F10 gauges & road view
            cockpitEyeGo.transform.localPosition = new Vector3(steerLocal.x, steerLocal.y + 0.245f, steerLocal.z - 0.36f);
            cockpitEyeGo.transform.localRotation = Quaternion.identity;
            cockpitCtrl.cockpitEyeAnchor = cockpitEyeGo.transform;

            var hoodCamGo = new GameObject("HoodCamAnchor");
            hoodCamGo.transform.SetParent(carRoot.transform, false);
            hoodCamGo.transform.localPosition = new Vector3(0f, 1.18f, 0.55f);
            cockpitCtrl.hoodCamAnchor = hoodCamGo.transform;

            var mainCamGo = new GameObject("Main Camera");
            mainCamGo.tag = "MainCamera";
            mainCamGo.transform.SetPositionAndRotation(cockpitEyeGo.transform.position, cockpitEyeGo.transform.rotation);
            var mainCam = mainCamGo.AddComponent<Camera>();
            mainCam.nearClipPlane = 0.05f;
            mainCam.farClipPlane = 260f;
            mainCam.fieldOfView = 59f;
            mainCam.allowHDR = true;
            mainCamGo.AddComponent<AudioListener>();

            var mainCamData = mainCamGo.AddComponent<UniversalAdditionalCameraData>();
            mainCamData.renderPostProcessing = true;
            // Use hardware 2x MSAA instead of post-process FXAA so thin gauge numbers stay razor-sharp!
            mainCamData.antialiasing = AntialiasingMode.None;
            cockpitCtrl.mainCamera = mainCam;

            // Subtle overhead cabin ambient warmth (placed away from glossy gauge glass to avoid specular glare!)
            var dashGlowGo = new GameObject("CockpitCabinAmbientGlow");
            dashGlowGo.transform.SetParent(carRoot.transform, false);
            dashGlowGo.transform.localPosition = new Vector3(-0.05f, 1.18f, -0.05f);
            var dashGlow = dashGlowGo.AddComponent<Light>();
            dashGlow.type = LightType.Point;
            dashGlow.color = new Color(1.0f, 0.48f, 0.18f);
            dashGlow.intensity = 0.07f;
            dashGlow.range = 1.15f;
            dashGlow.shadows = LightShadows.None;
            dashGlowGo.AddComponent<UniversalAdditionalLightData>();

            // 9. BMW Xenon/LED Headlights (with Soft Shadows!) + Volumetric Beams + Red Taillights + Rear Snow Spray
            SetupCarLightsAndParticles(carRoot.transform, assets, driftCtrl, cockpitCtrl, volumetricObjects);

            // 10. Planar Reflection Cameras (Center Mirror, Left Mirror, Road Ice Planar)
            Transform centerMirrorAnchor = CreateMirrorAnchorAndCamera(
                carRoot.transform, centerMirrorRenderer, new Vector3(0f, 1.22f, 0.24f), new Vector3(-0.08f, 0.02f, -1f),
                "CenterMirror", out Camera centerMirrorCam);

            Transform leftMirrorAnchor = CreateMirrorAnchorAndCamera(
                carRoot.transform, leftMirrorRenderer, new Vector3(-0.95f, 1.02f, 0.44f), new Vector3(0.22f, 0.02f, -1f),
                "LeftMirror", out Camera leftMirrorCam);

            var roadPlanarCamGo = new GameObject("RoadIce_PlanarReflectionCamera");
            var roadPlanarCam = roadPlanarCamGo.AddComponent<Camera>();
            roadPlanarCam.depth = -12f;
            roadPlanarCam.allowHDR = true;
            roadPlanarCam.allowMSAA = false;
            roadPlanarCam.enabled = false;
            var roadCamData = roadPlanarCamGo.AddComponent<UniversalAdditionalCameraData>();
            roadCamData.renderPostProcessing = false;
            roadCamData.renderShadows = false;

            // Place BMW M5 F10 cleanly on the snowy forest road starting grid
            track.GetSpawnPose(0, out Vector3 startPos, out Quaternion startRot);
            carRoot.transform.SetPositionAndRotation(startPos, startRot);

            return new BmwBuildResult
            {
                CarController = driftCtrl,
                Rigidbody = rb,
                MainCamera = mainCam,
                CenterMirrorCam = centerMirrorCam,
                CenterMirrorAnchor = centerMirrorAnchor,
                LeftMirrorCam = leftMirrorCam,
                LeftMirrorAnchor = leftMirrorAnchor,
                RoadPlanarCam = roadPlanarCam
            };
        }

        private static void UpgradeBmwMaterialsToUrp(
            GameObject bmwInstance,
            GeneratedAssets assets,
            out Renderer centerMirrorRenderer,
            out Renderer leftMirrorRenderer)
        {
            centerMirrorRenderer = null;
            leftMirrorRenderer = null;

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Texture2D interiorTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/interior_lod0.png");
            Texture2D lightsTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/lights_lod0.png");
            Texture2D bodyTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/nodamage_lod0.png");
            Texture2D wheelTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/wheel_lod0.png");
            Texture2D tireTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/tireA0.png");
            Texture2D stitchNrm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/stitches_nrm.png");
            Texture2D underTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/undercarriage.png");
            Texture2D frameTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{BmwTexFolder}/bumper_frame.png");

            var cache = new Dictionary<string, Material>();

            foreach (var r in bmwInstance.GetComponentsInChildren<Renderer>(true))
            {
                string objName = r.gameObject.name.ToLowerInvariant();
                // Per-object motion vectors ensure the cockpit has ZERO motion blur relative to the cockpit camera!
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;

                // Hide the reflective plastic cover directly over the gauge dials so zero glare ever obscures the numbers!
                if (objName.Contains("cockpit_interior_glass"))
                {
                    r.enabled = false;
                    continue;
                }

                // Configure shadows selectively for Intel UHD performance
                bool isSmallInteriorPart = objName.Contains("cockpit_") && !objName.Contains("interior_plastic") && !objName.Contains("steering_wheel_bump_leather") && !objName.Contains("hooda");
                if (isSmallInteriorPart)
                    r.shadowCastingMode = ShadowCastingMode.Off;

                // Dedicated planar mirror surfaces
                if (objName.Contains("mirrormiddle"))
                {
                    centerMirrorRenderer = r;
                    ConfigureMirrorObjectSpaceProjection(r, assets.CenterMirrorMat);
                    r.sharedMaterial = assets.CenterMirrorMat;
                    continue;
                }
                if (objName.Contains("mirrorleft"))
                {
                    leftMirrorRenderer = r;
                    ConfigureMirrorObjectSpaceProjection(r, assets.LeftMirrorMat);
                    r.sharedMaterial = assets.LeftMirrorMat;
                    continue;
                }

                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string matKey = mats[i] != null ? mats[i].name.ToLowerInvariant() : objName;
                    if (!cache.TryGetValue(matKey, out Material upgraded))
                    {
                        upgraded = BuildSpecificBmwUrpMaterial(
                            matKey, urpLit, interiorTex, assets.SharpGauges2K, lightsTex, bodyTex, wheelTex, tireTex, stitchNrm, underTex, frameTex, assets.LeatherMicroNormal);
                        CreateOrReplaceAsset(upgraded, $"{CarMaterialsFolder}/BMW_{SanitizeFileName(matKey)}.mat");
                        cache[matKey] = upgraded;
                    }
                    mats[i] = upgraded;
                }
                r.sharedMaterials = mats;
            }
        }

        private static Material BuildSpecificBmwUrpMaterial(
            string key,
            Shader urpLit,
            Texture2D interiorTex,
            Texture2D sharpGauges2K,
            Texture2D lightsTex,
            Texture2D bodyTex,
            Texture2D wheelTex,
            Texture2D tireTex,
            Texture2D stitchNrm,
            Texture2D underTex,
            Texture2D frameTex,
            Texture2D leatherMicroNrm)
        {
            var mat = new Material(urpLit) { name = $"BMW_{key}" };

            if (key.Contains("window") || (key.Contains("glass") && !key.Contains("black_glass") && !key.Contains("red")))
            {
                // Transparent windshield & side glass
                ConfigureMaterialTransparent(mat);
                mat.SetColor("_BaseColor", new Color(0.76f, 0.86f, 0.96f, 0.065f));
                mat.SetFloat("_Metallic", 0.04f);
                mat.SetFloat("_Smoothness", 0.94f);
                return mat;
            }

            if (key.Contains("gauge_emissive"))
            {
                // Razor-sharp 2048x2048 BMW M5 F10 backlit dials: high-contrast warm white/amber so every number & ///M badge is super clear!
                Texture2D dialTex = sharpGauges2K != null ? sharpGauges2K : interiorTex;
                if (dialTex != null) mat.SetTexture("_BaseMap", dialTex);
                mat.SetColor("_BaseColor", Color.black); // Pure unlit-style emissive face so external shadows/lights never wash out numbers!
                mat.EnableKeyword("_EMISSION");
                if (dialTex != null) mat.SetTexture("_EmissionMap", dialTex);
                mat.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.50f) * 1.24f);
                mat.SetFloat("_Smoothness", 0.0f); // Zero specular hotspot on the dial face itself!
                mat.SetFloat("_SpecularHighlights", 0f);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                return mat;
            }

            if (key.Contains("gauge_needle"))
            {
                if (interiorTex != null) mat.SetTexture("_BaseMap", interiorTex);
                mat.SetColor("_BaseColor", new Color(1f, 0.16f, 0.06f));
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(1.0f, 0.22f, 0.06f) * 1.85f);
                mat.SetFloat("_Smoothness", 0.15f);
                return mat;
            }

            if (key.Contains("digital_gauge"))
            {
                mat.SetColor("_BaseColor", Color.black);
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(0.28f, 0.09f, 0.02f, 1f));
                mat.SetFloat("_Smoothness", 0.0f);
                return mat;
            }

            if (key.Contains("head_light"))
            {
                if (lightsTex != null) mat.SetTexture("_BaseMap", lightsTex);
                mat.EnableKeyword("_EMISSION");
                if (lightsTex != null) mat.SetTexture("_EmissionMap", lightsTex);
                mat.SetColor("_EmissionColor", new Color(1.8f, 2.1f, 2.6f));
                mat.SetFloat("_Smoothness", 0.9f);
                return mat;
            }

            if (key.Contains("tail_light") || key.Contains("detail_glass_red"))
            {
                if (lightsTex != null) mat.SetTexture("_BaseMap", lightsTex);
                mat.SetColor("_BaseColor", new Color(1f, 0.12f, 0.08f));
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(2.4f, 0.14f, 0.06f));
                mat.SetFloat("_Smoothness", 0.92f);
                return mat;
            }

            if (key.Contains("stitching"))
            {
                mat.SetColor("_BaseColor", new Color(0.55f, 0.58f, 0.65f));
                if (stitchNrm != null)
                {
                    mat.SetTexture("_BumpMap", stitchNrm);
                    mat.EnableKeyword("_NORMALMAP");
                    mat.SetFloat("_BumpScale", 1.2f);
                }
                mat.SetFloat("_Smoothness", 0.25f);
                return mat;
            }

            if (key.Contains("leather"))
            {
                if (interiorTex != null) mat.SetTexture("_BaseMap", interiorTex);
                mat.SetColor("_BaseColor", new Color(0.88f, 0.88f, 0.90f));
                if (leatherMicroNrm != null)
                {
                    mat.SetTexture("_BumpMap", leatherMicroNrm);
                    mat.SetTextureScale("_BumpMap", new Vector2(18f, 18f));
                    mat.EnableKeyword("_NORMALMAP");
                    mat.SetFloat("_BumpScale", 0.65f);
                }
                mat.SetFloat("_Smoothness", 0.46f); // Satin Nappa leather sheen
                return mat;
            }

            if (key.Contains("plastic") || key.Contains("headliner") || key.Contains("cloth") || key.Contains("mottled") || key.Contains("rubber"))
            {
                if (interiorTex != null && !key.Contains("plastic2")) mat.SetTexture("_BaseMap", interiorTex);
                else if (bodyTex != null && key.Contains("plastic2")) mat.SetTexture("_BaseMap", bodyTex);

                mat.SetColor("_BaseColor", key.Contains("headliner") ? new Color(0.24f, 0.25f, 0.27f) : new Color(0.82f, 0.83f, 0.85f));
                if (leatherMicroNrm != null)
                {
                    mat.SetTexture("_BumpMap", leatherMicroNrm);
                    mat.SetTextureScale("_BumpMap", new Vector2(26f, 26f));
                    mat.EnableKeyword("_NORMALMAP");
                    mat.SetFloat("_BumpScale", 0.35f);
                }
                mat.SetFloat("_Smoothness", key.Contains("headliner") || key.Contains("cloth") ? 0.12f : 0.30f);
                return mat;
            }

            if (key.Contains("body"))
            {
                // BMW Monte Carlo Blue Metallic
                if (bodyTex != null) mat.SetTexture("_BaseMap", bodyTex);
                mat.SetColor("_BaseColor", new Color(0.05f, 0.15f, 0.44f, 1f));
                mat.SetFloat("_Metallic", 0.68f);
                mat.SetFloat("_Smoothness", 0.89f);
                return mat;
            }

            if (key.Contains("chrome") || key.Contains("metal") || key.Contains("mirrorright") || key.Contains("rotor"))
            {
                mat.SetColor("_BaseColor", new Color(0.82f, 0.84f, 0.88f, 1f));
                mat.SetFloat("_Metallic", 0.90f);
                mat.SetFloat("_Smoothness", 0.86f);
                return mat;
            }

            if (key.Contains("rim") || key.Contains("wheel_emblem") || key.Contains("material_52"))
            {
                if (wheelTex != null) mat.SetTexture("_BaseMap", wheelTex);
                mat.SetColor("_BaseColor", new Color(0.75f, 0.78f, 0.82f, 1f));
                mat.SetFloat("_Metallic", 0.78f);
                mat.SetFloat("_Smoothness", 0.80f);
                return mat;
            }

            if (key.Contains("tire"))
            {
                if (tireTex != null) mat.SetTexture("_BaseMap", tireTex);
                mat.SetColor("_BaseColor", new Color(0.16f, 0.17f, 0.19f, 1f));
                mat.SetFloat("_Smoothness", 0.24f);
                return mat;
            }

            if (key.Contains("undercarriage") && underTex != null)
            {
                mat.SetTexture("_BaseMap", underTex);
                mat.SetFloat("_Smoothness", 0.2f);
                return mat;
            }

            if (key.Contains("bumper_frame") && frameTex != null)
            {
                mat.SetTexture("_BaseMap", frameTex);
                mat.SetFloat("_Smoothness", 0.25f);
                return mat;
            }

            if (interiorTex != null) mat.SetTexture("_BaseMap", interiorTex);
            mat.SetColor("_BaseColor", new Color(0.32f, 0.33f, 0.35f, 1f));
            mat.SetFloat("_Smoothness", 0.35f);
            return mat;
        }

        private static void ConfigureMirrorObjectSpaceProjection(Renderer mirrorRenderer, Material mirrorMat)
        {
            var mf = mirrorRenderer.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Bounds b = mf.sharedMesh.bounds;
            Transform t = mirrorRenderer.transform;

            // Project car world right (+X) and world up (+Y) into mirror's object space for distortion-free UVs
            Vector3 rightOS = t.InverseTransformDirection(Vector3.right).normalized;
            Vector3 upOS = t.InverseTransformDirection(Vector3.up).normalized;

            Vector3[] verts = mf.sharedMesh.vertices;
            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            foreach (var v in verts)
            {
                Vector3 d = v - b.center;
                float u = Vector3.Dot(d, rightOS);
                float w = Vector3.Dot(d, upOS);
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (w < minV) minV = w;
                if (w > maxV) maxV = w;
            }

            float width = Mathf.Max(0.02f, maxU - minU);
            float height = Mathf.Max(0.02f, maxV - minV);

            mirrorMat.SetFloat("_UseObjectSpaceProjection", 1f);
            mirrorMat.SetVector("_MirrorCenterOS", new Vector4(b.center.x, b.center.y, b.center.z, 1f));
            mirrorMat.SetVector("_MirrorRightOS", rightOS / width);
            mirrorMat.SetVector("_MirrorUpOS", upOS / height);
        }

        private static Transform CreateMirrorAnchorAndCamera(
            Transform carRoot,
            Renderer mirrorRenderer,
            Vector3 fallbackLocalPos,
            Vector3 localNormalDir,
            string prefix,
            out Camera mirrorCam)
        {
            var anchorGo = new GameObject($"{prefix}_PlaneAnchor");
            anchorGo.transform.SetParent(carRoot, false);
            if (mirrorRenderer != null)
                anchorGo.transform.position = mirrorRenderer.bounds.center;
            else
                anchorGo.transform.localPosition = fallbackLocalPos;

            anchorGo.transform.localRotation = Quaternion.LookRotation(localNormalDir.normalized, Vector3.up);

            var camGo = new GameObject($"{prefix}_PlanarCamera");
            camGo.transform.SetParent(anchorGo.transform, false);
            mirrorCam = camGo.AddComponent<Camera>();
            mirrorCam.depth = -11f;
            mirrorCam.nearClipPlane = 0.25f;
            mirrorCam.farClipPlane = 110f;
            mirrorCam.allowHDR = true;
            mirrorCam.allowMSAA = false;
            mirrorCam.enabled = false;

            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = false;
            camData.renderShadows = false;
            return anchorGo.transform;
        }

        private static void RigFourWheels(
            Transform carRoot,
            Transform visualRoot,
            Transform bmwModel,
            BmwSnowDriftController driftCtrl)
        {
            var wheelRoots = new List<Transform>();
            foreach (Transform child in bmwModel.GetComponentsInChildren<Transform>(true))
            {
                string n = child.name;
                if (n == "bmw_m5_12_wheel_wheel_tire_"
                    || n == "bmw_m5_12_wheel_wheel_tire_001"
                    || n == "bmw_m5_12_wheel_wheel_tire_002"
                    || n == "bmw_m5_12_wheel_wheel_tire_003")
                {
                    wheelRoots.Add(child);
                }
            }

            var wheelSlots = new BmwSnowDriftController.WheelAxlePoint[4];
            if (wheelRoots.Count == 4)
            {
                foreach (var wr in wheelRoots)
                {
                    var rends = wr.GetComponentsInChildren<Renderer>(true);
                    Bounds wb = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) wb.Encapsulate(rends[i].bounds);

                    Vector3 localCenter = carRoot.InverseTransformPoint(wb.center);
                    bool isFront = localCenter.z >= 0f;
                    bool isLeft = localCenter.x <= 0f;
                    int slotIdx = isFront ? (isLeft ? 0 : 1) : (isLeft ? 2 : 3);
                    string label = (isFront ? "F" : "R") + (isLeft ? "L" : "R");
                    float radius = Mathf.Clamp(wb.extents.y, 0.28f, 0.42f);

                    var mountGo = new GameObject($"SuspensionMount_{label}");
                    mountGo.transform.SetParent(carRoot, false);
                    mountGo.transform.position = wb.center + Vector3.up * driftCtrl.suspensionRestLength;

                    var steerGo = new GameObject($"Wheel_{label}_SteerPivot");
                    steerGo.transform.SetParent(carRoot, false);
                    steerGo.transform.position = wb.center;

                    var spinGo = new GameObject($"Wheel_{label}_SpinPivot");
                    spinGo.transform.SetParent(steerGo.transform, false);
                    spinGo.transform.localPosition = Vector3.zero;

                    wr.SetParent(spinGo.transform, true);

                    // Also attach matching brake rotor to SpinPivot and brake caliper to SteerPivot so wheel hubs stay complete
                    string rotorKey = (isLeft ? "rotorl" : "rotorr") + (isFront ? "f" : "r");
                    string caliperKey = (isLeft ? "caliperl" : "caliperr") + (isFront ? "f" : "r");
                    foreach (Transform part in bmwModel.GetComponentsInChildren<Transform>(true))
                    {
                        string pn = part.name.ToLowerInvariant();
                        if (pn.Contains(rotorKey)) part.SetParent(spinGo.transform, true);
                        else if (pn.Contains(caliperKey)) part.SetParent(steerGo.transform, true);
                    }

                    wheelSlots[slotIdx] = new BmwSnowDriftController.WheelAxlePoint
                    {
                        name = label,
                        suspensionMount = mountGo.transform,
                        steerPivot = steerGo.transform,
                        spinPivot = spinGo.transform,
                        isFront = isFront,
                        isLeft = isLeft,
                        tireRadius = radius
                    };
                }
            }
            else
            {
                // Safe fallback suspension corners if hierarchy names ever change
                Vector3[] offsets =
                {
                    new Vector3(-0.81f, 0.34f, 1.48f),
                    new Vector3( 0.81f, 0.34f, 1.48f),
                    new Vector3(-0.81f, 0.34f, -1.48f),
                    new Vector3( 0.81f, 0.34f, -1.48f)
                };
                string[] labels = { "FL", "FR", "RL", "RR" };
                for (int i = 0; i < 4; i++)
                {
                    var mountGo = new GameObject($"SuspensionMount_{labels[i]}");
                    mountGo.transform.SetParent(carRoot, false);
                    mountGo.transform.localPosition = offsets[i] + Vector3.up * driftCtrl.suspensionRestLength;
                    wheelSlots[i] = new BmwSnowDriftController.WheelAxlePoint
                    {
                        name = labels[i],
                        suspensionMount = mountGo.transform,
                        isFront = i < 2,
                        isLeft = (i % 2 == 0),
                        tireRadius = 0.34f
                    };
                }
            }

            driftCtrl.wheels = wheelSlots;
        }

        private static Transform RigSteeringWheelPivot(Transform visualRoot, Transform bmwModel, out Bounds rimBounds)
        {
            var steerParts = new List<Transform>();
            Renderer leatherRimRenderer = null;

            foreach (var r in bmwModel.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (n.Contains("cockpit_steering_wheel_"))
                {
                    steerParts.Add(r.transform);
                    if (n.Contains("bump_leather"))
                        leatherRimRenderer = r;
                }
            }

            if (steerParts.Count == 0)
            {
                rimBounds = new Bounds(visualRoot.position + new Vector3(-0.39f, 0.89f, 0.28f), Vector3.one * 0.36f);
                return null;
            }

            if (leatherRimRenderer != null)
            {
                rimBounds = leatherRimRenderer.bounds;
            }
            else
            {
                rimBounds = steerParts[0].GetComponent<Renderer>().bounds;
                for (int i = 1; i < steerParts.Count; i++)
                    rimBounds.Encapsulate(steerParts[i].GetComponent<Renderer>().bounds);
            }

            // Compute true steering column tilt angle directly from circular rim Z-span vs X-diameter
            float diameter = Mathf.Max(0.28f, rimBounds.size.x);
            float sinTilt = Mathf.Clamp(rimBounds.size.z / diameter, 0.25f, 0.65f);
            float tiltRad = Mathf.Asin(sinTilt);
            // Steering column axis points forward (+Z) and slightly downward (-Y) into dashboard
            Vector3 columnAxis = new Vector3(0f, -Mathf.Sin(tiltRad), Mathf.Cos(tiltRad)).normalized;

            var pivotGo = new GameObject("SteeringWheelPivot");
            pivotGo.transform.SetParent(visualRoot, false);
            pivotGo.transform.position = rimBounds.center;
            pivotGo.transform.rotation = Quaternion.LookRotation(columnAxis, Vector3.up);

            foreach (var part in steerParts)
            {
                part.SetParent(pivotGo.transform, true);
            }

            return pivotGo.transform;
        }

        private static Transform RigGaugeNeedlePivot(Transform visualRoot, Transform bmwModel, string needleKeyword, string pivotName)
        {
            var needleParts = new List<Renderer>();
            foreach (var r in bmwModel.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.name.ToLowerInvariant().Contains(needleKeyword))
                    needleParts.Add(r);
            }

            if (needleParts.Count == 0) return null;

            Bounds nb = needleParts[0].bounds;
            for (int i = 1; i < needleParts.Count; i++) nb.Encapsulate(needleParts[i].bounds);

            // At 0 km/h & 0 RPM on BMW M5 F10 gauges, needles point down-and-left (7:30 position),
            // so the dial center cap sits near the upper-right corner of the needle bounding box.
            Vector3 hubPos = new Vector3(
                Mathf.Lerp(nb.min.x, nb.max.x, 0.84f),
                Mathf.Lerp(nb.min.y, nb.max.y, 0.84f),
                nb.center.z
            );

            // Refine hub position using vertex cluster density around the circular needle cap if mesh is readable
            var mf = needleParts[0].GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable)
            {
                Vector3[] verts = mf.sharedMesh.vertices;
                Vector3 sum = Vector3.zero;
                int count = 0;
                float midX = nb.center.x;
                float midY = nb.center.y;
                foreach (var v in verts)
                {
                    Vector3 wv = needleParts[0].transform.TransformPoint(v);
                    if (wv.x >= midX && wv.y >= midY)
                    {
                        sum += wv;
                        count++;
                    }
                }
                if (count > 3) hubPos = sum / count;
            }

            var pivotGo = new GameObject(pivotName);
            pivotGo.transform.SetParent(visualRoot, false);
            pivotGo.transform.position = hubPos;
            // Gauge cluster face tilts slightly upward (~14 deg) toward driver's eyes
            pivotGo.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -0.24f, 0.97f).normalized, Vector3.up);

            foreach (var r in needleParts)
            {
                r.transform.SetParent(pivotGo.transform, true);
            }

            return pivotGo.transform;
        }

        private static void SetupCarLightsAndParticles(
            Transform carRoot,
            GeneratedAssets assets,
            BmwSnowDriftController driftCtrl,
            BmwCockpitController cockpitCtrl,
            List<GameObject> volumetricObjects)
        {
            var lightsList = new List<Light>(2);
            var conesList = new List<GameObject>(2);

            float[] sideSigns = { -1f, 1f };
            for (int i = 0; i < 2; i++)
            {
                string sideName = sideSigns[i] < 0f ? "L" : "R";
                var hlGo = new GameObject($"Headlight_Xenon_{sideName}");
                hlGo.transform.SetParent(carRoot, false);
                hlGo.transform.localPosition = new Vector3(sideSigns[i] * 0.68f, 0.69f, 2.04f);
                hlGo.transform.localRotation = Quaternion.Euler(3.6f, sideSigns[i] * 1.5f, 0f);

                var spot = hlGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(0.88f, 0.94f, 1.0f);
                spot.intensity = 155f;
                spot.range = 62f;
                spot.spotAngle = 58f;
                spot.innerSpotAngle = 28f;
                // Left headlight casts soft shadows across snowbanks & pine trees [Requirement #6]
                spot.shadows = (i == 0) ? LightShadows.Soft : LightShadows.None;
                spot.shadowStrength = 0.85f;
                hlGo.AddComponent<UniversalAdditionalLightData>();
                lightsList.Add(spot);

                var coneGo = new GameObject($"VolumetricHeadlightCone_{sideName}");
                coneGo.transform.SetParent(hlGo.transform, false);
                coneGo.transform.localPosition = new Vector3(0f, 0f, 0.08f);
                coneGo.transform.localRotation = Quaternion.identity;
                coneGo.transform.localScale = new Vector3(1f, 0.82f, 1.15f);
                coneGo.AddComponent<MeshFilter>().sharedMesh = assets.VolumetricConeMesh;
                var coneMr = coneGo.AddComponent<MeshRenderer>();
                coneMr.sharedMaterial = assets.VolumetricHeadlightMat;
                coneMr.shadowCastingMode = ShadowCastingMode.Off;
                coneMr.receiveShadows = false;
                conesList.Add(coneGo);
                volumetricObjects.Add(coneGo);
            }

            cockpitCtrl.headlights = lightsList.ToArray();
            cockpitCtrl.volumetricHeadlightCones = conesList.ToArray();

            // Rear red brake / tail lights — strictly backward-pointing Spot lights so ZERO red light leaks forward into the cockpit gauges!
            var brakeLights = new Light[2];
            for (int i = 0; i < 2; i++)
            {
                var blGo = new GameObject($"BrakeTailLight_{(i == 0 ? "L" : "R")}");
                blGo.transform.SetParent(carRoot, false);
                blGo.transform.localPosition = new Vector3(sideSigns[i] * 0.70f, 0.76f, -2.35f);
                blGo.transform.localRotation = Quaternion.Euler(14f, 180f, 0f);
                var spot = blGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(1.0f, 0.08f, 0.04f);
                spot.intensity = 1.2f;
                spot.range = 4.8f;
                spot.spotAngle = 112f;
                spot.innerSpotAngle = 55f;
                spot.shadows = LightShadows.None;
                blGo.AddComponent<UniversalAdditionalLightData>();
                brakeLights[i] = spot;
            }
            driftCtrl.brakeLights = brakeLights;

            // Rear tire snow powder spray particle emitters [Requirement #9]
            driftCtrl.leftRearSnowSpray = CreateTireSnowSprayEmitter(carRoot, new Vector3(-0.82f, 0.14f, -1.62f), "RearLeft_SnowSpray", assets.SnowParticleMat);
            driftCtrl.rightRearSnowSpray = CreateTireSnowSprayEmitter(carRoot, new Vector3(0.82f, 0.14f, -1.62f), "RearRight_SnowSpray", assets.SnowParticleMat);
        }

        private static ParticleSystem CreateTireSnowSprayEmitter(Transform carRoot, Vector3 localPos, string name, Material snowMat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(carRoot, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(-22f, 180f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 6.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.95f);
            main.startColor = new Color(0.84f, 0.90f, 0.98f, 0.36f);
            main.gravityModifier = 0.25f;
            main.maxParticles = 240;

            var em = ps.emission;
            em.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 26f;
            shape.radius = 0.16f;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.45f, 1f, 2.2f));

            var colorOverLife = ps.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.82f, 0.92f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.18f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = snowMat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        private static ParticleSystem CreateAmbientSnowfall(Transform carTransform, Rigidbody carRb, Material snowMat)
        {
            var go = new GameObject("WinterSnowfall_Particles");
            var follow = go.AddComponent<SnowfallFollowCamera>();
            follow.target = carTransform;
            follow.targetBody = carRb;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.4f, 5.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
            main.startColor = new Color(0.92f, 0.96f, 1.0f, 0.78f);
            main.gravityModifier = 0.22f;
            main.maxParticles = 1400; // Crisp RAVE34 blizzard density while super light on Intel UHD!

            var em = ps.emission;
            em.rateOverTime = 320f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(34f, 10f, 38f);
            shape.rotation = new Vector3(90f, 0f, 0f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.85f;
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.45f;

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = snowMat;
            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.025f;
            psr.lengthScale = 1.15f;
            psr.shadowCastingMode = ShadowCastingMode.Off;

            return ps;
        }

        private static void CreateCarEnvironmentProbe(Transform carRoot)
        {
            var probeGo = new GameObject("HDR_EnvironmentReflectionProbe");
            probeGo.transform.SetParent(carRoot, false);
            probeGo.transform.localPosition = new Vector3(0f, 1.35f, 0.2f);

            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake; // Bakes HDR sky once on launch — zero per-frame GPU cost!
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.resolution = 128;
            probe.hdr = true;
            probe.size = new Vector3(24f, 16f, 24f);
            probe.cullingMask = 0; // Skybox only so interior cockpit meshes don't self-occlude hood sky reflections
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
        }

        private static void FlushTreeChunk(
            Transform parent,
            int chunkIndex,
            List<CombineInstance> trunkCombines,
            List<CombineInstance> boughCombines,
            Material barkMat,
            Material foliageMat)
        {
            var trunkMesh = new Mesh { name = $"ForestTrunks_Chunk_{chunkIndex}", indexFormat = IndexFormat.UInt32 };
            trunkMesh.CombineMeshes(trunkCombines.ToArray(), mergeSubMeshes: true, useMatrices: true);
            trunkMesh.RecalculateBounds();
            CreateOrReplaceAsset(trunkMesh, $"{GeneratedFolder}/ForestTrunks_Chunk_{chunkIndex}.asset");

            var boughMesh = new Mesh { name = $"ForestBoughs_Chunk_{chunkIndex}", indexFormat = IndexFormat.UInt32 };
            boughMesh.CombineMeshes(boughCombines.ToArray(), mergeSubMeshes: true, useMatrices: true);
            boughMesh.RecalculateBounds();
            CreateOrReplaceAsset(boughMesh, $"{GeneratedFolder}/ForestBoughs_Chunk_{chunkIndex}.asset");

            var chunkGo = new GameObject($"SpruceChunk_{chunkIndex}");
            chunkGo.transform.SetParent(parent, false);
            chunkGo.isStatic = true;

            var trunksGo = new GameObject("Trunks");
            trunksGo.transform.SetParent(chunkGo.transform, false);
            trunksGo.isStatic = true;
            trunksGo.AddComponent<MeshFilter>().sharedMesh = trunkMesh;
            trunksGo.AddComponent<MeshRenderer>().sharedMaterial = barkMat;

            var boughsGo = new GameObject("SnowBoughs_SSS");
            boughsGo.transform.SetParent(chunkGo.transform, false);
            boughsGo.isStatic = true;
            boughsGo.AddComponent<MeshFilter>().sharedMesh = boughMesh;
            boughsGo.AddComponent<MeshRenderer>().sharedMaterial = foliageMat;

            trunkCombines.Clear();
            boughCombines.Clear();
        }

        private static void BuildSpruceTreeMeshes(out Mesh trunkMesh, out Mesh boughsMesh)
        {
            trunkMesh = BuildTaperedConeFrustum(7, 0.36f, 0.10f, 0f, 8.8f);

            var tiers = new CombineInstance[5];
            tiers[0] = new CombineInstance { mesh = BuildTaperedConeFrustum(9, 3.10f, 0.55f, 0.7f, 4.4f), transform = Matrix4x4.identity };
            tiers[1] = new CombineInstance { mesh = BuildTaperedConeFrustum(9, 2.65f, 0.45f, 2.7f, 6.6f), transform = Matrix4x4.identity };
            tiers[2] = new CombineInstance { mesh = BuildTaperedConeFrustum(8, 2.15f, 0.34f, 4.9f, 8.8f), transform = Matrix4x4.identity };
            tiers[3] = new CombineInstance { mesh = BuildTaperedConeFrustum(8, 1.55f, 0.20f, 7.1f, 10.9f), transform = Matrix4x4.identity };
            tiers[4] = new CombineInstance { mesh = BuildTaperedConeFrustum(7, 0.95f, 0.03f, 9.3f, 13.0f), transform = Matrix4x4.identity };

            boughsMesh = new Mesh { name = "SpruceSnowBoughsMesh" };
            boughsMesh.CombineMeshes(tiers, mergeSubMeshes: true, useMatrices: true);
            boughsMesh.RecalculateNormals();
            boughsMesh.RecalculateTangents();
            boughsMesh.RecalculateBounds();
        }

        private static Mesh BuildTaperedConeFrustum(int sides, float bottomRadius, float topRadius, float yBottom, float yTop)
        {
            int ringVerts = sides + 1;
            var verts = new Vector3[ringVerts * 2 + 1];
            var uvs = new Vector2[verts.Length];
            var tris = new List<int>(sides * 9);

            for (int i = 0; i <= sides; i++)
            {
                float u = i / (float)sides;
                float ang = u * Mathf.PI * 2f;
                float wobble = 1f + Mathf.Sin(ang * 5f) * 0.07f;
                float cos = Mathf.Cos(ang) * wobble;
                float sin = Mathf.Sin(ang) * wobble;

                verts[i] = new Vector3(cos * bottomRadius, yBottom, sin * bottomRadius);
                uvs[i] = new Vector2(u, 0f);

                verts[ringVerts + i] = new Vector3(cos * topRadius, yTop, sin * topRadius);
                uvs[ringVerts + i] = new Vector2(u, 1f);
            }

            int baseCenterIdx = ringVerts * 2;
            verts[baseCenterIdx] = new Vector3(0f, yBottom + 0.15f, 0f);
            uvs[baseCenterIdx] = new Vector2(0.5f, 0.5f);

            for (int i = 0; i < sides; i++)
            {
                int b0 = i;
                int b1 = i + 1;
                int t0 = ringVerts + i;
                int t1 = ringVerts + i + 1;

                tris.Add(b0); tris.Add(t0); tris.Add(b1);
                tris.Add(b1); tris.Add(t0); tris.Add(t1);

                // Bottom skirt cap so branches look full from driver's low cockpit angle
                tris.Add(baseCenterIdx); tris.Add(b0); tris.Add(b1);
            }

            var mesh = new Mesh();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static Mesh BuildVolumetricConeMesh(int sides, float nearRadius, float farRadius, float length)
        {
            int ring = sides + 1;
            var verts = new Vector3[ring * 2];
            var uvs = new Vector2[ring * 2];
            var tris = new int[sides * 6];

            for (int i = 0; i <= sides; i++)
            {
                float u = i / (float)sides;
                float ang = u * Mathf.PI * 2f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);

                verts[i] = new Vector3(c * nearRadius, s * nearRadius, 0f);
                uvs[i] = new Vector2(u, 0f);

                verts[ring + i] = new Vector3(c * farRadius, s * farRadius, length);
                uvs[ring + i] = new Vector2(u, 1f);
            }

            int t = 0;
            for (int i = 0; i < sides; i++)
            {
                int a = i;
                int b = i + 1;
                int d = ring + i;
                int e = ring + i + 1;

                tris[t++] = a; tris[t++] = d; tris[t++] = b;
                tris[t++] = b; tris[t++] = d; tris[t++] = e;
            }

            var mesh = new Mesh { name = "VolumetricLightConeMesh" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void ConfigureMaterialTransparent(Material mat)
        {
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 0f);   // Alpha
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }

        private static void ExtractAndOptimizeSnowGlbAssets(ref GeneratedAssets assets)
        {
            string snowFolder = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "raw_models", "snow"));
            if (!Directory.Exists(snowFolder))
            {
                Debug.LogWarning($"[BMW Winter Drift] Folder '{snowFolder}' not found — using procedural fallback trees.");
                return;
            }

            Shader foliageCutoutSss = Shader.Find("DriftGame/WinterFoliageCutoutSSS");
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            string genSnowFolder = $"{GeneratedFolder}/SnowModels";
            if (!AssetDatabase.IsValidFolder(genSnowFolder))
                AssetDatabase.CreateFolder(GeneratedFolder, "SnowModels");

            // 1. Hero Foreground Spruce (spruce_tree.glb — 10k tris, textures capped to 512px compressed)
            var heroGlb = GlbModelExtractor.LoadGlb(Path.Combine(snowFolder, "spruce_tree.glb"));
            if (heroGlb != null)
            {
                Texture2D barkAlb = GlbModelExtractor.ExtractTexture(heroGlb, 0, $"{genSnowFolder}/HeroSpruce_Bark_Albedo", 512, isNormalMap: false);
                Texture2D barkNrm = GlbModelExtractor.ExtractTexture(heroGlb, 1, $"{genSnowFolder}/HeroSpruce_Bark_Normal", 512, isNormalMap: true);
                Texture2D branchAlb = GlbModelExtractor.ExtractTexture(heroGlb, 2, $"{genSnowFolder}/HeroSpruce_Branch_Albedo", 512, isNormalMap: false, alphaIsTransparency: true);
                Texture2D branchNrm = GlbModelExtractor.ExtractTexture(heroGlb, 3, $"{genSnowFolder}/HeroSpruce_Branch_Normal", 512, isNormalMap: true);

                GlbModelExtractor.ExtractAlignedBarkAndFoliage(
                    heroGlb,
                    (n, name, mat) => mat == 0,
                    (n, name, mat) => mat == 1,
                    targetHeightMeters: 13.8f,
                    "HeroSpruce_BarkMesh",
                    "HeroSpruce_FoliageMesh",
                    out Mesh heroBark,
                    out Mesh heroFoliage);

                if (heroBark != null && heroFoliage != null)
                {
                    CreateOrReplaceAsset(heroBark, $"{genSnowFolder}/HeroSpruce_BarkMesh.asset");
                    CreateOrReplaceAsset(heroFoliage, $"{genSnowFolder}/HeroSpruce_FoliageMesh.asset");

                    var barkMat = new Material(urpLit) { name = "HeroSpruce_Bark_Mat", enableInstancing = true };
                    if (barkAlb != null) barkMat.SetTexture("_BaseMap", barkAlb);
                    if (barkNrm != null) { barkMat.SetTexture("_BumpMap", barkNrm); barkMat.EnableKeyword("_NORMALMAP"); barkMat.SetFloat("_BumpScale", 1.0f); }
                    barkMat.SetFloat("_Smoothness", 0.16f);
                    CreateOrReplaceAsset(barkMat, $"{genSnowFolder}/HeroSpruce_Bark_Mat.mat");

                    var branchMat = new Material(foliageCutoutSss) { name = "HeroSpruce_Foliage_SSS", enableInstancing = true };
                    if (branchAlb != null) branchMat.SetTexture("_BaseMap", branchAlb);
                    if (branchNrm != null) branchMat.SetTexture("_BumpMap", branchNrm);
                    branchMat.SetFloat("_Cutoff", 0.28f);
                    branchMat.SetFloat("_SnowAmount", 0.80f);
                    branchMat.SetFloat("_SSSStrength", 1.35f);
                    CreateOrReplaceAsset(branchMat, $"{genSnowFolder}/HeroSpruce_Foliage_SSS.mat");

                    assets.HeroSpruceBarkMesh = heroBark;
                    assets.HeroSpruceFoliageMesh = heroFoliage;
                    assets.HeroSpruceBarkMat = barkMat;
                    assets.HeroSpruceFoliageMat = branchMat;
                }
            }

            // 2. Varied Mid/Deep Forest Winter Trees (low_poly_winter_tree_pack.glb — 5 distinct shapes, shared 512px atlas!)
            var winterPackGlb = GlbModelExtractor.LoadGlb(Path.Combine(snowFolder, "low_poly_winter_tree_pack.glb"));
            if (winterPackGlb != null)
            {
                Texture2D wpAlb = GlbModelExtractor.ExtractTexture(winterPackGlb, 0, $"{genSnowFolder}/WinterPack_Branches_Albedo", 512, isNormalMap: false, alphaIsTransparency: true);
                Texture2D wpNrm = GlbModelExtractor.ExtractTexture(winterPackGlb, 2, $"{genSnowFolder}/WinterPack_Branches_Normal", 512, isNormalMap: true);

                var wpMat = new Material(foliageCutoutSss) { name = "WinterPack_Foliage_SSS", enableInstancing = true };
                if (wpAlb != null) wpMat.SetTexture("_BaseMap", wpAlb);
                if (wpNrm != null) wpMat.SetTexture("_BumpMap", wpNrm);
                wpMat.SetFloat("_Cutoff", 0.30f);
                wpMat.SetFloat("_SnowAmount", 0.84f);
                wpMat.SetFloat("_SSSStrength", 1.25f);
                CreateOrReplaceAsset(wpMat, $"{genSnowFolder}/WinterPack_Foliage_SSS.mat");

                int[] variantNodes = { 4, 10, 12, 25, 33 };
                float[] variantHeights = { 11.8f, 13.4f, 12.6f, 14.6f, 12.2f };
                var extractedVariants = new List<Mesh>(variantNodes.Length);

                for (int v = 0; v < variantNodes.Length; v++)
                {
                    int targetNode = variantNodes[v];
                    Mesh vm = GlbModelExtractor.ExtractCombinedMesh(
                        winterPackGlb,
                        $"WinterTreeVariant_{v}",
                        (nIdx, name, mat) => nIdx == targetNode,
                        centerXZAndGroundY: true,
                        targetHeightMeters: variantHeights[v]);
                    if (vm != null)
                    {
                        CreateOrReplaceAsset(vm, $"{genSnowFolder}/WinterTreeVariant_{v}.asset");
                        extractedVariants.Add(vm);
                    }
                }

                if (extractedVariants.Count > 0)
                {
                    assets.WinterPackTreeMeshes = extractedVariants.ToArray();
                    assets.WinterPackFoliageMat = wpMat;
                }
            }

            // 3. Lightweight Roadside Snow Bushes & Bare Dead Winter Trees (snow_trees_pack_lowpoly.glb)
            var lowSnowGlb = GlbModelExtractor.LoadGlb(Path.Combine(snowFolder, "snow_trees_pack_lowpoly.glb"));
            if (lowSnowGlb != null)
            {
                Texture2D bushAlb = GlbModelExtractor.ExtractTexture(lowSnowGlb, 4, $"{genSnowFolder}/SnowBush_Albedo", 256, isNormalMap: false, alphaIsTransparency: true);
                Mesh bushMesh = GlbModelExtractor.ExtractCombinedMesh(
                    lowSnowGlb, "SnowBush_Mesh", (nIdx, name, mat) => nIdx == 12, centerXZAndGroundY: true, targetHeightMeters: 1.45f);
                if (bushMesh != null && bushAlb != null)
                {
                    CreateOrReplaceAsset(bushMesh, $"{genSnowFolder}/SnowBush_Mesh.asset");
                    var bushMat = new Material(foliageCutoutSss) { name = "SnowBush_SSS", enableInstancing = true };
                    bushMat.SetTexture("_BaseMap", bushAlb);
                    bushMat.SetFloat("_Cutoff", 0.28f);
                    bushMat.SetFloat("_SnowAmount", 0.90f);
                    CreateOrReplaceAsset(bushMat, $"{genSnowFolder}/SnowBush_SSS.mat");
                    assets.SnowBushMesh = bushMesh;
                    assets.SnowBushMat = bushMat;
                }

                Texture2D deadAlb = GlbModelExtractor.ExtractTexture(lowSnowGlb, 1, $"{genSnowFolder}/DeadWinterTree_Albedo", 512, isNormalMap: false, alphaIsTransparency: true);
                Mesh deadMesh = GlbModelExtractor.ExtractCombinedMesh(
                    lowSnowGlb, "DeadWinterTree_Mesh", (nIdx, name, mat) => nIdx == 6, centerXZAndGroundY: true, targetHeightMeters: 11.2f);
                if (deadMesh != null && deadAlb != null)
                {
                    CreateOrReplaceAsset(deadMesh, $"{genSnowFolder}/DeadWinterTree_Mesh.asset");
                    var deadMat = new Material(foliageCutoutSss) { name = "DeadWinterTree_SSS", enableInstancing = true };
                    deadMat.SetTexture("_BaseMap", deadAlb);
                    deadMat.SetFloat("_Cutoff", 0.30f);
                    deadMat.SetFloat("_SnowAmount", 0.65f);
                    CreateOrReplaceAsset(deadMat, $"{genSnowFolder}/DeadWinterTree_SSS.mat");
                    assets.DeadWinterTreeMesh = deadMesh;
                    assets.DeadWinterTreeMat = deadMat;
                }
            }

            // 4. Photogrammetry Abandoned Snow-Buried Car (abandoned_snow_carraw.glb — 500k tris decimated to ~15k + 1024px DXT1!)
            var snowCarGlb = GlbModelExtractor.LoadGlb(Path.Combine(snowFolder, "abandoned_snow_carraw.glb"));
            if (snowCarGlb != null)
            {
                Texture2D carAlb = GlbModelExtractor.ExtractTexture(snowCarGlb, 0, $"{genSnowFolder}/AbandonedSnowCar_Albedo", 1024, isNormalMap: false);
                Mesh rawCarMesh = GlbModelExtractor.ExtractCombinedMesh(snowCarGlb, "AbandonedSnowCar_Raw", null, centerXZAndGroundY: true);
                if (rawCarMesh != null)
                {
                    Mesh optCarMesh = GlbModelExtractor.DecimateMeshByVertexClustering(rawCarMesh, 88, "AbandonedSnowCar_Optimized");
                    Object.DestroyImmediate(rawCarMesh);

                    // Normalize horizontal car length to realistic 4.65 meters & ground Y = 0
                    Bounds cb = optCarMesh.bounds;
                    float horizLen = Mathf.Max(0.1f, Mathf.Max(cb.size.x, cb.size.z));
                    float carScale = 4.65f / horizLen;
                    Vector3[] cv = optCarMesh.vertices;
                    Vector3 cShift = new Vector3(-cb.center.x, -cb.min.y, -cb.center.z);
                    for (int i = 0; i < cv.Length; i++) cv[i] = (cv[i] + cShift) * carScale;
                    optCarMesh.vertices = cv;
                    optCarMesh.RecalculateBounds();

                    CreateOrReplaceAsset(optCarMesh, $"{genSnowFolder}/AbandonedSnowCar_Optimized.asset");

                    var snowCarMat = new Material(urpLit) { name = "AbandonedSnowCar_PBR", enableInstancing = true };
                    if (carAlb != null) snowCarMat.SetTexture("_BaseMap", carAlb);
                    snowCarMat.SetColor("_BaseColor", new Color(0.92f, 0.95f, 1.0f, 1f));
                    snowCarMat.SetFloat("_Smoothness", 0.22f);
                    CreateOrReplaceAsset(snowCarMat, $"{genSnowFolder}/AbandonedSnowCar_PBR.mat");

                    assets.AbandonedSnowCarMesh = optCarMesh;
                    assets.AbandonedSnowCarMat = snowCarMat;
                    Debug.Log($"[BMW Winter Drift] Zoptymalizowano zasypany samochód: {optCarMesh.triangles.Length / 3} trójkątów, wymiary={optCarMesh.bounds.size}");
                }
            }
        }

        private static void PopulateRealisticWinterForestAndProps(WinterForestTrack track, Transform trackRoot, GeneratedAssets assets)
        {
            var forestParent = new GameObject("SnowyWinterForest");
            forestParent.transform.SetParent(trackRoot, false);

            var nodes = track.Nodes;
            int nodeCount = nodes.Count;
            uint rng = 0x9E3779B9u;

            bool hasRealTrees = assets.WinterPackTreeMeshes != null && assets.WinterPackTreeMeshes.Length > 0;
            bool hasHeroSpruce = assets.HeroSpruceBarkMesh != null && assets.HeroSpruceFoliageMesh != null;

            if (!hasRealTrees)
            {
                // Fallback procedural spruces if GLBs are absent
                BuildSpruceTreeMeshes(out Mesh trunkMesh, out Mesh boughsMesh);
                CreateOrReplaceAsset(trunkMesh, $"{GeneratedFolder}/SpruceTrunkMesh.asset");
                CreateOrReplaceAsset(boughsMesh, $"{GeneratedFolder}/SpruceSnowBoughsMesh.asset");
                var tComb = new List<CombineInstance>(70);
                var bComb = new List<CombineInstance>(70);
                int cIdx = 0;
                for (int i = 0; i < nodeCount; i += 2)
                {
                    var n = nodes[i];
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float signedOff = side * 9.5f;
                        float h = track.EvaluateCrossSectionHeight(i, signedOff, n.CumulativeDistance);
                        Matrix4x4 m = Matrix4x4.TRS(n.Position + n.Right * signedOff + Vector3.up * h, Quaternion.identity, Vector3.one);
                        tComb.Add(new CombineInstance { mesh = trunkMesh, transform = m });
                        bComb.Add(new CombineInstance { mesh = boughsMesh, transform = m });
                        if (tComb.Count >= 65) FlushTreeChunk(forestParent.transform, cIdx++, tComb, bComb, assets.PineBarkMat, assets.PineFoliageMat);
                    }
                }
                if (tComb.Count > 0) FlushTreeChunk(forestParent.transform, cIdx, tComb, bComb, assets.PineBarkMat, assets.PineFoliageMat);
                return;
            }

            // A) Place ~72 Hero Foreground 3D Spruces (spruce_tree.glb) along immediate roadside curves with LOD distance culling
            if (hasHeroSpruce)
            {
                var heroBarkComb = new List<CombineInstance>(6);
                var heroFolComb = new List<CombineInstance>(6);
                int heroChunkIdx = 0;
                int heroStride = Mathf.Max(10, nodeCount / 72);

                for (int i = 4; i < nodeCount; i += heroStride)
                {
                    var n = nodes[i];
                    rng = rng * 1664525u + 1013904223u;
                    int side = ((rng & 1u) == 0u) ? -1 : 1;
                    float r01 = ((rng >> 8) & 1023u) / 1023f;
                    float r02 = ((rng >> 18) & 1023u) / 1023f;

                    float lateral = Mathf.Lerp(track.snowbankBreakthroughOffset + 0.5f, 9.8f, r01);
                    float signedOff = side * lateral;
                    float localH = track.EvaluateCrossSectionHeight(i, signedOff, n.CumulativeDistance);
                    Vector3 pos = n.Position + n.Right * signedOff + Vector3.up * (localH - 0.15f);
                    float scale = Mathf.Lerp(0.88f, 1.24f, r02);
                    Matrix4x4 trs = Matrix4x4.TRS(pos, Quaternion.Euler(0f, r01 * 360f, 0f), new Vector3(scale, scale * Mathf.Lerp(0.94f, 1.12f, r01), scale));

                    heroBarkComb.Add(new CombineInstance { mesh = assets.HeroSpruceBarkMesh, transform = trs });
                    heroFolComb.Add(new CombineInstance { mesh = assets.HeroSpruceFoliageMesh, transform = trs });

                    var colGo = new GameObject("TreeTrunkCollider");
                    colGo.transform.SetParent(forestParent.transform, false);
                    colGo.transform.position = pos + Vector3.up * (2.6f * scale);
                    var cap = colGo.AddComponent<CapsuleCollider>();
                    cap.radius = 0.35f * scale;
                    cap.height = 5.4f * scale;

                    if (heroBarkComb.Count >= 6)
                    {
                        FlushHeroSpruceChunkWithLod(forestParent.transform, heroChunkIdx++, heroBarkComb, heroFolComb, assets.HeroSpruceBarkMat, assets.HeroSpruceFoliageMat);
                    }
                }
                if (heroBarkComb.Count > 0)
                {
                    FlushHeroSpruceChunkWithLod(forestParent.transform, heroChunkIdx, heroBarkComb, heroFolComb, assets.HeroSpruceBarkMat, assets.HeroSpruceFoliageMat);
                }
            }

            // B) Dense Varied Winter Forest (5 real tree variants sharing 1 512px atlas!) + Snowy Bushes + Dead Winter Trees
            var winterComb = new List<CombineInstance>(55);
            var bushComb = new List<CombineInstance>(60);
            var deadComb = new List<CombineInstance>(28);
            int wpChunk = 0, bushChunk = 0, deadChunk = 0;

            for (int i = 0; i < nodeCount; i++)
            {
                var n = nodes[i];
                for (int side = -1; side <= 1; side += 2)
                {
                    // Roadside snowy bushes tucked right behind the snowbank crest
                    if (assets.SnowBushMesh != null && (i % 3 == 0))
                    {
                        rng = rng * 1664525u + 1013904223u;
                        if ((rng & 1023u) > 380u)
                        {
                            float rb1 = ((rng >> 9) & 1023u) / 1023f;
                            float rb2 = ((rng >> 19) & 1023u) / 1023f;
                            float bushLat = side * Mathf.Lerp(track.snowbankPeakOffset + 0.45f, track.snowbankBreakthroughOffset + 1.8f, rb1);
                            float bh = track.EvaluateCrossSectionHeight(i, bushLat, n.CumulativeDistance);
                            Vector3 bPos = n.Position + n.Right * bushLat + Vector3.up * (bh - 0.12f);
                            float bScale = Mathf.Lerp(0.85f, 1.45f, rb2);
                            bushComb.Add(new CombineInstance
                            {
                                mesh = assets.SnowBushMesh,
                                transform = Matrix4x4.TRS(bPos, Quaternion.Euler(0f, rb1 * 360f, 0f), Vector3.one * bScale)
                            });
                            if (bushComb.Count >= 55)
                                FlushSingleMaterialChunk(forestParent.transform, "SnowBushChunk", bushChunk++, bushComb, assets.SnowBushMat, castShadows: false);
                        }
                    }

                    // 3 rows of varied winter trees enclosing the snowy forest road
                    for (int row = 0; row < 3; row++)
                    {
                        rng = rng * 1664525u + 1013904223u;
                        uint skip = row == 0 ? 250u : (row == 1 ? 330u : 450u);
                        if ((rng & 1023u) < skip) continue;

                        float r01 = ((rng >> 10) & 1023u) / 1023f;
                        float r02 = ((rng >> 20) & 1023u) / 1023f;

                        float lateral = row == 0
                            ? Mathf.Lerp(track.snowbankBreakthroughOffset + 0.7f, 11.4f, r01)
                            : (row == 1 ? Mathf.Lerp(11.8f, 20.2f, r01) : Mathf.Lerp(21.0f, 34.5f, r01));

                        float signedOff = side * lateral;
                        float localH = Mathf.Abs(signedOff) <= track.totalMeshHalfWidth
                            ? track.EvaluateCrossSectionHeight(i, signedOff, n.CumulativeDistance)
                            : -n.Position.y;

                        Vector3 pos = n.Position + n.Right * signedOff + n.Forward * ((r02 - 0.5f) * 2.8f) + Vector3.up * (localH - 0.16f);
                        float scale = Mathf.Lerp(0.88f, 1.38f, (r01 + r02) * 0.5f);
                        Quaternion rot = Quaternion.Euler((r01 - 0.5f) * 3f, r02 * 360f, (r02 - 0.5f) * 3f);
                        Matrix4x4 trs = Matrix4x4.TRS(pos, rot, new Vector3(scale, scale * Mathf.Lerp(0.94f, 1.18f, r02), scale));

                        // Occasional bare winter dead tree snag (~8%) for authentic forest variety
                        if (assets.DeadWinterTreeMesh != null && ((rng >> 4) & 31u) == 0u)
                        {
                            deadComb.Add(new CombineInstance { mesh = assets.DeadWinterTreeMesh, transform = trs });
                            if (deadComb.Count >= 24)
                                FlushSingleMaterialChunk(forestParent.transform, "DeadTreeChunk", deadChunk++, deadComb, assets.DeadWinterTreeMat, castShadows: true);
                        }
                        else
                        {
                            // Use richer higher-detail tree variants close to road (row 0) and lighter variants deeper in forest (row 2)
                            int variantCount = assets.WinterPackTreeMeshes.Length;
                            int vIdx = row == 0
                                ? (int)((rng >> 5) % (uint)variantCount)
                                : ((rng >> 5) % 2u == 0u ? 0 : variantCount - 1);
                            Mesh chosen = assets.WinterPackTreeMeshes[Mathf.Clamp(vIdx, 0, variantCount - 1)];

                            winterComb.Add(new CombineInstance { mesh = chosen, transform = trs });
                            if (winterComb.Count >= 48)
                                FlushSingleMaterialChunk(forestParent.transform, "WinterForestChunk", wpChunk++, winterComb, assets.WinterPackFoliageMat, castShadows: true);
                        }

                        if (row == 0 && (i % 2 == 0) && lateral < 10.6f)
                        {
                            var colGo = new GameObject("TreeTrunkCollider");
                            colGo.transform.SetParent(forestParent.transform, false);
                            colGo.transform.position = pos + Vector3.up * (2.5f * scale);
                            var cap = colGo.AddComponent<CapsuleCollider>();
                            cap.radius = 0.34f * scale;
                            cap.height = 5.2f * scale;
                        }
                    }
                }
            }

            if (winterComb.Count > 0)
                FlushSingleMaterialChunk(forestParent.transform, "WinterForestChunk", wpChunk, winterComb, assets.WinterPackFoliageMat, castShadows: true);
            if (bushComb.Count > 0)
                FlushSingleMaterialChunk(forestParent.transform, "SnowBushChunk", bushChunk, bushComb, assets.SnowBushMat, castShadows: false);
            if (deadComb.Count > 0)
                FlushSingleMaterialChunk(forestParent.transform, "DeadTreeChunk", deadChunk, deadComb, assets.DeadWinterTreeMat, castShadows: true);

            // C) Place 6 Snow-Buried Abandoned Roadside Cars (abandoned_snow_carraw.glb) partially buried in snowbanks!
            if (assets.AbandonedSnowCarMesh != null && assets.AbandonedSnowCarMat != null)
            {
                var carsParent = new GameObject("AbandonedSnowCars");
                carsParent.transform.SetParent(trackRoot, false);

                // First car placed right at node 16 (~60m ahead of spawn!) on the right snowbank, plus 5 more around the forest loop
                int[] carNodes =
                {
                    16,
                    nodeCount / 6,
                    (nodeCount * 2) / 6,
                    (nodeCount * 3) / 6,
                    (nodeCount * 4) / 6,
                    (nodeCount * 5) / 6
                };

                for (int c = 0; c < carNodes.Length; c++)
                {
                    int idx = Mathf.Clamp(carNodes[c], 0, nodeCount - 1);
                    var n = nodes[idx];
                    int side = (c % 2 == 0) ? 1 : -1;
                    // Stranded half-on / half-in the roadside snowbank shoulder
                    float carLat = side * (track.roadHalfWidth + 1.25f);
                    float bankH = track.EvaluateCrossSectionHeight(idx, carLat, n.CumulativeDistance);

                    var parkedGo = new GameObject($"AbandonedSnowCar_{c}");
                    parkedGo.transform.SetParent(carsParent.transform, false);
                    parkedGo.transform.position = n.Position + n.Right * carLat + Vector3.up * (bankH - 0.16f);

                    // Angled naturally as if slid into the snowdrift during a blizzard
                    float yawSkew = side * ((c % 3 == 0) ? 16f : -12f) + ((c % 2 == 0) ? 0f : 180f);
                    float rollTilt = -side * 5.5f;
                    parkedGo.transform.rotation = Quaternion.LookRotation(n.Forward, Vector3.up) * Quaternion.Euler(2f, yawSkew, rollTilt);
                    parkedGo.isStatic = true;

                    var mf = parkedGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = assets.AbandonedSnowCarMesh;
                    var mr = parkedGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = assets.AbandonedSnowCarMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;

                    var bc = parkedGo.AddComponent<BoxCollider>();
                    bc.center = assets.AbandonedSnowCarMesh.bounds.center;
                    bc.size = assets.AbandonedSnowCarMesh.bounds.size * 0.90f;

                    // Distance cull beyond ~115m in winter fog so only nearby parked car renders on Intel UHD
                    var lodGroup = parkedGo.AddComponent<LODGroup>();
                    lodGroup.SetLODs(new[] { new LOD(0.035f, new Renderer[] { mr }) });
                    lodGroup.RecalculateBounds();
                }
            }
        }

        private static void FlushHeroSpruceChunkWithLod(
            Transform parent,
            int chunkIndex,
            List<CombineInstance> barkComb,
            List<CombineInstance> folComb,
            Material barkMat,
            Material folMat)
        {
            var barkMesh = new Mesh { name = $"HeroSpruceBark_Chunk_{chunkIndex}", indexFormat = IndexFormat.UInt32 };
            barkMesh.CombineMeshes(barkComb.ToArray(), mergeSubMeshes: true, useMatrices: true);
            barkMesh.RecalculateBounds();
            CreateOrReplaceAsset(barkMesh, $"{GeneratedFolder}/SnowModels/HeroSpruceBark_Chunk_{chunkIndex}.asset");

            var folMesh = new Mesh { name = $"HeroSpruceFol_Chunk_{chunkIndex}", indexFormat = IndexFormat.UInt32 };
            folMesh.CombineMeshes(folComb.ToArray(), mergeSubMeshes: true, useMatrices: true);
            folMesh.RecalculateBounds();
            CreateOrReplaceAsset(folMesh, $"{GeneratedFolder}/SnowModels/HeroSpruceFol_Chunk_{chunkIndex}.asset");

            var chunkGo = new GameObject($"HeroSpruceChunk_{chunkIndex}");
            chunkGo.transform.SetParent(parent, false);
            chunkGo.isStatic = true;

            var bGo = new GameObject("HeroBark");
            bGo.transform.SetParent(chunkGo.transform, false);
            bGo.isStatic = true;
            bGo.AddComponent<MeshFilter>().sharedMesh = barkMesh;
            var bMr = bGo.AddComponent<MeshRenderer>();
            bMr.sharedMaterial = barkMat;

            var fGo = new GameObject("HeroBranches_SSS");
            fGo.transform.SetParent(chunkGo.transform, false);
            fGo.isStatic = true;
            fGo.AddComponent<MeshFilter>().sharedMesh = folMesh;
            var fMr = fGo.AddComponent<MeshRenderer>();
            fMr.sharedMaterial = folMat;

            var lod = chunkGo.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.06f, new Renderer[] { bMr, fMr }) });
            lod.RecalculateBounds();

            barkComb.Clear();
            folComb.Clear();
        }

        private static void FlushSingleMaterialChunk(
            Transform parent,
            string prefix,
            int chunkIndex,
            List<CombineInstance> combines,
            Material mat,
            bool castShadows)
        {
            var mesh = new Mesh { name = $"{prefix}_{chunkIndex}", indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(combines.ToArray(), mergeSubMeshes: true, useMatrices: true);
            mesh.RecalculateBounds();
            CreateOrReplaceAsset(mesh, $"{GeneratedFolder}/SnowModels/{prefix}_{chunkIndex}.asset");

            var go = new GameObject($"{prefix}_{chunkIndex}");
            go.transform.SetParent(parent, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;

            combines.Clear();
        }

        private static Texture2D SaveCrispUiOrGaugeTexture(Texture2D runtimeTex, string assetPath)
        {
            byte[] png = runtimeTex.EncodeToPNG();
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            File.WriteAllBytes(fullPath, png);
            Object.DestroyImmediate(runtimeTex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.mipmapEnabled = false; // Zero mipmap downsampling blur on cockpit gauge digits!
                ti.maxTextureSize = 2048;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.filterMode = FilterMode.Bilinear;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D SavePngTexture(Texture2D runtimeTex, string assetPath, bool isNormal, bool sRGB, bool alphaIsTransparency = false)
        {
            byte[] png = runtimeTex.EncodeToPNG();
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            File.WriteAllBytes(fullPath, png);
            Object.DestroyImmediate(runtimeTex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = sRGB && !isNormal;
                ti.alphaIsTransparency = alphaIsTransparency;
                ti.wrapMode = alphaIsTransparency ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 4;
                ti.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static void CreateOrReplaceAsset(Object asset, string path)
        {
            Object existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null)
            {
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.CreateAsset(asset, path);
        }

        private static void RegisterSceneInBuildSettings(string scenePath)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == scenePath);
            scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static string SanitizeFileName(string raw)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                raw = raw.Replace(c, '_');
            return raw.Replace(' ', '_');
        }
    }
}
