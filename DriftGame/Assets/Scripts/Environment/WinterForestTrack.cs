using System;
using System.Collections.Generic;
using DriftGame.Procedural;
using UnityEngine;

namespace DriftGame.Environment
{
    /// <summary>
    /// Generates and queries a continuous 2.8 km winding winter forest road with
    /// sculpted 3D roadside snowbanks (zaspy), icy tire ruts, retroreflective posts,
    /// misty streetlamps with volumetric cones, and snow-laden spruce/pine trees.
    /// </summary>
    public sealed class WinterForestTrack : MonoBehaviour
    {
        [Header("Track Dimensions")]
        public int controlPointCount = 56;
        public int samplesPerSegment = 14;
        public float loopRadiusX = 390f;
        public float loopRadiusZ = 290f;

        [Tooltip("Half-width of the drivable plowed snowy road before roadside snowbanks begin (+20% wider for smooth drifts).")]
        public float roadHalfWidth = 4.40f;

        [Tooltip("Lateral offset where the raised roadside snowbank peaks.")]
        public float snowbankPeakOffset = 6.15f;

        [Tooltip("Lateral offset beyond the outer snowbank crest (breakthrough off-road threshold).")]
        public float snowbankBreakthroughOffset = 8.10f;

        [Tooltip("Total half-width of the generated road + snowbank + forest verge mesh.")]
        public float totalMeshHalfWidth = 34.0f;

        public float maxSnowbankHeight = 1.02f;

        [Serializable]
        public struct TrackNode
        {
            public Vector3 Position;
            public Vector3 Forward;
            public Vector3 Right;
            public Vector3 Up;
            public float CumulativeDistance;
            public float LeftBankHeightScale;
            public float RightBankHeightScale;
        }

        public struct RoadQueryResult
        {
            public int ClosestIndex;
            public Vector3 RoadCenter;
            public Vector3 Forward;
            public Vector3 Right;
            public Vector3 Up;
            public float SignedLateralOffset;
            public float AbsLateralOffset;
            public float DistanceAlongTrack;
            /// <summary>0 on plowed road, 0..1 inside the raised snowbank, > 1 after punching past the outer crest.</summary>
            public float SnowbankPenetration;
            public bool IsBeyondSnowbankCrest;
            public float IcyRutFactor;
        }

        [SerializeField, HideInInspector]
        private List<TrackNode> nodes = new List<TrackNode>();

        [SerializeField, HideInInspector]
        private float totalTrackLength;

        public IReadOnlyList<TrackNode> Nodes => nodes;
        public float TotalTrackLength => totalTrackLength;

        public void EnsureTrackNodesGenerated()
        {
            if (nodes != null && nodes.Count > 32 && totalTrackLength > 100f)
                return;

            GenerateSplineNodes();
        }

        public void GenerateSplineNodes()
        {
            nodes = new List<TrackNode>(controlPointCount * samplesPerSegment);
            var controlPts = new Vector3[controlPointCount];

            // Build an organic winding forest drift circuit using harmonic bends + multi-octave Perlin fBm
            for (int i = 0; i < controlPointCount; i++)
            {
                float t = (i / (float)controlPointCount) * Mathf.PI * 2f;

                // Sweeping touge/forest drift S-bends of varied radii
                float radialWave =
                    1f
                    + 0.22f * Mathf.Sin(t * 2f + 0.4f)
                    + 0.15f * Mathf.Sin(t * 3f - 1.1f)
                    + 0.11f * Mathf.Cos(t * 5f + 0.7f)
                    + 0.055f * Mathf.Sin(t * 8f);

                float noiseAngleX = Mathf.Cos(t) * 1.4f + 3.1f;
                float noiseAngleZ = Mathf.Sin(t) * 1.4f + 7.7f;
                float fbmRadial = (ProceduralNoise.Fbm2D(noiseAngleX, noiseAngleZ, 3) - 0.5f) * 0.18f;

                float rScale = radialWave + fbmRadial;
                float px = Mathf.Cos(t) * loopRadiusX * rScale;
                float pz = Mathf.Sin(t) * loopRadiusZ * rScale;

                // Grounded natural forest terrain grade (always near y = 0.1..1.4m, NEVER floating 15m in the air!)
                float py = 0.12f + ProceduralNoise.Fbm2D(px * 0.004f, pz * 0.004f, 3) * 1.15f
                           + (Mathf.Sin(t * 2f) * 0.5f + 0.5f) * 0.45f;

                controlPts[i] = new Vector3(px, py, pz);
            }

            // Sample closed Catmull-Rom spline
            var rawPositions = new List<Vector3>(controlPointCount * samplesPerSegment);
            for (int i = 0; i < controlPointCount; i++)
            {
                Vector3 p0 = controlPts[(i - 1 + controlPointCount) % controlPointCount];
                Vector3 p1 = controlPts[i];
                Vector3 p2 = controlPts[(i + 1) % controlPointCount];
                Vector3 p3 = controlPts[(i + 2) % controlPointCount];

                for (int s = 0; s < samplesPerSegment; s++)
                {
                    float u = s / (float)samplesPerSegment;
                    rawPositions.Add(CatmullRom(p0, p1, p2, p3, u));
                }
            }

            int count = rawPositions.Count;
            float dist = 0f;

            for (int i = 0; i < count; i++)
            {
                Vector3 prev = rawPositions[(i - 1 + count) % count];
                Vector3 curr = rawPositions[i];
                Vector3 next = rawPositions[(i + 1) % count];

                if (i > 0)
                    dist += Vector3.Distance(prev, curr);

                Vector3 fwd = (next - prev).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                Vector3 up = Vector3.Cross(fwd, right).normalized;

                float leftNoise = 0.72f + 0.55f * ProceduralNoise.Ridged2D(dist * 0.028f, 1.7f, 3);
                float rightNoise = 0.72f + 0.55f * ProceduralNoise.Ridged2D(dist * 0.028f, 9.3f, 3);

                nodes.Add(new TrackNode
                {
                    Position = transform.TransformPoint(curr),
                    Forward = transform.TransformDirection(fwd),
                    Right = transform.TransformDirection(right),
                    Up = transform.TransformDirection(up),
                    CumulativeDistance = dist,
                    LeftBankHeightScale = leftNoise,
                    RightBankHeightScale = rightNoise
                });
            }

            totalTrackLength = dist + Vector3.Distance(rawPositions[count - 1], rawPositions[0]);
        }

