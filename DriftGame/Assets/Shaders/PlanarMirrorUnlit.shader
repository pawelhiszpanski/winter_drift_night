Shader "DriftGame/PlanarMirrorUnlit"
{
    Properties
    {
        [MainTexture] _BaseMap("Mirror RenderTexture", 2D) = "black" {}
        _MirrorTint("Electrochromic Night Tint", Color) = (0.86, 0.93, 1.0, 1.0)
        _Exposure("Mirror Exposure", Range(0.2, 3.0)) = 1.2
        _FlipX("Flip Horizontal", Float) = 1.0
        _UseObjectSpaceProjection("Use Object Space Projection", Float) = 1.0
        _MirrorCenterOS("Mirror Center OS", Vector) = (0, 0, 0, 1)
        _MirrorRightOS("Mirror Right Axis OS (scaled 1/width)", Vector) = (4, 0, 0, 0)
        _MirrorUpOS("Mirror Up Axis OS (scaled 1/height)", Vector) = (0, 8, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Unlit"
            "AlwaysRenderMotionVectors" = "true"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "MirrorUnlit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _MirrorTint;
                half   _Exposure;
                float  _FlipX;
                float  _UseObjectSpaceProjection;
                float4 _MirrorCenterOS;
                float4 _MirrorRightOS;
                float4 _MirrorUpOS;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.positionOS = input.positionOS.xyz;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                if (_UseObjectSpaceProjection > 0.5)
                {
                    float3 delta = i.positionOS - _MirrorCenterOS.xyz;
                    uv.x = dot(delta, _MirrorRightOS.xyz) + 0.5;
                    uv.y = dot(delta, _MirrorUpOS.xyz) + 0.5;
                }

                if (_FlipX > 0.5) uv.x = 1.0 - uv.x;
                uv = saturate(uv);

                half3 col = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                float2 centered = uv * 2.0 - 1.0;
                half edgeVignette = 1.0h - 0.16h * saturate(dot(centered, centered));
                col *= _MirrorTint.rgb * (_Exposure * edgeVignette);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _MirrorTint;
                half   _Exposure;
                float  _FlipX;
                float  _UseObjectSpaceProjection;
                float4 _MirrorCenterOS;
                float4 _MirrorRightOS;
                float4 _MirrorUpOS;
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
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half4 DepthFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                return 0;
            }
            ENDHLSL
        }

        // Object Motion Vectors pass: ensures CameraAndObjects Motion Blur treats the moving car's
        // mirrors as stationary relative to the cockpit camera (ZERO motion blur on mirrors!)
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }

            ZWrite On
            ZTest LEqual
            ColorMask RG
            Cull Off

            HLSLPROGRAM
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma shader_feature_local_vertex _ADD_PRECOMPUTED_VELOCITY
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _MirrorTint;
                half   _Exposure;
                float  _FlipX;
                float  _UseObjectSpaceProjection;
                float4 _MirrorCenterOS;
                float4 _MirrorRightOS;
                float4 _MirrorUpOS;
            CBUFFER_END

            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ObjectMotionVectors.hlsl"
            ENDHLSL
        }
    }
}
