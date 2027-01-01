Shader "DriftGame/BmwFrostOverlay"
{
    Properties
    {
        _FrostAmount("Accumulated Snow & Frost", Range(0.0, 1.0)) = 0.0
        _FrostColor("Frost / Powdery Snow Color", Color) = (0.86, 0.91, 0.98, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-10"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BmwFrostForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -2, -2

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half  _FrostAmount;
                half4 _FrostColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR; // r = frost exposure weight (hood/bumper/roof bias)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                half   exposure   : TEXCOORD3;
                half   fogFactor  : TEXCOORD4;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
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
                return 0.60 * Noise2(p) + 0.40 * Noise2(p * 2.4 + float2(5.7, 13.1));
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.positionOS = input.positionOS.xyz;
                o.normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                o.exposure = input.color.r;
                o.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                if (_FrostAmount <= 0.008h) discard;

                // Tri-planar-like wind-streaked frost & powdery snow across roof, hood, doors, skirts, and bumpers!
                float2 frostUV = float2((i.positionOS.x + i.positionOS.y * 0.85) * 4.4, i.positionOS.z * 2.1);
                float streak = Fbm2(frostUV);
                float grain  = Noise2(float2(i.positionOS.x * 24.0 + i.positionOS.y * 18.0, i.positionOS.z * 24.0));
                float pattern = streak * 0.70 + grain * 0.30;

                // Smooth cohesive buildup across the ENTIRE painted body (hood, roof, doors, fenders, skirts, bumpers)
                float coverage = smoothstep(0.92 - (float)_FrostAmount * (0.78 + 0.28 * (float)i.exposure), 1.06 - (float)_FrostAmount * 0.32, pattern + (float)i.exposure * 0.30);
                half alpha = (half)saturate(coverage * (float)_FrostAmount * 0.54);
                if (alpha <= 0.008h) discard;

                half3 N = normalize(i.normalWS);
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 albedo = _FrostColor.rgb * (0.88h + (half)grain * 0.16h);

                // Frost crystal micro-glint
                float sp = pow(saturate(Hash21(floor(i.positionOS.xz * 95.0) + floor(V.xz * 6.0))), 16.0);
                half sparkle = (half)(sp * 0.45 * (float)_FrostAmount);

                half3 ambient = SampleSH(N) * 0.75h + half3(0.06h, 0.09h, 0.15h);
                Light mainLight = GetMainLight();
                half ndl = saturate(dot(N, mainLight.direction) * 0.85h + 0.15h);
                half3 lit = (ambient + mainLight.color * ndl) * albedo + mainLight.color * sparkle;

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
                    half ndlA = saturate(dot(N, addLight.direction) * 0.85h + 0.15h);
                    lit += addLight.color * (atten * ndlA) * albedo + addLight.color * (atten * sparkle * 0.7h);
                LIGHT_LOOP_END
                #endif

                lit = MixFog(lit, i.fogFactor);
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
