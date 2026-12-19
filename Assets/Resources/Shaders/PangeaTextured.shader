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
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half shade : TEXCOORD1; };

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
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb * _Tint.rgb;
                return half4(c * i.shade, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
