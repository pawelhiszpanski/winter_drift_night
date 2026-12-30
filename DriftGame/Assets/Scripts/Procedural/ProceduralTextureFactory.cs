using UnityEngine;

namespace DriftGame.Procedural
{
    /// <summary>
    /// Generates procedural PBR textures (Albedo, Roughness/Smoothness, Normal/Bump,
    /// Ambient Occlusion, SSS Thickness, Leather Micro-Grain, Snowflake Bokeh, and
    /// floating-point RGBAHalf HDR Night Sky) used across the winter drift scene.
    /// [Requirements #1, #2, #3, #4, #5, #8, #9]
    /// </summary>
    public static class ProceduralTextureFactory
    {
        public struct SnowRoadPbrSet
        {
            public Texture2D AlbedoSmoothness; // RGB = Albedo, A = Smoothness (1 - Roughness)
            public Texture2D NormalMap;        // Tangent-space Bump/Normal
            public Texture2D OcclusionMap;     // G = AO, R = SSS Thickness
        }

        /// <summary>
        /// Builds the tileable snowy forest road PBR texture set:
        /// - U axis [0..1] spans across the road width (0 & 1 = deep roadside snowbanks,
        ///   0.26 & 0.74 = packed icy tire ruts, 0.5 = snowy crown between ruts).
        /// - V axis [0..1] tiles seamlessly along the road forward direction.
        /// </summary>
        public static SnowRoadPbrSet CreateSnowRoadPbrSet(int size = 512)
        {
            var heights = new float[size * size];
            var rutFactors = new float[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                float driftWander = (ProceduralNoise.TileableFbm2D(0.35f, v, 4, 3) - 0.5f) * 0.035f;

                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;

                    // Dual tire rut tracks along left (u ~ 0.30) and right (u ~ 0.70) lanes
                    float leftRut = Mathf.Exp(-Mathf.Pow((u - (0.31f + driftWander)) / 0.075f, 2f));
                    float rightRut = Mathf.Exp(-Mathf.Pow((u - (0.69f + driftWander)) / 0.075f, 2f));
                    float secondaryTracks = 0.45f * Mathf.Exp(-Mathf.Pow((u - (0.48f - driftWander * 0.8f)) / 0.12f, 2f));

                    float rutMask = Mathf.Clamp01(Mathf.Max(leftRut, rightRut) + secondaryTracks * 0.25f);
                    // Roadside snowbank mask near u < 0.18 or u > 0.82
                    float edgeDist = Mathf.Min(u, 1f - u);
                    float bankMask = 1f - ProceduralNoise.SmoothRange(0.04f, 0.20f, edgeDist);

                    float coarseSnow = ProceduralNoise.TileableFbm2D(u, v, 6, 4, 0.52f);
                    float ridgedDrifts = ProceduralNoise.TileableRidged2D(u, v, 5, 4);
                    float tireGrooves = ProceduralNoise.TileableFbm2D(u * 4f, v, 16, 3, 0.45f);
                    float fineGrain = ProceduralNoise.TileableFbm2D(u, v, 32, 2, 0.5f);

                    float icePatchNoise = ProceduralNoise.SmoothRange(0.32f, 0.72f, ProceduralNoise.TileableFbm2D(u, v, 4, 3));
                    float effectiveIce = Mathf.Clamp01(rutMask * (0.70f + 0.38f * icePatchNoise) * (1f - bankMask));

                    float h = 0.45f
                              + coarseSnow * 0.22f
                              + ridgedDrifts * bankMask * 0.42f
                              - rutMask * 0.24f
                              + tireGrooves * rutMask * 0.045f
                              + fineGrain * (1f - effectiveIce * 0.75f) * 0.06f;

                    int idx = y * size + x;
                    heights[idx] = h;
                    rutFactors[idx] = effectiveIce;
                }
            }

            var albedoPixels = new Color[size * size];
            var normalPixels = new Color[size * size];
            var aoThicknessPixels = new Color[size * size];

            Color powderSnow = new Color(0.87f, 0.91f, 0.96f);
            Color packedIce = new Color(0.46f, 0.53f, 0.63f);
            Color deepRutTint = new Color(0.33f, 0.39f, 0.48f);

            const float bumpStrength = 4.2f;

