// Adapted for Unity 6 and scene painting from ColinLeung-NiloCat (MIT).
Shader "PFE/HerbeIndirecte/ColinLeung"
{
    Properties
    {
        [MainColor] _BaseColor("Couleur aleatoire A", Color) = (1,1,1,1)
        _BaseColorTexture("_BaseColorTexture", 2D) = "white" {}
        _GroundColor("Couleur racine", Color) = (0.5,0.5,0.5)

        [Header(Grass Shape)]
        [HideInInspector] _GrassWidth("Legacy width", Float) = 1
        [HideInInspector] _GrassHeight("Legacy height", Float) = 1
        [HideInInspector] _AppearanceVersion("Appearance version", Float) = 0
        _BladeHeight("Hauteur moyenne (m)", Range(.05,2)) = .6
        _BladeWidth("Largeur moyenne (m)", Range(.01,.3)) = .065
        _HeightVariation("Variation de hauteur", Range(0,.9)) = .43
        _WidthVariation("Variation de largeur", Range(0,.9)) = .45
        _Curvature("Courbure", Range(0,1.2)) = .3
        _TopViewScale("Taille vue du dessus", Range(.05,.8)) = .25
        _TallColor("Couleur aleatoire B", Color) = (.62,.7,.3,1)
        [HideInInspector] _ColorHeightMin("Ancien seuil bas", Float) = .4
        [HideInInspector] _ColorHeightMax("Ancien seuil haut", Float) = .8
        _ColorVariation("Variation de couleur", Range(0,1)) = .25

        [Header(Wind)]
        _WindAIntensity("_WindAIntensity", Float) = 1.77
        _WindAFrequency("_WindAFrequency", Float) = 4
        _WindATiling("_WindATiling", Vector) = (0.1,0.1,0)
        _WindAWrap("_WindAWrap", Vector) = (0.5,0.5,0)

        _WindBIntensity("_WindBIntensity", Float) = 0.25
        _WindBFrequency("_WindBFrequency", Float) = 7.7
        _WindBTiling("_WindBTiling", Vector) = (.37,3,0)
        _WindBWrap("_WindBWrap", Vector) = (0.5,0.5,0)


        _WindCIntensity("_WindCIntensity", Float) = 0.125
        _WindCFrequency("_WindCFrequency", Float) = 11.7
        _WindCTiling("_WindCTiling", Vector) = (0.77,3,0)
        _WindCWrap("_WindCWrap", Vector) = (0.5,0.5,0)

        [Header(Lighting)]
        _RandomNormal("_RandomNormal", Float) = 0.15

        //make SRP batcher happy
        [HideInInspector]_PivotPosWS("_PivotPosWS", Vector) = (0,0,0,0)
        [HideInInspector]_BoundSize("_BoundSize", Vector) = (1,1,0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline"}

        Pass
        {
            Cull Off //use default culling because this shader is billboard 
            ZTest Less
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            // -------------------------------------
            // Universal Render Pipeline keywords
            // When doing custom shaders you most often want to copy and paste these #pragmas
            // These multi_compile variants are stripped from the build depending on:
            // 1) Settings in the URP Asset assigned in the GraphicsSettings at build time
            // e.g If you disabled AdditionalLights in the asset then all _ADDITIONA_LIGHTS variants
            // will be stripped from build
            // 2) Invalid combinations are stripped. e.g variants with _MAIN_LIGHT_SHADOWS_CASCADE
            // but not _MAIN_LIGHT_SHADOWS are invalid and therefore stripped.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _SHADOWS_SOFT
            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_fog
            // -------------------------------------

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
            #include "UnityIndirect.cginc"
            #include "IndirectGrassInteraction.hlsl"
            float4x4 _GrassLocalToWorld;
            StructuredBuffer<float3> _AllInstancesTransformBuffer;
            StructuredBuffer<uint> _VisibleInstanceOnlyTransformIDBuffer;

            struct Attributes
            {
                float4 positionOS   : POSITION;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                half3 color        : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                float3 _PivotPosWS;
                float2 _BoundSize;

                float _GrassWidth;
                float _GrassHeight;
                float _AppearanceVersion, _BladeHeight, _BladeWidth;
                float _HeightVariation, _WidthVariation, _Curvature, _TopViewScale;
                half3 _TallColor;
                float _ColorHeightMin, _ColorHeightMax, _ColorVariation;

                float _WindAIntensity;
                float _WindAFrequency;
                float2 _WindATiling;
                float2 _WindAWrap;

                float _WindBIntensity;
                float _WindBFrequency;
                float2 _WindBTiling;
                float2 _WindBWrap;

                float _WindCIntensity;
                float _WindCFrequency;
                float2 _WindCTiling;
                float2 _WindCWrap;

                half3 _BaseColor;
                float4 _BaseColorTexture_ST;
                half3 _GroundColor;

                half _RandomNormal;



            CBUFFER_END

            sampler2D _GrassCoverage;
            float4 _GrassCoverageWorld;
            float _UseGrassCoverage, _EdgeHeightScale;
            sampler2D _GrassBendingRT;
            sampler2D _BaseColorTexture;

            half3 ApplySingleDirectLight(Light light, half3 N, half3 V, half3 albedo, half positionOSY)
            {
                half3 H = normalize(light.direction + V);

                //direct diffuse 
                half directDiffuse = dot(N, light.direction) * 0.5 + 0.5; //half lambert, to fake grass SSS

                //direct specular
                float directSpecular = saturate(dot(N,H));
                //pow(directSpecular,8)
                directSpecular *= directSpecular;
                directSpecular *= directSpecular;
                directSpecular *= directSpecular;
                //directSpecular *= directSpecular; //enable this line = change to pow(directSpecular,16)

                //add direct directSpecular to result
                directSpecular *= 0.1 * positionOSY;//only apply directSpecular to grass's top area, to simulate grass AO

                half3 lighting = light.color * (light.shadowAttenuation * light.distanceAttenuation);
                half3 result = (albedo * directDiffuse + directSpecular) * lighting;
                return result; 
            }

            Varyings vert(Attributes IN, uint instanceID : SV_InstanceID)
            {
                Varyings OUT;

                InitIndirectDrawArgs(0);
                instanceID = GetIndirectInstanceID(instanceID);
                float3 perGrassPivotPosWS = mul(_GrassLocalToWorld, float4(_AllInstancesTransformBuffer[_VisibleInstanceOnlyTransformIDBuffer[instanceID]],1)).xyz;//we pre-transform to posWS in C# now

                // Stable, independent variation per blade, unrelated to camera angle.
                float3 seed = frac(sin(float3(dot(perGrassPivotPosWS.xz,float2(12.9898,78.233)),
                    dot(perGrassPivotPosWS.xz,float2(39.346,11.135)),
                    dot(perGrassPivotPosWS.xz,float2(73.156,52.235)))) * 43758.5453);
                float perGrassHeight = _BladeHeight * lerp(1-_HeightVariation,1+_HeightVariation,seed.x);
                float2 coverageUV = (perGrassPivotPosWS.xz-_GrassCoverageWorld.xy)*_GrassCoverageWorld.zw;
                float edge = tex2Dlod(_GrassCoverage,float4(coverageUV,0,0)).r;
                float inside = step(0,coverageUV.x)*step(0,coverageUV.y)*step(coverageUV.x,1)*step(coverageUV.y,1);
                float edgeScale = lerp(1,lerp(_EdgeHeightScale,1,smoothstep(0,1,edge))*step(.025,edge)*inside,_UseGrassCoverage);
                perGrassHeight *= edgeScale;
                float bladeWidth = _BladeWidth * lerp(1-_WidthVariation,1+_WidthVariation,seed.y);
                bladeWidth *= sqrt(edgeScale);
                float3 viewWS = GetWorldSpaceViewDir(perGrassPivotPosWS);
                float ViewWSLength = max(.001,length(viewWS));
                float3 viewDirection = viewWS / ViewWSLength;
                float3 cameraTransformRightWS = UNITY_MATRIX_V[0].xyz;
                float3 cameraTransformUpWS = UNITY_MATRIX_V[1].xyz;
                float3 cameraTransformForwardWS = -UNITY_MATRIX_V[2].xyz;
                float overhead = smoothstep(.35,.95,abs(viewDirection.y));
                float topScale = lerp(1,_TopViewScale,overhead);
                float3 side = cross(float3(0,1,0),viewDirection);
                float sideLength = dot(side,side);
                // Stable at a perfectly vertical view: never normalize a zero cross product.
                side = sideLength > .0001 ? side * rsqrt(sideLength) : cameraTransformRightWS;
                float t = IN.positionOS.y;
                float3 growthAxis = lerp(float3(0,1,0),cameraTransformUpWS,overhead*.3);
                float angle = seed.z * 6.2831853;
                float3 curveDirection = float3(cos(angle),0,sin(angle));
                float taper = pow(saturate(1-t),.8);
                float farWidth = min(_BladeWidth*.35,ViewWSLength*.0008)*sqrt(edgeScale);
                float3 positionOS = growthAxis * (t * perGrassHeight * topScale);
                positionOS += curveDirection * (_Curvature * perGrassHeight * t*t * topScale);
                positionOS += side * IN.positionOS.x * (bladeWidth+farWidth) * taper * lerp(1,.6,overhead);
                float3 positionWS = positionOS + perGrassPivotPosWS;

                //wind animation (biilboard Left Right direction only sin wave)            
                float wind = 0;
                wind += (sin(_Time.y * _WindAFrequency + perGrassPivotPosWS.x * _WindATiling.x + perGrassPivotPosWS.z * _WindATiling.y)*_WindAWrap.x+_WindAWrap.y) * _WindAIntensity; //windA
                wind += (sin(_Time.y * _WindBFrequency + perGrassPivotPosWS.x * _WindBTiling.x + perGrassPivotPosWS.z * _WindBTiling.y)*_WindBWrap.x+_WindBWrap.y) * _WindBIntensity; //windB
                wind += (sin(_Time.y * _WindCFrequency + perGrassPivotPosWS.x * _WindCTiling.x + perGrassPivotPosWS.z * _WindCTiling.y)*_WindCWrap.x+_WindCWrap.y) * _WindCIntensity; //windC
                wind *= IN.positionOS.y * IN.positionOS.y * topScale * edgeScale; //wind only affect top region, don't affect root region
                float3 windOffset = side * wind; //swing using billboard left right direction
                positionWS.xyz += windOffset;
                PFE_BendPaintedGrass(positionWS, perGrassPivotPosWS, IN.positionOS.y);
                
                //vertex position logic done, complete posWS -> posCS
                OUT.positionCS = TransformWorldToHClip(positionWS);

                /////////////////////////////////////////////////////////////////////
                //lighting & color
                /////////////////////////////////////////////////////////////////////

                //lighting data
                Light mainLight;
#if _MAIN_LIGHT_SHADOWS
                mainLight = GetMainLight(TransformWorldToShadowCoord(positionWS));
#else
                mainLight = GetMainLight();
#endif
                half3 randomAddToN = (_RandomNormal* sin(perGrassPivotPosWS.x * 82.32523 + perGrassPivotPosWS.z) + wind * -0.25) * cameraTransformRightWS;//random normal per grass 
                //default grass's normal is pointing 100% upward in world space, it is an important but simple grass normal trick
                //-apply random to normal else lighting is too uniform
                //-apply cameraTransformForwardWS to normal because grass is billboard
                half3 N = normalize(half3(0,1,0) + randomAddToN - cameraTransformForwardWS*0.5);

                half3 V = viewWS / ViewWSLength;

                // Separate hashes keep colour independent of blade height, width and bending.
                // Root position makes the choice stable when the camera or wind moves.
                float3 colorSeed = frac(sin(float3(dot(perGrassPivotPosWS.xz,float2(95.357,27.619)),
                    dot(perGrassPivotPosWS.xz,float2(17.783,91.127)),
                    dot(perGrassPivotPosWS.xz,float2(61.913,43.771)))) * 43758.5453);
                half3 bladeTint = lerp(_BaseColor,_TallColor,colorSeed.x);
                half3 randomTint = lerp(half3(1,1,1),half3(lerp(.8,1.12,colorSeed.y),lerp(.9,1.08,colorSeed.z),lerp(.8,1.15,colorSeed.y)),_ColorVariation);
                half3 baseColor = tex2Dlod(_BaseColorTexture, float4(TRANSFORM_TEX(positionWS.xz,_BaseColorTexture),0,0)).rgb * bladeTint * randomTint;//sample mip 0 only
                half3 albedo = lerp(_GroundColor,baseColor, IN.positionOS.y);

                //indirect
                half3 lightingResult = SampleSH(N) * albedo;

                // Indirect draws do not carry a Renderer light-list attenuation flag.
                mainLight.distanceAttenuation = 1;
                //main direct light
                lightingResult += ApplySingleDirectLight(mainLight, N, V, albedo, positionOS.y);

                // Additional lights loop
#if _ADDITIONAL_LIGHTS

                // Returns the amount of lights affecting the object being renderer.
                // These lights are culled per-object in the forward renderer
                int additionalLightsCount = GetAdditionalLightsCount();
                for (int i = 0; i < additionalLightsCount; ++i)
                {
                    // Similar to GetMainLight, but it takes a for-loop index. This figures out the
                    // per-object light index and samples the light buffer accordingly to initialized the
                    // Light struct. If _ADDITIONAL_LIGHT_SHADOWS is defined it will also compute shadows.
                    Light light = GetAdditionalLight(i, positionWS);

                    // Same functions used to shade the main light.
                    lightingResult += ApplySingleDirectLight(light, N, V, albedo, positionOS.y);
                }
#endif

                //fog
                float fogFactor = ComputeFogFactor(OUT.positionCS.z);
                // Mix the pixel color with fogColor. You can optionaly use MixFogColor to override the fogColor
                // with a custom one.
                OUT.color = MixFog(lightingResult, fogFactor);

                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return half4(IN.color,1);
            }
            ENDHLSL
        }

        //copy pass, change LightMode to ShadowCaster will make grass cast shadow
        //copy pass, change LightMode to DepthOnly will make grass render into _CameraDepthTexture
    }
}
