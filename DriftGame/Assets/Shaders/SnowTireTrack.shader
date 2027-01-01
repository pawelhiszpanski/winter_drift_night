Shader "DriftGame/SnowTireTrack"
{
    Properties
    {
        _TroughColor("Compressed Snow Trough Color", Color) = (0.34, 0.41, 0.52, 1.0)
        _ShoulderColor("Displaced Snow Shoulder Color", Color) = (0.86, 0.91, 0.98, 1.0)
        _GrooveDepth("Normal Relief Depth", Range(0.2, 2.5)) = 1.25
        _TrackOpacity("Track Visibility", Range(0.1, 1.0)) = 0.88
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TroughColor;
                half4 _ShoulderColor;
                half  _GrooveDepth;
                half  _TrackOpacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT; // xyz = across-track right dir, w = +1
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

            half4 Frag(Varyings i) : SV_Target
            {
                half fadeA = i.color.a;
                if (fadeA <= 0.004h) discard;

                half trackDepth = i.color.r;
                half slipSmear  = i.color.g;
                half bankFactor = i.color.b;

                // Across-track coordinate s in [-1..+1] (0 = center of tire contact patch)
                float s = i.uv.x * 2.0 - 1.0;
                float absS = abs(s);

                // Organic snowy edge breakup so edges look like crumbled snow, never a flat ruler stripe!
                float edgeNoise = ValueNoise2D(float2(i.uv.x * 9.0, i.uv.y * 4.5));
                float grainNoise = ValueNoise2D(i.positionWS.xz * 18.0);
                float sNoisy = absS + (edgeNoise - 0.5) * 0.11;

                // 1. Sunken tire trough (|s| < 0.68) vs raised displaced snow shoulders (0.66 < |s| < 0.96)
                half troughMask = 1.0h - (half)smoothstep(0.56, 0.78, sNoisy);
                half shoulderMask = (half)smoothstep(0.58, 0.76, sNoisy) * (1.0h - (half)smoothstep(0.80, 0.98, sNoisy));
                half outerFade = 1.0h - (half)smoothstep(0.86, 1.0, absS);

                // 2. Winter tire V-chevron tread lugs when rolling cleanly vs churned drift scrape grooves when sliding!
                float chevronPhase = i.uv.y * 15.5 - absS * 2.8;
                float treadLugs = smoothstep(-0.15, 0.55, sin(chevronPhase * 6.28318));
                // Twin center water/snow evacuation channels on BMW winter tires (265/295mm tread pattern)
                float centerChannel1 = 1.0 - smoothstep(0.03, 0.09, abs(absS - 0.21));
                float centerChannel2 = 1.0 - smoothstep(0.025, 0.075, abs(absS - 0.44));
                float cleanTread = saturate(treadLugs * 0.72 + 0.28 - (centerChannel1 + centerChannel2) * 0.55);

                // Sideways drift churn grooves (longitudinal/diagonal scraped snow streaks)
                float driftGrooves = ValueNoise2D(float2(i.uv.x * 22.0 + i.uv.y * 1.6, i.uv.y * 3.8));
                half treadRelief = (half)lerp(cleanTread, driftGrooves, (float)slipSmear);

                // 3. Analytical 3D sculpted groove normal (concave inner trough walls + convex outer snow shoulders!)
                //    This catches headlights, brake lights, streetlamps & moonlight with genuine 3D trench depth!
                float wallSlope = (smoothstep(0.42, 0.70, absS) * (1.0 - smoothstep(0.70, 0.86, absS))) * sign(s);
                float shoulderOuterSlope = (smoothstep(0.76, 0.94, absS)) * sign(s);
                float lateralTilt = (-wallSlope * 0.85 + shoulderOuterSlope * 0.48) * (float)(_GrooveDepth * (0.55h + trackDepth * 0.55h));
                float lugSlope = cos(chevronPhase * 6.28318) * (1.0 - (float)slipSmear) * (float)troughMask * 0.26;

                half3 N = normalize(i.normalWS + i.rightWS * (half)lateralTilt + i.fwdWS * (half)lugSlope);
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);

                // 4. Compressed snow trough vs fluffy displaced snow shoulder albedo
                half deeperTone = saturate(0.72h + trackDepth * 0.28h + bankFactor * 0.22h);
                half3 troughCol = _TroughColor.rgb * (0.78h + treadRelief * 0.34h + (half)grainNoise * 0.12h);
                // Compressed icy tire ruts darken slightly more when slipping/digging deep
                troughCol *= lerp(1.0h, 0.80h, saturate(slipSmear * 0.65h + bankFactor * 0.45h));
                half3 shoulderCol = _ShoulderColor.rgb * (0.86h + (half)grainNoise * 0.18h);

                half shoulderWeight = saturate(shoulderMask * 1.15h);
                half3 albedo = lerp(troughCol, shoulderCol, shoulderWeight);

                // Slightly glossier packed ice inside compressed tire tracks vs matte fluffy shoulders
                half smoothness = lerp(0.32h + slipSmear * 0.14h, 0.10h, shoulderWeight);
                half grooveAo = lerp(1.0h - 0.36h * deeperTone, 1.0h, shoulderWeight);

                // 5. Full URP Forward+ lighting (Moon + BMW Xenon Headlights + Streetlamps + Red Brake & White Reverse Lights!)
                half3 ambient = SampleSH(N) * 0.65h + half3(0.035h, 0.052h, 0.088h);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlMain = saturate(dot(N, mainLight.direction) * 0.85h + 0.15h);
                half3 lit = (ambient + mainLight.color * (ndlMain * mainLight.shadowAttenuation)) * albedo * grooveAo;

                half3 Hmain = normalize(mainLight.direction + V);
                lit += mainLight.color * (pow(saturate(dot(N, Hmain)), 22.0h) * smoothness * 0.18h * mainLight.shadowAttenuation);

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
                    lit += addLight.color * (atten * (ndl * 0.92h + 0.08h)) * albedo * grooveAo;

                    half3 H = normalize(addLight.direction + V);
                    lit += addLight.color * (atten * pow(saturate(dot(N, H)), 24.0h) * smoothness * 0.28h);
                LIGHT_LOOP_END
                #endif

                lit = MixFog(lit, i.fogFactor);

                half shapeAlpha = saturate(troughMask * (0.76h + trackDepth * 0.24h) + shoulderMask * (0.48h + bankFactor * 0.32h));
                half finalAlpha = saturate(shapeAlpha * outerFade * fadeA * _TrackOpacity);
                return half4(lit, finalAlpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
