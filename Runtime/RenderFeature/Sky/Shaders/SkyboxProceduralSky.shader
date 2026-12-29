Shader "Skybox/EAStudio/ProceduralSky"
{
    Properties
    {
        [Gamma] _Exposure ("Exposure", Float) = 1.0
        [HideInInspector] _SkyBrightness ("Sky Brightness", Float) = 1.0

        _SunSize ("Sun Size", Range(0.001, 0.2)) = 0.04
        _SunConvergence ("Sun Halo Convergence", Range(1.0, 30.0)) = 8.0

        _AtmosphereThickness ("Atmosphere Thickness", Range(0.1, 5.0)) = 1.0
        _OzoneAbsorption ("Ozone Absorption", Range(0.0, 5.0)) = 1.0
        _AerosolHaze ("Aerosol Haze", Range(0.1, 5.0)) = 1.0

        _SkyTint ("Sky Tint", Color) = (.5, .5, .5, 1)
        _GroundColor ("Ground Color", Color) = (0.369, 0.349, 0.341, 1)
        _GroundFade ("Ground Transition Width", Range(0.01, 1.0)) = 0.25
        _NightSkyColor ("Night Sky Color", Color) = (0.02, 0.03, 0.06, 1)

        [Header(Night Sky HDRI)]
        [NoScaleOffset] _NightSkyMap ("Night Sky Cubemap", Cube) = "" {}
        _NightExposure ("Night Sky Exposure", Float) = 1.0
        _NightRotation ("Night Sky Rotation", Range(0, 360)) = 0.0
        [HideInInspector] _HasNightSkyMap ("Has Night Sky Map", Float) = 0.0

        [Header(Moon)]
        [NoScaleOffset] _MoonTexture ("Moon Surface Texture", 2D) = "white" {}
        [HideInInspector] _MoonDirection ("Moon Direction", Vector) = (0, -0.707, -0.707, 0)
        [HideInInspector] _MoonLightLocal ("Moon Light Local Direction", Vector) = (0, 0, 1, 0)
        [HideInInspector] _MoonParams ("Moon Parameters (Size, Brightness, Earthshine, Halo)", Vector) = (0.06, 1.2, 0.04, 0.5)
        [HideInInspector] _MoonColor ("Moon Color", Color) = (0.92, 0.95, 1.0, 1)
        [HideInInspector] _EnableMoon ("Enable Moon", Float) = 1.0
        [HideInInspector] _MoonRiseFade ("Moon Rise Fade", Float) = 0.1736

        [HideInInspector] _SunDirection ("Sun Direction", Vector) = (0, 0.707, 0.707, 0)
        [HideInInspector] _SunColor ("Sun Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _SunBrightness ("Sun Brightness", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
        }

        Cull Off
        ZWrite Off

        Pass
        {
            Name "ProceduralSkyboxPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 2.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/EntityLighting.hlsl"

            #if !defined(UNITY_COLORSPACE_GAMMA)
            #define unity_ColorSpaceDouble half4(4.59479380, 4.59479380, 4.59479380, 2.0)
            #else
            #define unity_ColorSpaceDouble half4(2.0, 2.0, 2.0, 2.0)
            #endif

            TEXTURE2D(_CloudTexture);
            TEXTURECUBE(_NightSkyMap);
            SAMPLER(sampler_NightSkyMap);
            TEXTURE2D(_MoonTexture);
            SAMPLER(sampler_MoonTexture);

            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
                float _SunSize;
                float _SunConvergence;
                float _AtmosphereThickness;
                float _OzoneAbsorption;
                float _AerosolHaze;
                float _GroundFade;
                float4 _SkyTint;
                float4 _GroundColor;
                float4 _NightSkyColor;
                float4 _SunDirection;
                float4 _SunColor;
                float _SunBrightness;
                float _SkyBrightness;
                float4 _NightSkyMap_HDR;

                float _NightExposure;
                float _NightRotation;
                float _HasNightSkyMap;
                float _HasClouds;

                float4 _MoonDirection;
                float4 _MoonLightLocal;
                float4 _MoonParams;
                float4 _MoonColor;
                float _EnableMoon;
                float _MoonRiseFade;
            CBUFFER_END

            float4x4 _CelestialStarsMatrix;
            float _UseCelestialStarsMatrix;

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 texcoord : TEXCOORD0;
                float3 cloudScreenPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                float2 cloudScreenXY = output.positionCS.xy;
#if UNITY_UV_STARTS_AT_TOP
                cloudScreenXY.y = -cloudScreenXY.y;
#endif
                output.cloudScreenPosition = float3(cloudScreenXY * 0.5 + output.positionCS.w * 0.5, output.positionCS.w);
                output.texcoord = input.positionOS.xyz;
                return output;
            }

            // Atmosphere Constants (Felix Westin analytical model)
            #define C_RAYLEIGH (float3(5.802, 13.558, 33.100) * 1e-6)
            #define C_MIE      (float3(3.996, 3.996, 3.996) * 1e-6)
            #define C_OZONE    (float3(0.650, 1.881, 0.085) * 1e-6)

            #define RAYLEIGH_MAX_LUM 2.5
            #define MIE_MAX_LUM      0.3
            #define M_FAKE_MS        0.3
            #define M_AERIAL         2.5
            #define NIGHT_LIGHT      0.15
            #define M_MIE            float3(0.95, 0.85, 0.75)
            #define M_OZONE2         5.0
            #define M_DENSITY_HEIGHT_MOD 1e-12

            // Solar irradiance scale feeding the dome scatter source. Deliberately constant (cf. Unity's built-in
            // kSUN_BRIGHTNESS): the spectral transmittance above already carries the day/night falloff, so the dome
            // must not inherit the artistic light-intensity ramp a second time — doing so crushes the low-sun dome
            // to black. Sun disc and corona keep using _SunColor for their own radiance.
            #define SKY_SOLAR_IRRADIANCE 3.0

            static const float kPlanetRadius = 6371000.0;
            static const float kAtmosphereHeight = 100000.0;

            float CalcSunAttenuation(float3 lightPos, float3 ray, float sunSize, float sunConvergence)
            {
                if (sunSize <= 0.00001)
                    return 0.0;

                float eyeCos = dot(lightPos, ray);
                if (eyeCos <= 0.0)
                    return 0.0;

                // Angular distance in radians: 2 * (1 - cos(theta)) ≈ theta^2
                float dist2 = max(0.0, 2.0 * (1.0 - eyeCos));
                float dist = sqrt(dist2);

                // Core sun radius (allows continuous shrinking down to a needle-point dot)
                float sunRadius = max(sunSize, 0.0) * 0.40;
                float normDist = dist / max(sunRadius, 1e-5);

                // 1. Crisp Sun Disc with distinct limb boundary visible on all standard screens
                float discEdge = smoothstep(1.05, 0.94, normDist);
                float core = discEdge * (1.0 + 2.5 * saturate(1.0 - normDist * 0.85));

                // 2. Smooth Coronal Glow enveloping the sun disc
                float convergence = clamp(sunConvergence, 1.0, 30.0);
                float haloSpread = sunRadius * (14.0 / convergence);
                float halo = exp(-dist / max(haloSpread, 1e-4)) * 0.35;

                return core + halo;
            }

            float2 SphereIntersection(float3 rayDir, float3 sphereCenter, float sphereRadius)
            {
                float3 oc = -sphereCenter;
                float b = dot(oc, rayDir);
                float c = dot(oc, oc) - (sphereRadius * sphereRadius);
                float h = b * b - c;
                h = sqrt(max(0.0, h));
                return float2(-b - h, -b + h);
            }

            float3 RotateAroundY(float3 v, float deg)
            {
                float rad = deg * 0.0174532925;
                float s, c;
                sincos(rad, s, c);
                return float3(v.x * c - v.z * s, v.y, v.x * s + v.z * c);
            }

            float PhaseRayleigh(float costh)
            {
                return (1.0 + costh * costh) * 0.06;
            }

            float4 CalcMoon(float3 rayDir)
            {
                if (_EnableMoon < 0.5)
                    return float4(0, 0, 0, 0);

                float3 moonDir = _MoonDirection.xyz;
                float eyeCos = dot(rayDir, moonDir);
                // Early exit: covers wide atmospheric halo up to ~50 degrees (eyeCos > 0.65)
                if (eyeCos < 0.65)
                    return float4(0, 0, 0, 0);

                float lenSq = dot(moonDir, moonDir);
                if (lenSq < 0.001)
                    return float4(0, 0, 0, 0);
                moonDir = moonDir * rsqrt(lenSq);

                // Orthonormal basis for moon billboard projection
                float3 upRef = abs(moonDir.y) > 0.99 ? float3(0, 0, 1) : float3(0, 1, 0);
                float3 moonRight = normalize(cross(upRef, moonDir));
                float3 moonUp = cross(moonDir, moonRight);

                // Angular projection (scaled 1:1 with sunRadius for visually consistent SIZE)
                float moonRadius = max(_MoonParams.x, 0.0) * 0.40;
                if (moonRadius <= 0.00001)
                    return float4(0, 0, 0, 0);

                float2 uvOffset = float2(dot(rayDir, moonRight), dot(rayDir, moonUp)) / eyeCos;
                float2 normUV = uvOffset / moonRadius;
                float r2 = dot(normUV, normUV);

                float3 moonColor = float3(0, 0, 0);
                float moonMask = 0.0;

                // Inside the spherical moon disc
                if (r2 <= 1.05)
                {
                    float discEdge = smoothstep(1.02, 0.96, sqrt(r2));
                    float z = sqrt(saturate(1.0 - r2));
                    float3 localNormal = normalize(float3(normUV.x, normUV.y, z));

                    // NASA 2:1 equirectangular spherical UV mapping
                    float u = atan2(localNormal.x, localNormal.z) / (2.0 * 3.14159265) + 0.5;
                    float v = asin(clamp(localNormal.y, -1.0, 1.0)) / 3.14159265 + 0.5;
                    float3 moonAlbedo = SAMPLE_TEXTURE2D_LOD(_MoonTexture, sampler_LinearRepeat, float2(u, v), 0).rgb;

                    // Lunar phase terminator lighting + earthshine
                    float lambert = smoothstep(-0.05, 0.15, dot(localNormal, _MoonLightLocal.xyz));
                    float earthshine = _MoonParams.z * 0.15;
                    float shading = lambert + earthshine;

                    moonColor = moonAlbedo * shading * _MoonColor.rgb * _MoonParams.y * discEdge;
                    moonMask = discEdge;
                }

                // Expansive, multi-layer atmospheric moonlight halo
                float haloIntensity = _MoonParams.w;
                float safeEyeCos = max(eyeCos, 0.0);
                float wideHalo = pow(safeEyeCos, 16.0) * 0.20;
                float midHalo = pow(safeEyeCos, 60.0) * 0.35;
                float innerHalo = pow(safeEyeCos, 200.0) * 0.45;
                float moonHalo = (wideHalo + midHalo + innerHalo) * haloIntensity;
                float3 haloColor = moonHalo * _MoonColor.rgb * (1.0 - moonMask * 0.85);

                return float4(moonColor + haloColor, moonMask);
            }

            float PhaseM(float costh, float g)
            {
                g = min(g, 0.9381);
                float k = 1.55 * g - 0.55 * g * g * g;
                float a = 1.0 - k * k;
                float b = 12.57 * pow(1.0 - k * costh, 2.0);
                return a / max(b, 1e-4);
            }

            // HDRP's aerosol phase is present throughout the atmosphere. The old horizon-only gate removed
            // almost all Mie scattering from the upper sky, which flattened the warm band at sunrise and sunset.
            // Keep a small amount overhead and concentrate the remainder toward the horizon.
            float MieHorizonWeight(float viewY, float sunY)
            {
                float viewWeight = 0.12 + 0.88 * smoothstep(0.65, -0.05, viewY);
                // Keep the low-sun aerosol veil tied to the lower sky. Raising the Mie floor over the whole
                // hemisphere makes the zenith grey at sunset, unlike HDRP's horizon-weighted aerosol layer.
                float lowSun = 1.0 - smoothstep(0.02, 0.35, max(sunY, 0.0));
                float lowerSky = 1.0 - smoothstep(0.05, 0.55, max(viewY, 0.0));
                return saturate(viewWeight + 0.20 * lowSun * lowerSky);
            }

            void GetRayleighMie(float opticalDepth, float densityR, float densityM, out float3 R, out float3 M)
            {
                R = (1.0 - exp(-opticalDepth * densityR * C_RAYLEIGH / RAYLEIGH_MAX_LUM)) * RAYLEIGH_MAX_LUM;
                M = (1.0 - exp(-opticalDepth * densityM * C_MIE / MIE_MAX_LUM)) * MIE_MAX_LUM;
            }

            // Lifted elevation of a celestial body, used for the night transition and for the atmospheric
            // transmittance. Below the horizon the raw elevation is lifted so the terminator band does not collapse
            // onto the horizon line. Mirrors ProceduralSkyRadiance.AdjustedLightY.
            float AdjustedLightYScalar(float y)
            {
                return clamp(y + saturate(-y + 0.02) * saturate(y + 0.7), -1.0, 1.0);
            }

            float AdjustedLightY(float3 lightDir)
            {
                return AdjustedLightYScalar(lightDir.y);
            }

            // Approximate HDRP's altitude-dependent sun optical depth without a LUT or a fragment raymarch.
            // The multiplier depends only on the light elevation. Using the camera ray's hbias here makes the
            // same horizon turn darker or lighter as the camera pitches, which is the source of the visible band.
            float SunAirMass(float lightY)
            {
                float aboveHorizon = 1.0 - smoothstep(0.0, 0.6, max(lightY, 0.0));
                float belowHorizon = saturate(-lightY / 0.35);
                // Keep the optical path at or above one air mass around the horizon. The old capped curve
                // reduced extinction exactly where HDRP's sky-view LUT starts to redden, making dusk snap late.
                return 0.52 + 0.75 * aboveHorizon + 1.10 * belowHorizon;
            }

            // Low-sun multiple scattering is represented by one smooth horizon term. HDRP obtains this from its
            // sky-view LUT. The analytic approximation keeps the warm band at sunset while adding only a handful of
            // ALU instructions and no extra texture fetches.
            float TwilightWindow(float sunY)
            {
                // A broad dusk window avoids the abrupt red jump between two adjacent TOD samples.
                // It starts while the sun is still above the horizon and leaves a visible afterglow until roughly
                // seven degrees below it, where the night ramp takes over.
                float sunsetOnset = 1.0 - smoothstep(-0.12, 0.55, sunY);
                float afterglow = smoothstep(-0.75, -0.10, sunY);
                return sunsetOnset * afterglow;
            }

            float3 TwilightHorizonInscatter(float3 lightColor, float sunY, float viewY, float skyBrightness)
            {
                float twilight = TwilightWindow(sunY);
                float horizon = 1.0 - smoothstep(0.0, 0.55, max(viewY, 0.0));
                // HDRP's multiple scattering is visible above the exact horizon. Keep a restrained amount in the
                // upper dome so the sky does not stay blue while the cloud deck has already turned orange.
                float viewWeight = lerp(0.05, 1.0, horizon);
                float colorLerp = saturate(sunY * 2.0 + 0.5);
                float3 sunsetColor = lerp(float3(1.0, 0.24, 0.055), float3(1.0, 0.66, 0.28), colorLerp);
                // Keep a small solar-independent floor. HDRP's multiple-scattering LUT retains sunset radiance after
                // direct transmittance has collapsed, while the old term followed lightColor and became too dark.
                float warmRadiance = max(lightColor.r, 0.0) * 0.18 + 0.16;
                return sunsetColor * (warmRadiance * twilight * viewWeight * skyBrightness);
            }

            float3 TwilightGroundColor(float3 groundColor, float sunY)
            {
                float twilight = TwilightWindow(AdjustedLightYScalar(sunY));
                return lerp(groundColor, float3(0.32, 0.08, 0.02), 0.35 * twilight);
            }

            float TwilightDomeAttenuation(float twilight, float upperSky)
            {
                // Keep the low-sun falloff continuous across elevation. A clamped linear ramp creates a flat dark
                // plateau over the zenith, which then produces a visible brown-to-purple band in the sky gradient.
                return exp(-0.90 * twilight * upperSky);
            }

            // Direct atmospheric transmittance along a celestial body direction (sun and moon share it).
            // Reference model: Norex Fast Sky 2 (GetLightTransmittance). The relative air mass grows sharply as the
            // body sinks, which is what reddens the beam near the horizon. Keep this the ONLY reddening term: the
            // wavelength-dependent C_RAYLEIGH/C_OZONE coefficients do the tinting on their own.
            float3 GetAtmosphereTransmittance(float3 lightDir, float thickness, float haze, float multiplier, float ozoneMultiplier)
            {
                float lightExtinctionAmount =
                    exp(-(saturate(lightDir.y + 0.05) * 40.0)) +
                    exp(-(saturate(lightDir.y + 0.5) * 5.0)) * 0.4 +
                    pow(saturate(1.0 - lightDir.y), 2.0) * 0.02 +
                    0.002;

                // Rayleigh and ozone scale with atmosphere thickness only; Mie scales with aerosol haze.
                float3 extinctionCoeff = C_RAYLEIGH * thickness
                    + C_MIE * thickness * haze
                    + C_OZONE * ozoneMultiplier * thickness;
                return exp(-extinctionCoeff * lightExtinctionAmount * multiplier * 1e6);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 rayDir = normalize(input.texcoord);
                float3 o_rayDir = rayDir;

                float fadeWidth = clamp(_GroundFade, 0.02, 1.0);
                float groundBlend = smoothstep(0.0, fadeWidth, saturate(-o_rayDir.y));

                // Early exit when looking below the horizon:
                // Skips 100% of atmospheric scattering, sphere intersections, and texture samples for the ground!
                if (groundBlend >= 0.999)
                {
                    float3 groundBase = TwilightGroundColor(_GroundColor.rgb, _SunDirection.y)
                        * (saturate(_SunDirection.y * 2.0 + 0.2) * 0.6 + 0.1);
                    float exposure = _Exposure <= 0.001 ? 1.0 : _Exposure;
                    return half4(groundBase * exposure, 1.0);
                }

                // Safe sun direction extraction
                float3 lightDir = _SunDirection.xyz;
                float lenSq = dot(lightDir, lightDir);
                if (lenSq < 0.001)
                    lightDir = float3(0.0, 0.7071, 0.7071);
                else
                    lightDir = lightDir * rsqrt(lenSq);

                float thickness = max(_AtmosphereThickness, 0.0);
                float haze = max(_AerosolHaze, 0.0);
                float sunSize = max(_SunSize, 0.0);
                float convergence = clamp(_SunConvergence, 1.0, 30.0);
                float ozone = max(_OzoneAbsorption, 0.0);

                // Planet and atmosphere intersection (Fast Sky 2 exact method)
                float3 planetCenter = float3(0.0, -kPlanetRadius, 0.0);
                float2 t1 = SphereIntersection(rayDir, planetCenter, kPlanetRadius);
                float2 t2 = SphereIntersection(rayDir, planetCenter, kPlanetRadius + kAtmosphereHeight);

                float opticalDepth = min(t2.y, 1e7 * M_AERIAL);

                // Height density
                float hbias = 1.0 - 1.0 / (2.0 + pow(t2.y, 2.0) * M_DENSITY_HEIGHT_MOD);
                float sqhbias = hbias * hbias;
                float densityR = sqhbias * thickness;
                float densityM = sqhbias * sqhbias * hbias * thickness * haze;

                // Sunset transmission: spectral extinction along the sun direction. This IS the reddening term.
                float adjLightY = AdjustedLightY(lightDir);
                float twilightWindow = TwilightWindow(adjLightY);
                float3 sunTransmittance = GetAtmosphereTransmittance(
                    float3(lightDir.x, adjLightY, lightDir.z), thickness, haze, SunAirMass(adjLightY), M_OZONE2 * ozone);

                // Scatter source: purely atmospheric — constant solar energy tinted by the spectral transmittance.
                // Feeding the tinted Light color in here instead would redden and darken the dome twice (once by
                // the light gradient, once by the transmittance above), which is what blackened the sky.
                float3 lightColor = sunTransmittance * SKY_SOLAR_IRRADIANCE;

                // Atmospheric Rayleigh & Mie scattering
                float3 R, M;
                GetRayleighMie(opticalDepth, densityR, densityM, R, M);

                float costh = dot(o_rayDir, lightDir);
                float phaseR = PhaseRayleigh(costh);
                float phaseM = PhaseM(costh, 0.88) * MieHorizonWeight(o_rayDir.y, lightDir.y);

                float sunBrightness = max(_SunBrightness, 0.0);
                float skyBrightness = max(_SkyBrightness, 0.0);

                // Forward Mie aerosol scattering: scale the intense forward solar glare hotspot by sunBrightness!
                // When sunBrightness = 0, the bright forward glare spot is completely removed, leaving smooth diffuse sky!
                float forwardMie = 1.0 + (phaseM - 1.0) * sunBrightness;
                float nightPhase = NIGHT_LIGHT * phaseR * (1.0 - 0.75 * twilightWindow);
                float3 mie = ((forwardMie + phaseR * M_FAKE_MS) * lightColor * sunBrightness + nightPhase) * M_MIE;

                // HDRP's multiple-scattering LUT keeps the zenith cooler than the direct low-sun beam. Recover a
                // restrained neutral Rayleigh source only at high view elevations, leaving the orange horizon and
                // Mie layer untouched. This avoids a uniformly red-brown dome with only a few ALU operations.
                float upperSky = smoothstep(0.1, 0.8, max(o_rayDir.y, 0.0));
                float rayleighRecovery = upperSky * twilightWindow * 0.70;
                float3 rayleighLight = lerp(lightColor, float3(SKY_SOLAR_IRRADIANCE, SKY_SOLAR_IRRADIANCE, SKY_SOLAR_IRRADIANCE), rayleighRecovery);
                float3 rayleigh = (phaseR + phaseR * M_FAKE_MS) * rayleighLight + nightPhase;
                float3 scattering = (mie * M + rayleigh * R) * skyBrightness;

                // HDRP's sky-view LUT keeps a soft, warm multiple-scattering band at sunset even after the direct
                // solar transmittance has become small. Mirror that band analytically for the visible sky and probe.
                scattering *= TwilightDomeAttenuation(twilightWindow, upperSky);
                // Keep the low-sun multiple-scattering veil outside the direct-dome attenuation. HDRP's sky-view LUT
                // suppresses the direct beam overhead while retaining a warm aerial fill across the upper atmosphere.
                scattering += TwilightHorizonInscatter(lightColor, adjLightY, o_rayDir.y, skyBrightness);

                // Night sky transition: fades in as sun descends below horizon
                float nightWeight = smoothstep(0.04, -0.20, adjLightY);

                if (_HasNightSkyMap > 0.5)
                {
                    float3 nightRayDir = (_UseCelestialStarsMatrix > 0.5) ? mul((float3x3)_CelestialStarsMatrix, o_rayDir) : o_rayDir;
                    float3 rotatedNightDir = RotateAroundY(nightRayDir, _NightRotation);
                    float4 rawNightTex = SAMPLE_TEXTURECUBE_LOD(_NightSkyMap, sampler_LinearClamp, rotatedNightDir, 0);
                    float3 nightSkyHDR = DecodeHDREnvironment(rawNightTex, _NightSkyMap_HDR) * _NightExposure;

                    // Blend daytime atmospheric scattering smoothly into the starry HDRI backdrop
                    scattering = lerp(scattering, nightSkyHDR, nightWeight);
                }
                else
                {
                    // Match the HDRI branch: once the sun is below the horizon, fade the daytime atmosphere out
                    // instead of adding the night colour on top of a still-bright blue scattering dome.
                    scattering = lerp(scattering, _NightSkyColor.rgb, nightWeight);
                }

                // Planet / ground atmospheric absorption
                if (t1.y > 0.0)
                {
                    float planetOpticalDepth = t1.y - max(0.0, t1.x);
                    float skyWeight = exp(-planetOpticalDepth * 1e-6);
                    scattering *= lerp(_GroundColor.rgb, 1.0, skyWeight);
                }

                // Modulate by SkyTint
                scattering *= _SkyTint.rgb * 2.0;

                // --- Moon evaluation (Deep Space) ---
                float4 moonData = CalcMoon(o_rayDir);
                float3 moonFinal = moonData.rgb;
                float moonMask = moonData.a;

                // The moon rises and sets through the same atmosphere as the sun, so it carries the same spectral
                // transmittance and the same horizon fade. Transmittance alone does not make it emerge, though: it
                // only reddens and trims the disc, which still snapped into existence the frame its centre crossed
                // the skyline.
                float3 moonDir = _MoonDirection.xyz;
                moonDir *= rsqrt(max(dot(moonDir, moonDir), 1e-6));
                float moonAdjustedY = AdjustedLightY(moonDir);
                float3 moonTransmittance = GetAtmosphereTransmittance(
                    float3(moonDir.x, moonAdjustedY, moonDir.z), thickness, haze, SunAirMass(moonAdjustedY), M_OZONE2 * ozone);
                // `groundBlend` fades the moon by where the *viewer* looks, so it is 0 everywhere above the skyline
                // and a disc one degree up still rendered at full strength. The rise band is therefore keyed to the
                // moon's own elevation -- the same lifted elevation the transmittance above uses -- which is what
                // turns the disc into a glow that resolves instead of a lamp switching on.
                float moonHorizonFade = saturate(1.0 - groundBlend * 2.0);
                float moonRiseFade = smoothstep(0.0, max(_MoonRiseFade, 1e-5), AdjustedLightY(moonDir));
                // The mask replaces sky with moon, so it has to fade with the disc: a moon that is dimmed but still
                // fully masked punches a hole in the sky where its disc is.
                float moonFade = moonHorizonFade * moonRiseFade;
                moonFinal *= saturate(moonTransmittance) * moonFade;
                moonMask *= moonFade;

                // --- Crisp Sun Shape & Tight Coronal Halo (Deep Space) ---
                float sunAttenuation = CalcSunAttenuation(lightDir, o_rayDir, sunSize, convergence);
                float3 sunRadiance = 6.0 * sunBrightness * saturate(sunTransmittance) * _SunColor.rgb;
                float sunHorizonFade = saturate(1.0 - groundBlend * 2.0);
                float3 sunFinal = sunRadiance * sunAttenuation * sunHorizonFade;

                // --- Tropospheric Cloud Deck Occlusion & Celestial Extinction ---
                if (_HasClouds > 0.5)
                {
                    float2 screenUV = input.cloudScreenPosition.xy / input.cloudScreenPosition.z;
                    half4 cloud = SAMPLE_TEXTURE2D_LOD(_CloudTexture, sampler_LinearClamp, screenUV, 0);

                    // 1. Celestial beam extinction:
                    // High dynamic range Sun (50-500+) burns through linear alpha unless strictly extinguished in dense cloud cores.
                    // Under overcast/dense clouds (cloud.a >= 0.6), the solid solar disc is 100% completely extinguished.
                    // Moon is gentler, softly penetrating medium clouds and only extinguished under deep overcast.
                    float sunExtinction = exp(-cloud.a * 16.0) * smoothstep(0.60, 0.15, cloud.a);
                    float moonExtinction = exp(-cloud.a * 5.0) * smoothstep(0.85, 0.30, cloud.a);

                    sunFinal *= sunExtinction;
                    moonFinal *= moonExtinction;
                    moonMask *= moonExtinction;

                    // 2. Composite background sky (atmosphere + extinguished celestial bodies)
                    float3 backgroundSky = scattering * (1.0 - moonMask) + moonFinal + sunFinal;

                    // 3. Physical pre-multiplied inscattering blend (Takram / Frostbite standard)
                    scattering = backgroundSky * (1.0 - cloud.a) + cloud.rgb;
                }
                else
                {
                    // No clouds: direct composition
                    scattering = scattering * (1.0 - moonMask) + moonFinal + sunFinal;
                }

                // Synchronize ground transition: ground smoothly covers sky, clouds, and sun below horizon!
                float3 groundBase = TwilightGroundColor(_GroundColor.rgb, lightDir.y)
                    * (saturate(lightDir.y * 2.0 + 0.2) * 0.6 + 0.1);
                scattering = lerp(scattering, groundBase, groundBlend);

                // Linear exposure
                float exposure = _Exposure <= 0.001 ? 1.0 : _Exposure;
                scattering *= exposure;

                return half4(scattering, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
