// Adapted from ColinLeung-NiloCat's MIT-licensed instanced grass technique.
Shader "PFE/Fourrure/PoilsIndirects"
{
    Properties
    {
        _RootColor("Couleur racine", Color) = (.24,.13,.06,1)
        _TipColor("Couleur pointe", Color) = (.65,.44,.22,1)
        _FurLength("Longueur des poils (metres)", Range(.005,.2)) = .055
        _FurWidth("Largeur des poils (metres)", Range(.0003,.006)) = .0015
        _LengthVariation("Variation de longueur", Range(0,1)) = .35
        _Groom("Inclinaison des poils", Range(0,1)) = .3
        _Droop("Retombee", Range(0,1)) = .25
        _WindStrength("Mouvement du vent", Range(0,.5)) = .05
        _WindSpeed("Vitesse du vent", Range(0,8)) = 1.5
        _RootShade("Ombre aux racines", Range(0,1)) = .4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="AlphaTest" }
        Pass
        {
            Name "FurForward"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off ZWrite On AlphaToMask On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
            #include "UnityIndirect.cginc"
            struct SurfaceVertex { float3 position; float3 normal; };
            struct StrandRoot { uint a; uint b; uint c; float3 barycentric; float2 random; };
            StructuredBuffer<SurfaceVertex> _FurVertices;
            StructuredBuffer<StrandRoot> _FurRoots;
            float4x4 _FurLocalToWorld;
            float4x4 _FurNormalMatrix;
            CBUFFER_START(UnityPerMaterial)
                half4 _RootColor, _TipColor;
                float _FurLength, _FurWidth, _LengthVariation, _Groom, _Droop;
                float _WindStrength, _WindSpeed, _RootShade;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; uint instanceID : SV_InstanceID; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half3 color : TEXCOORD2; half2 strandUV : TEXCOORD3; half fog : TEXCOORD4; };
            Varyings Vert(Attributes v)
            {
                InitIndirectDrawArgs(0);
                uint id = GetIndirectInstanceID(v.instanceID);
                StrandRoot root = _FurRoots[id];
                SurfaceVertex a = _FurVertices[root.a], b = _FurVertices[root.b], c = _FurVertices[root.c];
                float3 local = a.position * root.barycentric.x + b.position * root.barycentric.y + c.position * root.barycentric.z;
                float3 normal = a.normal * root.barycentric.x + b.normal * root.barycentric.y + c.normal * root.barycentric.z;
                float3 n = normalize(mul((float3x3)_FurNormalMatrix, normal));
                float3 origin = mul(_FurLocalToWorld, float4(local,1)).xyz + n * .0005;
                float3 tangent = normalize(cross(abs(n.y) < .95 ? float3(0,1,0) : float3(1,0,0), n));
                float3 bitangent = cross(n,tangent);
                float angle = root.random.x * 6.2831853;
                float3 lean = tangent * cos(angle) + bitangent * sin(angle);
                float3 view = GetWorldSpaceNormalizeViewDir(origin);
                float3 side = cross(n, view);
                side = dot(side,side) > .0001 ? normalize(side) : tangent;
                float t = v.positionOS.y;
                float length = _FurLength * lerp(1, lerp(.5,1.5,root.random.y), _LengthVariation);
                float wave = sin(_Time.y * _WindSpeed + dot(origin,float3(3.7,2.1,4.3)) + angle);
                float3 bend = lean * _Groom + float3(0,-_Droop,0) + tangent * wave * _WindStrength;
                float3 position = origin + n * t * length + bend * t * t * length;
                position += side * v.positionOS.x * _FurWidth * (1 - t) * lerp(.7,1.3,root.random.y);
                Varyings o;
                o.positionCS = TransformWorldToHClip(position); o.positionWS = position; o.normalWS = n;
                o.color = lerp(_RootColor.rgb,_TipColor.rgb,sqrt(t)) * lerp(.85,1.15,root.random.x);
                o.strandUV = half2(v.positionOS.x + .5,t); o.fog = ComputeFogFactor(o.positionCS.z); return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half coverage = saturate((1 - abs(i.strandUV.x * 2 - 1)) * 6);
                clip(coverage - .1);
                half3 n = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half diffuse = saturate(dot(n, light.direction) * .6 + .4);
                half shadow = lerp(.45,1,light.shadowAttenuation);
                half occlusion = lerp(1-_RootShade,1,i.strandUV.y);
                half3 color = i.color * (max(SampleSH(n),half3(.08,.08,.08)) + light.color * diffuse * shadow) * occlusion;
                color = MixFog(color, i.fog);
                return half4(color, coverage);
            }
            ENDHLSL
        }
    }
}
