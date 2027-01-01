Shader "DriftGame/BmwInteriorButtons"
{
    Properties
    {
        _BaseMap ("Interior Atlas (RGB)", 2D) = "white" {}
        _MaskMap ("Button Icon Alpha Mask", 2D) = "white" {}
        [HDR] _AmberColor ("BMW Classic Amber Color", Color) = (1.48, 0.22, 0.012, 1)
        [HDR] _HazardRedColor ("Hazard / Hot Red Color", Color) = (1.62, 0.025, 0.008, 1)
        [HDR] _ColdBlueColor ("Cold Climate Blue Color", Color) = (0.035, 0.28, 1.42, 1)
        [HDR] _ClusterWhiteColor ("Cluster Arc Warm White", Color) = (1.15, 0.98, 0.78, 1)
        _BacklightIntensity ("Backlight Intensity", Range(0, 2.5)) = 1.0
        _IsSeatEmblem ("Non-Emissive Seat Emblem Mode", Range(0, 1)) = 0.0
        _IsClimateLcd ("Climate Control LCD Mode", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-20"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            Offset -2, -2

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MaskMap);
            SAMPLER(sampler_MaskMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _AmberColor;
                half4 _HazardRedColor;
                half4 _ColdBlueColor;
                half4 _ClusterWhiteColor;
                half  _BacklightIntensity;
                half  _IsSeatEmblem;
                half  _IsClimateLcd;
            CBUFFER_END

            half _BmwHazardPulse;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_IsClimateLcd > 0.5h)
                {
                    half lcdAlpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, saturate(IN.uv)).a;
                    clip(lcdAlpha - 0.02h);
                    half lcdFade = saturate(_BacklightIntensity);
                    return half4(_AmberColor.rgb * (0.96h * _BacklightIntensity), lcdAlpha * lcdFade);
                }

                float2 uv = frac(IN.uv);
                float u = uv.x;
                float vTop = 1.0 - uv.y; // 0 = top of texture, 1 = bottom of texture

                half3 baseRGB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                half rawMask  = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uv).r;

                // Restore crisp stroke body for fine text icons stored in sRGB mask
                half alpha = smoothstep(0.05h, 0.62h, rawMask);
                clip(alpha - 0.02h);

                float3 N = normalize(IN.normalWS);
                Light mainLight = GetMainLight();
                half ndl = saturate(dot(N, mainLight.direction) * 0.5h + 0.5h);
                half3 ambientLit = SampleSH(N) + mainLight.color * (ndl * 0.25h);

                // Non-emissive cutout mode for seat headrest badges
                if (_IsSeatEmblem > 0.5h)
                {
                    half3 seatCol = baseRGB * (0.28h + ambientLit * 0.85h);
                    return half4(seatCol, alpha);
                }

                half baseMax = max(baseRGB.r, max(baseRGB.g, baseRGB.b));
                half baseMin = min(baseRGB.r, min(baseRGB.g, baseRGB.b));
                half sat = baseMax - baseMin;

                // 1. Identify non-backlit embossed plastic decals (horn, AIRBAG tags, BC stalk print, side airbag)
                bool isHorn       = (u > 0.39 && u < 0.47 && vTop > 0.32 && vTop < 0.375);
                bool isAirbagText = (u > 0.952 && vTop > 0.08 && vTop < 0.19);
                bool isBcStalk    = (u > 0.37 && u < 0.48 && vTop < 0.06);
                bool isSideAirbag = (u > 0.895 && u < 0.962 && vTop > 0.088 && vTop < 0.152);
                bool isUnlitDecal = isHorn || isAirbagText || isBcStalk || isSideAirbag;

                // 2. Identify special backlit BMW zones
                bool isRoofDome   = (u > 0.80 && u < 0.86 && vTop > 0.045 && vTop < 0.10);
                bool isClusterArc = (u > 0.515 && u < 0.815 && vTop > 0.345 && vTop < 0.445);
                bool isMLogo      = (u > 0.89 && vTop < 0.064);
                bool isThumbBar   = (u > 0.885 && vTop >= 0.064 && vTop < 0.095);
                bool isStatusLed  = (u > 0.832 && u < 0.915 && vTop > 0.312 && vTop < 0.348);
                bool isHazard     = (u > 0.30 && u < 0.375 && vTop > 0.595 && vTop < 0.675);

                half3 diffuseCol = baseRGB * (0.14h + ambientLit * 0.45h);
                half3 emissive = half3(0.0h, 0.0h, 0.0h);

                if (isUnlitDecal)
                {
                    // Embossed matte white/silver print — never glows orange
                    diffuseCol = baseRGB * (0.20h + ambientLit * 0.65h);
                    emissive = baseRGB * (0.03h * _BacklightIntensity);
                }
                else if (isRoofDome)
                {
                    // Subtle frosted warm overhead map/dome light covers
                    diffuseCol = half3(0.18h, 0.14h, 0.10h);
                    emissive = half3(0.36h, 0.22h, 0.09h) * _BacklightIntensity;
                }
                else if (isClusterArc)
                {
                    // Bottom curved accent arcs under Oil Temp & Fuel dials — match BMW warm-white dials
                    emissive = _ClusterWhiteColor.rgb * (0.85h * _BacklightIntensity);
                }
                else if (isMLogo)
                {
                    // Authentic 3-color Blue / Navy / Red / White ///M shifter emblem
                    emissive = baseRGB * (1.05h * _BacklightIntensity);
                }
                else if (isThumbBar)
                {
                    // Steering wheel left/right scroll roller tick bars
                    emissive = _AmberColor.rgb * (0.68h * _BacklightIntensity);
                }
                else
                {
                    // All backlit steering wheel, climate, audio, console, shifter, headlight, door & roof icons!
                    // Keep dark painted areas (e.g. black body of round knob & hazard triangle interior) dark!
                    half inkGlow = smoothstep(0.08h, 0.36h, baseMax);

                    // Preserve saturated red & blue accents (Hazard triangle, Red/Blue hot-cold climate rings & vent dots)
                    half colorWeight = smoothstep(0.18h, 0.44h, sat);
                    half isBlueDominant = smoothstep(0.05h, 0.25h, baseRGB.b - baseRGB.r);
                    half3 accentCol = lerp(_HazardRedColor.rgb, _ColdBlueColor.rgb, isBlueDominant);

                    half zoneBoost = 1.0h;
                    if (isStatusLed) zoneBoost = 1.24h;
                    else if (isHazard) zoneBoost = 1.22h + _BmwHazardPulse * 1.15h;

                    half3 targetGlow = lerp(_AmberColor.rgb, accentCol, colorWeight);
                    emissive = targetGlow * (inkGlow * zoneBoost * _BacklightIntensity);
                }

                // Slightly brighten thin strokes at center so small letters stay crisp against dark cabin
                half3 finalRgb = diffuseCol + emissive;
                return half4(finalRgb, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
