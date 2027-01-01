Shader "DriftGame/BmwHudOptical"
{
    Properties
    {
        _BaseMap ("HUD / Cluster RGBA Texture", 2D) = "black" {}
        _Intensity ("Optical Brightness", Range(0.0, 2.0)) = 1.12
        _AdditiveMode ("0=AlphaBlend (Cluster), 1=Optical Additive (Windshield HUD)", Float) = 1.0
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination Blend", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-12"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BmwHudOpticalPass"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha [_DstBlend]
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -3, -3

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half _Intensity;
                half _AdditiveMode;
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
            };

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, saturate(IN.uv));
                clip(tex.a - 0.02h);
                return half4(tex.rgb * _Intensity, tex.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
