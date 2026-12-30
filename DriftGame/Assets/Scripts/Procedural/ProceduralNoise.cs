using UnityEngine;

namespace DriftGame.Procedural
{
    /// <summary>
    /// Deterministic 2D/3D procedural noise library (Gradient Perlin, Fractal Brownian Motion,
    /// Ridged Multifractal, and Domain Warping) used for road curvature, snowbanks (zaspy),
    /// surface micro-relief, and procedural PBR maps.
    /// [Requirement #1: Szum proceduralny]
    /// </summary>
    public static class ProceduralNoise
    {
        private static readonly int[] Perm = BuildPermutationTable(1337);

        private static int[] BuildPermutationTable(int seed)
        {
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;

            uint state = (uint)(seed ^ 0x5DEECE66D);
            for (int i = 255; i > 0; i--)
            {
                state = state * 1664525u + 1013904223u;
                int j = (int)(state % (uint)(i + 1));
                (p[i], p[j]) = (p[j], p[i]);
            }

            var table = new int[512];
            for (int i = 0; i < 512; i++) table[i] = p[i & 255];
            return table;
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        /// <summary>
        /// HLSL/GLSL-style smoothstep returning [0..1] as x moves from edge0 to edge1.
        /// (Avoids Unity's Mathf.SmoothStep(from, to, t) which interpolates [from..to] instead of normalizing x!)
        /// </summary>
        public static float SmoothRange(float edge0, float edge1, float x)
        {
            float t = Mathf.InverseLerp(edge0, edge1, x);
            return t * t * (3f - 2f * t);
        }

        private static float Grad2D(int hash, float x, float y)
        {
            return (hash & 7) switch
            {
                0 => x + y,
                1 => -x + y,
                2 => x - y,
                3 => -x - y,
                4 => x,
                5 => -x,
                6 => y,
                _ => -y
            };
        }

        /// <summary>
        /// Periodic 2D Gradient Perlin noise in [-1, 1], seamlessly tileable over (periodX, periodY).
        /// </summary>
        public static float PerlinPeriodic2D(float x, float y, int periodX, int periodY)
        {
            int xi0 = ModFloor(Mathf.FloorToInt(x), periodX);
            int yi0 = ModFloor(Mathf.FloorToInt(y), periodY);
            int xi1 = (xi0 + 1) % periodX;
            int yi1 = (yi0 + 1) % periodY;

            float xf = x - Mathf.Floor(x);
            float yf = y - Mathf.Floor(y);

            float u = Fade(xf);
            float v = Fade(yf);

            int aa = Perm[(Perm[xi0 & 255] + (yi0 & 255)) & 255];
            int ab = Perm[(Perm[xi0 & 255] + (yi1 & 255)) & 255];
            int ba = Perm[(Perm[xi1 & 255] + (yi0 & 255)) & 255];
            int bb = Perm[(Perm[xi1 & 255] + (yi1 & 255)) & 255];

            float x1 = Mathf.Lerp(Grad2D(aa, xf, yf), Grad2D(ba, xf - 1f, yf), u);
            float x2 = Mathf.Lerp(Grad2D(ab, xf, yf - 1f), Grad2D(bb, xf - 1f, yf - 1f), u);
            return Mathf.Clamp(Mathf.Lerp(x1, x2, v) * 0.85f, -1f, 1f);
        }

        /// <summary>
        /// Continuous 2D Perlin noise in [0, 1].
        /// </summary>
        public static float Noise01(float x, float y)
        {
            return Mathf.PerlinNoise(x + 131.7f, y + 259.3f);
        }

        /// <summary>
        /// Multi-octave Fractal Brownian Motion in [0, 1].
        /// </summary>
        public static float Fbm2D(float x, float y, int octaves = 4, float lacunarity = 2.05f, float gain = 0.5f)
        {
            float sum = 0f;
            float amp = 1f;
            float freq = 1f;
            float norm = 0f;

            for (int i = 0; i < octaves; i++)
            {
                sum += Noise01(x * freq + i * 17.3f, y * freq + i * 31.7f) * amp;
                norm += amp;
                amp *= gain;
                freq *= lacunarity;
            }
            return norm > 0f ? sum / norm : 0.5f;
        }

        /// <summary>
        /// Seamlessly tileable multi-octave fBm in [0, 1] for UV-mapped PBR textures.
        /// </summary>
        public static float TileableFbm2D(float u, float v, int basePeriod, int octaves = 4, float gain = 0.5f)
        {
            float sum = 0f;
            float amp = 1f;
            float norm = 0f;
            int period = Mathf.Max(2, basePeriod);

            for (int i = 0; i < octaves; i++)
            {
                float n = PerlinPeriodic2D(u * period, v * period, period, period) * 0.5f + 0.5f;
                sum += n * amp;
                norm += amp;
                amp *= gain;
                period *= 2;
            }
            return norm > 0f ? Mathf.Clamp01(sum / norm) : 0.5f;
        }

        /// <summary>
        /// Ridged multifractal noise in [0, 1] — produces wind-sculpted snowbank ridges (zaspy).
        /// </summary>
        public static float Ridged2D(float x, float y, int octaves = 4)
        {
            float sum = 0f;
            float amp = 0.5f;
            float freq = 1f;
            float prev = 1f;

            for (int i = 0; i < octaves; i++)
            {
                float n = Noise01(x * freq + i * 43.1f, y * freq + i * 19.9f) * 2f - 1f;
                n = 1f - Mathf.Abs(n);
                n *= n;
                sum += n * amp * prev;
                prev = Mathf.Clamp(n * 1.6f, 0.25f, 1.15f);
                freq *= 2.1f;
                amp *= 0.5f;
            }
            return Mathf.Clamp01(sum);
        }

        /// <summary>
        /// Seamlessly tileable ridged snowdrift noise in [0, 1].
        /// </summary>
        public static float TileableRidged2D(float u, float v, int basePeriod, int octaves = 4)
        {
            float sum = 0f;
            float amp = 0.55f;
            float norm = 0f;
            int period = Mathf.Max(2, basePeriod);

            for (int i = 0; i < octaves; i++)
            {
                float n = PerlinPeriodic2D(u * period, v * period, period, period);
                float ridge = 1f - Mathf.Abs(n);
                ridge *= ridge;
                sum += ridge * amp;
                norm += amp;
                amp *= 0.5f;
                period *= 2;
            }
            return norm > 0f ? Mathf.Clamp01(sum / norm) : 0.5f;
        }

        private static int ModFloor(int a, int n)
        {
            int r = a % n;
            return r < 0 ? r + n : r;
        }
    }
}
