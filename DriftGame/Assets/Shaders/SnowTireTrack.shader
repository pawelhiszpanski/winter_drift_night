Shader "DriftGame/SnowTireTrack"
{
    Properties
    {
        _TroughColor("Compacted Snow Trough Albedo", Color) = (0.76, 0.81, 0.89, 1.0)
        _IceTintColor("Packed Ice / Shadow Cavity Tint", Color) = (0.54, 0.64, 0.78, 1.0)
        _ShoulderColor("Displaced Powdery Snow Berm Albedo", Color) = (0.93, 0.96, 1.00, 1.0)
        _GrooveDepth("3D Sculpted Relief Depth", Range(0.2, 2.8)) = 1.18
        _ParallaxDepth("Parallax Trench Depth", Range(0.0, 0.09)) = 0.032
        _SparkleStrength("Packed Snow Ice Sparkle", Range(0.0, 2.0)) = 0.48
        _TrackOpacity("Track Visibility", Range(0.1, 1.0)) = 0.66
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent-30"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "SnowTireTrackForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -3, -3

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TroughColor;
                half4 _IceTintColor;
                half4 _ShoulderColor;
                half  _GrooveDepth;
                float _ParallaxDepth;
                half  _SparkleStrength;
                half  _TrackOpacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT; // xyz = across-track right dir, w = drift lateral push sign
                float2 uv         : TEXCOORD0; // x = across track [0..1], y = rolled distance in meters
                half4  color      : COLOR;     // r = depth, g = slip/drift smear, b = snowbank factor, a = fade alpha
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half3  rightWS    : TEXCOORD2;
                half3  fwdWS      : TEXCOORD3;
                float2 uv         : TEXCOORD4;
                half4  color      : TEXCOORD5;
                half   fogFactor  : TEXCOORD6;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm2(float2 p)
            {
                float v = 0.62 * ValueNoise2D(p);
                v += 0.38 * ValueNoise2D(p * 2.35 + float2(17.3, 9.1));
                return v;
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                o.rightWS = normalize(TransformObjectToWorldDir(input.tangentOS.xyz));
                o.fwdWS = normalize(cross(o.normalWS, o.rightWS));
                o.uv = input.uv;
                o.color = input.color;
                o.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            // Evaluates heightfield of the carved snow trench + winter tire tread + raised crumbly snow berms
            void EvaluateTrackRelief(
                float s, float distM, float2 worldXZ, half trackDepth, half slipSmear, half bankFactor,
                out float heightVal, out half troughMask, out half bermMask, out half innerWallMask, out half treadHighlight)
            {
                float absS = abs(s);

                // Multi-scale organic snow-crumb breakup so tracks NEVER look like clean laser-cut stripes!
                float clumpCoarse = Fbm2(float2(s * 3.8 + worldXZ.x * 1.4, distM * 2.9 + worldXZ.y * 1.4));
                float clumpFine   = ValueNoise2D(worldXZ * 24.0);
                float edgeJitter  = (clumpCoarse - 0.5) * 0.14 + (clumpFine - 0.5) * 0.06;
                float sOrganic    = absS + edgeJitter;

                // Cross-section zones:
                // |s| < 0.48        -> sunken compacted snow/ice tire contact trough
                // |s| in 0.44..0.64 -> steep beveled trench wall catching strong 3D rim light & cavity shadow
                // |s| in 0.56..0.90 -> raised fluffy displaced snow berm ridge piled beside the tire!
                troughMask    = 1.0h - (half)smoothstep(0.42, 0.58, sOrganic);
                innerWallMask = (half)(smoothstep(0.36, 0.52, sOrganic) * (1.0 - smoothstep(0.56, 0.72, sOrganic)));
                bermMask      = (half)(smoothstep(0.48, 0.65, sOrganic) * (1.0 - smoothstep(0.76, 0.98, sOrganic)));

                // Winter Michelin Pilot Alpin V-chevron tread lugs + twin water/snow evacuation channels
                float chevronFreq = distM * 14.5 - absS * 2.6;
                float lugWave     = sin(chevronFreq * 6.28318);
                float lugBlock    = smoothstep(-0.22, 0.45, lugWave);
                float sipeNotch   = smoothstep(0.30, 0.85, sin((distM * 42.0 - absS * 5.0) * 6.28318));
                float rib1 = 1.0 - smoothstep(0.025, 0.075, abs(absS - 0.15));
                float rib2 = 1.0 - smoothstep(0.022, 0.065, abs(absS - 0.34));
                float cleanTread = saturate(lugBlock * (0.78 + 0.14 * sipeNotch) + 0.16 - (rib1 + rib2) * 0.68);

                // Sideways drift churn ridges & broken snow slush streaks when sliding
                float driftStreak = Fbm2(float2(s * 14.0 + distM * 1.4, distM * 3.4));
                float churnCrumb  = ValueNoise2D(float2(s * 28.0, distM * 16.0));
                float driftTread  = saturate(driftStreak * 0.75 + churnCrumb * 0.25);

                float treadPattern = lerp(cleanTread, driftTread, (float)slipSmear);
                treadHighlight = (half)treadPattern;

                // Continuous sculpted height profile:
                // -0.70 inside deep trough + tread lugs, rising up to +0.58 on the lumpy snow berms!
                float depthAmp = 0.70 + (float)trackDepth * 0.38 + (float)bankFactor * 0.32;
                float troughFloor = -0.68 * depthAmp + (treadPattern - 0.5) * 0.22 * (1.0 - (float)slipSmear * 0.35);
                float bermCrest   = (0.42 + clumpCoarse * 0.34 + clumpFine * 0.14) * (0.75 + (float)bankFactor * 0.45 + (float)slipSmear * 0.30);

                heightVal = troughFloor * (float)troughMask + bermCrest * (float)bermMask;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half fadeA = i.color.a;
                if (fadeA <= 0.004h) discard;

                half trackDepth = i.color.r;
                half slipSmear  = i.color.g;
                half bankFactor = i.color.b;

                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 geomN = normalize(i.normalWS);
                half3 rightDir = normalize(i.rightWS);
                half3 fwdDir = normalize(i.fwdWS);

                // Tangent-space view direction for subtle Parallax Occlusion trench depth!
                float vRight = dot(V, rightDir);
                float vFwd   = dot(V, fwdDir);
                float vUp    = max(0.28, dot(V, geomN));

                float s0 = i.uv.x * 2.0 - 1.0;
                float absS0 = abs(s0);

                // 2-step parallax relief shift pushes the compressed tire floor visibly DOWN below the raised snow lips!
                float rawTroughWeight = 1.0 - smoothstep(0.42, 0.66, absS0);
                float pScale = _ParallaxDepth * (0.75 + (float)trackDepth * 0.45) * rawTroughWeight / vUp;
                float sP = clamp(s0 - vRight * pScale * 2.2, -1.0, 1.0);
                float dP = i.uv.y - vFwd * pScale * 0.55;

                // Sample heightfield at center + right + forward offsets to derive razor-sharp 3D sculpted normals!
                float hC, hR, hF;
                half troughMask, bermMask, innerWallMask, treadRelief;
                half dummy1, dummy2, dummy3, dummy4;

                EvaluateTrackRelief(sP, dP, i.positionWS.xz, trackDepth, slipSmear, bankFactor,
                    hC, troughMask, bermMask, innerWallMask, treadRelief);
                EvaluateTrackRelief(sP + 0.032, dP, i.positionWS.xz + rightDir.xz * 0.015, trackDepth, slipSmear, bankFactor,
                    hR, dummy1, dummy2, dummy3, dummy4);
                EvaluateTrackRelief(sP, dP + 0.024, i.positionWS.xz + fwdDir.xz * 0.024, trackDepth, slipSmear, bankFactor,
                    hF, dummy1, dummy2, dummy3, dummy4);

                float dHdS = (hR - hC) / 0.032;
                float dHdD = (hF - hC) / 0.024;
                float reliefGain = (float)_GrooveDepth * 0.24;

                // Combine geometric 3D berm mesh normal with fine parallax trench-wall & tread-lug relief normal!
                half3 N = normalize(geomN - rightDir * (half)(dHdS * reliefGain) - fwdDir * (half)(dHdD * reliefGain * 0.72));

                // Granular snow texture & micro-crystalline ice glint (matches WinterSnowSSS.shader!)
                float grain = Fbm2(i.positionWS.xz * 19.0);
                float crumb = ValueNoise2D(i.positionWS.xz * 44.0);

                // Realistic winter compacted snow vs displaced powdery snow berm colors (subtle, natural, never harsh black!)
                half cavityFactor = saturate(troughMask * (1.0h - treadRelief * 0.55h) + innerWallMask * 0.38h);
                half3 compressedSnow = lerp(_TroughColor.rgb, _IceTintColor.rgb, cavityFactor * (0.34h + trackDepth * 0.22h + slipSmear * 0.18h));
                compressedSnow *= (0.91h + treadRelief * 0.14h + (half)grain * 0.08h);

                // Displaced powdery snow berms blend seamlessly with the road snow
                half3 bermSnow = _ShoulderColor.rgb * (0.90h + (half)grain * 0.12h + (half)crumb * 0.05h);

                half bermMix = saturate(bermMask * 1.15h);
                half3 albedo = lerp(compressedSnow, bermSnow, bermMix);

                // Gentle Cavity AO so tracks read with subtle natural winter depth instead of dark painted ribbons!
                half trenchAO = lerp(1.0h - 0.19h * (0.50h + trackDepth * 0.45h) * (1.0h - treadRelief * 0.45h), 1.02h, bermMix);
                // Glossier compacted ice sheen inside tire rut vs matte fluffy displaced snow berms
                half smoothness = lerp(0.32h + slipSmear * 0.18h, 0.10h, bermMix);

                // World-space snow-crystal micro-sparkle (glitters softly in headlights & streetlamps!)
                float2 spCell = floor(i.positionWS.xz * 58.0);
                float spRand = Hash21(spCell + floor(V.xz * 5.0));
                half sparkle = (half)(pow(saturate(spRand), 18.0) * _SparkleStrength * (0.45 + 0.55 * (float)troughMask));

                // Subsurface snow wrap lighting matching WinterSnowSSS.shader so tracks blend organically into snow!
                half3 sssBlue = half3(0.28h, 0.50h, 0.82h);
                half3 ambient = (SampleSH(N) * 0.72h + half3(0.052h, 0.078h, 0.128h)) * albedo * trenchAO;

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlRaw = dot(N, mainLight.direction);
                half ndlWrap = saturate((ndlRaw + 0.28h) / 1.28h);
                half3 mainDiff = mainLight.color * (ndlWrap * mainLight.shadowAttenuation) * albedo * trenchAO;
                // Subtle cool blue SSS bounce inside snow shadows
                mainDiff += mainLight.color * (saturate(-ndlRaw) * 0.10h * mainLight.shadowAttenuation) * sssBlue * albedo;

                half3 Hmain = normalize(mainLight.direction + V);
                half specMain = pow(saturate(dot(N, Hmain)), 28.0h) * smoothness * 0.24h + sparkle * 0.35h;
                half3 lit = ambient + mainDiff + mainLight.color * (specMain * mainLight.shadowAttenuation);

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
                    half ndlAdd = dot(N, addLight.direction);
                    half ndlAddWrap = saturate((ndlAdd + 0.24h) / 1.24h);
                    lit += addLight.color * (atten * ndlAddWrap) * albedo * trenchAO;

                    // Crisp specular sheen on packed snow ruts & raised snow-berm highlight catch from headlights/lamps!
                    half3 H = normalize(addLight.direction + V);
                    half ndh = saturate(dot(N, H));
                    half specAdd = pow(ndh, 30.0h) * smoothness * 0.38h + sparkle * pow(ndh, 8.0h) * 0.65h;
                    lit += addLight.color * (atten * specAdd);
                LIGHT_LOOP_END
                #endif

                lit = MixFog(lit, i.fogFactor);

                // Low- and mid-frequency world-space snow cover variation breaks ALL visual monotony!
                // Wind-swept icy patches leave faint broken marks, deeper powder patches leave fuller carved tracks.
                float macroSnowPatch = Fbm2(i.positionWS.xz * 0.14 + float2(3.7, 11.2));
                float midWindBreak   = Fbm2(i.positionWS.xz * 0.62 + float2(19.4, 5.1));
                half patchyVariation = (half)lerp(0.28, 1.04, smoothstep(0.18, 0.84, macroSnowPatch * 0.62 + midWindBreak * 0.38));

                // Subtle rolling marks vs deeper, clearer tracks when actually drifting or plowing into snowbanks!
                half driveEmphasis = lerp(0.46h, 1.05h, saturate(slipSmear * 0.80h + bankFactor * 0.65h));

                // Organic ragged snowy edge dissolve — zero sharp straight-tape boundary!
                float edgeDissolve = Fbm2(float2(s0 * 4.5, i.uv.y * 3.8 + macroSnowPatch * 2.5));
                half outerFade = 1.0h - (half)smoothstep(0.70, 0.98, absS0 + (edgeDissolve - 0.5) * 0.22);
                half coverage = saturate(troughMask * (0.76h + trackDepth * 0.18h) + innerWallMask * 0.72h + bermMask * (0.48h + bankFactor * 0.26h));
                half finalAlpha = saturate(coverage * outerFade * fadeA * _TrackOpacity * patchyVariation * driveEmphasis);
                return half4(lit, finalAlpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
