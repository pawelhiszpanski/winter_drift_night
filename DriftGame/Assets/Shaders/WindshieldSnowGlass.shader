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
        _HeadlightGlow("Forward Headlight Scatter", Range(0.0, 2.0)) = 0.72
        _LeftWiperParams("Left Wiper (px, py, rMax, endRad)", Vector) = (0.088, -0.085, 0.468, 1.518)
        _RightWiperParams("Right Wiper (px, py, rMax, endRad)", Vector) = (0.495, -0.085, 0.382, 1.990)
        _WiperStreakStrength("Concentric Wiper Micro-Streak Visibility", Range(0.0, 1.0)) = 0.55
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

            float Fbm2D(float2 p)
            {
                float v = 0.0;
                v += 0.52 * ValueNoise2D(p);
                v += 0.30 * ValueNoise2D(p * 2.17 + float2(5.3, 1.9));
                v += 0.18 * ValueNoise2D(p * 4.61 + float2(11.7, 8.2));
                return v;
            }

            // Realistic 3D wet rain & melting-snow droplet layer: returns (mask, rimSpec, shadowCrescent)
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

                float r = (0.072 + rnd.x * 0.115) * (float)sizeScale;
                float dist = length(d);
                if (dist >= r) return half3(0.0h, 0.0h, 0.0h);

                float normR = dist / r;
                half bodyMask = (1.0h - (half)smoothstep(0.66, 1.0, normR)) * active;

                // 3D hemispherical water bead lighting: crisp glossy highlight + refracted dark bottom edge
                float2 n2 = d / max(r, 0.0001);
                half upperGlint = (half)pow(saturate(dot(normalize(float3(n2, 0.85)), normalize(float3(-0.24, 0.62, 0.75)))), 14.0) * active;
                half edgeRim = (half)smoothstep(0.42, 0.86, normR) * (1.0h - (half)smoothstep(0.86, 1.0, normR)) * active;
                half darkBottom = saturate((half)(-n2.y) * 0.75h) * bodyMask;

                return half3(bodyMask, upperGlint * 1.55h + edgeRim * 0.82h, darkBottom);
            }

            // Crisp clinging frozen snow crystals & fine slush grains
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
                float r = (0.048 + rnd.y * 0.088) * (float)sizeScale;
                float dist = length(d);
                return (1.0h - (half)smoothstep(r * 0.25, r, dist)) * active;
            }

            // Sinuous vertical meltwater rivulets trickling down through the wet frost/slush in unwiped zones:
            // Returns (clearChannelMask, glossyEdgeHighlight)
            half2 MeltwaterRivulets(float2 uv, float scroll)
            {
                float colScale = 24.0;
                float xPos = uv.x * colScale;
                float colId = floor(xPos);
                float colRnd = Hash11(colId * 17.3 + 4.1);

                // Only ~42% of columns have an active meltwater trickle
                half hasTrack = (half)smoothstep(0.54, 0.64, colRnd);
                if (hasTrack <= 0.001h) return half2(0.0h, 0.0h);

                // Organic meandering wobble as water trickles downward under gravity
                float wiggle = sin(uv.y * 16.0 + colId * 3.7) * 0.18
                             + sin(uv.y * 37.0 + colId * 9.1) * 0.09;
                float localX = frac(xPos) - 0.5 - wiggle;
                float absX = abs(localX);

                // Rivulets originate mostly from melting snow clumps in the upper half of the glass
                float startY = 0.22 + Hash11(colId * 9.7 + 1.3) * 0.52;
                half vMask = (half)smoothstep(startY, startY + 0.26, uv.y);

                // Slow glistening bead pulsing downward along the wet channel
                float beadPhase = frac(uv.y * 3.2 + scroll * (0.10 + colRnd * 0.08) + colRnd * 5.0);
                half beadGlint = (half)smoothstep(0.84, 0.96, beadPhase) * (1.0h - (half)smoothstep(0.96, 1.0, beadPhase));

                float trackHalfW = 0.055 + colRnd * 0.045;
                half clearChannel = (1.0h - (half)smoothstep(trackHalfW * 0.35, trackHalfW, absX)) * hasTrack * vMask;
                half glossyRim = (half)smoothstep(trackHalfW * 0.55, trackHalfW * 1.05, absX)
                               * (1.0h - (half)smoothstep(trackHalfW * 1.05, trackHalfW * 1.85, absX))
                               * hasTrack * vMask;

                return half2(clearChannel, saturate(glossyRim * 0.95h + clearChannel * beadGlint * 1.15h));
            }

            // Ultra-delicate concentric rubber-wiper micro-streaks inside the swept arcs
            half EvaluateConcentricWiperStreak(float2 uv, float4 wiperParams)
            {
                float2 d = float2(uv.x - wiperParams.x, (uv.y - wiperParams.y) * 0.52);
                float r = length(d);
                if (r < 0.03 || r > wiperParams.z + 0.005) return 0.0h;

                float ang = atan2(d.y, d.x);
                if (ang < 0.02 || ang > wiperParams.w + 0.015) return 0.0h;

                // Fine concentric hairline rubber streaks (non-uniform spacing so it looks organic, never banded)
                float rScaled1 = r * 260.0;
                float rScaled2 = r * 115.0;
                float n1 = Hash11(floor(rScaled1) + 3.1);
                float n2 = Hash11(floor(rScaled2) + 19.7);
                float f1 = abs(frac(rScaled1) - 0.5) * 2.0;
                float f2 = abs(frac(rScaled2) - 0.5) * 2.0;

                half fineArc = (1.0h - (half)smoothstep(0.18, 0.72, f1)) * (half)smoothstep(0.66, 0.94, n1);
                half medArc  = (1.0h - (half)smoothstep(0.22, 0.80, f2)) * (half)smoothstep(0.76, 0.97, n2);

                // Slightly stronger near outer 35% of arc & gently broken up along the sweep angle
                float angBreak = 0.45 + 0.55 * ValueNoise2D(float2(r * 28.0, ang * 5.5));
                half radialWeight = (half)smoothstep(0.10, wiperParams.z, r) * (0.45h + 0.55h * (half)smoothstep(wiperParams.z * 0.58, wiperParams.z, r));
                half outerEdgeFade = 1.0h - (half)smoothstep(wiperParams.z - 0.008, wiperParams.z + 0.004, r);
                half angFade = (half)smoothstep(0.02, 0.14, ang) * (1.0h - (half)smoothstep(wiperParams.w - 0.05, wiperParams.w + 0.01, ang));

                return saturate((fineArc * 0.70h + medArc * 0.55h) * (half)angBreak * radialWeight * outerEdgeFade * angFade);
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
                half wetFrostVeil = 0.0h;
                half snowClumps = 0.0h;
                half rivuletSpec = 0.0h;
                half wiperArcStreaks = 0.0h;
                half slushRidge = 0.0h;

                if (_IsSideWindow < 0.5)
                {
                    // Front windshield: live 256x128 wiper-cleared R8 mask
                    snowAccum = SAMPLE_TEXTURE2D(_SnowMaskTex, sampler_SnowMaskTex, glassUV).r;

                    // 1) Translucent wet frost & rain film in unwiped areas (keeps sky, trees & headlights visible THROUGH!)
                    half unwipedMask = smoothstep(0.32h, 0.68h, snowAccum);
                    float fbmBroad = Fbm2D(glassUV * float2(11.0, 6.2) + float2(2.4, 5.1));
                    float fbmFine  = Fbm2D(glassUV * float2(29.0, 16.0) + float2(8.7, 1.3));

                    // 2) Vertical meltwater rivulets trickling down from top snow patches through the frost!
                    half2 riv = MeltwaterRivulets(glassUV, _StreakOffset);
                    half rivClear = riv.x * unwipedMask;
                    rivuletSpec = riv.y * unwipedMask;

                    // 3) Organic patchy white snow & slush clumps (heavier near top roof edge, A-pillar, & right corner;
                    //    semi-transparent wet glass gaps between clumps so you ALWAYS see through!)
                    float topBorderBias = smoothstep(0.55, 0.96, glassUV.y) * 0.26
                                        + (1.0 - smoothstep(0.0, 0.14, glassUV.x)) * 0.22
                                        + smoothstep(0.76, 1.0, glassUV.x) * 0.14;
                    float clumpField = fbmBroad * 0.66 + fbmFine * 0.34 + topBorderBias;
                    snowClumps = smoothstep(0.62h, 0.86h, (half)clumpField) * unwipedMask * (1.0h - rivClear * 0.72h);

                    // Crisp pushed wet-slush rim right along the wiper boundary arc (where snowAccum transitions ~0.35..0.75)
                    slushRidge = smoothstep(0.84h, 0.98h, snowAccum) * (0.45h + 0.55h * (half)fbmFine);

                    // Translucent wet icy haze in the non-clump gaps (intentionally semi-transparent ~0.18..0.30!)
                    wetFrostVeil = unwipedMask * (0.16h + 0.16h * (half)fbmBroad) * (1.0h - rivClear * 0.65h);

                    // 4) Delicate concentric rubber-wiper micro-streaks inside the cleared area
                    half clearedZone = 1.0h - smoothstep(0.18h, 0.48h, snowAccum);
                    half sL = EvaluateConcentricWiperStreak(glassUV, _LeftWiperParams);
                    half sR = EvaluateConcentricWiperStreak(glassUV, _RightWiperParams);
                    wiperArcStreaks = max(sL, sR) * clearedZone * _WiperStreakStrength;
                }
                else
                {
                    // Side windows (glassLF / glassRF): rich RAVE34 wind-blown melting snow droplets & bright streetlamp glints!
                    float borderBias = saturate((1.0 - glassUV.y) * 0.35 + abs(glassUV.x - 0.5) * 0.45);
                    snowAccum = _SideSnowAmount * (0.58h + (half)borderBias * 0.42h);
                }

                // Wind-driven droplet drift
                float2 driftUV = glassUV;
                half sX = 0.0h, sY = 0.0h;
                if (_IsSideWindow > 0.5)
                {
                    driftUV.x += _StreakOffset * 0.085;
                    driftUV.y -= _StreakOffset * 0.015;
                    sX = _SpeedNorm * 0.70h;
                }
                else
                {
                    driftUV.y += _StreakOffset * 0.018; // Subtle gravity creep on unwiped wet droplets
                    sY = 0.25h + _SpeedNorm * 0.35h;
                }

                // 3-scale 3D Glistening Wet Rain & Snow-Melt Droplets
                half dropDensity = (_IsSideWindow < 0.5)
                    ? saturate(snowAccum * 1.25h)
                    : saturate(snowAccum * 1.15h);
                half3 dropFine = WetDropletLayer(glassUV, float2(185.0, 86.0), saturate(dropDensity * 1.05h), 0.96h, sX * 0.3h, sY * 0.3h);
                half3 dropMed  = WetDropletLayer(driftUV + float2(4.1, 2.3), float2(96.0, 46.0), saturate(dropDensity * 0.92h), 1.02h, sX, sY);
                half3 dropBig  = WetDropletLayer(driftUV + float2(11.4, 6.7), float2(48.0, 24.0), saturate((dropDensity - 0.20h) * 0.78h), 0.98h, sX * 1.1h, sY * 1.2h);

                // Crisp clinging frozen snow crystals mixed in with the wet beads
                half crystalFine = SnowCrystalLayer(glassUV + float2(1.7, 5.2), float2(240.0, 110.0), saturate(snowAccum * 1.05h), 0.95h);
                half crystalMed  = SnowCrystalLayer(glassUV + float2(8.3, 1.4), float2(126.0, 58.0), saturate((snowAccum - 0.14h) * 0.85h), 0.92h);

                half dropMask  = saturate(dropFine.x * 0.62h + dropMed.x * 0.88h + dropBig.x * 0.82h);
                half dropSpec  = saturate(dropFine.y * 0.58h + dropMed.y * 1.00h + dropBig.y * 1.12h + rivuletSpec * 0.95h);
                half dropShade = saturate(dropFine.z * 0.45h + dropMed.z * 0.65h + dropBig.z * 0.68h);
                half crystalMask = saturate(crystalFine * 0.62h + crystalMed * 0.85h);

                // URP Forward+ lighting: every wet droplet, snow clump, rivulet & wiper streak catches moon, headlights & streetlamps!
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 nWS = normalize(i.normalWS);
                half fresnel = pow(saturate(1.0h - abs(dot(nWS, viewDirWS))), 3.4h);

                Light mainLight = GetMainLight();
                half3 ambientCol = half3(0.15h, 0.21h, 0.31h) + mainLight.color * 0.40h;
                half3 headlightCol = half3(0.44h, 0.52h, 0.66h) * _HeadlightGlow;
                half3 lightAccum = ambientCol + headlightCol;
                half3 specLightAccum = mainLight.color * 0.72h + headlightCol * 0.95h;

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
                    lightAccum += addLight.color * (atten * 0.55h);
                    specLightAccum += addLight.color * (atten * 1.25h);
                LIGHT_LOOP_END
                #endif

                // Glossy translucent water beads & rivulets (dark refracted underside + bright sparkling specular rim)
                half3 wetBeadCol = _SnowColor.rgb * min(lightAccum, half3(1.85h, 1.75h, 1.65h)) * (0.48h - dropShade * 0.26h)
                                 + min(specLightAccum, half3(2.5h, 2.2h, 1.9h)) * dropSpec * 0.98h;

                // Soft bright snow clumps, fine frost crystals & pushed wiper slush ridge
                half3 snowCol = _SnowColor.rgb * min(lightAccum, half3(2.15h, 2.00h, 1.90h));

                // Delicate glassy sheen for concentric wiper micro-streaks inside the cleared area
                half3 streakCol = lerp(_SnowColor.rgb * min(lightAccum, half3(1.4h, 1.4h, 1.5h)),
                                       min(specLightAccum, half3(1.8h, 1.7h, 1.6h)), 0.55h);

                half snowPatchWeight = saturate(snowClumps * 0.85h + slushRidge * 0.72h + crystalMask * 0.78h);
                half wetWeight = saturate(dropMask * 0.68h + dropSpec * 0.58h + wetFrostVeil);

                // Keep unwiped wet glass translucent (~0.24..0.52) so trees/headlights show through,
                // rising to ~0.76 ONLY on thick white snow clumps & pushed wiper slush ridges!
                half totalAlphaRaw = saturate(
                    wetFrostVeil * 0.85h
                  + dropMask * 0.34h
                  + dropSpec * 0.32h
                  + crystalMask * 0.36h
                  + snowClumps * 0.56h
                  + slushRidge * 0.42h
                  + wiperArcStreaks * 0.14h);

                half3 cleanGlassCol = _GlassTint.rgb * (0.28h + fresnel * 0.85h) * (lightAccum * 0.48h + 0.14h);
                half cleanAlpha = saturate(_GlassTint.a + fresnel * 0.07h);

                half3 combinedCol = lerp(wetBeadCol, snowCol, saturate(snowPatchWeight * 0.95h));
                combinedCol = lerp(combinedCol, streakCol, saturate(wiperArcStreaks * 1.4h * (1.0h - snowPatchWeight)));

                half visBlend = saturate(totalAlphaRaw * 1.65h);
                half3 finalRGB = lerp(cleanGlassCol, combinedCol, visBlend);
                half maxGlassAlpha = (_IsSideWindow < 0.5) ? 0.78h : 0.68h;
                half finalAlpha = saturate(lerp(cleanAlpha, maxGlassAlpha, totalAlphaRaw));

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
