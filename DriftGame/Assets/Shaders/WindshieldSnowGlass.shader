Shader "DriftGame/WindshieldSnowGlass"
{
    Properties
    {
        _GlassTint("Clean Glass Tint", Color) = (0.76, 0.86, 0.96, 0.05)
        _SnowColor("Snow Flake Color", Color) = (0.86, 0.91, 0.98, 1.0)
        _SnowMaskTex("Dynamic Wiper Snow Mask (R8)", 2D) = "black" {}
        _GlassOriginOS("Glass Origin OS", Vector) = (0, 0, 0, 1)
        _GlassRightOS("Glass Right Axis OS (1/width)", Vector) = (1, 0, 0, 0)
        _GlassUpOS("Glass Up Axis OS (1/height)", Vector) = (0, 1, 0, 0)
        _IsSideWindow("Is Side Window (0=Front, 1=Side)", Float) = 0.0
        _SideSnowAmount("Side Window Snow Intensity", Range(0.0, 1.0)) = 0.42
        _StreakOffset("Wet Streak Scroll", Float) = 0.0
        _SpeedNorm("Car Speed Normalized", Range(0.0, 1.0)) = 0.0
        _HeadlightGlow("Forward Headlight Scatter", Range(0.0, 2.0)) = 0.55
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

            // Crisp cellular snowflake / melting droplet layer on glass (like RAVE34!)
            half FlakeLayer(float2 uv, float2 scale, half densityThreshold, half radiusScale, half streakY)
            {
                float2 p = uv * scale;
                float2 cell = floor(p);
                float2 f = frac(p);

                float2 rnd = Hash22(cell);
                float id = Hash21(cell + 17.3);

                // Cell active probability controlled by accumulated snow density
                half active = smoothstep(1.0h - densityThreshold, 1.0h - densityThreshold + 0.18h, (half)id);
                if (active <= 0.001h) return 0.0h;

                float2 center = 0.22 + rnd * 0.56;
                float2 d = f - center;
                // Subtle vertical stretch only when wet droplets streak at speed
                d.y /= (1.0 + streakY * 0.55);

                float dist = length(d);
                float r = (0.065 + rnd.x * 0.115) * radiusScale;
                half dotMask = 1.0h - (half)smoothstep(r * 0.20, r, dist);
                return dotMask * active;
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
                // Distortion-free car-local glass UV [0..1] x [0..1]
                float3 delta = i.positionOS - _GlassOriginOS.xyz;
                float2 glassUV = saturate(float2(dot(delta, _GlassRightOS.xyz), dot(delta, _GlassUpOS.xyz)));

                half snowAccum;
                half edgeFrost = 0.0h;
                if (_IsSideWindow < 0.5)
                {
                    // Front windshield: read live wiper-cleared R8 accumulation texture
                    snowAccum = SAMPLE_TEXTURE2D(_SnowMaskTex, sampler_SnowMaskTex, glassUV).r;

                    // Natural frosted corner/border accumulation outside the main wiper sweep
                    float2 centered = abs(glassUV - float2(0.5, 0.44)) * 2.0;
                    half cornerDist = saturate(length(max(centered - float2(0.66, 0.58), 0.0)) * 1.8);
                    edgeFrost = cornerDist * saturate(snowAccum * 1.35h) * 0.55h;
                }
                else
                {
                    // Side windows: light clinging winter snow pellets & wind-streaked droplets (like RAVE34!)
                    float edgeFactor = saturate((1.0 - glassUV.y) * 0.45 + abs(glassUV.x - 0.5) * 0.55);
                    snowAccum = _SideSnowAmount * (0.45h + (half)edgeFactor * 0.55h);
                }

                // Subtle upward/backward wind drift for wet snow droplets at speed
                float2 streakUV = glassUV;
                if (_IsSideWindow > 0.5)
                {
                    streakUV.x += _StreakOffset * 0.14;
                    streakUV.y -= _StreakOffset * 0.03;
                }
                else
                {
                    streakUV.y -= _StreakOffset * 0.05;
                }

                // 3 aspect-corrected scales (~2.3:1) of fine, crisp RAVE34 snow crystals & wet droplets (NO giant oval blobs!)
                half streakAmt = _SpeedNorm * 0.55h;
                half flakesSmall  = FlakeLayer(glassUV, float2(230.0, 100.0), saturate(snowAccum * 1.15h), 0.95h, streakAmt * 0.25h);
                half flakesMed    = FlakeLayer(streakUV + float2(3.7, 1.9), float2(138.0, 60.0), saturate(snowAccum * 0.85h), 0.92h, streakAmt * 0.65h);
                half flakesLarge  = FlakeLayer(streakUV + float2(9.1, 4.3), float2(78.0, 34.0), saturate((snowAccum - 0.14h) * 0.72h), 0.85h, streakAmt * 0.85h);

                // Delicate icy frost haze when thick snow piles up (translucent, never an opaque white wall!)
                half slushHaze = saturate((snowAccum - 0.36h) * 0.65h) * 0.28h + edgeFrost * 0.55h;
                half totalFlake = saturate(flakesSmall * 0.58h + flakesMed * 0.78h + flakesLarge * 0.68h);
                half snowCoverage = saturate(totalFlake * (0.42h + snowAccum * 0.52h) + slushHaze);

                // Evaluate URP Forward+ lighting so windshield snow GLOWS warmly under streetlamps & cool in headlights!
                half3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 nWS = normalize(i.normalWS);
                half fresnel = pow(1.0h - abs(dot(nWS, viewDirWS)), 3.2h);

                Light mainLight = GetMainLight();
                half3 lightAccum = half3(0.10h, 0.14h, 0.22h) // Cold arctic night ambient
                                 + mainLight.color * 0.32h
                                 + half3(0.30h, 0.36h, 0.46h) * _HeadlightGlow; // Forward Xenon headlight backscatter!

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
                    // Omnidirectional snow crystal translucency catches streetlamps & road lights warmly!
                    lightAccum += addLight.color * (addLight.distanceAttenuation * 0.48h);
                LIGHT_LOOP_END
                #endif

                half3 snowLit = _SnowColor.rgb * min(lightAccum, half3(2.2h, 2.0h, 1.9h));
                // Subtle glass edge reflection when clean
                half3 cleanGlassCol = _GlassTint.rgb * (0.35h + fresnel * 0.95h) * (lightAccum * 0.55h + 0.18h);
                half cleanAlpha = saturate(_GlassTint.a + fresnel * 0.09h);

                half3 finalRGB = lerp(cleanGlassCol, snowLit, saturate(snowCoverage * 1.35h));
                half finalAlpha = saturate(lerp(cleanAlpha, 0.64h, snowCoverage));

                return half4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }
}