        /// <summary>
        /// Evaluates the exact cross-section snow height profile (offset relative to node.Position.y)
        /// at a given lateral offset [-totalMeshHalfWidth..+totalMeshHalfWidth].
        /// Smoothly blends outer forest floor down to world y = 0 so there is NEVER a floating cliff edge!
        /// </summary>
        public float EvaluateCrossSectionHeight(int nodeIndex, float signedOffset, float alongDist)
        {
            TrackNode node = nodes[nodeIndex];
            float absOff = Mathf.Abs(signedOffset);

            // Subtle micro-crown & dual tire rut depression on the plowed road
            float leftRut = Mathf.Exp(-Mathf.Pow((signedOffset + 1.55f) / 0.68f, 2f));
            float rightRut = Mathf.Exp(-Mathf.Pow((signedOffset - 1.55f) / 0.68f, 2f));
            float roadMicroNoise = (ProceduralNoise.Fbm2D(signedOffset * 0.45f, alongDist * 0.09f, 3) - 0.5f) * 0.024f;
            float roadProfile = 0.025f * (1f - Mathf.Clamp01(absOff / roadHalfWidth))
                                - (leftRut + rightRut) * 0.032f
                                + roadMicroNoise;

            float heightOffset = roadProfile;

            if (absOff > roadHalfWidth - 0.30f)
            {
                // Chunky raised snowplow bank (zaspa) right along the road edge!
                float bankScale = signedOffset < 0f ? node.LeftBankHeightScale : node.RightBankHeightScale;
                float bankRise = ProceduralNoise.SmoothRange(roadHalfWidth - 0.30f, snowbankPeakOffset, absOff);
                float outerSlope = 1f - 0.72f * ProceduralNoise.SmoothRange(snowbankPeakOffset + 0.25f, snowbankBreakthroughOffset + 2.4f, absOff);

                float driftLumps = 0.80f + 0.38f * ProceduralNoise.Ridged2D(signedOffset * 0.36f + 11f, alongDist * 0.085f, 3);
                float bankHeight = maxSnowbankHeight * bankScale * bankRise * outerSlope * driftLumps;

                float forestUndulation = 0f;
                if (absOff > snowbankPeakOffset)
                {
                    float forestMask = ProceduralNoise.SmoothRange(snowbankPeakOffset, snowbankBreakthroughOffset + 4f, absOff);
                    forestUndulation = (ProceduralNoise.Fbm2D(signedOffset * 0.16f, alongDist * 0.055f, 3) - 0.45f) * 0.45f * forestMask;
                }

                heightOffset += bankHeight + forestUndulation;
            }

            // Seamlessly blend outer forest verge (18m..28m) to world ground plane (y = 0) so zero cliff edges exist!
            float outerGroundBlend = ProceduralNoise.SmoothRange(totalMeshHalfWidth - 9.0f, totalMeshHalfWidth, absOff);
            float targetWorldZeroOffset = -node.Position.y;
            return Mathf.Lerp(heightOffset, targetWorldZeroOffset, outerGroundBlend);
        }

