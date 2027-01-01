using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DriftGame.Environment
{
    /// <summary>
    /// Feature #6: Physically slippery glazed Black Ice ("Czarny Lód") patches placed naturally on
    /// selected sweeping winter forest corners. Conforms flush to the curved road crown, catches crisp
    /// headlight &amp; streetlamp glints via BlackIcePatch.shader, and provides fast per-wheel grip queries!
    /// </summary>
    [DefaultExecutionOrder(92)]
    public sealed class BmwBlackIceSystem : MonoBehaviour
    {
        public WinterForestTrack track;

        private struct IcePatchData
        {
            public Vector3 center;
            public Vector3 forward;
            public Vector3 right;
            public float halfLength;
            public float halfWidth;
            public float boundingRadiusSqr;
        }

        [System.NonSerialized] private GameObject patchesRoot;
        [System.NonSerialized] private Material iceMat;
        [System.NonSerialized] private readonly List<Mesh> runtimeMeshes = new List<Mesh>(8);
        [System.NonSerialized] private readonly List<IcePatchData> patches = new List<IcePatchData>(8);
        [System.NonSerialized] private bool initialized;

        public int PatchCount => patches.Count;

        private void Start()
        {
            InitializeBlackIce();
        }

        private void OnDestroy()
        {
            if (iceMat != null) Destroy(iceMat);
            if (patchesRoot != null) Destroy(patchesRoot);
            for (int i = 0; i < runtimeMeshes.Count; i++)
                if (runtimeMeshes[i] != null) Destroy(runtimeMeshes[i]);
            runtimeMeshes.Clear();
            patches.Clear();
        }

        public void InitializeBlackIce()
        {
            if (initialized && patchesRoot != null) return;
            initialized = true;

            if (track == null) track = FindFirstObjectByType<WinterForestTrack>();
            if (track == null) return;

            var old = GameObject.Find("WinterForest_BlackIcePatches");
            if (old != null) Destroy(old);
            patches.Clear();

            track.EnsureTrackNodesGenerated();
            var nodes = track.Nodes;
            if (nodes == null || nodes.Count < 64) return;

            Shader iceShader = Shader.Find("DriftGame/BlackIcePatch");
            if (iceShader == null) return;

            iceMat = new Material(iceShader) { name = "WinterForest_BlackIce_Mat" };
            patchesRoot = new GameObject("WinterForest_BlackIcePatches");

            // Select 6 medium-to-sharp sweeping corners spaced nicely around the 2.8 km circuit
            int n = nodes.Count;
            var candidates = new List<(int idx, float curv)>(n / 4);
            for (int i = 14; i < n - 14; i += 4)
            {
                Vector3 f0 = nodes[(i - 4 + n) % n].Forward;
                Vector3 f1 = nodes[(i + 4) % n].Forward;
                float curv = Mathf.Abs(Vector3.Cross(f0, f1).y);
                if (curv > 0.10f)
                    candidates.Add((i, curv));
            }

            // Pick diverse corners spaced >= 280m apart, keeping clear of the spawn straight
            candidates.Sort((a, b) => b.curv.CompareTo(a.curv));
            var chosen = new List<int>(6);
            for (int c = 0; c < candidates.Count && chosen.Count < 6; c++)
            {
                int idx = candidates[c].idx;
                float dAlong = nodes[idx].CumulativeDistance;
                if (dAlong < 150f || dAlong > track.TotalTrackLength - 150f) continue;

                bool tooClose = false;
                for (int s = 0; s < chosen.Count; s++)
                {
                    float dist = Mathf.Abs(dAlong - nodes[chosen[s]].CumulativeDistance);
                    dist = Mathf.Min(dist, track.TotalTrackLength - dist);
                    if (dist < 280f) { tooClose = true; break; }
                }
                if (!tooClose) chosen.Add(idx);
            }

            for (int p = 0; p < chosen.Count; p++)
            {
                BuildCurvedBlackIcePatch(chosen[p], p);
            }
        }

        private void BuildCurvedBlackIcePatch(int centerNodeIdx, int patchIndex)
        {
            var nodes = track.Nodes;
            int n = nodes.Count;

            // Span ~5 spline nodes (~18-22m long) and ~70-82% of the plowed snow road width!
            const int halfNodeSpan = 3;
            const int rows = halfNodeSpan * 2 + 1; // 7 lengthwise rows
            const int cols = 9;                    // 9 cross-road columns hugging exact road crown!

            float lateralBias = (patchIndex % 2 == 0) ? -0.45f : 0.45f;
            float halfW = Mathf.Min(track.roadHalfWidth * 0.78f, 3.25f);

            var verts = new Vector3[rows * cols];
            var norms = new Vector3[rows * cols];
            var uvs = new Vector2[rows * cols];
            var tris = new int[(rows - 1) * (cols - 1) * 6];

            for (int r = 0; r < rows; r++)
            {
                int nIdx = (centerNodeIdx - halfNodeSpan + r + n) % n;
                var node = nodes[nIdx];
                float v = r / (float)(rows - 1);

                for (int c = 0; c < cols; c++)
                {
                    float u = c / (float)(cols - 1);
                    float lat = lateralBias + Mathf.Lerp(-halfW, halfW, u);
                    float h = track.EvaluateCrossSectionHeight(nIdx, lat, node.CumulativeDistance);

                    int vi = r * cols + c;
                    verts[vi] = node.Position + node.Right * lat + Vector3.up * (h + 0.0075f);
                    norms[vi] = node.Up;
                    uvs[vi] = new Vector2(u, v);
                }
            }

            int ti = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < cols - 1; c++)
                {
                    int i00 = r * cols + c;
                    int i10 = i00 + 1;
                    int i01 = i00 + cols;
                    int i11 = i01 + 1;

                    tris[ti++] = i00;
                    tris[ti++] = i01;
                    tris[ti++] = i11;
                    tris[ti++] = i00;
                    tris[ti++] = i11;
                    tris[ti++] = i10;
                }
            }

            var mesh = new Mesh { name = $"BlackIcePatchMesh_{patchIndex}" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            runtimeMeshes.Add(mesh);

            var go = new GameObject($"BlackIcePatch_{patchIndex + 1}");
            go.transform.SetParent(patchesRoot.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = iceMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            var centerNode = nodes[centerNodeIdx];
            Vector3 pStart = nodes[(centerNodeIdx - halfNodeSpan + n) % n].Position;
            Vector3 pEnd = nodes[(centerNodeIdx + halfNodeSpan) % n].Position;
            float halfLen = Vector3.Distance(pStart, pEnd) * 0.52f;
            float boundR = Mathf.Sqrt(halfLen * halfLen + halfW * halfW) + 1.5f;

            patches.Add(new IcePatchData
            {
                center = centerNode.Position + centerNode.Right * lateralBias,
                forward = Vector3.ProjectOnPlane(centerNode.Forward, Vector3.up).normalized,
                right = Vector3.ProjectOnPlane(centerNode.Right, Vector3.up).normalized,
                halfLength = Mathf.Max(6f, halfLen),
                halfWidth = halfW,
                boundingRadiusSqr = boundR * boundR
            });
        }

        /// <summary>
        /// Returns 0..1 glazed black-ice factor under a given wheel contact point (ultra-fast O(6) check!).
        /// </summary>
        public float QueryBlackIceAt(Vector3 worldPos)
        {
            if (patches.Count == 0) return 0f;

            float maxIce = 0f;
            for (int i = 0; i < patches.Count; i++)
            {
                var p = patches[i];
                Vector3 d = worldPos - p.center;
                d.y = 0f;
                if (d.sqrMagnitude > p.boundingRadiusSqr) continue;

                float nx = Vector3.Dot(d, p.right) / p.halfWidth;
                float nz = Vector3.Dot(d, p.forward) / p.halfLength;
                float radial = Mathf.Sqrt(nx * nx + nz * nz);
                if (radial < 0.95f)
                {
                    float strength = Mathf.Clamp01(1f - Mathf.InverseLerp(0.45f, 0.95f, radial));
                    if (strength > maxIce) maxIce = strength;
                }
            }
            return maxIce;
        }
    }
}
