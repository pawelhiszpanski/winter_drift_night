Shader "DriftGame/WindshieldSnowGlass"
{
    Properties
    {
        _GlassTint("Clean Glass Tint", Color) = (0.76, 0.86, 0.96, 0.035)
        _SnowColor("Snow & Slush Color", Color) = (0.88, 0.93, 0.99, 1.0)
        _SnowMaskTex("Dynamic Wiper Snow Mask (R8)", 2D) = "black" {}
        _GlassOriginOS("Glass Origin OS", Vector) = (0, 0, 0, 1)
        _GlassRightOS("Glass Right Axis OS (1/width)", Vector) = (1, 0, 0, 0)
        _GlassUpOS("Glass Up Axis OS (1/height)", Vector) = (0, 1, 0, 0)
        _IsSideWindow("Is Side Window (0=Front, 1=Side)", Float) = 0.0
        _SideSnowAmount("Side Window Snow Intensity", Range(0.0, 1.0)) = 0.50
        _WindowOpenClip("Power Window Door Sill Clip V", Range(-0.05, 1.05)) = -0.05
        _StreakOffset("Wet Streak Scroll", Float) = 0.0
        _SpeedNorm("Car Speed Normalized", Range(0.0, 1.0)) = 0.0
        _HeadlightGlow("Forward Headlight Scatter", Range(0.0, 2.0)) = 0.68
        _LeftWiperParams("Left Wiper (px, py, rMax, endRad)", Vector) = (0.088, -0.085, 0.468, 1.518)
        _RightWiperParams("Right Wiper (px, py, rMax, endRad)", Vector) = (0.495, -0.085, 0.382, 1.990)
        _WiperStreakStrength("Concentric Wiper Micro-Streak Visibility", Range(0.0, 1.0)) = 0.42
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WindshieldSnowForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_SnowMaskTex); SAMPLER(sampler_SnowMaskTex);

            CBUFFER_START(UnityPerMaterial)
                half4  _GlassTint;
                half4  _SnowColor;
                float4 _GlassOriginOS;
                float4 _GlassRightOS;
                float4 _GlassUpOS;
                float  _IsSideWindow;
                half   _SideSnowAmount;
                float  _WindowOpenClip;
                float  _StreakOffset;
                half   _SpeedNorm;
                half   _HeadlightGlow;
                float4 _LeftWiperParams;
                float4 _RightWiperParams;
                half   _WiperStreakStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                float2 uv         : TEXCOORD3;
            };

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float ValueNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Realistic 3D hemispherical wet water & melting-snow droplet layer: returns (mask, rimSpec, shadowCrescent)
            half3 WetDropletLayer(float2 uv, float2 scale, half density, half sizeScale, half stretchX, half stretchY)
            {
                float2 p = uv * scale;
                float2 cell = floor(p);
                float2 f = frac(p);

                float2 rnd = Hash22(cell);
                float id = Hash21(cell + 31.7);

                half active = smoothstep(1.0h - density, 1.0h - density + 0.15h, (half)id);
                if (active <= 0.001h) return half3(0.0h, 0.0h, 0.0h);

                float2 center = 0.20 + rnd * 0.60;
                float2 d = f - center;
                d.x /= (1.0 + stretchX * 0.75);
                d.y /= (1.0 + stretchY * 0.75);

                float r = (0.068 + rnd.x * 0.108) * (float)sizeScale;
                float dist = length(d);
                if (dist >= r) return half3(0.0h, 0.0h, 0.0h);

                float normR = dist / r;
                half bodyMask = (1.0h - (half)smoothstep(0.66, 1.0, normR)) * active;

                float2 n2 = d / max(r, 0.0001);
                half upperGlint = (half)pow(saturate(dot(normalize(float3(n2, 0.85)), normalize(float3(-0.24, 0.62, 0.75)))), 14.0) * active;
                half edgeRim = (half)smoothstep(0.42, 0.86, normR) * (1.0h - (half)smoothstep(0.86, 1.0, normR)) * active;
                half darkBottom = saturate((half)(-n2.y) * 0.75h) * bodyMask;

                return half3(bodyMask, upperGlint * 1.50h + edgeRim * 0.80h, darkBottom);
            }

            // Crisp clinging frozen snow crystals & fine winter mist specks
            half SnowCrystalLayer(float2 uv, float2 scale, half density, half sizeScale)
            {
                float2 p = uv * scale;
                float2 cell = floor(p);
                float2 f = frac(p);

                float2 rnd = Hash22(cell + 7.1);
                float id = Hash21(cell + 53.9);

                half active = smoothstep(1.0h - density, 1.0h - density + 0.18h, (half)id);
                if (active <= 0.001h) return 0.0h;

                float2 d = f - (0.20 + rnd * 0.60);
                float r = (0.044 + rnd.y * 0.082) * (float)sizeScale;
                float dist = length(d);
                return (1.0h - (half)smoothstep(r * 0.25, r, dist)) * active;
            }

            // Analytical per-pixel wiper arc coverage (eliminates 256x128 mask stair-stepping along curved arcs!)
            half EvaluateAnalyticalWiperArc(float2 uv, float4 wiperParams)
            {
                float2 d = float2(uv.x - wiperParams.x, (uv.y - wiperParams.y) * 0.52);
                float r = length(d);
                float ang = atan2(d.y, d.x);

                half rIn  = (half)smoothstep(0.012, 0.026, r);
                half rOut = 1.0h - (half)smoothstep(wiperParams.z - 0.010, wiperParams.z + 0.012, r);
                half aIn  = (half)smoothstep(0.015, 0.045, ang);
                half aOut = 1.0h - (half)smoothstep(wiperParams.w - 0.020, wiperParams.w + 0.018, ang);
                return rIn * rOut * aIn * aOut;
            }

            // Ultra-delicate concentric rubber-wiper micro-streaks inside the swept arcs
            half EvaluateConcentricWiperStreak(float2 uv, float4 wiperParams)
            {
                float2 d = float2(uv.x - wiperParams.x, (uv.y - wiperParams.y) * 0.52);
                float r = length(d);
                if (r < 0.03 || r > wiperParams.z + 0.005) return 0.0h;

                float ang = atan2(d.y, d.x);
                if (ang < 0.02 || ang > wiperParams.w + 0.015) return 0.0h;

                float rScaled1 = r * 260.0;
                float rScaled2 = r * 115.0;
                float n1 = Hash11(floor(rScaled1) + 3.1);
                float n2 = Hash11(floor(rScaled2) + 19.7);
                float f1 = abs(frac(rScaled1) - 0.5) * 2.0;
                float f2 = abs(frac(rScaled2) - 0.5) * 2.0;

                half fineArc = (1.0h - (half)smoothstep(0.18, 0.72, f1)) * (half)smoothstep(0.68, 0.95, n1);
                half medArc  = (1.0h - (half)smoothstep(0.22, 0.80, f2)) * (half)smoothstep(0.78, 0.97, n2);

                float angBreak = 0.45 + 0.55 * ValueNoise2D(float2(r * 28.0, ang * 5.5));
                half radialWeight = (half)smoothstep(0.10, wiperParams.z, r) * (0.45h + 0.55h * (half)smoothstep(wiperParams.z * 0.58, wiperParams.z, r));
                half outerEdgeFade = 1.0h - (half)smoothstep(wiperParams.z - 0.008, wiperParams.z + 0.004, r);
                half angFade = (half)smoothstep(0.02, 0.14, ang) * (1.0h - (half)smoothstep(wiperParams.w - 0.05, wiperParams.w + 0.01, ang));

                return saturate((fineArc * 0.65h + medArc * 0.50h) * (half)angBreak * radialWeight * outerEdgeFade * angFade);
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = posInputs.positionCS;
                o.positionOS = input.positionOS.xyz;
                o.positionWS = posInputs.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = input.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 delta = i.positionOS - _GlassOriginOS.xyz;
                float2 glassUV = saturate(float2(dot(delta, _GlassRightOS.xyz), dot(delta, _GlassUpOS.xyz)));

                // Clean door-sill cutout when front side windows are rolled down into the door pocket [G/T]
                half topGlassRim = 0.0h;
                if (_IsSideWindow > 0.5)
                {
                    clip(glassUV.y - _WindowOpenClip);
                    half isPartiallyOpen = (half)smoothstep(0.005, 0.03, _WindowOpenClip);
                    topGlassRim = (half)smoothstep(0.976, 0.996, glassUV.y) * isPartiallyOpen;
                }

                half snowAccum;
                half subtleWetVeil = 0.0h;
                half arcRimBeads = 0.0h;
                half wiperArcStreaks = 0.0h;

                if (_IsSideWindow < 0.5)
                {
                    // Front windshield: combine live R8 mask with silky-smooth per-pixel analytical wiper arcs
                    // so the curved boundary is razor-smooth with ZERO stair-step pixels!
                    half texMask = SAMPLE_TEXTURE2D(_SnowMaskTex, sampler_SnowMaskTex, glassUV).r;
                    half arcL = EvaluateAnalyticalWiperArc(glassUV, _LeftWiperParams);
                    half arcR = EvaluateAnalyticalWiperArc(glassUV, _RightWiperParams);
                    half inWipedZone = max(arcL, arcR);

                    // Unwiped zone: crisp side-window-style dense droplets & snow crystals (+ subtle light wet veil)
                    // Wiped zone: tracks live falling snow between wiper sweeps!
                    half unwipedBase = 0.68h + (half)ValueNoise2D(glassUV * float2(14.0, 7.5)) * 0.18h;
                    snowAccum = lerp(max(texMask, unwipedBase), texMask, inWipedZone);

                    half unwipedZone = 1.0h - inWipedZone;

                    // Very subtle, tasteful translucent cold-glass mist in unwiped area (NEVER chalky white!)
                    float edgeNoise = ValueNoise2D(glassUV * float2(18.0, 10.0) + float2(3.1, 7.4));
                    float borderBias = smoothstep(0.65, 1.0, glassUV.y) * 0.06
                                     + (1.0 - smoothstep(0.0, 0.11, glassUV.x)) * 0.05;
                    subtleWetVeil = unwipedZone * (0.075h + (half)edgeNoise * 0.065h + (half)borderBias);

                    // Subtle thin wet-snow bead rim right along the smooth outer curve of the wiper arcs
                    half edgeBand = smoothstep(0.02h, 0.45h, inWipedZone) * (1.0h - smoothstep(0.45h, 0.96h, inWipedZone));
                    arcRimBeads = edgeBand * (0.55h + 0.45h * (half)edgeNoise) * 0.24h;

                    // Delicate concentric rubber-wiper micro-streaks inside the cleared area
                    half clearedZone = inWipedZone * (1.0h - smoothstep(0.18h, 0.48h, texMask));
                    half sL = EvaluateConcentricWiperStreak(glassUV, _LeftWiperParams);
                    half sR = EvaluateConcentricWiperStreak(glassUV, _RightWiperParams);
                    wiperArcStreaks = max(sL, sR) * clearedZone * _WiperStreakStrength;
                }
                else
                {
                    // Side windows (glassLF / glassRF): crisp RAVE34 wet droplets & snow specks!
                    float borderBias = saturate((1.0 - glassUV.y) * 0.35 + abs(glassUV.x - 0.5) * 0.45);
                    snowAccum = _SideSnowAmount * (0.58h + (half)borderBias * 0.42h);
                }

                // Wind-driven droplet drift — STRICTLY 0 when parked (_StreakOffset stops & _SpeedNorm == 0)!
                float2 driftUV = glassUV;
                half sX = 0.0h, sY = 0.0h;
                if (_IsSideWindow > 0.5)
                {
                    driftUV.x += _StreakOffset * 0.085;
                    driftUV.y -= _StreakOffset * 0.012;
                    sX = _SpeedNorm * 0.72h;
                }
                else
                {
                    driftUV.y -= _StreakOffset * 0.032;
                    sY = _SpeedNorm * 0.42h;
                }

                // 3-scale 3D Glistening Wet Water Droplets (front unwiped is ~30% richer than side window!)
                half dropDens = (_IsSideWindow < 0.5)
                    ? saturate(snowAccum * 1.32h)
                    : saturate(snowAccum * 1.15h);
                half3 dropFine = WetDropletLayer(glassUV, float2(182.0, 82.0), saturate(dropDens * 1.05h), 0.96h, sX * 0.3h, sY * 0.3h);
                half3 dropMed  = WetDropletLayer(driftUV + float2(4.1, 2.3), float2(96.0, 44.0), saturate(dropDens * 0.90h), 1.00h, sX, sY);
                half3 dropBig  = WetDropletLayer(driftUV + float2(11.4, 6.7), float2(50.0, 23.0), saturate((dropDens - 0.14h) * 0.72h), 0.92h, sX * 1.1h, sY * 1.1h);

                // Fine clinging winter snowflakes & frost crystals scattered among the wet droplets
                half crystalFine = SnowCrystalLayer(glassUV + float2(1.7, 5.2), float2(235.0, 108.0), saturate(snowAccum * 1.15h), 0.95h);
                half crystalMed  = SnowCrystalLayer(glassUV + float2(8.3, 1.4), float2(124.0, 56.0), saturate((snowAccum - 0.08h) * 0.82h), 0.92h);

                half dropMask  = saturate(dropFine.x * 0.65h + dropMed.x * 0.88h + dropBig.x * 0.80h);
                half dropSpec  = saturate(dropFine.y * 0.58h + dropMed.y * 0.98h + dropBig.y * 1.08h);
                half dropShade = saturate(dropFine.z * 0.45h + dropMed.z * 0.65h + dropBig.z * 0.65h);
                half crystalMask = saturate(crystalFine * 0.66h + crystalMed * 0.86h);

                // URP Forward+ lighting: every wet droplet & snowflake catches moonlight, Xenon headlights & amber streetlamps!
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 nWS = normalize(i.normalWS);
                half fresnel = pow(saturate(1.0h - abs(dot(nWS, viewDirWS))), 3.4h);

                Light mainLight = GetMainLight();
                half3 ambientCol = half3(0.11h, 0.15h, 0.23h) + mainLight.color * 0.34h;
                half3 headlightCol = half3(0.40h, 0.48h, 0.62h) * _HeadlightGlow;
                half3 lightAccum = ambientCol + headlightCol;
                half3 specLightAccum = mainLight.color * 0.62h + headlightCol * 0.90h;

                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = nWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, i.positionWS, inputData.shadowMask);
                    half atten = addLight.distanceAttenuation;
                    lightAccum += addLight.color * (atten * 0.52h);
                    specLightAccum += addLight.color * (atten * 1.18h);
                LIGHT_LOOP_END
                #endif

                half3 wetBeadCol = _SnowColor.rgb * min(lightAccum, half3(1.80h, 1.70h, 1.60h)) * (0.50h - dropShade * 0.28h)
                                 + min(specLightAccum, half3(2.4h, 2.1h, 1.8h)) * dropSpec * 0.95h;

                half3 crystalCol = _SnowColor.rgb * min(lightAccum, half3(2.10h, 1.95h, 1.85h));

                half3 streakCol = lerp(_SnowColor.rgb * min(lightAccum, half3(1.3h, 1.3h, 1.4h)),
                                       min(specLightAccum, half3(1.7h, 1.6h, 1.5h)), 0.50h);

                half frostHaze = subtleWetVeil + arcRimBeads;
                half wetWeight = saturate(dropMask * 0.74h + dropSpec * 0.56h);
                half totalVis = saturate(wetWeight * 0.76h + crystalMask * 0.84h + frostHaze + wiperArcStreaks * 0.12h);

                half3 cleanGlassCol = _GlassTint.rgb * (0.28h + fresnel * 0.88h) * (lightAccum * 0.50h + 0.14h);
                half cleanAlpha = saturate(_GlassTint.a + fresnel * 0.08h);

                half3 snowAndWetCol = lerp(wetBeadCol, crystalCol, saturate(crystalMask * 1.10h + frostHaze * 1.05h));
                snowAndWetCol = lerp(snowAndWetCol, streakCol, saturate(wiperArcStreaks * 1.35h * (1.0h - crystalMask)));

                half3 finalRGB = lerp(cleanGlassCol, snowAndWetCol, saturate(totalVis * 1.35h));
                half finalAlpha = saturate(lerp(cleanAlpha, 0.72h, totalVis));

                // Subtle polished tempered-glass rim along the exposed top edge of a lowered side window
                if (topGlassRim > 0.001h)
                {
                    half3 rimCol = half3(0.45h, 0.62h, 0.68h) * (0.55h + min(lightAccum, half3(1.5h, 1.5h, 1.5h)) * 0.55h);
                    finalRGB = lerp(finalRGB, rimCol, topGlassRim * 0.85h);
                    finalAlpha = max(finalAlpha, topGlassRim * 0.62h);
                }

                return half4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }
}
