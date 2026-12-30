Shader "DriftGame/VolumetricLightBeam"
{
    Properties
    {
        [HDR] _BeamColor("Beam Color", Color) = (1.1, 1.25, 1.55, 0.22)
        _Intensity("Volumetric Intensity", Range(0.0, 4.0)) = 1.0
        _FresnelPower("Edge Softness Power", Range(0.5, 6.0)) = 2.2
        _DepthFade("Soft Scene Intersection Distance", Range(0.1, 5.0)) = 1.5
        _NearCameraFade("Near Camera Fade Distance", Range(0.2, 6.0)) = 1.4
        _NoiseScale("3D Fog Noise Scale", Float) = 0.28
        _NoiseStrength("Fog Wisp Contrast", Range(0.0, 1.0)) = 0.38
        _WindVelocity("Fog Drift Velocity", Vector) = (0.6, -0.35, 0.8, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+20"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "VolumetricBeam"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex BeamVert
            #pragma fragment BeamFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4  _BeamColor;
                half   _Intensity;
                half   _FresnelPower;
                float  _DepthFade;
                float  _NearCameraFade;
                float  _NoiseScale;
                half   _NoiseStrength;
                float4 _WindVelocity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0; // uv.y = 0 at light source, 1 at far end of cone
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                float4 screenPos  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash3(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            // Procedural 3D value noise for drifting winter mist inside volumetric beam [Requirements #1 & #10]
            float Noise3D(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);

                float n000 = Hash3(i + float3(0, 0, 0));
                float n100 = Hash3(i + float3(1, 0, 0));
                float n010 = Hash3(i + float3(0, 1, 0));
                float n110 = Hash3(i + float3(1, 1, 0));
                float n001 = Hash3(i + float3(0, 0, 1));
                float n101 = Hash3(i + float3(1, 0, 1));
                float n011 = Hash3(i + float3(0, 1, 1));
                float n111 = Hash3(i + float3(1, 1, 1));

                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);

                float nxy0 = lerp(nx00, nx10, f.y);
                float nxy1 = lerp(nx01, nx11, f.y);
                return lerp(nxy0, nxy1, f.z);
            }

            float Fbm3D(float3 p)
            {
                float v = 0.0;
                v += 0.62 * Noise3D(p);
                v += 0.38 * Noise3D(p * 2.13 + 7.1);
                return v;
            }

            Varyings BeamVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(posInputs.positionCS);
                return output;
            }

            half4 BeamFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 viewVec = _WorldSpaceCameraPos.xyz - input.positionWS;
                float camDist = length(viewVec);
                half3 viewDirWS = viewVec / max(0.0001, camDist);

                // Silhouette edge softness
                half ndotv = abs(dot(normalize(input.normalWS), viewDirWS));
                half edgeFade = pow(ndotv, _FresnelPower);

                // Axial falloff from lamp emitter (uv.y = 0) to far cone tip (uv.y = 1)
                half originFade = smoothstep(0.0h, 0.09h, input.uv.y);
                half distanceFade = pow(saturate(1.0h - input.uv.y), 1.85h);

                // Soft scene depth intersection with snowbanks, trees, and road
                float2 screenUV = input.screenPos.xy / max(0.0001, input.screenPos.w);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float fragEyeDepth = input.screenPos.w;
                half depthSoft = saturate((sceneEyeDepth - fragEyeDepth) / max(0.05, _DepthFade));

                // Smooth fade very close to cockpit windshield
                half nearFade = saturate((camDist - 0.35) / max(0.1, _NearCameraFade));

                // Animated 3D turbulent winter fog density
                float3 samplePos = input.positionWS * _NoiseScale + _WindVelocity.xyz * _Time.y;
                half fogNoise = lerp(1.0h - _NoiseStrength, 1.0h + _NoiseStrength * 0.45h, (half)Fbm3D(samplePos));

                half alpha = saturate(_BeamColor.a * _Intensity * edgeFade * originFade * distanceFade * depthSoft * nearFade * fogNoise);
                return half4(_BeamColor.rgb * _Intensity, alpha);
            }
            ENDHLSL
        }
    }
}
