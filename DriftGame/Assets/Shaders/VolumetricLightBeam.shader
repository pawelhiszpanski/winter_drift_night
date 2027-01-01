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
                    // Vertical-axis billboard anchored right under the streetlamp cowl:
                    // uses WORLD UP so the solid metal lamp hood cutoff stays strictly horizontal regardless of camera pitch!
                    float3 bulbWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                    float3 toCam = _WorldSpaceCameraPos.xyz - bulbWS;
                    toCam.y = 0.0;
                    float toCamLen = max(0.0001, length(toCam));
                    float3 camRight = normalize(cross(float3(0.0, 1.0, 0.0), toCam / toCamLen));
                    float3 worldUp  = float3(0.0, 1.0, 0.0);

                    // Anchor bulb near top of quad (uv.y = 0.88) so the entire mist volume hangs DOWNWARD under the metal hood!
                    float2 qOff = (input.uv - float2(0.5, 0.88)) * _HaloSize.xy;
                    float3 posWS = bulbWS + camRight * qOff.x + worldUp * qOff.y;

                    output.positionWS = posWS;
                    // Pass local quad offset (x = horizontal m, y = vertical m relative to lamp cowl) in positionOS.xy
                    output.positionOS = float3(qOff.x, qOff.y, 0.0);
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
                    // Physically realistic cobra-head streetlamp atmospheric scatter:
                    // Solid metal lamp hood blocks ALL light going upward (dy > 0) — light ONLY fans downward into the snowy air!
                    float dxM = input.positionOS.x; // meters horizontally from bulb center
                    float dyM = input.positionOS.y; // meters vertically (+ above cowl, - below cowl)

                    // Strict physical lamp-hood shadow cutoff right at the bottom lip of the metal cowl!
                    half cowlCutoff = (half)smoothstep(0.04, -0.14, dyM);
                    if (cowlCutoff <= 0.002h) return half4(0, 0, 0, 0);

                    // 1) Crisp compact warm-amber glass-lens bloom strictly on the UNDERSIDE of the lamp
                    float2 lensRel = float2(dxM * 1.25, (dyM + 0.10) * 1.75);
                    float rLens = length(lensRel);
                    half lensGlow = (half)(exp(-rLens * rLens * 3.1) * 0.68 * smoothstep(0.03, -0.12, dyM));

                    // 2) Silky downward-opening ~115 deg snowy air mist veil below the reflector cowl (zero hard cone edges!)
                    float downM = max(0.0, -dyM);
                    float sigmaX = 0.42 + downM * 0.62;
                    float lateralBell = exp(-(dxM * dxM) / (2.0 * sigmaX * sigmaX));
                    // Angular cowl reflector cutoff prevents sideways light leaking horizontally out of the top rim
                    float horzSlope = abs(dxM) / max(0.12, downM + 0.06);
                    half reflectorCut = (half)(1.0 - smoothstep(1.15, 2.35, horzSlope));
                    float vertDecay = exp(-downM * 0.46) * smoothstep(0.0, 0.28, downM);
                    half mistVeil = (half)(lateralBell * vertDecay * 0.34) * reflectorCut;

                    // Guaranteed zero-border radial window well inside quad edges
                    float2 edgeDist = min(input.uv, 1.0 - input.uv);
                    half edgeMask = (half)(smoothstep(0.0, 0.14, edgeDist.x) * smoothstep(0.0, 0.14, edgeDist.y));

                    // Gentle distance attenuation so far streetlamps stay crisp & atmospheric
                    half distFade = (half)saturate(1.15 - camDist / 135.0);

                    half haloShape = (lensGlow + mistVeil * fogNoise) * cowlCutoff * edgeMask * distFade;
                    half alpha = saturate(_BeamColor.a * _Intensity * haloShape * depthSoft * nearFade);

                    half3 col = lerp(_BeamColor.rgb * 0.86h, _BeamColor.rgb * 1.22h, saturate(lensGlow));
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