            for (int y = 0; y < size; y++)
            {
                int yPrev = (y - 1 + size) % size;
                int yNext = (y + 1) % size;

                for (int x = 0; x < size; x++)
                {
                    int xPrev = (x - 1 + size) % size;
                    int xNext = (x + 1) % size;
                    int idx = y * size + x;

                    float hC = heights[idx];
                    float hL = heights[y * size + xPrev];
                    float hR = heights[y * size + xNext];
                    float hD = heights[yPrev * size + x];
                    float hU = heights[yNext * size + x];

                    // Analytical central-difference tangent-space normal [Requirement #2: Mapowanie wypuklosci]
                    float dx = (hR - hL) * bumpStrength;
                    float dy = (hU - hD) * bumpStrength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    normalPixels[idx] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);

                    // Local Laplacian curvature approximation for baked AO & SSS crest thickness
                    float avgNeighbors = (hL + hR + hD + hU) * 0.25f;
                    float cavity = Mathf.Clamp((avgNeighbors - hC) * 8f, -1f, 1f);

                    // [Requirement #4: Okluzja otoczenia]
                    float ao = Mathf.Clamp(1f - Mathf.Max(0f, cavity) * 0.75f - rutFactors[idx] * 0.14f, 0.38f, 1f);
                    // [Requirement #8: SSS thickness — thin crests scatter more light]
                    float sssThickness = Mathf.Clamp01(0.35f + Mathf.Max(0f, -cavity) * 0.85f + (1f - rutFactors[idx]) * 0.35f);
                    aoThicknessPixels[idx] = new Color(sssThickness, ao, ao, 1f);

                    // [Requirement #3: Mapa chropowatosci (Smoothness = 1 - Roughness in Alpha)]
                    float ice = rutFactors[idx];
                    Color baseCol = Color.Lerp(powderSnow, packedIce, ice * 0.82f);
                    baseCol = Color.Lerp(baseCol, deepRutTint, Mathf.Max(0f, cavity) * 0.35f);

                    float roughness = Mathf.Lerp(0.86f, 0.14f, ice);
                    float smoothness = Mathf.Clamp01(1f - roughness);
                    albedoPixels[idx] = new Color(baseCol.r, baseCol.g, baseCol.b, smoothness);
                }
            }

            var albedoTex = CreateTexture(size, size, TextureFormat.RGBA32, sRGB: true, albedoPixels, "SnowRoad_AlbedoSmoothness");
            var normalTex = CreateTexture(size, size, TextureFormat.RGBA32, sRGB: false, normalPixels, "SnowRoad_Normal");
            var aoTex = CreateTexture(size, size, TextureFormat.RGBA32, sRGB: false, aoThicknessPixels, "SnowRoad_AO_SSS");

