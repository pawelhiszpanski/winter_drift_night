using UnityEngine;

namespace DriftGame.Rendering
{
    /// <summary>
    /// Implements true mathematical Planar Reflections optimized for Intel UHD Graphics:
    /// 1) Cockpit Rearview & Left Side Mirrors (reflecting driver eye ray across mirror plane),
    /// 2) Planar Road/Ice Reflection (reflecting main camera across the local road plane with an
    ///    oblique near-clip matrix and binding _PlanarReflectionTex on the snow road shader).
    /// Cameras stagger updates across frames so only ONE low-res reflection camera renders per frame!
    /// [Requirement #7: Odbicia planarne]
    /// </summary>
    public sealed class PlanarReflectionSystem : MonoBehaviour
    {
        [Header("Source Reference")]
        public Camera mainCamera;
        public Transform carTransform;

        [Header("Cockpit Planar Mirrors")]
        public Camera centerMirrorCamera;
        public Transform centerMirrorPlane;
        public Camera leftMirrorCamera;
        public Transform leftMirrorPlane;

        [Header("Planar Road / Ice Reflection")]
        public Camera roadPlanarCamera;
        public Material snowRoadMaterial;
        [Range(0f, 1f)]
        public float roadPlanarIntensity = 0.42f;

        public bool planarReflectionsEnabled = true;

        private RenderTexture centerMirrorRT;
        private RenderTexture leftMirrorRT;
        private RenderTexture roadPlanarRT;
        private int frameCounter;

        private static readonly int PlanarReflectionTexId = Shader.PropertyToID("_PlanarReflectionTex");
        private static readonly int PlanarReflectionIntensityId = Shader.PropertyToID("_PlanarReflectionIntensity");

        public Material centerMirrorMaterial;
        public Material leftMirrorMaterial;

        private void Start()
        {
            if (mainCamera == null) mainCamera = Camera.main;

            centerMirrorRT = CreateLowResRT("CenterMirror_PlanarRT", 256, 128);
            leftMirrorRT = CreateLowResRT("LeftMirror_PlanarRT", 256, 128);
            roadPlanarRT = CreateLowResRT("RoadIce_PlanarRT", 384, 192);

            if (centerMirrorCamera != null) centerMirrorCamera.targetTexture = centerMirrorRT;
            if (leftMirrorCamera != null) leftMirrorCamera.targetTexture = leftMirrorRT;
            if (roadPlanarCamera != null) roadPlanarCamera.targetTexture = roadPlanarRT;

            if (centerMirrorMaterial != null) centerMirrorMaterial.mainTexture = centerMirrorRT;
            if (leftMirrorMaterial != null) leftMirrorMaterial.mainTexture = leftMirrorRT;
            if (snowRoadMaterial != null)
            {
                snowRoadMaterial.SetTexture(PlanarReflectionTexId, roadPlanarRT);
                snowRoadMaterial.SetFloat(PlanarReflectionIntensityId, roadPlanarIntensity);
            }
        }

        private void LateUpdate()
        {
            if (mainCamera == null) return;

            if (!planarReflectionsEnabled)
            {
                if (centerMirrorCamera != null) centerMirrorCamera.enabled = false;
                if (leftMirrorCamera != null) leftMirrorCamera.enabled = false;
                if (roadPlanarCamera != null) roadPlanarCamera.enabled = false;
                if (snowRoadMaterial != null) snowRoadMaterial.SetFloat(PlanarReflectionIntensityId, 0f);
                return;
            }

            if (snowRoadMaterial != null)
                snowRoadMaterial.SetFloat(PlanarReflectionIntensityId, roadPlanarIntensity);

            // Stagger across 3 frames so Intel UHD renders at most 1 tiny planar pass per frame (20 Hz each, silky smooth)
            frameCounter = (frameCounter + 1) % 3;

            UpdateCockpitMirrorPose(centerMirrorCamera, centerMirrorPlane, fov: 36f, activeThisFrame: frameCounter == 0);
            UpdateCockpitMirrorPose(leftMirrorCamera, leftMirrorPlane, fov: 34f, activeThisFrame: frameCounter == 1);
            UpdateRoadPlanarReflection(activeThisFrame: frameCounter == 2);
        }

