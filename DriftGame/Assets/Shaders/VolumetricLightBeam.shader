Shader "DriftGame/VolumetricLightBeam"
{
    Properties
    {
        [HDR] _BeamColor("Beam Color", Color) = (1.1, 1.25, 1.55, 0.22)
        _Intensity("Volumetric Intensity", Range(0.0, 4.0)) = 1.0
        _FresnelPower("Edge Softness Power", Range(0.5, 6.0)) = 2.6
        _DepthFade("Soft Scene Intersection Distance", Range(0.1, 5.0)) = 1.5
        _NearCameraFade("Near Camera Fade Distance", Range(0.2, 6.0)) = 1.4
        _NoiseScale("3D Fog Noise Scale", Float) = 0.24
        _NoiseStrength("Fog Wisp Contrast", Range(0.0, 1.0)) = 0.28
        _WindVelocity("Fog Drift Velocity", Vector) = (0.45, -0.35, 0.55, 0)
        _BillboardHalo("Natural Atmospheric Mist Halo Mode (0=Headlight Cone, 1=Streetlamp Halo)", Range(0.0, 1.0)) = 0.0
        _HaloSize("Streetlamp Mist Halo Width/Height (m)", Vector) = (8.8, 9.8, 0, 0)
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode("Cull Mode (2=Back for Cone, 0=Off for Halo)", Float) = 2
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
            Cull [_CullMode]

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
                half   _BillboardHalo;
                float4 _HaloSize;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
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

                if (_BillboardHalo > 0.5h)
                {
                    // Camera-aligned natural winter mist halo anchored at the streetlamp bulb!
                    // Completely eliminates rigid triangle cone silhouettes and vertical polygon stripes!
                    float3 bulbWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                    float3 camRight = normalize(UNITY_MATRIX_V[0].xyz);
                    float3 camUp    = normalize(UNITY_MATRIX_V[1].xyz);

                    // Shift quad slightly downward so bulb sits at upper-center (uv.y = 0.72) and mist hangs naturally below
                    float2 qOff = (input.uv - float2(0.5, 0.72)) * _HaloSize.xy;
                    float3 posWS = bulbWS + camRight * qOff.x + camUp * qOff.y;

                    output.positionWS = posWS;
                    output.positionOS = input.positionOS.xyz;
                    output.positionCS = TransformWorldToHClip(posWS);
                    output.uv = input.uv;
                    output.screenPos = ComputeScreenPos(output.positionCS);
                    return output;
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.positionOS = input.positionOS.xyz;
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

                // Soft scene depth intersection with snowbanks, trees, and road
                float2 screenUV = input.screenPos.xy / max(0.0001, input.screenPos.w);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float fragEyeDepth = input.screenPos.w;
                half depthSoft = saturate((sceneEyeDepth - fragEyeDepth) / max(0.05, _DepthFade));

                // Smooth fade very close to cockpit windshield
                half nearFade = saturate((camDist - 0.55) / max(0.15, _NearCameraFade));

                // Gentle animated 3D winter snow-mist turbulence
                float3 samplePos = input.positionWS * _NoiseScale + _WindVelocity.xyz * _Time.y;
                half fogNoise = lerp(1.0h - _NoiseStrength, 1.0h + _NoiseStrength * 0.35h, (half)Fbm3D(samplePos));

                if (_BillboardHalo > 0.5h)
                {
                    // Natural winter streetlamp atmospheric scatter:
                    // 1) Tight warm Mie-scattering glow right around the lamp bulb (round, ZERO stripes!)
                    // 2) Ultra-soft wide diffused downward mist aura in the snowy air (ZERO hard cone triangle!)
                    float2 rel = input.uv - float2(0.5, 0.72);
                    float rBulb = length(rel * float2(1.0, 1.08));

                    half coreHalo = (half)(exp(-rBulb * rBulb * 68.0) * 0.90 + exp(-rBulb * rBulb * 15.0) * 0.34);

                    // Soft downward-drifting atmospheric mist bell (smooth Gaussian laterally & vertically)
                    float down = max(0.0, -rel.y);
                    float up = max(0.0, rel.y);
                    float sigmaX = 0.115 + down * 0.30;
                    float latBell = exp(-(rel.x * rel.x) / (2.0 * sigmaX * sigmaX));
                    float vertBell = exp(-down * 4.4) * exp(-up * 11.5);
                    half mistVeil = (half)(latBell * vertBell * 0.28);

                    // Guaranteed zero-border radial window well inside the quad edges
                    float2 edgeDist = min(input.uv, 1.0 - input.uv);
                    half edgeMask = (half)(smoothstep(0.0, 0.18, edgeDist.x) * smoothstep(0.0, 0.18, edgeDist.y));

                    // Slight distance attenuation so very distant streetlamps look delicate instead of huge blobs
                    half distFade = (half)saturate(1.15 - camDist / 135.0);

                    half haloShape = (coreHalo + mistVeil * fogNoise) * edgeMask * distFade;
                    half alpha = saturate(_BeamColor.a * _Intensity * haloShape * depthSoft * nearFade);

                    // Warmer golden center near bulb, slightly cooler misty amber further out
                    half3 col = lerp(_BeamColor.rgb * 0.85h, _BeamColor.rgb * 1.25h, saturate(coreHalo));
                    return half4(col * _Intensity, alpha);
                }

                // Headlight cone path: exact per-pixel analytical smooth cone normal eliminates ALL vertical stripes!
                float2 radXY = input.positionOS.xy;
                float radLen = max(0.0001, length(radXY));
                float3 smoothNormalOS = normalize(float3(radXY / radLen, -0.17));
                half3 smoothNormalWS = normalize(TransformObjectToWorldNormal(smoothNormalOS));

                half ndotv = saturate(dot(smoothNormalWS, viewDirWS));
                half edgeFade = pow(ndotv, _FresnelPower);

                // Smooth axial falloff from headlight emitter to far tip
                half originFade = smoothstep(0.0h, 0.14h, (half)input.uv.y);
                half distanceFade = pow(saturate(1.0h - (half)input.uv.y), 2.15h);

                half alphaBeam = saturate(_BeamColor.a * _Intensity * edgeFade * originFade * distanceFade * depthSoft * nearFade * fogNoise);
                return half4(_BeamColor.rgb * _Intensity, alphaBeam);
            }
            ENDHLSL
        }
    }
}
