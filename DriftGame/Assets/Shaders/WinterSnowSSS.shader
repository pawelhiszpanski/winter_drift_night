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

            // Fast GPU 3D procedural hash noise for ice/snow crystal glints [Requirement #1]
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

            half3 EvaluateLightSSS(Light light, half3 normalWS, half3 viewDirWS, half thickness, half3 albedo)
            {
                half atten = light.distanceAttenuation * light.shadowAttenuation;
                // Wrap diffuse scattering inside snow/foliage volume
                half NdotLWrap = saturate((dot(normalWS, light.direction) + _SSSWrap) / (1.0h + _SSSWrap));
                half NdotLStandard = saturate(dot(normalWS, light.direction));
                half wrapExtra = max(0.0h, NdotLWrap - NdotLStandard);

                // View-dependent back-scattered translucency [Requirement #8]
                half3 scatterDir = normalize(light.direction + normalWS * _SSSDistortion);
                half VdotScatter = pow(saturate(dot(viewDirWS, -scatterDir)), _SSSPower);

                half3 sssTerm = (_SSSColor.rgb * (VdotScatter + wrapExtra * 0.65h)) * (_SSSStrength * thickness);
                return sssTerm * light.color * atten * lerp(half3(1, 1, 1), albedo, 0.35h);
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

                // World-space procedural untouched forest snow (ZERO UV tire-rut stripes outside the snowbanks!)
                float2 wsXZ = input.positionWS.xz;
                float driftCoarse = ValueNoise2D(wsXZ * 0.12);
                float driftFine = ValueNoise2D(wsXZ * 0.48);
                float snowDrift = driftCoarse * 0.65 + driftFine * 0.35;
                half3 powderAlbedo = lerp(half3(0.74h, 0.80h, 0.89h), half3(0.90h, 0.94h, 0.99h), (half)snowDrift);

                // Suppress tire-rut normal grooves beyond the snowbank peak, replacing with soft powder undulations
                half3 normalTS = UnpackNormalScale(normalSample, _BumpScale);
                float nDx = (ValueNoise2D((wsXZ + float2(0.35, 0.0)) * 0.45) - ValueNoise2D((wsXZ - float2(0.35, 0.0)) * 0.45)) * 0.35;
                float nDz = (ValueNoise2D((wsXZ + float2(0.0, 0.35)) * 0.45) - ValueNoise2D((wsXZ - float2(0.0, 0.35)) * 0.45)) * 0.35;
                half3 powderNormalTS = normalize(half3((half)(-nDx), (half)(-nDz), 1.0h));
                normalTS = normalize(lerp(normalTS, powderNormalTS, offRoad));

                half3 bitangentWS = input.tangentWS.w * cross(input.normalWS.xyz, input.tangentWS.xyz);
                half3x3 TBN = half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS.xyz);
                half3 normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS, TBN));
                half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);

                half roadSmoothness = saturate(baseSample.a * _Smoothness);
                half smoothness = lerp(roadSmoothness, 0.14h, offRoad);
                half roadAo = lerp(1.0h, aoSssSample.g, _OcclusionStrength);
                half ao = lerp(roadAo, lerp(0.84h, 1.0h, (half)snowDrift), offRoad);
                half sssThickness = lerp(aoSssSample.r, 0.65h, offRoad);

                // Procedural snow crystal micro-sparkle in powder zones
                float3 cell = floor(input.positionWS * _SparkleScale);
                float glintHash = Hash31(cell);
                half powderMask = saturate(1.0h - smoothness * 1.15h);
                half glint = step(0.986, glintHash) * powderMask * _SparkleStrength;

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = lerp(baseSample.rgb, powderAlbedo, offRoad) * _BaseColor.rgb;
                surfaceData.metallic = _Metallic;
                surfaceData.specular = half3(0.04h, 0.04h, 0.04h);
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = normalTS;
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

                // Standard URP PBR lighting (Normal, Roughness/Smoothness, AO, SSAO, HDR IBL, Soft Shadows)
                half4 color = UniversalFragmentPBR(inputData, surfaceData);

                // Subsurface Scattering + Snow Crystal Sparkle from Main Light & Forward+ Cluster Lights
                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, inputData.shadowMask);
                half3 sssAccum = EvaluateLightSSS(mainLight, normalWS, viewDirWS, sssThickness, surfaceData.albedo);
                half3 sparkleAccum = mainLight.color * (mainLight.shadowAttenuation * glint * 0.45h);

                #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
                    sssAccum += EvaluateLightSSS(addLight, normalWS, viewDirWS, sssThickness, surfaceData.albedo);
                    half addAtten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                    sparkleAccum += addLight.color * (addAtten * glint * 1.35h);
                LIGHT_LOOP_END
                #endif

                color.rgb += sssAccum + sparkleAccum;

                // Planar Reflection blended across slick icy tire ruts by Fresnel & Smoothness [Requirement #7]
                half planarMask = (1.0h - offRoad) * _PlanarReflectionIntensity;
                if (planarMask > 0.001h && smoothness > 0.35h)
                {
                    float2 reflUV = saturate(inputData.normalizedScreenSpaceUV + normalTS.xy * 0.025);
                    half3 planarRefl = SAMPLE_TEXTURE2D(_PlanarReflectionTex, sampler_PlanarReflectionTex, reflUV).rgb;
                    half fresnel = pow(1.0h - saturate(dot(normalWS, viewDirWS)), 4.0h);
                    half iceMask = saturate((smoothness - 0.35h) * 1.85h);
                    half reflWeight = saturate((0.18h + 0.82h * fresnel) * iceMask * planarMask);
                    color.rgb = lerp(color.rgb, color.rgb * 0.72h + planarRefl, reflWeight);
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

            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half4  tangentWS  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings DepthNormalsVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = normInputs.normalWS;
                output.tangentWS = half4(normInputs.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.offRoadMask = input.color.r;
                return output;
            }

            half4 DepthNormalsFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 bitangentWS = input.tangentWS.w * cross(input.normalWS.xyz, input.tangentWS.xyz);
                half3x3 TBN = half3x3(input.tangentWS.xyz, bitangentWS, input.normalWS.xyz);
                half3 normalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS, TBN));
                return half4(normalWS, 0.0h);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
