// Magma qui coule, uniquement sur les zones d'une certaine couleur de la texture (ex. l'orange de la bouche).
// Matériau AJOUTÉ par-dessus le matériau d'origine (additif, HDR -> bloom) : le modèle et son shader ne sont pas modifiés.
// Masque : soit par COULEUR (teinte / saturation / valeur de la texture d'origine), soit par une texture de masque (canal R).
// La texture d'origine (_BaseMap) et sa tuile (_BaseMap_ST) sont copiées par MagmaFxController (MaterialPropertyBlock par emplacement).
Shader "MagmaFx/MagmaOverlay"
{
    Properties
    {
        _BaseMap ("Texture d'origine (script)", 2D) = "white" {}
        _MaskMap ("Masque (canal R, optionnel)", 2D) = "white" {}
        _MaskMode ("Mode masque (0 = couleur, 1 = texture)", Range(0, 1)) = 0
        _KeyHue ("Teinte clé (0..1)", Range(0, 1)) = 0.065
        _HueRange ("Tolérance de teinte", Range(0.005, 0.5)) = 0.07
        _SatMin ("Saturation minimale", Range(0, 1)) = 0.30
        _ValMin ("Luminosité minimale", Range(0, 1)) = 0.12
        _Soft ("Douceur du masque", Range(0.005, 0.3)) = 0.06

        [HDR] _ColHot ("Magma chaud (HDR)", Color) = (1.0, 0.92, 0.55, 1)
        [HDR] _ColMid ("Magma moyen (HDR)", Color) = (1.0, 0.42, 0.04, 1)
        [HDR] _ColDeep ("Magma sombre (HDR)", Color) = (0.55, 0.07, 0.0, 1)
        _Intensity ("Intensité (HDR)", Range(0, 6)) = 0.9
        _Scale ("Échelle du motif", Range(1, 30)) = 7
        _FlowSpeed ("Vitesse d'écoulement", Range(0, 2)) = 0.25
        _Crust ("Croûte sombre", Range(0, 1)) = 0.55
        _VeinSharp ("Finesse des fissures", Range(1, 12)) = 5

        _Heat ("Chaleur (script)", Range(0, 1)) = 1
        _Flare ("Éclat (script)", Range(0, 1)) = 0
        _DebugMask ("Afficher le masque", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "MagmaOverlay"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _MaskMap_ST;
                float  _MaskMode;
                float  _KeyHue;
                float  _HueRange;
                float  _SatMin;
                float  _ValMin;
                float  _Soft;
                float4 _ColHot;
                float4 _ColMid;
                float4 _ColDeep;
                float  _Intensity;
                float  _Scale;
                float  _FlowSpeed;
                float  _Crust;
                float  _VeinSharp;
                float  _Heat;
                float  _Flare;
                float  _DebugMask;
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

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float VNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                            lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    v += a * VNoise(p);
                    p = p * 2.03 + 17.1;
                    a *= 0.5;
                }
                return v;
            }

            float3 RgbToHsv(float3 c)
            {
                float4 K = float4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
                float4 p = lerp(float4(c.bg, K.wz), float4(c.gb, K.xy), step(c.b, c.g));
                float4 q = lerp(float4(p.xyw, c.r), float4(c.r, p.yzx), step(p.x, c.r));
                float d = q.x - min(q.w, q.y);
                float e = 1.0e-4;
                return float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
            }

            // Masque 0..1 : où le magma doit apparaître.
            float ComputeMask(float2 uv)
            {
                float byColor;
                {
                    float3 rgb = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                    float3 hsv = RgbToHsv(pow(max(rgb, 1.0e-4), 1.0 / 2.2));       // valeurs "sRGB" : les seuils se règlent comme dans l'éditeur de couleur
                    float dh = abs(hsv.x - _KeyHue);
                    dh = min(dh, 1.0 - dh);                                         // la teinte tourne en rond (rouge = 0 = 1)
                    float hueMask = 1.0 - smoothstep(_HueRange, _HueRange + _Soft, dh);
                    float satMask = smoothstep(_SatMin - _Soft, _SatMin, hsv.y);
                    float valMask = smoothstep(_ValMin - _Soft, _ValMin, hsv.z);
                    byColor = hueMask * satMask * valMask;
                }
                float byTexture = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uv * _MaskMap_ST.xy + _MaskMap_ST.zw).r;
                return lerp(byColor, byTexture, _MaskMode);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                float mask = ComputeMask(uv);
                if (_DebugMask > 0.5) return half4(mask.xxx, 1.0);
                if (mask < 0.01 || _Heat <= 0.001) return half4(0, 0, 0, 1);       // hors masque : aucun calcul de bruit

                float t = _Time.y * _FlowSpeed;
                float2 p = uv * _Scale;

                // Écoulement : bruit déformé par un autre bruit qui défile (le magma "coule" lentement vers le bas).
                float2 warp = float2(Fbm(p + float2(t, 0.0)), Fbm(p + float2(0.0, -t) + 5.2));
                float flow = Fbm(p + warp * 1.8 + float2(0.0, -t * 0.5));

                // Fissures lumineuses : crêtes fines d'un bruit (1 - |2n - 1|), affinées par une puissance.
                float ridge = 1.0 - abs(Fbm(p * 1.7 + warp * 2.0 + t * 0.3) * 2.0 - 1.0);
                float veins = pow(saturate(ridge), _VeinSharp);

                // Croûte : plaques sombres qui laissent passer la lumière par les fissures.
                float plates = smoothstep(0.35, 0.65, Fbm(p * 0.8 - warp));
                float crust = plates * _Crust * (1.0 - veins);

                float pulse = 0.85 + 0.15 * sin(_Time.y * 2.6 + flow * 6.0);
                float glow = saturate((flow * 0.9 + veins * 0.8) * (1.0 - crust) * pulse + _Flare * 0.5);

                float3 color = lerp(_ColDeep.rgb, _ColMid.rgb, smoothstep(0.0, 0.55, glow));
                color = lerp(color, _ColHot.rgb, smoothstep(0.55, 1.0, glow));
                float3 emission = color * (0.25 + glow) * _Intensity * (1.0 + _Flare * 1.5);
                return half4(emission * (mask * _Heat), 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
