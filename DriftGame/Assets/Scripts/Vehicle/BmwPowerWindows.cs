using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Interactive BMW M5 F10 power front side windows (driver glassLF + passenger glassRF):
    /// - Hold [G] to lower the windows smoothly along their true curved tumblehome door track,
    /// - Hold [T] to raise the windows back up cleanly into the roof weatherstrip seal,
    /// - Drives the shader's _WindowOpenClip door-sill cutout so glass & snow droplets slide cleanly
    ///   inside the door pocket with ZERO clipping through the leather door card or outer door skin,
    /// - Exposes live WindowOpenAmount (0..1) and motor state for dynamic V8/wind cabin acoustics!
    /// </summary>
    [DefaultExecutionOrder(96)]
    public sealed class BmwPowerWindows : MonoBehaviour
    {
        [Header("Power Window Tuning")]
        [Tooltip("Seconds to travel from fully closed (0) to fully lowered (1).")]
        public float lowerDurationSec = 2.35f;
        [Tooltip("Seconds to travel from fully lowered (1) back to closed (0) against gravity.")]
        public float raiseDurationSec = 2.60f;

        private struct DoorWindowRig
        {
            public Transform transform;
            public Renderer renderer;
            public Vector3 baseLocalPos;
            public Vector3 fullLowerLocalOffset;
            public Material material;
        }

        private readonly List<DoorWindowRig> frontWindows = new List<DoorWindowRig>(2);
        private static readonly int WindowOpenClipId = Shader.PropertyToID("_WindowOpenClip");

        private float windowOpen; // 0 = closed, 1 = fully open
        private int motorDir;     // +1 lowering (G), -1 raising (T), 0 idle
        private bool initialized;

        public float WindowOpenAmount => windowOpen;
        public int WindowMotorDirection => motorDir;
        public string WindowToastText { get; private set; } = string.Empty;
        public float WindowToastTimer { get; private set; }
        public float StopThudPulse { get; private set; }

        private void Start()
        {
            InitializePowerWindows();
        }

        public void InitializePowerWindows()
        {
            if (initialized) return;
            initialized = true;

            frontWindows.Clear();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                if (!n.Contains("cockpit_glasslf_window") && !n.Contains("cockpit_glassrf_window"))
                    continue;

                var mf = r.GetComponent<MeshFilter>();
                Vector3 slideCarSpace = ComputeWindowTumblehomeSlideCarSpace(r, mf);

                Transform parent = r.transform.parent;
                Vector3 worldDelta = transform.TransformVector(slideCarSpace);
                Vector3 localDelta = parent != null ? parent.InverseTransformVector(worldDelta) : worldDelta;

                frontWindows.Add(new DoorWindowRig
                {
                    transform = r.transform,
                    renderer = r,
                    baseLocalPos = r.transform.localPosition,
                    fullLowerLocalOffset = localDelta,
                    material = r.sharedMaterial
                });
            }

            ApplyWindowPose();
        }

        private Vector3 ComputeWindowTumblehomeSlideCarSpace(Renderer r, MeshFilter mf)
        {
            bool isLeft = r.gameObject.name.ToLowerInvariant().Contains("glasslf");
            // Measured BMW M5 F10 fallback from GLB (H = 0.406m, tumblehome DX = +-0.161m)
            Vector3 fallback = new Vector3(isLeft ? -0.152f : 0.152f, -0.392f, 0f);
            if (mf == null || mf.sharedMesh == null) return fallback;

            Vector3[] verts = mf.sharedMesh.vertices;
            if (verts == null || verts.Length < 4) return fallback;

            Transform gt = r.transform;
            float minY = float.MaxValue, maxY = float.MinValue;
            var carPts = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 cp = transform.InverseTransformPoint(gt.TransformPoint(verts[i]));
                carPts[i] = cp;
                if (cp.y < minY) minY = cp.y;
                if (cp.y > maxY) maxY = cp.y;
            }

            float height = maxY - minY;
            if (height < 0.15f) return fallback;

            float botXSum = 0f, topXSum = 0f;
            int botCnt = 0, topCnt = 0;
            for (int i = 0; i < carPts.Length; i++)
            {
                float t = (carPts[i].y - minY) / height;
                if (t < 0.16f) { botXSum += carPts[i].x; botCnt++; }
                else if (t > 0.84f) { topXSum += carPts[i].x; topCnt++; }
            }

            float tiltDX = (botCnt > 0 && topCnt > 0)
                ? (botXSum / botCnt) - (topXSum / topCnt)
                : (isLeft ? -0.160f : 0.160f);

            // Follow exact door glass tumblehome plane smoothly into the rubber beltline seal
            return new Vector3(tiltDX * 0.94f, -height * 0.96f, 0f);
        }

        private void Update()
        {
            if (!initialized) InitializePowerWindows();

            float dt = Time.deltaTime;
            if (WindowToastTimer > 0f)
                WindowToastTimer = Mathf.Max(0f, WindowToastTimer - dt);
            if (StopThudPulse > 0f)
                StopThudPulse = Mathf.Max(0f, StopThudPulse - dt * 8f);

            var kb = Keyboard.current;
            bool holdLower = kb != null && kb.gKey.isPressed;
            bool holdRaise = kb != null && kb.tKey.isPressed;

            int desiredDir = 0;
            if (holdLower && !holdRaise) desiredDir = 1;
            else if (holdRaise && !holdLower) desiredDir = -1;

            float prevOpen = windowOpen;
            motorDir = 0;

            if (desiredDir > 0 && windowOpen < 1f)
            {
                motorDir = 1;
                windowOpen = Mathf.Clamp01(windowOpen + dt / Mathf.Max(0.4f, lowerDurationSec));
                if (windowOpen >= 1f && prevOpen < 1f)
                    StopThudPulse = 1f;
            }
            else if (desiredDir < 0 && windowOpen > 0f)
            {
                motorDir = -1;
                windowOpen = Mathf.Clamp01(windowOpen - dt / Mathf.Max(0.4f, raiseDurationSec));
                if (windowOpen <= 0f && prevOpen > 0f)
                    StopThudPulse = 1f;
            }

            if (Mathf.Abs(windowOpen - prevOpen) > 0.00001f)
            {
                ApplyWindowPose();

                int pct = Mathf.RoundToInt(windowOpen * 100f);
                if (pct <= 0) WindowToastText = "SZYBY BOCZNE: ZAMKNIĘTE";
                else if (pct >= 100) WindowToastText = "SZYBY BOCZNE: OTWARTE (100%)";
                else WindowToastText = $"SZYBY BOCZNE: OTWARCIE {pct}% (T — w górę / G — w dół)";
                WindowToastTimer = 1.6f;
            }
        }

        private void ApplyWindowPose()
        {
            float clipV = windowOpen <= 0.001f ? -0.05f : Mathf.Lerp(0.0f, 0.995f, windowOpen);
            bool fullyHidden = windowOpen >= 0.995f;

            for (int i = 0; i < frontWindows.Count; i++)
            {
                DoorWindowRig rig = frontWindows[i];
                if (rig.transform == null || rig.renderer == null) continue;

                // Keep material reference synced if BmwWindshieldSnowAndWipers swapped it after Start
                Material activeMat = rig.renderer.sharedMaterial;
                if (activeMat != null)
                {
                    rig.material = activeMat;
                    frontWindows[i] = rig;
                    if (activeMat.HasProperty(WindowOpenClipId))
                        activeMat.SetFloat(WindowOpenClipId, clipV);
                }

                rig.transform.localPosition = rig.baseLocalPos + rig.fullLowerLocalOffset * windowOpen;
                rig.renderer.enabled = !fullyHidden;
            }
        }
    }
}
