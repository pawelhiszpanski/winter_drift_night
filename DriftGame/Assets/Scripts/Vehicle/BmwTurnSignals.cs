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
    /// - [,] (&lt;) toggles Left Turn Signal (auto-cancels cleanly after completing a left turn!),
    /// - [.] (&gt;) toggles Right Turn Signal (auto-cancels cleanly after completing a right turn!),
    /// - Extracts the exact curved OEM upper-brow contour of both symmetric BMW F10 rear taillights
    ///   (glassLTL_detail_glass_red / glassRTL_detail_glass_red) and outer front headlight amber reflectors,
    ///   hiding the indicator overlays completely when OFF (zero dark artifacts or protruding bars) and
    ///   casting a subtle, realistic low-intensity amber glint when ON.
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
        private static readonly Color ActiveAmberEmission = new Color(2.55f, 0.82f, 0.02f, 1f);
        private static readonly Color OffBulbEmission = new Color(0.002f, 0.001f, 0f, 1f);

        private Material leftAmberMat;
        private Material rightAmberMat;
        private readonly List<MeshRenderer> leftOverlayRenderers = new List<MeshRenderer>(2);
        private readonly List<MeshRenderer> rightOverlayRenderers = new List<MeshRenderer>(2);
        private readonly List<Light> leftPointLights = new List<Light>(2);
        private readonly List<Light> rightPointLights = new List<Light>(2);
        private readonly List<Mesh> runtimeMeshes = new List<Mesh>(4);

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
            for (int i = 0; i < runtimeMeshes.Count; i++)
                if (runtimeMeshes[i] != null) Destroy(runtimeMeshes[i]);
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
                // Symmetric front outer amber corner reflectors!
                else if (n.Contains("headlightl_reflector_") && !n.Contains("textured")) headL = r;
                else if (n.Contains("headlightr_reflector_") && !n.Contains("textured")) headR = r;
                // Symmetric outer red taillight lenses (extract exact TOP-EDGE amber LED strip!)
                else if (n.Contains("glassltl_detail_glass_red")) tailL = r;
                else if (n.Contains("glassrtl_detail_glass_red")) tailR = r;
            }

            // Build OEM-contoured curved amber LED overlays strictly on the TOP of both rear taillights
            // and inside the outer corners of both front headlights (hidden completely when OFF!).
            MountConformalIndicator(visualRoot, headL, isFront: true, isLeft: true, leftAmberMat, leftOverlayRenderers, leftPointLights);
            MountConformalIndicator(visualRoot, headR, isFront: true, isLeft: false, rightAmberMat, rightOverlayRenderers, rightPointLights);
            MountConformalIndicator(visualRoot, tailL, isFront: false, isLeft: true, leftAmberMat, leftOverlayRenderers, leftPointLights);
            MountConformalIndicator(visualRoot, tailR, isFront: false, isLeft: false, rightAmberMat, rightOverlayRenderers, rightPointLights);

            ApplyOutputs(false, false);
        }

        private Material CreateAmberLampMaterial(Shader urpLit, string matName)
        {
            var m = new Material(urpLit) { name = matName };
            m.SetColor("_BaseColor", new Color(0.55f, 0.24f, 0.01f, 1f));
            m.SetFloat("_Smoothness", 0.90f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            m.EnableKeyword("_EMISSION");
            m.SetColor(EmissionColorId, OffBulbEmission);
            m.SetShaderPassEnabled("MotionVectors", true);
            return m;
        }

        private void MountConformalIndicator(
            Transform visualRoot,
            Renderer sourceRenderer,
            bool isFront,
            bool isLeft,
            Material mat,
            List<MeshRenderer> overlayList,
            List<Light> lightList)
        {
            Vector3 lightAnchorCarLocal = isFront
                ? new Vector3(isLeft ? -0.80f : 0.80f, 0.72f, 1.94f)
                : new Vector3(isLeft ? -0.71f : 0.71f, 0.92f, -2.35f);

            Mesh slicedMesh = null;
            if (sourceRenderer != null)
            {
                var mf = sourceRenderer.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable)
                {
                    // Rear BMW F10 turn signal = crisp upper strip (top 22% of the outer taillight lens!).
                    // Front BMW F10 turn signal = upper-outer amber LED corner reflector!
                    float yCutNorm = isFront ? 0.28f : 0.78f;
                    float outwardOffset = isFront ? 0.0028f : 0.0026f;
                    slicedMesh = BuildClippedTopBandMesh(visualRoot, sourceRenderer.transform, mf.sharedMesh, yCutNorm, outwardOffset, isFront, isLeft, out Vector3 centerVisLocal);
                    if (slicedMesh != null)
                    {
                        runtimeMeshes.Add(slicedMesh);
                        lightAnchorCarLocal = transform.InverseTransformPoint(visualRoot.TransformPoint(centerVisLocal));
                    }
                }
            }

            if (slicedMesh != null)
            {
                var go = new GameObject($"BMW_TurnSignal_{(isFront ? "F" : "R")}_{(isLeft ? "L" : "R")}");
                go.transform.SetParent(visualRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = slicedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                mr.enabled = false; // Completely invisible when OFF!
                overlayList.Add(mr);
            }

            // Microscopic local amber glint strictly around the lamp bezel (range < ground height -> ZERO ground spill!)
            var ptGo = new GameObject($"BMW_TurnSignalLight_{(isFront ? "F" : "R")}_{(isLeft ? "L" : "R")}");
            ptGo.transform.SetParent(transform, false);
            ptGo.transform.localPosition = lightAnchorCarLocal + new Vector3(isLeft ? -0.05f : 0.05f, 0.0f, isFront ? 0.08f : -0.08f);
            var pl = ptGo.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.color = new Color(1.0f, 0.48f, 0.03f);
            pl.intensity = 0f;
            pl.range = 0.62f;
            pl.shadows = LightShadows.None;
            pl.enabled = false;
            ptGo.AddComponent<UniversalAdditionalLightData>();
            lightList.Add(pl);
        }

        /// <summary>
        /// Clones and cleanly horizontally clips (Sutherland-Hodgman) the upper Y band of a BMW lamp mesh
        /// into visualRoot local space, producing a razor-sharp OEM-contoured curved LED strip with zero floating edges.
        /// </summary>
        private Mesh BuildClippedTopBandMesh(
            Transform visualRoot,
            Transform srcTf,
            Mesh srcMesh,
            float yCutNorm,
            float normalPush,
            bool isFront,
            bool isLeft,
            out Vector3 centroidVisLocal)
        {
            centroidVisLocal = Vector3.zero;
            Vector3[] srcVerts = srcMesh.vertices;
            int[] srcTris = srcMesh.triangles;
            if (srcVerts == null || srcVerts.Length == 0 || srcTris == null || srcTris.Length < 3) return null;

            // Transform all source vertices into visualRoot local space once
            var vLocal = new Vector3[srcVerts.Length];
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;
            for (int i = 0; i < srcVerts.Length; i++)
            {
                Vector3 p = visualRoot.InverseTransformPoint(srcTf.TransformPoint(srcVerts[i]));
                vLocal[i] = p;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
            }
            if (maxY - minY < 0.005f) return null;

            float yCut = Mathf.Lerp(minY, maxY, yCutNorm);
            Vector3 outwardBias = new Vector3(isLeft ? -0.35f : 0.35f, 0.10f, isFront ? 0.92f : -0.92f).normalized;

            var outVerts = new List<Vector3>(256);
            var outNormals = new List<Vector3>(256);
            var outTris = new List<int>(384);
            var poly = new List<Vector3>(6);
            Vector3 accum = Vector3.zero;

            for (int t = 0; t + 2 < srcTris.Length; t += 3)
            {
                Vector3 a = vLocal[srcTris[t]];
                Vector3 b = vLocal[srcTris[t + 1]];
                Vector3 c = vLocal[srcTris[t + 2]];

                // Quick reject if completely below the horizontal cut plane
                if (a.y < yCut && b.y < yCut && c.y < yCut) continue;

                Vector3 faceCross = Vector3.Cross(b - a, c - a);
                float area2 = faceCross.magnitude;
                if (area2 < 1e-7f) continue;
                Vector3 n = faceCross / area2;

                // Keep outward-facing exterior lens triangles only (discard interior hidden backfaces)
                if (Vector3.Dot(n, outwardBias) < -0.15f)
                    continue;

                // Exact 1-plane Sutherland-Hodgman clip against y >= yCut
                poly.Clear();
                ClipEdgeAgainstMinY(a, b, yCut, poly);
                ClipEdgeAgainstMinY(b, c, yCut, poly);
                ClipEdgeAgainstMinY(c, a, yCut, poly);
                if (poly.Count < 3) continue;

                // Slight outward offset along surface normal so the glowing amber strip sits cleanly proud of the glass
                Vector3 pushDir = (n * 0.70f + outwardBias * 0.30f).normalized * normalPush;
                int baseIdx = outVerts.Count;
                for (int p = 0; p < poly.Count; p++)
                {
                    Vector3 vp = poly[p] + pushDir;
                    outVerts.Add(vp);
                    outNormals.Add(n);
                    accum += vp;
                }
                for (int p = 1; p + 1 < poly.Count; p++)
                {
                    outTris.Add(baseIdx);
                    outTris.Add(baseIdx + p);
                    outTris.Add(baseIdx + p + 1);
                }
            }

            if (outVerts.Count < 3 || outTris.Count < 3) return null;

            centroidVisLocal = accum / outVerts.Count;
            var mesh = new Mesh { name = $"BMW_ConformalBlink_{(isFront ? "F" : "R")}_{(isLeft ? "L" : "R")}" };
            mesh.SetVertices(outVerts);
            mesh.SetNormals(outNormals);
            mesh.SetTriangles(outTris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void ClipEdgeAgainstMinY(Vector3 p0, Vector3 p1, float minY, List<Vector3> outPoly)
        {
            bool in0 = p0.y >= minY;
            bool in1 = p1.y >= minY;
            if (in0 && in1)
            {
                outPoly.Add(p1);
            }
            else if (in0 && !in1)
            {
                float t = Mathf.Clamp01((minY - p0.y) / (p1.y - p0.y));
                outPoly.Add(Vector3.Lerp(p0, p1, t));
            }
            else if (!in0 && in1)
            {
                float t = Mathf.Clamp01((minY - p0.y) / (p1.y - p0.y));
                outPoly.Add(Vector3.Lerp(p0, p1, t));
                outPoly.Add(p1);
            }
        }

        private void Update()
        {
            if (!initialized) InitializeTurnSignals();

            float dt = Time.deltaTime;
            if (SignalToastTimer > 0f)
                SignalToastTimer = Mathf.Max(0f, SignalToastTimer - dt);

            var kb = Keyboard.current;
            var pad = Gamepad.current;
            bool pressHazard = (kb != null && kb.hKey.wasPressedThisFrame) || (pad != null && pad.dpad.down.wasPressedThisFrame);
            bool pressLeft = (kb != null && kb.commaKey.wasPressedThisFrame) || (pad != null && pad.dpad.left.wasPressedThisFrame);
            bool pressRight = (kb != null && kb.periodKey.wasPressedThisFrame) || (pad != null && pad.dpad.right.wasPressedThisFrame);

            if (Time.timeScale > 0.01f)
            {
                if (pressHazard)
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
                else if (pressLeft)
                {
                    hazardOn = false;
                    singleDir = (singleDir == -1) ? 0 : -1;
                    armedAutoCancel = false;
                    blinkTimer = 0f;
                    prevBlinkPhaseOn = false;
                    SignalToastText = singleDir < 0 ? "KIERUNKOWSKAZ: LEWY  [,]" : "KIERUNKOWSKAZY: WYŁĄCZONE";
                    SignalToastTimer = 1.8f;
                }
                else if (pressRight)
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

            // Show conformal amber LED overlays ONLY while flashing ON (zero visible strips when OFF!)
            for (int i = 0; i < leftOverlayRenderers.Count; i++)
                if (leftOverlayRenderers[i] != null) leftOverlayRenderers[i].enabled = leftOn;
            for (int i = 0; i < rightOverlayRenderers.Count; i++)
                if (rightOverlayRenderers[i] != null) rightOverlayRenderers[i].enabled = rightOn;

            // Microscopic bezel-only amber glint (zero orange spill onto the snowy ground!)
            for (int i = 0; i < leftPointLights.Count; i++)
            {
                if (leftPointLights[i] == null) continue;
                leftPointLights[i].enabled = leftOn;
                leftPointLights[i].intensity = leftOn ? 0.03f : 0f;
            }
            for (int i = 0; i < rightPointLights.Count; i++)
            {
                if (rightPointLights[i] == null) continue;
                rightPointLights[i].enabled = rightOn;
                rightPointLights[i].intensity = rightOn ? 0.03f : 0f;
            }

            // Pulse the modeled red Hazard Warning Triangle button on the center BMW dashboard in sync!
            Shader.SetGlobalFloat(HazardPulseGlobalId, (hazardOn && leftOn) ? 1.0f : 0.0f);
        }
    }
}