        /// <summary>
        /// Fast O(1) tracked query (with full-loop fallback) returning where a world position sits relative to the snowy road and snowbanks.
        /// </summary>
        public RoadQueryResult QueryRoad(Vector3 worldPos, int hintIndex = -1)
        {
            EnsureTrackNodesGenerated();
            int count = nodes.Count;

            int bestIdx = 0;
            float bestSqr = float.MaxValue;

            if (hintIndex >= 0 && hintIndex < count)
            {
                const int window = 26;
                for (int offset = -window; offset <= window; offset++)
                {
                    int idx = (hintIndex + offset + count) % count;
                    float sqr = (nodes[idx].Position - worldPos).sqrMagnitude;
                    if (sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        bestIdx = idx;
                    }
                }
            }

            if (hintIndex < 0 || bestSqr > 900f)
            {
                bestSqr = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    float sqr = (nodes[i].Position - worldPos).sqrMagnitude;
                    if (sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        bestIdx = i;
                    }
                }
            }

            // Sub-segment projection onto adjacent spline segment for smooth continuous lateral offset
            TrackNode curr = nodes[bestIdx];
            TrackNode next = nodes[(bestIdx + 1) % count];
            TrackNode prev = nodes[(bestIdx - 1 + count) % count];

            Vector3 segFwd = next.Position - curr.Position;
            float segLen = segFwd.magnitude;
            Vector3 interpPos = curr.Position;
            Vector3 interpFwd = curr.Forward;
            Vector3 interpRight = curr.Right;
            Vector3 interpUp = curr.Up;
            float interpDist = curr.CumulativeDistance;

            if (segLen > 0.001f)
            {
                float tNext = Vector3.Dot(worldPos - curr.Position, segFwd / segLen) / segLen;
                if (tNext >= 0f)
                {
                    tNext = Mathf.Clamp01(tNext);
                    interpPos = Vector3.Lerp(curr.Position, next.Position, tNext);
                    interpFwd = Vector3.Slerp(curr.Forward, next.Forward, tNext).normalized;
                    interpRight = Vector3.Slerp(curr.Right, next.Right, tNext).normalized;
                    interpUp = Vector3.Slerp(curr.Up, next.Up, tNext).normalized;
                    interpDist = curr.CumulativeDistance + segLen * tNext;
                }
                else
                {
                    Vector3 segPrev = curr.Position - prev.Position;
                    float prevLen = Mathf.Max(0.001f, segPrev.magnitude);
                    float tPrev = Mathf.Clamp01(Vector3.Dot(worldPos - prev.Position, segPrev / prevLen) / prevLen);
                    interpPos = Vector3.Lerp(prev.Position, curr.Position, tPrev);
                    interpFwd = Vector3.Slerp(prev.Forward, curr.Forward, tPrev).normalized;
                    interpRight = Vector3.Slerp(prev.Right, curr.Right, tPrev).normalized;
                    interpUp = Vector3.Slerp(prev.Up, curr.Up, tPrev).normalized;
                    interpDist = prev.CumulativeDistance + prevLen * tPrev;
                }
            }

            Vector3 delta = worldPos - interpPos;
            float signedLat = Vector3.Dot(delta, interpRight);
            float absLat = Mathf.Abs(signedLat);

            float bankPenetration = 0f;
            if (absLat > roadHalfWidth)
            {
                bankPenetration = (absLat - roadHalfWidth) / Mathf.Max(0.25f, snowbankBreakthroughOffset - roadHalfWidth);
            }

            float leftRut = Mathf.Exp(-Mathf.Pow((signedLat + 1.55f) / 0.72f, 2f));
            float rightRut = Mathf.Exp(-Mathf.Pow((signedLat - 1.55f) / 0.72f, 2f));
            float rutFactor = Mathf.Clamp01(Mathf.Max(leftRut, rightRut));

            return new RoadQueryResult
            {
                ClosestIndex = bestIdx,
                RoadCenter = interpPos,
                Forward = interpFwd,
                Right = interpRight,
                Up = interpUp,
                SignedLateralOffset = signedLat,
                AbsLateralOffset = absLat,
                DistanceAlongTrack = interpDist,
                SnowbankPenetration = bankPenetration,
                IsBeyondSnowbankCrest = absLat > snowbankBreakthroughOffset,
                IcyRutFactor = rutFactor
            };
        }

        public void GetSpawnPose(int nodeIndex, out Vector3 position, out Quaternion rotation)
        {
            EnsureTrackNodesGenerated();
            int idx = ((nodeIndex % nodes.Count) + nodes.Count) % nodes.Count;
            TrackNode n = nodes[idx];
            position = n.Position + Vector3.up * 0.04f;
            rotation = Quaternion.LookRotation(n.Forward, Vector3.up);
        }

        private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1)
                + (-p0 + p2) * t
                + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
                + (-p0 + 3f * p1 - 3f * p2 + p3) * t3
            );
        }
    }
}