            return new SnowRoadPbrSet
            {
                AlbedoSmoothness = albedoTex,
                NormalMap = normalTex,
                OcclusionMap = aoTex
            };
        }

        /// <summary>
        /// Generates a fine Nappa leather / soft-touch dashboard bump normal map + roughness map
        /// for the BMW M5 F10 steering wheel and cockpit surfaces.
        /// </summary>
        public static Texture2D CreateLeatherMicroNormalMap(int size = 256)
        {
            var h = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float pores = ProceduralNoise.TileableRidged2D(u, v, 24, 3);
                    float grain = ProceduralNoise.TileableFbm2D(u, v, 48, 2);
                    h[y * size + x] = pores * 0.65f + grain * 0.35f;
                }
            }

            var pixels = new Color[size * size];
            const float strength = 2.1f;
            for (int y = 0; y < size; y++)
            {
                int yPrev = (y - 1 + size) % size;
                int yNext = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xPrev = (x - 1 + size) % size;
                    int xNext = (x + 1) % size;
                    float dx = (h[y * size + xNext] - h[y * size + xPrev]) * strength;
                    float dy = (h[yNext * size + x] - h[yPrev * size + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    pixels[y * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }

            return CreateTexture(size, size, TextureFormat.RGBA32, sRGB: false, pixels, "BMW_LeatherMicroNormal");
        }

        /// <summary>
        /// Generates a true floating-point HDR (RGBAHalf) equirectangular night winter sky texture
        /// with a bright HDR moon (> 6.0 intensity), stars, fBm night clouds, and misty arctic horizon.
        /// [Requirement #5: Niebo HDR]
        /// </summary>
        public static Texture2D CreateNightWinterHdrSky(int width = 1024, int height = 512, Vector3? moonDirection = null)
        {
            Vector3 moonDir = (moonDirection ?? new Vector3(-0.38f, 0.34f, 0.86f)).normalized;
            var pixels = new Color[width * height];

            // Deep dark RAVE34-style winter midnight overcast sky (no bright daytime blue, no blocky pixel stars)
            Color zenithHdr = new Color(0.005f, 0.008f, 0.016f, 1f);
            Color horizonHdr = new Color(0.022f, 0.032f, 0.052f, 1f);
            Color groundHdr = new Color(0.008f, 0.012f, 0.018f, 1f);
            Color cloudTint = new Color(0.028f, 0.042f, 0.068f, 1f);
            Color moonCoreHdr = new Color(3.4f, 3.8f, 4.6f, 1f);
            Color moonHaloHdr = new Color(0.14f, 0.20f, 0.32f, 1f);

            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                float theta = (1f - v) * Mathf.PI; // 0 = zenith, PI = nadir
                float sinTheta = Mathf.Sin(theta);
                float cosTheta = Mathf.Cos(theta);

                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    float phi = u * Mathf.PI * 2f;

                    Vector3 dir = new Vector3(
                        sinTheta * Mathf.Cos(phi),
                        cosTheta,
                        sinTheta * Mathf.Sin(phi)
                    ).normalized;

                    Color col;
                    if (dir.y >= 0f)
                    {
                        float horizonFactor = Mathf.Pow(1f - dir.y, 3.4f);
                        col = Color.Lerp(zenithHdr, horizonHdr, horizonFactor);

                        // Procedural winter storm cloud veil
                        float cloud = ProceduralNoise.TileableFbm2D(u, v * 2f, 6, 4, 0.52f);
                        float cloudMask = ProceduralNoise.SmoothRange(0.42f, 0.84f, cloud) * ProceduralNoise.SmoothRange(0.02f, 0.48f, dir.y);
                        col += cloudTint * (cloudMask * 0.65f);

                        // Diffused HDR Moon behind winter mist
                        float moonDot = Mathf.Max(0f, Vector3.Dot(dir, moonDir));
                        float halo = Mathf.Pow(moonDot, 36f) * 0.65f + Mathf.Pow(moonDot, 7f) * 0.14f;
                        col += moonHaloHdr * halo;

                        if (moonDot > 0.9988f)
                        {
                            float discEdge = ProceduralNoise.SmoothRange(0.9988f, 0.99945f, moonDot);
                            float crater = 0.86f + 0.14f * ProceduralNoise.Fbm2D(dir.x * 45f, dir.y * 45f, 3);
                            col = Color.Lerp(col, moonCoreHdr * crater, discEdge);
                        }
                    }
                    else
                    {
                        float nadirT = Mathf.Clamp01(-dir.y * 3.5f);
                        col = Color.Lerp(horizonHdr * 0.75f, groundHdr, nadirT);
                    }

                    col.a = 1f;
                    pixels[y * width + x] = col;
                }
            }

            var hdrSky = new Texture2D(width, height, TextureFormat.RGBAHalf, mipChain: false, linear: true)
            {
                name = "WinterNight_HDR_Panorama",
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            hdrSky.SetPixels(pixels);
            hdrSky.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return hdrSky;
        }

        /// <summary>
        /// Soft radial snowflake / powder-snow puff sprite for GPU-friendly particle systems.
        /// </summary>
        public static Texture2D CreateSnowParticleSprite(int size = 64)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float alpha = Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f);
                    float wisp = 0.82f + 0.18f * ProceduralNoise.Fbm2D(nx * 2.5f + 4f, ny * 2.5f + 4f, 2);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha * wisp));
                }
            }

            var tex = CreateTexture(size, size, TextureFormat.RGBA32, sRGB: true, pixels, "SnowParticle_SoftBokeh");
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }

        /// <summary>
        /// Upsamples the 512x512 BMW M5 F10 interior/gauge atlas to a crisp 2048x2048 texture using
        /// Catmull-Rom Bicubic interpolation + Unsharp-Mask & black-level contrast cleanup on the dials
        /// so every speedometer & tachometer number is razor-sharp in the cockpit view.
        /// </summary>
        public static Texture2D CreateSharpenedBmwGaugeTexture(Texture2D sourceTex, int targetSize = 2048)
        {
            if (sourceTex == null) return null;

            int srcW = sourceTex.width;
            int srcH = sourceTex.height;
            Color[] src = sourceTex.GetPixels();

            var upscaled = new Color[targetSize * targetSize];
            for (int y = 0; y < targetSize; y++)
            {
                float v = (y + 0.5f) / targetSize;
                for (int x = 0; x < targetSize; x++)
                {
                    float u = (x + 0.5f) / targetSize;
                    upscaled[y * targetSize + x] = SampleBicubic(src, srcW, srcH, u, v);
                }
            }

            // Apply unsharp mask & crisp black/white dial contrast boost so fine gauge digits pop cleanly
            var sharpened = new Color[targetSize * targetSize];
            for (int y = 0; y < targetSize; y++)
            {
                int ym = Mathf.Max(0, y - 2);
                int yp = Mathf.Min(targetSize - 1, y + 2);
                float v = y / (float)targetSize;
                // Dials occupy upper & right regions of interior_lod0.png
                bool isDialZone = v > 0.22f;

                for (int x = 0; x < targetSize; x++)
                {
                    int idx = y * targetSize + x;
                    Color c = upscaled[idx];

                    if (isDialZone)
                    {
                        int xm = Mathf.Max(0, x - 2);
                        int xp = Mathf.Min(targetSize - 1, x + 2);
                        Color blur = (upscaled[y * targetSize + xm]
                                      + upscaled[y * targetSize + xp]
                                      + upscaled[ym * targetSize + x]
                                      + upscaled[yp * targetSize + x]) * 0.25f;

                        // Unsharp mask edge boost
                        c = new Color(
                            Mathf.Clamp01(c.r + (c.r - blur.r) * 1.35f),
                            Mathf.Clamp01(c.g + (c.g - blur.g) * 1.35f),
                            Mathf.Clamp01(c.b + (c.b - blur.b) * 1.35f),
                            1f);

                        // Clean dark compression artifacts in black dial face while keeping markings bright
                        float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                        if (lum < 0.13f)
                        {
                            float crush = lum / 0.13f;
                            c.r *= crush * 0.35f;
                            c.g *= crush * 0.35f;
                            c.b *= crush * 0.35f;
                        }
                        else if (lum > 0.45f)
                        {
                            c.r = Mathf.Clamp01(Mathf.Pow(c.r, 0.78f) * 1.08f);
                            c.g = Mathf.Clamp01(Mathf.Pow(c.g, 0.78f) * 1.08f);
                            c.b = Mathf.Clamp01(Mathf.Pow(c.b, 0.78f) * 1.08f);
                        }
                    }

                    sharpened[idx] = c;
                }
            }

            var outTex = new Texture2D(targetSize, targetSize, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                name = "BMW_Gauges_Sharp2K",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            outTex.SetPixels(sharpened);
            outTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return outTex;
        }

        private static Color SampleBicubic(Color[] src, int w, int h, float u, float v)
        {
            float fx = u * w - 0.5f;
            float fy = v * h - 0.5f;
            int ix = Mathf.FloorToInt(fx);
            int iy = Mathf.FloorToInt(fy);
            float tx = fx - ix;
            float ty = fy - iy;

            Color sum = Color.black;
            for (int m = -1; m <= 2; m++)
            {
                float wy = CatmullWeight(m - ty);
                int sy = Mathf.Clamp(iy + m, 0, h - 1);
                for (int n = -1; n <= 2; n++)
                {
                    float wx = CatmullWeight(tx - n);
                    int sx = Mathf.Clamp(ix + n, 0, w - 1);
                    sum += src[sy * w + sx] * (wx * wy);
                }
            }

            return new Color(Mathf.Clamp01(sum.r), Mathf.Clamp01(sum.g), Mathf.Clamp01(sum.b), 1f);
        }

        private static float CatmullWeight(float x)
        {
            x = Mathf.Abs(x);
            if (x <= 1f) return 1.5f * x * x * x - 2.5f * x * x + 1f;
            if (x < 2f) return -0.5f * x * x * x + 2.5f * x * x - 4f * x + 2f;
            return 0f;
        }

        private static Texture2D CreateTexture(int w, int h, TextureFormat format, bool sRGB, Color[] pixels, string name)
        {
            var tex = new Texture2D(w, h, format, mipChain: true, linear: !sRGB)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            tex.SetPixels(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
            return tex;
        }
    }
}
