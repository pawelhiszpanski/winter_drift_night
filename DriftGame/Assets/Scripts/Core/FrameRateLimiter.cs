using UnityEngine;

namespace DriftGame.Core
{
    /// <summary>
    /// Caps runtime frame rate to 60 FPS to keep laptop GPU/CPU temperatures and fan noise low.
    /// Automatically applies on startup without requiring a scene object.
    /// </summary>
    public sealed class FrameRateLimiter : MonoBehaviour
    {
        [SerializeField, Range(30, 120)]
        private int targetFps = 60;

        [SerializeField]
        private bool useVSync = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyDefaultCapOnLoad()
        {
            ApplySettings(60, useVSync: false);
        }

        private void Awake()
        {
            ApplySettings(targetFps, useVSync);
        }

        public static void ApplySettings(int fps, bool useVSync)
        {
            if (useVSync)
            {
                QualitySettings.vSyncCount = 1;
                Application.targetFrameRate = fps;
            }
            else
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = fps;
            }
        }
    }
}
