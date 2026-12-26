// Modelos texturizados do Tripo (personagens e armas) com a mesma luz fixa do Pangea/LowPoly:
// o 2D Renderer da URP não ilumina malhas, então o sombreamento lambert é calculado aqui.
// _Shade dosa a luz por material: textura de cor chapada usa 1; textura que já vem com luz e
// sombra pintadas (Tanque, Arqueira) usa menos, para todos lerem com o mesmo volume.
Shader "Pangea/Textured"
{
    Properties
    {
        [MainTexture] _BaseMap ("Textura", 2D) = "white" {}
        [MainColor] _BaseColor ("Cor", Color) = (1,1,1,1)
        _Tint ("Tint (multiplica)", Color) = (1,1,1,1)
        _Shade ("Força da luz", Range(0,1)) = 1
        // Metal das magias físicas (2026-12-26): 0 = desligado, e o corpo é desenhado como sempre.
        _MetalBody ("Metal no corpo", Range(0,1)) = 0
        _MetalArm ("Metal nas mãos", Range(0,1)) = 0
        _MetalGlow ("Brilho do metal", Range(0,2)) = 0
        _MetalPhase ("Reflexo que corre", Float) = 0
        _MetalColor ("Cor do metal", Color) = (0.08,0.08,0.10,1)
        _MetalRim ("Cor da borda", Color) = (0.8,0.8,0.9,1)
        _MetalFront ("Frente (mundo; w = raio)", Vector) = (0,0,0,1000)
        _HandA ("Mão direita (mundo; w = raio)", Vector) = (0,0,0,0)
        _HandB ("Mão esquerda (mundo; w = raio)", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Tint;
                half  _Shade;
                half  _MetalBody, _MetalArm, _MetalGlow;
                float _MetalPhase;
                half4 _MetalColor, _MetalRim;
                float4 _MetalFront, _HandA, _HandB;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half shade : TEXCOORD1; float3 positionWS : TEXCOORD2; half3 normalVS : TEXCOORD3; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                float3 n = normalize(TransformObjectToWorldNormal(v.normalOS));
                // Mesma luz do Pangea/LowPoly: de cima, vindo da frente-esquerda.
                float3 l = normalize(float3(-0.45, 1.0, -0.55));
                half lit = 0.55 + 0.55 * saturate(dot(n, l));
                o.shade = lerp(1.0, lit, _Shade);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalVS = mul((float3x3)UNITY_MATRIX_V, n);
                return o;
            }

            // Metal polido sem luz de cena: o reflexo sai da direção da superfície em relação à câmera (céu claro em cima,
            // horizonte num risco fino, chão escuro). Cresce a partir de um ponto, com a beirada acesa.
            half3 Metal(half3 c, Varyings i)
            {
                half near = max(saturate((_HandA.w - distance(i.positionWS, _HandA.xyz)) / max(0.4 * _HandA.w, 0.001)),
                                saturate((_HandB.w - distance(i.positionWS, _HandB.xyz)) / max(0.4 * _HandB.w, 0.001)));
                half amount = lerp(_MetalBody, max(_MetalBody, _MetalArm), near);
                float ahead = _MetalFront.w - distance(i.positionWS, _MetalFront.xyz);
                half inside = saturate(ahead / 0.25 + 0.5);
                half edge = saturate(1 - abs(ahead) / 0.28) * step(_MetalFront.w, 900);
                half3 n = normalize(i.normalVS);
                half lum = dot(c, half3(0.30, 0.59, 0.11));
                half y = n.y + 0.22 * n.x;
                half sky = smoothstep(0.35, 0.95, y);
                half band = exp2(-110 * (y - 0.18) * (y - 0.18));
                half spec = pow(saturate(dot(n, normalize(half3(-0.42, 0.60, 0.68)))), 30);
                half rim = pow(1 - saturate(n.z), 3.2);
                // um reflexo que corre pela peça de tempos em tempos
                half run = frac(dot(i.positionWS, float3(0.09, 0.13, 0.05)) - _MetalPhase);
                half glint = exp2(-900 * (run - 0.5) * (run - 0.5)) * amount * amount;
                half3 m = _MetalColor.rgb * (0.30 + 1.3 * lum + 2.2 * sky);
                m += _MetalRim.rgb * (0.55 * rim + 0.38 * band * (0.6 + 0.8 * lum) + 0.55 * glint + _MetalGlow * (0.08 + 0.75 * rim + 0.35 * band));
                m += lerp(_MetalRim.rgb, half3(1, 1, 1), 0.65) * spec * (0.95 + _MetalGlow);
                c = lerp(c, m, amount * inside);
                return c + lerp(_MetalRim.rgb, half3(1, 1, 1), 0.35) * edge * saturate(amount * 1.6) * 0.9;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb * _Tint.rgb;
                c *= i.shade;
                if (_MetalBody + _MetalArm > 0.001) c = Metal(c, i);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
