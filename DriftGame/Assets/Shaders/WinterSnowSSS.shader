Shader "DriftGame/WinterSnowSSS"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo (RGB) Smoothness (A)", 2D) = "white" {}
        [MainColor]   _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap("Normal Map", 2D) = "bump" {}
        _BumpScale("Normal Scale", Range(0.0, 3.0)) = 1.15
        _OcclusionMap("SSS Thickness (R) Ambient Occlusion (G)", 2D) = "white" {}
        _OcclusionStrength("AO Strength", Range(0.0, 1.0)) = 0.85
        _Smoothness("Smoothness Multiplier", Range(0.0, 1.5)) = 1.0
        _Metallic("Metallic", Range(0.0, 1.0)) = 0.02

        [Header(Subsurface Scattering)]
        [HDR] _SSSColor("Subsurface Scatter Color", Color) = (0.32, 0.58, 0.88, 1)
        _SSSStrength("SSS Translucency Strength", Range(0.0, 3.0)) = 1.15
        _SSSDistortion("SSS Normal Distortion", Range(0.0, 1.0)) = 0.42
        _SSSPower("SSS View Falloff Power", Range(1.0, 12.0)) = 3.5
        _SSSWrap("Diffuse Wrap Lighting", Range(0.0, 0.75)) = 0.32

        [Header(Procedural Snow Micro Sparkle)]
        _SparkleStrength("Procedural Snow Sparkle", Range(0.0, 2.0)) = 0.55
        _SparkleScale("Sparkle Noise Scale", Float) = 65.0

        [Header(Planar Ice Reflection)]
        _PlanarReflectionTex("Planar Reflection RT", 2D) = "black" {}
        _PlanarReflectionIntensity("Planar Reflection Strength", Range(0.0, 1.0)) = 0.45
        _ForceOffRoadSnow("Force Pure Forest Powder Snow", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "Queue" = "Geometry"
        }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex SnowVert
            #pragma fragment SnowFrag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);             SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);             SAMPLER(sampler_BumpMap);
            TEXTURE2D(_OcclusionMap);        SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_PlanarReflectionTex); SAMPLER(sampler_PlanarReflectionTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _OcclusionStrength;
                half   _Smoothness;
                half   _Metallic;
                half4  _SSSColor;
                half   _SSSStrength;
                half   _SSSDistortion;
                half   _SSSPower;
                half   _SSSWrap;
                half   _SparkleStrength;
                float  _SparkleScale;
                half   _PlanarReflectionIntensity;
                half   _ForceOffRoadSnow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                half3  normalWS    : TEXCOORD2;
                half4  tangentWS   : TEXCOORD3;
                half   fogFactor   : TEXCOORD4;
                half   offRoadMask : TEXCOORD6;
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 5);
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise2D(float2 x)
            {
                float2 i = floor(x);
                float2 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm3(float2 p)
            {
                float sum = 0.0;
                float amp = 0.55;
                sum += ValueNoise2D(p) * amp; p = p * 2.07 + float2(13.7, 7.1); amp *= 0.5;
                sum += ValueNoise2D(p) * amp; p = p * 2.09 + float2(5.3, 19.4); amp *= 0.5;
                sum += ValueNoise2D(p) * amp;
                return sum;
            }

            float Ridged2(float2 p)
            {
                float r1 = 1.0 - abs(ValueNoise2D(p) * 2.0 - 1.0);
                float r2 = 1.0 - abs(ValueNoise2D(p * 2.15 + float2(9.2, 4.7)) * 2.0 - 1.0);
                return r1 * r1 * 0.65 + r2 * r2 * 0.35;
            }

            // Analytical multi-scale procedural snow surface height (crisp winter rally snow, wind-carved sastrugi & clumps!)
            float EvaluateSnowHeight(float2 uv, float2 wsXZ, half offRoad, out float rutPacked, out float ridgeCrest)
            {
                // Multi-track overlapping winter rally tire grooves along road UV.x [0..1]
                float wander1 = (ValueNoise2D(float2(0.7, uv.y * 0.85)) - 0.5) * 0.055;
                float wander2 = (ValueNoise2D(float2(4.3, uv.y * 1.35)) - 0.5) * 0.045;

                float dl1 = (uv.x - (0.31 + wander1)) / 0.058;
                float dr1 = (uv.x - (0.69 + wander1)) / 0.058;
                float dl2 = (uv.x - (0.38 - wander2)) / 0.048;
                float dr2 = (uv.x - (0.62 + wander2)) / 0.048;
                float dc  = (uv.x - 0.50) / 0.095;

                float trackL1 = exp(-(dl1 * dl1));
                float trackR1 = exp(-(dr1 * dr1));
                float trackL2 = exp(-(dl2 * dl2)) * 0.55;
                float trackR2 = exp(-(dr2 * dr2)) * 0.55;

                // Subtle compacted wheel grooves + crumbly snow ridges between them (RAVE34 winter forest road look!)
                float rawRuts = saturate(max(max(trackL1, trackR1), max(trackL2, trackR2)));
                float roadMask = 1.0 - (float)offRoad;
                rutPacked = rawRuts * roadMask;

                // Raised churned snow ridge along center crown and outer plowed road edges
                float centerCrown = exp(-(dc * dc)) * roadMask;
                float plowVerge = saturate((abs(uv.x - 0.50) - 0.34) * 5.0) * roadMask;

                // World-space multi-octave snow micro-relief (infinite resolution, zero blurry tiling!)
                float sastrugi = Ridged2(wsXZ * float2(0.28, 0.22));     // Sculpted wind drifts (~3-4m)
                float snowClumps = Fbm3(wsXZ * 1.45);                    // Packed snow chunks (~0.5m)
                float fineCrunch = ValueNoise2D(wsXZ * 7.5) * 0.65       // Crunchy snow grain (~12cm)
                                 + ValueNoise2D(wsXZ * 22.0) * 0.35;     // Crisp snow crust micro-texture (~4cm)

                // Tire tread micro-ribs inside compacted wheel ruts
                float tireRibs = ValueNoise2D(float2(uv.x * 75.0, uv.y * 28.0)) * rutPacked * 0.14;

                float powderHeight = sastrugi * 0.42 + snowClumps * 0.36 + fineCrunch * 0.22;
                float roadHeight = centerCrown * 0.24 + plowVerge * 0.32 - rutPacked * 0.34
                                 + snowClumps * (0.28 - rutPacked * 0.12)
                                 + fineCrunch * (0.22 - rutPacked * 0.08)
                                 + tireRibs;

                ridgeCrest = saturate(sastrugi * (0.45 + (float)offRoad * 0.55) + centerCrown * 0.4 + plowVerge * 0.5);
                return lerp(roadHeight, powderHeight, (float)offRoad);
            }

            half3 EvaluateLightSSS(Light light, half3 normalWS, half3 viewDirWS, half thickness, half3 albedo)
            {
                half atten = light.distanceAttenuation * light.shadowAttenuation;
                half NdotLWrap = saturate((dot(normalWS, light.direction) + _SSSWrap) / (1.0h + _SSSWrap));
                half NdotLStandard = saturate(dot(normalWS, light.direction));
                half wrapExtra = max(0.0h, NdotLWrap - NdotLStandard);

                half3 scatterDir = normalize(light.direction + normalWS * _SSSDistortion);
                half VdotScatter = pow(saturate(dot(viewDirWS, -scatterDir)), _SSSPower);

                half3 sssTerm = (_SSSColor.rgb * (VdotScatter * 0.55h + wrapExtra * 0.65h)) * (_SSSStrength * thickness);
                return sssTerm * light.color * atten * lerp(half3(1, 1, 1), albedo, 0.45h);
            }

            Varyings SnowVert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = normInputs.normalWS;
                output.tangentWS = half4(normInputs.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.offRoadMask = input.color.r;

                #if defined(_FOG_FRAGMENT)
                    output.fogFactor = 0;
                #else
                    output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                #endif

                OUTPUT_SH(output.normalWS, output.vertexSH);
                return output;
            }

            half4 SnowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 normalSample = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv);
                half4 aoSssSample = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv);

                half offRoad = saturate(max(input.offRoadMask, _ForceOffRoadSnow));
                float2 wsXZ = input.positionWS.xz;

                // Crisp world-space multi-scale rally snow height & finite-difference bump normal!
                float rutPacked, ridgeCrest;
                float hC = EvaluateSnowHeight(input.uv, wsXZ, offRoad, rutPacked, ridgeCrest);
                float dummy1, dummy2;
                float eps = 0.045;
                float hX = EvaluateSnowHeight(input.uv + float2(0.004, 0.0), wsXZ + float2(eps, 0.0), offRoad, dummy1, dummy2);
                float hZ = EvaluateSnowHeight(input.uv + float2(0.0, 0.004), wsXZ + float2(0.0, eps), offRoad, dummy1, dummy2);

                // Combine procedural crisp snow normals with subtle baked road normal map
                float reliefScale = (float)_BumpScale * lerp(2.1, 1.85, (float)offRoad);
                half3 procNormalWS = normalize(half3((half)(-(hX - hC) * reliefScale), 1.0h, (half)(-(hZ - hC) * reliefScale)));

                half3 bakedNormalTS = UnpackNormalScale(normalSample, _BumpScale * 0.45h);
                half3 bitangentWS = input.tangentWS.w * cross(input.normalWS.xyz, input.tangentWS.xyz);
                half3x3 TBN = half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS.xyz);
                half3 bakedNormalWS = NormalizeNormalPerPixel(TransformTangentToWorld(bakedNormalTS, TBN));

                // Blend analytical world snow crust normal onto the sculpted track surface normal
                half3 baseSurfaceN = normalize(lerp(bakedNormalWS, input.normalWS, offRoad * 0.7h));
                half3 normalWS = normalize(baseSurfaceN + half3(procNormalWS.x, 0.0h, procNormalWS.z) * 0.85h);
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // Tactile RAVE34 winter snow coloration (crisp bright powder crests, cool shaded crevices, compacted darker ruts)
                half snowGrain = (half)ValueNoise2D(wsXZ * 16.0);
                half3 freshPowder = lerp(half3(0.76h, 0.81h, 0.89h), half3(0.93h, 0.96h, 1.00h), saturate((half)hC * 0.85h + snowGrain * 0.22h));
                half3 compactedRut = lerp(half3(0.42h, 0.49h, 0.59h), half3(0.62h, 0.68h, 0.77h), snowGrain);
                half3 roadAlbedo = lerp(freshPowder, compactedRut, (half)rutPacked * 0.72h);
                half3 snowAlbedo = lerp(roadAlbedo, freshPowder, offRoad) * _BaseColor.rgb;

                // Matte crunchy snow roughness (eliminates fake glossy wet-plastic spotlight circles!)
                half icyRutPatch = (half)rutPacked * (half)smoothstep(0.35, 0.75, ValueNoise2D(wsXZ * 0.35));
                half targetSmoothness = lerp(0.10h + snowGrain * 0.08h, 0.34h + icyRutPatch * 0.14h, (half)rutPacked * (1.0h - offRoad));
                half smoothness = saturate(targetSmoothness * clamp(_Smoothness, 0.2h, 1.0h));

                // Deep crevice AO in plowed tire grooves and wind-sculpted drifts
                half procAo = saturate(0.74h + (half)hC * 0.42h - (half)rutPacked * 0.10h);
                half ao = lerp(1.0h, min(aoSssSample.g, procAo), _OcclusionStrength);
                half sssThickness = saturate(0.35h + (half)ridgeCrest * 0.55h);

                // Sub-pixel delicate ice-crystal micro-shimmer (4.5x finer & strictly below Bloom threshold -> ZERO shiny circles!)
                float3 fineCell = floor(input.positionWS * (_SparkleScale * 4.5));
                float glintHash = Hash31(fineCell);
                half microGlint = step(0.993, glintHash) * saturate(1.0h - (half)rutPacked * 0.7h) * _SparkleStrength * 0.24h;

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = snowAlbedo;
                surfaceData.metallic = 0.0h;
                surfaceData.specular = half3(0.03h, 0.03h, 0.03h);
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = ao;
                surfaceData.alpha = 1.0h;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(input.positionWS, 1.0), input.fogFactor);
                inputData.bakedGI = SAMPLE_GI(input.staticLightmapUV, input.vertexSH, normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                half4 color = UniversalFragmentPBR(inputData, surfaceData);

                // Subsurface Scattering + delicate view-dependent micro-crystal shimmer
                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
                half3 sssAccum = EvaluateLightSSS(mainLight, normalWS, viewDirWS, sssThickness, snowAlbedo);
                half3 halfMain = normalize(mainLight.direction + viewDirWS);
                half mainTwinkle = pow(saturate(dot(normalWS, halfMain)), 18.0h) * microGlint;
                half3 sparkleAccum = mainLight.color * (mainLight.shadowAttenuation * mainTwinkle * 0.35h);

                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
                    sssAccum += EvaluateLightSSS(addLight, normalWS, viewDirWS, sssThickness, snowAlbedo);
                    half addAtten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                    half3 halfAdd = normalize(addLight.direction + viewDirWS);
                    half addTwinkle = pow(saturate(dot(normalWS, halfAdd)), 20.0h) * microGlint;
                    sparkleAccum += addLight.color * (addAtten * addTwinkle * 0.55h);
                LIGHT_LOOP_END
                #endif

                color.rgb += sssAccum * 0.72h + min(sparkleAccum, half3(0.45h, 0.48h, 0.55h));

                // Subtle icy planar sheen strictly inside compacted wheel tracks (never shiny mirror puddles!)
                half planarMask = (1.0h - offRoad) * _PlanarReflectionIntensity * icyRutPatch;
                if (planarMask > 0.01h)
                {
                    float2 reflUV = saturate(inputData.normalizedScreenSpaceUV + float2(procNormalWS.x, procNormalWS.z) * 0.018);
                    half3 planarRefl = SAMPLE_TEXTURE2D(_PlanarReflectionTex, sampler_PlanarReflectionTex, reflUV).rgb;
                    half fresnel = pow(1.0h - saturate(dot(normalWS, viewDirWS)), 4.2h);
                    half reflWeight = saturate((0.08h + 0.52h * fresnel) * planarMask * 0.55h);
                    color.rgb = lerp(color.rgb, color.rgb * 0.82h + planarRefl * 0.65h, reflWeight);
                }

                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return half4(color.rgb, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _OcclusionStrength;
                half   _Smoothness;
                half   _Metallic;
                half4  _SSSColor;
                half   _SSSStrength;
                half   _SSSDistortion;
                half   _SSSPower;
                half   _SSSWrap;
                half   _SparkleStrength;
                float  _SparkleScale;
                half   _PlanarReflectionIntensity;
                half   _ForceOffRoadSnow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - posWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif

                float4 posCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, lightDirWS));
                output.positionCS = ApplyShadowClamping(posCS);
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _OcclusionStrength;
                half   _Smoothness;
                half   _Metallic;
                half4  _SSSColor;
                half   _SSSStrength;
                half   _SSSDistortion;
                half   _SSSPower;
                half   _SSSWrap;
                half   _SparkleStrength;
                float  _SparkleScale;
                half   _PlanarReflectionIntensity;
                half   _ForceOffRoadSnow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _OcclusionStrength;
                half   _Smoothness;
                half   _Metallic;
                half4  _SSSColor;
                half   _SSSStrength;
                half   _SSSDistortion;
                half   _SSSPower;
                half   _SSSWrap;
                half   _SparkleStrength;
                float  _SparkleScale;
                half   _PlanarReflectionIntensity;
                half   _ForceOffRoadSnow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3  normalWS   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthNormalsVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 DepthNormalsFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0h);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