        private void UpdateCockpitMirrorPose(Camera mirrorCam, Transform mirrorSurface, float fov, bool activeThisFrame)
        {
            if (mirrorCam == null || mirrorSurface == null || carTransform == null)
                return;

            mirrorCam.enabled = activeThisFrame;
            if (!activeThisFrame) return;

            // Mirror surface normal faces backward into the cabin toward driver (-car.forward with natural driver angle)
            Vector3 mirrorPos = mirrorSurface.position;
            Vector3 mirrorNormal = mirrorSurface.forward; // Configured by scene builder to point toward driver/rear
            Vector3 eyeToMirror = (mirrorPos - mainCamera.transform.position).normalized;
            Vector3 reflectedDir = Vector3.Reflect(eyeToMirror, mirrorNormal).normalized;

            // Keep horizon upright relative to car roof
            mirrorCam.transform.SetPositionAndRotation(mirrorPos + reflectedDir * 0.08f, Quaternion.LookRotation(reflectedDir, carTransform.up));
            mirrorCam.fieldOfView = fov;
        }

        private void UpdateRoadPlanarReflection(bool activeThisFrame)
        {
            if (roadPlanarCamera == null || carTransform == null)
                return;

            roadPlanarCamera.enabled = activeThisFrame;
            if (!activeThisFrame) return;

            Vector3 planePos = carTransform.position + carTransform.up * 0.03f;
            Vector3 planeNormal = carTransform.up;

            // Reflect main camera across the local road plane: P' = R * P
            float d = -Vector3.Dot(planeNormal, planePos) - 0.02f;
            Vector4 reflectionPlane = new Vector4(planeNormal.x, planeNormal.y, planeNormal.z, d);

            Matrix4x4 reflectionMat = CalculateReflectionMatrix(reflectionPlane);
            Vector3 reflectedPos = reflectionMat.MultiplyPoint3x4(mainCamera.transform.position);
            Vector3 reflectedFwd = reflectionMat.MultiplyVector(mainCamera.transform.forward);
            Vector3 reflectedUp = reflectionMat.MultiplyVector(mainCamera.transform.up);

            roadPlanarCamera.ResetProjectionMatrix();
            roadPlanarCamera.fieldOfView = mainCamera.fieldOfView;
            roadPlanarCamera.nearClipPlane = 0.3f;
            roadPlanarCamera.farClipPlane = 115f;
            roadPlanarCamera.transform.SetPositionAndRotation(reflectedPos, Quaternion.LookRotation(reflectedFwd, reflectedUp));

            // Oblique clip plane so geometry below the road surface doesn't bleed into planar reflection
            Vector4 camSpacePlane = CameraSpacePlane(roadPlanarCamera, planePos, planeNormal, 1.0f);
            roadPlanarCamera.projectionMatrix = roadPlanarCamera.CalculateObliqueMatrix(camSpacePlane);
        }

        private static RenderTexture CreateLowResRT(string name, int width, int height)
        {
            var rt = new RenderTexture(width, height, 16, RenderTextureFormat.DefaultHDR)
            {
                name = name,
                useMipMap = false,
                autoGenerateMips = false,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            rt.Create();
            return rt;
        }

        private static Matrix4x4 CalculateReflectionMatrix(Vector4 plane)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = 1f - 2f * plane[0] * plane[0];
            m.m01 = -2f * plane[0] * plane[1];
            m.m02 = -2f * plane[0] * plane[2];
            m.m03 = -2f * plane[3] * plane[0];

            m.m10 = -2f * plane[1] * plane[0];
            m.m11 = 1f - 2f * plane[1] * plane[1];
            m.m12 = -2f * plane[1] * plane[2];
            m.m13 = -2f * plane[3] * plane[1];

            m.m20 = -2f * plane[2] * plane[0];
            m.m21 = -2f * plane[2] * plane[1];
            m.m22 = 1f - 2f * plane[2] * plane[2];
            m.m23 = -2f * plane[3] * plane[2];

            m.m30 = 0f;
            m.m31 = 0f;
            m.m32 = 0f;
            m.m33 = 1f;
            return m;
        }

        private static Vector4 CameraSpacePlane(Camera cam, Vector3 pos, Vector3 normal, float sideSign)
        {
            Vector3 offsetPos = pos + normal * 0.04f;
            Matrix4x4 m = cam.worldToCameraMatrix;
            Vector3 cPos = m.MultiplyPoint3x4(offsetPos);
            Vector3 cNormal = m.MultiplyVector(normal).normalized * sideSign;
            return new Vector4(cNormal.x, cNormal.y, cNormal.z, -Vector3.Dot(cPos, cNormal));
        }

        private void OnDestroy()
        {
            if (centerMirrorRT != null) centerMirrorRT.Release();
            if (leftMirrorRT != null) leftMirrorRT.Release();
            if (roadPlanarRT != null) roadPlanarRT.Release();
        }
    }
}
