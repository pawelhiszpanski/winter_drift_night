using UnityEngine;

namespace DriftGame.Environment
{
    /// <summary>
    /// Upgrades roadside streetlamps at runtime (without requiring a full scene rebuild) from
    /// rigid streaky volumetric cone meshes to natural, silky Mie-scattering winter mist halos
    /// and softens their SpotLight ground falloff for authentic snowy night forest atmosphere.
    /// </summary>
    public static class StreetlampAtmosphereUpgrader
    {
        private static Mesh sharedHaloQuad;

        public static void ApplyToSceneStreetlamps()
        {
            Mesh haloQuad = GetOrCreateHaloQuadMesh();

            // 1. Replace every rigid streaky StreetlampVolumetricCone mesh with our GPU-billboarded mist halo quad
            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            Material upgradedLampMat = null;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                string name = mr.gameObject.name;
                if (!name.Contains("StreetlampVolumetricCone") && !name.Contains("StreetlampMistHalo"))
                    continue;

                var mf = mr.GetComponent<MeshFilter>();
                if (mf != null)
                    mf.sharedMesh = haloQuad;

                mr.transform.localPosition = Vector3.zero;
                mr.transform.localRotation = Quaternion.identity;
                mr.transform.localScale = Vector3.one;

                Material m = mr.sharedMaterial;
                if (m != null && upgradedLampMat == null)
                {
                    upgradedLampMat = m;
                    ConfigureStreetlampHaloMaterial(upgradedLampMat);
                }
            }

            // 2. Widen and soften StreetlampSpotLights so snow illumination diffuses organically with no harsh bands
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l == null || l.type != LightType.Spot) continue;
                if (!l.gameObject.name.Contains("StreetlampSpotLight")) continue;

                l.color = new Color(1.0f, 0.78f, 0.50f);
                l.intensity = 66f;
                l.range = 28f;
                l.spotAngle = 122f;
                l.innerSpotAngle = 26f;
            }
        }

        public static void ConfigureStreetlampHaloMaterial(Material mat)
        {
            if (mat == null) return;
            mat.SetFloat("_BillboardHalo", 1f);
            mat.SetFloat("_CullMode", 0f);
            mat.SetColor("_BeamColor", new Color(1.18f, 0.86f, 0.52f, 0.34f));
            mat.SetVector("_HaloSize", new Vector4(8.8f, 9.8f, 0f, 0f));
            mat.SetFloat("_Intensity", 0.92f);
            mat.SetFloat("_DepthFade", 2.6f);
            mat.SetFloat("_NearCameraFade", 2.4f);
            mat.SetFloat("_NoiseScale", 0.22f);
            mat.SetFloat("_NoiseStrength", 0.24f);
        }

        public static Mesh GetOrCreateHaloQuadMesh()
        {
            if (sharedHaloQuad != null) return sharedHaloQuad;

            sharedHaloQuad = new Mesh { name = "StreetlampMistHaloQuad" };
            sharedHaloQuad.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f)
            };
            sharedHaloQuad.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back
            };
            sharedHaloQuad.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            sharedHaloQuad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            // Generous world-space bounds so GPU-billboarded 9m mist halo is never frustum-culled prematurely!
            sharedHaloQuad.bounds = new Bounds(Vector3.zero, new Vector3(12f, 12f, 12f));
            return sharedHaloQuad;
        }
    }
}
