Shader "DriftGame/BlackIcePatch"
{
    Properties
    {
        _IceBaseColor("Glazed Black Ice Tint", Color) = (0.045, 0.068, 0.105, 1.0)
        _IceRimColor("Frosty Ice Edge Color", Color) = (0.58, 0.72, 0.88, 1.0)
        _Smoothness("Ice Gloss Smoothness", Range(0.5, 0.99)) = 0.95
        _Opacity("Black Ice Visibility", Range(0.1, 0.95)) = 0.72
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-34"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BlackIceForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -2, -2

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _IceBaseColor;
                half4 _IceRimColor;
                half  _Smoothness;
                half  _Opacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0; // [0..1] across & along the ice patch
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.5);
                return frac(p.x * p.y);
            }

            float Noise2(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm2(float2 p)
            {
                return 0.64 * Noise2(p) + 0.36 * Noise2(p * 2.25 + float2(11.3, 7.9));
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                o.uv = input.uv;
                o.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                // Irregular organic frozen-puddle silhouette (zero straight edges!)
                float2 p = i.uv * 2.0 - 1.0;
                float edgeWarp = Fbm2(i.positionWS.xz * 0.28 + float2(4.1, 9.7)) - 0.5;
                float edgeFine = Noise2(i.positionWS.xz * 1.35) - 0.5;
                float radial = length(p * float2(1.02, 0.96)) + edgeWarp * 0.42 + edgeFine * 0.14;

                half patchMask = 1.0h - (half)smoothstep(0.46, 0.96, radial);
                if (patchMask <= 0.005h) discard;

                // Subtle thin frosty collar around the very outer border of the glazed ice puddle
                half frostRim = (half)(smoothstep(0.42, 0.72, radial) * (1.0 - smoothstep(0.76, 0.96, radial)));

                // Micro-rippled frozen glaze normal + tiny thermal crack lines
                float n1 = Fbm2(i.positionWS.xz * 0.85);
                float n2 = Fbm2(i.positionWS.xz * 0.85 + float2(0.08, 0.0));
                float n3 = Fbm2(i.positionWS.xz * 0.85 + float2(0.0, 0.08));
                half3 N = normalize(i.normalWS + half3((half)((n1 - n2) * 0.42), 0.0h, (half)((n1 - n3) * 0.42)));

                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half ndotv = saturate(dot(N, V));
                half fresnel = pow(1.0h - ndotv, 3.6h);

                half3 albedo = lerp(_IceBaseColor.rgb, _IceRimColor.rgb, frostRim * 0.65h);
                half gloss = lerp(_Smoothness, 0.35h, frostRim);
                half specExp = lerp(160.0h, 24.0h, frostRim);

                // Nocturnal glazed mirror reflection of moonlight sky at grazing angles!
                half3 skyRefl = half3(0.14h, 0.22h, 0.38h) * (0.25h + 0.95h * fresnel);
                half3 ambient = SampleSH(N) * 0.45h * albedo + skyRefl * (1.0h - frostRim * 0.6h);

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlMain = saturate(dot(N, mainLight.direction));
                half3 Hmain = normalize(mainLight.direction + V);
                half specMain = pow(saturate(dot(N, Hmain)), specExp) * gloss * 1.15h;
                half3 lit = ambient + mainLight.color * (mainLight.shadowAttenuation * (ndlMain * albedo * 0.65h + specMain));

                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, i.positionWS, inputData.shadowMask);
                    half atten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                    half ndl = saturate(dot(N, addLight.direction));
                    half3 H = normalize(addLight.direction + V);
                    // Crisp unmistakable wet-ice specular gleam under BMW Xenon headlights & streetlamps!
                    half spec = pow(saturate(dot(N, H)), specExp * 0.72h) * gloss * 1.65h;
                    lit += addLight.color * (atten * (ndl * albedo * 0.70h + spec));
                LIGHT_LOOP_END
                #endif

                lit = MixFog(lit, i.fogFactor);
                half alpha = saturate(patchMask * _Opacity * (0.78h + 0.22h * fresnel));
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
