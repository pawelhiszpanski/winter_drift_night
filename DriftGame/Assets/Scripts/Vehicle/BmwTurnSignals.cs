using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DriftGame.Vehicle
{
    /// <summary>
    /// Authentic BMW M5 F10 turn signals & hazard warning system:
    /// - [H] toggles Hazard Warning Lights (all 4 corners + wing-mirror repeaters + pulsing red dash triangle),
    /// - [,] (<) toggles Left Turn Signal (auto-cancels cleanly after completing a left turn!),
    /// - [.] (>) toggles Right Turn Signal (auto-cancels cleanly after completing a right turn!),
    /// - Drives the actual modeled side-mirror LED strips, front/rear amber corner bulbs, subtle exterior
    ///   amber snow-bounce point lights, cluster green arrows, and cockpit flasher relay audio clicks!
    /// </summary>
    [DefaultExecutionOrder(94)]
    public sealed class BmwTurnSignals : MonoBehaviour
    {
        public BmwSnowDriftController car;

        [Header("BMW Flasher Timing")]
        [Tooltip("Full ON+OFF flasher cycle in seconds (0.72s ~ 83 blinks/min OEM German cadence).")]
        public float blinkPeriodSec = 0.72f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int HazardPulseGlobalId = Shader.PropertyToID("_BmwHazardPulse");
        private static readonly Color ActiveAmberEmission = new Color(3.4f, 0.96f, 0.025f, 1f);
        private static readonly Color OffBulbEmission = new Color(0.002f, 0.001f, 0f, 1f);

        private Material leftAmberMat;
        private Material rightAmberMat;
        private readonly List<Light> leftPointLights = new List<Light>(2);
        private readonly List<Light> rightPointLights = new List<Light>(2);

        private bool hazardOn;
        private int singleDir; // -1 = left, 0 = none, +1 = right
        private bool armedAutoCancel;
        private float blinkTimer;
        private bool prevBlinkPhaseOn;
        private bool initialized;

        public bool HazardActive => hazardOn;
        public bool LeftActive => hazardOn || singleDir < 0;
        public bool RightActive => hazardOn || singleDir > 0;
        public bool LeftBlinkOn { get; private set; }
        public bool RightBlinkOn { get; private set; }
        /// <summary>Increments on each relay click transition (+1 = ON tick, -1 = OFF tock) for ProceduralCarAudio.</summary>
        public int RelayClickCounter { get; private set; }
        public bool LastClickWasOn { get; private set; }
        public string SignalToastText { get; private set; } = string.Empty;
        public float SignalToastTimer { get; private set; }

        private void Start()
        {
            InitializeTurnSignals();
        }

        private void OnDestroy()
        {
            Shader.SetGlobalFloat(HazardPulseGlobalId, 0f);
            if (leftAmberMat != null) Destroy(leftAmberMat);
            if (rightAmberMat != null) Destroy(rightAmberMat);
        }

        public void InitializeTurnSignals()
        {
            if (initialized) return;
            initialized = true;

            if (car == null) car = GetComponent<BmwSnowDriftController>();

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            leftAmberMat = CreateAmberLampMaterial(urpLit, "BMW_TurnSignal_L");
            rightAmberMat = CreateAmberLampMaterial(urpLit, "BMW_TurnSignal_R");

            Transform visualRoot = transform.Find("VisualRoot");
            if (visualRoot == null) visualRoot = transform;

            Renderer headL = null, headR = null, tailL = null, tailR = null;

            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name.ToLowerInvariant();
                // Wire the actual modeled BMW M5 F10 wing-mirror LED turn signal strips!
                if (n.Contains("cockpit_mirrorl_misc"))
                {
                    r.sharedMaterial = leftAmberMat;
                }
                else if (n.Contains("cockpit_mirrorr_misc"))
                {
                    r.sharedMaterial = rightAmberMat;
                }
                else if (n.Contains("headlightl_textured_reflector")) headL = r;
                else if (n.Contains("headlightr_textured_reflector")) headR = r;
                else if (n.Contains("taillightl_detail_glass_clear")) tailL = r;
                else if (n.Contains("taillightr_detail_glass_clear")) tailR = r;
            }

            // Place crisp compact amber LED strips inside front outer headlight corners & rear outer taillights
            MountIndicatorCluster(visualRoot, headL, new Vector3(-0.81f, 0.72f, 1.98f), isFront: true, isLeft: true, leftAmberMat, leftPointLights);
            MountIndicatorCluster(visualRoot, headR, new Vector3( 0.81f, 0.72f, 1.98f), isFront: true, isLeft: false, rightAmberMat, rightPointLights);
            MountIndicatorCluster(visualRoot, tailL, new Vector3(-0.74f, 0.84f, -2.31f), isFront: false, isLeft: true, leftAmberMat, leftPointLights);
            MountIndicatorCluster(visualRoot, tailR, new Vector3( 0.74f, 0.84f, -2.31f), isFront: false, isLeft: false, rightAmberMat, rightPointLights);

            ApplyOutputs(false, false);
        }

        private Material CreateAmberLampMaterial(Shader urpLit, string matName)
        {
            var m = new Material(urpLit) { name = matName };
            m.SetColor("_BaseColor", new Color(0.32f, 0.14f, 0.01f, 1f));
            m.SetFloat("_Smoothness", 0.88f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            m.EnableKeyword("_EMISSION");
            m.SetColor(EmissionColorId, OffBulbEmission);
            m.SetShaderPassEnabled("MotionVectors", true);
            return m;
        }

        private void MountIndicatorCluster(
            Transform visualRoot,
            Renderer anchorRef,
            Vector3 fallbackLocalPos,
            bool isFront,
            bool isLeft,
            Material mat,
            List<Light> lightList)
        {
            Vector3 localPos = fallbackLocalPos;
            if (anchorRef != null)
            {
                Bounds b = anchorRef.bounds;
                Vector3 c = transform.InverseTransformPoint(b.center);
                Vector3 minL = transform.InverseTransformPoint(b.min);
                Vector3 maxL = transform.InverseTransformPoint(b.max);
                float outerX = isLeft ? Mathf.Min(minL.x, maxL.x) + 0.03f : Mathf.Max(minL.x, maxL.x) - 0.03f;
                float faceZ = isFront ? Mathf.Max(minL.z, maxL.z) - 0.035f : Mathf.Min(minL.z, maxL.z) - 0.008f;
                float yPos = isFront ? Mathf.Lerp(Mathf.Min(minL.y, maxL.y), Mathf.Max(minL.y, maxL.y), 0.72f) : c.y - 0.015f;
                localPos = new Vector3(outerX, yPos, faceZ);
            }

            // Sleek BMW F10 amber LED indicator bar
            var led = GameObject.CreatePrimitive(PrimitiveType.Cube);
            led.name = $"BMW_TurnSignal_{(isFront ? "F" : "R")}_{(isLeft ? "L" : "R")}";
            Destroy(led.GetComponent<Collider>());
            led.transform.SetParent(visualRoot, false);
            led.transform.localPosition = localPos;
            led.transform.localRotation = Quaternion.Euler(0f, isLeft ? (isFront ? -26f : 18f) : (isFront ? 26f : -18f), 0f);
            led.transform.localScale = isFront ? new Vector3(0.085f, 0.022f, 0.022f) : new Vector3(0.115f, 0.018f, 0.018f);

            var mr = led.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;

            // Subtle compact amber Point Light casting authentic orange flashes onto nearby snow & snowbanks
            var ptGo = new GameObject($"BMW_TurnSignalLight_{(isFront ? "F" : "R")}_{(isLeft ? "L" : "R")}");
            ptGo.transform.SetParent(transform, false);
            ptGo.transform.localPosition = localPos + new Vector3(isLeft ? -0.10f : 0.10f, -0.02f, isFront ? 0.12f : -0.12f);
            var pl = ptGo.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.color = new Color(1.0f, 0.44f, 0.02f);
            pl.intensity = 0f;
            pl.range = 4.6f;
            pl.shadows = LightShadows.None;
            pl.enabled = false;
            ptGo.AddComponent<UniversalAdditionalLightData>();
            lightList.Add(pl);
        }

        private void Update()
        {
            if (!initialized) InitializeTurnSignals();

            float dt = Time.deltaTime;
            if (SignalToastTimer > 0f)
                SignalToastTimer = Mathf.Max(0f, SignalToastTimer - dt);

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.hKey.wasPressedThisFrame)
                {
                    hazardOn = !hazardOn;
                    if (hazardOn)
                    {
                        singleDir = 0;
                        blinkTimer = 0f;
                        prevBlinkPhaseOn = false;
                    }
                    SignalToastText = hazardOn ? "ŚWIATŁA AWARYJNE: WŁĄCZONE  [H]" : "ŚWIATŁA AWARYJNE: WYŁĄCZONE";
                    SignalToastTimer = 2.2f;
                }
                else if (kb.commaKey.wasPressedThisFrame)
                {
                    hazardOn = false;
                    singleDir = (singleDir == -1) ? 0 : -1;
                    armedAutoCancel = false;
                    blinkTimer = 0f;
                    prevBlinkPhaseOn = false;
                    SignalToastText = singleDir < 0 ? "KIERUNKOWSKAZ: LEWY  [,]" : "KIERUNKOWSKAZY: WYŁĄCZONE";
                    SignalToastTimer = 1.8f;
                }
                else if (kb.periodKey.wasPressedThisFrame)
                {
                    hazardOn = false;
                    singleDir = (singleDir == 1) ? 0 : 1;
                    armedAutoCancel = false;
                    blinkTimer = 0f;
                    prevBlinkPhaseOn = false;
                    SignalToastText = singleDir > 0 ? "KIERUNKOWSKAZ: PRAWY  [.]" : "KIERUNKOWSKAZY: WYŁĄCZONE";
                    SignalToastTimer = 1.8f;
                }
            }

            // Realistic BMW steering-column auto-cancel for left/right turn signal after completing a turn
            if (!hazardOn && singleDir != 0 && car != null)
            {
                float steerDeg = car.EffectiveSteerAngleDeg;
                if (singleDir < 0 && steerDeg < -14f) armedAutoCancel = true;
                else if (singleDir > 0 && steerDeg > 14f) armedAutoCancel = true;
                else if (armedAutoCancel && Mathf.Abs(steerDeg) < 4.5f && car.SpeedKmh > 6f)
                {
                    singleDir = 0;
                    armedAutoCancel = false;
                }
            }

            bool anyActive = hazardOn || singleDir != 0;
            bool phaseOn = false;
            if (anyActive)
            {
                phaseOn = (blinkTimer % blinkPeriodSec) < (blinkPeriodSec * 0.50f);
                blinkTimer += dt;
            }
            else
            {
                blinkTimer = 0f;
            }

            if (phaseOn != prevBlinkPhaseOn)
            {
                prevBlinkPhaseOn = phaseOn;
                if (anyActive || !phaseOn)
                {
                    RelayClickCounter++;
                    LastClickWasOn = phaseOn;
                }
            }

            bool leftOn = phaseOn && LeftActive;
            bool rightOn = phaseOn && RightActive;
            ApplyOutputs(leftOn, rightOn);
        }

        private void ApplyOutputs(bool leftOn, bool rightOn)
        {
            LeftBlinkOn = leftOn;
            RightBlinkOn = rightOn;

            if (leftAmberMat != null)
                leftAmberMat.SetColor(EmissionColorId, leftOn ? ActiveAmberEmission : OffBulbEmission);
            if (rightAmberMat != null)
                rightAmberMat.SetColor(EmissionColorId, rightOn ? ActiveAmberEmission : OffBulbEmission);

            for (int i = 0; i < leftPointLights.Count; i++)
            {
                if (leftPointLights[i] == null) continue;
                leftPointLights[i].enabled = leftOn;
                leftPointLights[i].intensity = leftOn ? 1.55f : 0f;
            }
            for (int i = 0; i < rightPointLights.Count; i++)
            {
                if (rightPointLights[i] == null) continue;
                rightPointLights[i].enabled = rightOn;
                rightPointLights[i].intensity = rightOn ? 1.55f : 0f;
            }

            // Pulse the modeled red Hazard Warning Triangle button on the center BMW dashboard in sync!
            Shader.SetGlobalFloat(HazardPulseGlobalId, (hazardOn && leftOn) ? 1.0f : 0.0f);
        }
    }
}
