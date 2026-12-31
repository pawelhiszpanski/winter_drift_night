Shader "DriftGame/WindshieldSnowGlass"
{
    Properties
    {
        _GlassTint("Clean Glass Tint", Color) = (0.76, 0.86, 0.96, 0.04)
        _SnowColor("Snow Flake Color", Color) = (0.88, 0.92, 0.98, 1.0)
        _SnowMaskTex("Dynamic Wiper Snow Mask (R8)", 2D) = "black" {}
        _GlassOriginOS("Glass Origin OS", Vector) = (0, 0, 0, 1)
        _GlassRightOS("Glass Right Axis OS (1/width)", Vector) = (1, 0, 0, 0)
        _GlassUpOS("Glass Up Axis OS (1/height)", Vector) = (0, 1, 0, 0)
        _IsSideWindow("Is Side Window (0=Front, 1=Side)", Float) = 0.0
        _SideSnowAmount("Side Window Snow Intensity", Range(0.0, 1.0)) = 0.50
        _WindowOpenClip("Power Window Door Sill Clip V", Range(-0.05, 1.05)) = -0.05
        _StreakOffset("Wet Streak Scroll", Float) = 0.0
        _SpeedNorm("Car Speed Normalized", Range(0.0, 1.0)) = 0.0
        _HeadlightGlow("Forward Headlight Scatter", Range(0.0, 2.0)) = 0.65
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

            // Realistic 3D wet melting snow droplet layer: returns (mask, rimSpec, shadowCrescent)
            // Looks like genuine glistening water & melting snow beads on dark winter glass (like RAVE34!)
            half3 WetDropletLayer(float2 uv, float2 scale, half density, half sizeScale, half stretchX, half stretchY)
            {
                float2 p = uv * scale;
                float2 cell = floor(p);
                float2 f = frac(p);

                float2 rnd = Hash22(cell);
                float id = Hash21(cell + 31.7);

                half active = smoothstep(1.0h - density, 1.0h - density + 0.16h, (half)id);
                if (active <= 0.001h) return half3(0.0h, 0.0h, 0.0h);

                float2 center = 0.22 + rnd * 0.56;
                float2 d = f - center;
                d.x /= (1.0 + stretchX * 0.75);
                d.y /= (1.0 + stretchY * 0.75);

                float r = (0.068 + rnd.x * 0.105) * (float)sizeScale;
                float dist = length(d);
                if (dist >= r) return half3(0.0h, 0.0h, 0.0h);

                float normR = dist / r; // 0 at droplet center, 1 at rim
                half bodyMask = (1.0h - (half)smoothstep(0.68, 1.0, normR)) * active;

                // 3D hemispherical bead lighting: glossy upper-front glint + subtle lower refracted edge ring
                float2 n2 = d / max(r, 0.0001);
                half upperGlint = pow(saturate(dot(normalize(float3(n2, 0.85)), normalize(float3(-0.25, 0.62, 0.74)))), 14.0) * active;
                half edgeRim = (half)smoothstep(0.45, 0.88, normR) * (1.0h - (half)smoothstep(0.88, 1.0, normR)) * active;
                half darkBottom = saturate((half)(-n2.y) * 0.7h) * bodyMask;

                return half3(bodyMask, upperGlint * 1.45h + edgeRim * 0.75h, darkBottom);
            }

            // Crisp powdery white snowflake crystals clinging to cold glass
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
                float r = (0.045 + rnd.y * 0.085) * (float)sizeScale;
                float dist = length(d);
                half crystal = (1.0h - (half)smoothstep(r * 0.25, r, dist)) * active;
                return crystal;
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
                    // Subtle polished tempered-glass top edge highlight visible as the window slides down/up!
                    half isPartiallyOpen = (half)smoothstep(0.005, 0.03, _WindowOpenClip);
                    topGlassRim = (half)smoothstep(0.976, 0.996, glassUV.y) * isPartiallyOpen;
                }

                half snowAccum;
                half edgeFrost = 0.0h;
                half wiperFilmSheen = 0.0h;
                half heavySnowCrust = 0.0h;
                if (_IsSideWindow < 0.5)
                {
                    // Front windshield: live 256x128 wiper-cleared R8 mask
                    snowAccum = SAMPLE_TEXTURE2D(_SnowMaskTex, sampler_SnowMaskTex, glassUV).r;

                    // Characteristic thick frosty snow buildup in unwiped areas (upper corners, top-center V-triangle
                    // behind the rear-view mirror, left A-pillar margin, and pushed wiper arc ridge!)
                    // Organic noise breaks up the snow layer so it looks like real granular winter snow & slush,
                    // while the wiped center arcs stay crystal-clear!
                    float2 cluP = glassUV * float2(38.0, 18.0);
                    half snowClump = (half)(Hash21(floor(cluP)) * 0.45 + Hash21(floor(cluP * 2.3 + 5.7)) * 0.55);
                    float2 smoothP = glassUV * float2(18.0, 9.0);
                    float2 fP = frac(smoothP); fP = fP * fP * (3.0 - 2.0 * fP);
                    float2 cP = floor(smoothP);
                    half n00 = (half)Hash21(cP);
                    half n10 = (half)Hash21(cP + float2(1, 0));
                    half n01 = (half)Hash21(cP + float2(0, 1));
                    half n11 = (half)Hash21(cP + float2(1, 1));
                    half organicSnow = lerp(lerp(n00, n10, (half)fP.x), lerp(n01, n11, (half)fP.x), (half)fP.y);

                    heavySnowCrust = smoothstep(0.40h, 0.86h, snowAccum + (organicSnow - 0.45h) * 0.24h)
                                   * (0.68h + organicSnow * 0.32h + snowClump * 0.14h);
                    heavySnowCrust = saturate(heavySnowCrust);

                    // Soft cozy frost enhancement along outer windshield borders & unwiped corners
                    float2 centered = abs(glassUV - float2(0.5, 0.40)) * 2.0;
                    half cornerDist = saturate(length(max(centered - float2(0.66, 0.54), 0.0)) * 1.75);
                    edgeFrost = cornerDist * smoothstep(0.32h, 0.78h, snowAccum) * 0.46h;

                    // Very subtle wet-glass micro-film right along the wiper edge transition
                    wiperFilmSheen = smoothstep(0.18h, 0.46h, snowAccum) * (1.0h - smoothstep(0.46h, 0.76h, snowAccum)) * 0.14h;
                }
                else
                {
                    // Side windows (glassLF / glassRF): rich RAVE34 wind-blown melting snow droplets & bright streetlamp glints!
                    float borderBias = saturate((1.0 - glassUV.y) * 0.35 + abs(glassUV.x - 0.5) * 0.45);
                    snowAccum = _SideSnowAmount * (0.58h + (half)borderBias * 0.42h);
                }

                // Wind-driven droplet trail drift (backward on side windows, gently upward on slanted front windshield)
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
                    driftUV.y -= _StreakOffset * 0.025;
                    sY = _SpeedNorm * 0.45h;
                }

                // 3D Glistening Wet Snow-Melt Droplets (aspect-matched 2.25:1 so every droplet is round & realistic!)
                half3 dropFine = WetDropletLayer(glassUV, float2(175.0, 78.0), saturate(snowAccum * 1.15h), 0.95h, sX * 0.3h, sY * 0.3h);
                half3 dropMed  = WetDropletLayer(driftUV + float2(4.1, 2.3), float2(96.0, 42.0), saturate(snowAccum * 0.85h), 0.98h, sX, sY);
                half3 dropBig  = WetDropletLayer(driftUV + float2(11.4, 6.7), float2(52.0, 23.0), saturate((snowAccum - 0.14h) * 0.62h), 0.88h, sX * 1.1h, sY * 1.1h);

                // Crisp clinging frozen snow crystals mixed in with the wet beads
                half crystalFine = SnowCrystalLayer(glassUV + float2(1.7, 5.2), float2(240.0, 106.0), saturate(snowAccum * 1.10h), 0.95h);
                half crystalMed  = SnowCrystalLayer(glassUV + float2(8.3, 1.4), float2(128.0, 56.0), saturate((snowAccum - 0.08h) * 0.75h), 0.90h);

                half dropMask = saturate(dropFine.x * 0.65h + dropMed.x * 0.85h + dropBig.x * 0.75h);
                half dropSpec = saturate(dropFine.y * 0.55h + dropMed.y * 0.95h + dropBig.y * 1.05h);
                half dropShade = saturate(dropFine.z * 0.45h + dropMed.z * 0.65h + dropBig.z * 0.65h);
                half crystalMask = saturate(crystalFine * 0.65h + crystalMed * 0.85h);

                // URP Forward+ lighting: every wet droplet & snowflake catches warm amber streetlamps + cool Xenon headlights!
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 nWS = normalize(i.normalWS);
                half fresnel = pow(saturate(1.0h - abs(dot(nWS, viewDirWS))), 3.4h);

                Light mainLight = GetMainLight();
                half3 ambientCol = half3(0.14h, 0.19h, 0.28h) + mainLight.color * 0.36h;
                half3 headlightCol = half3(0.42h, 0.50h, 0.64h) * _HeadlightGlow;
                half3 lightAccum = ambientCol + headlightCol;
                half3 specLightAccum = mainLight.color * 0.58h + headlightCol * 0.88h;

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
                    specLightAccum += addLight.color * (atten * 1.15h);
                LIGHT_LOOP_END
                #endif

                // Wet beads are glossy & translucent (bright sparkling rim, slightly dark refracted center);
                // Frozen crystals & corner frost are soft snowy white!
                half3 wetBeadCol = _SnowColor.rgb * min(lightAccum, half3(1.8h, 1.7h, 1.6h)) * (0.52h - dropShade * 0.28h)
                                 + min(specLightAccum, half3(2.4h, 2.1h, 1.8h)) * dropSpec * 0.92h;

                half3 crystalCol = _SnowColor.rgb * min(lightAccum, half3(2.1h, 1.95h, 1.85h));

                half frostHaze = saturate(heavySnowCrust * 0.72h + edgeFrost + wiperFilmSheen);
                half wetWeight = saturate(dropMask * 0.72h + dropSpec * 0.55h);
                half totalVis = saturate(wetWeight * 0.74h + crystalMask * 0.88h + frostHaze);

                half3 cleanGlassCol = _GlassTint.rgb * (0.30h + fresnel * 0.90h) * (lightAccum * 0.50h + 0.14h);
                half cleanAlpha = saturate(_GlassTint.a + fresnel * 0.08h);

                half3 snowAndWetCol = lerp(wetBeadCol, crystalCol, saturate(crystalMask * 1.15h + frostHaze * 1.10h));
                half3 finalRGB = lerp(cleanGlassCol, snowAndWetCol, saturate(totalVis * 1.35h));
                half maxSnowAlpha = (_IsSideWindow < 0.5) ? 0.84h : 0.70h;
                half finalAlpha = saturate(lerp(cleanAlpha, maxSnowAlpha, totalVis));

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
