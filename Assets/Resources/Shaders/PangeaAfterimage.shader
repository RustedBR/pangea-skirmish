// Vulto do Dash (2026-12-25): cópia parada do corpo que some. Silhueta cheia, puxada para uma cor clara, com só um resto da
// textura: o fantasma do planejamento (PangeaLowPolyGhost) é feito de borda e, sobre o chão, parecia vidro.
Shader "Pangea/Afterimage"
{
    Properties
    {
        [MainTexture] _BaseMap ("Textura", 2D) = "white" {}
        _Tint ("Cor do vulto", Color) = (0.74,0.87,1,1)
        _Amount ("Quanto da cor", Range(0,1)) = 0.52
        _Alpha ("Opacidade", Range(0,1)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        // A profundidade vem primeiro ("Universal2D" antes de "SRPDefaultUnlit"): o lado de dentro não aparece.
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _Tint;
                half  _Amount;
                half  _Alpha;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half shade : TEXCOORD0; float2 uv : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.shade = 0.55 + 0.45 * saturate(dot(normalize(TransformObjectToWorldNormal(v.normalOS)), normalize(float3(-0.45, 1.0, -0.55))));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * i.shade;
                return half4(lerp(tex, _Tint.rgb * i.shade, _Amount), _Alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
