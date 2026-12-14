// Desenho no chão do planejamento (redesenho 2026-12-13): preenchimento e contorno translúcidos sobre o topo
// do terreno (GroundOverlay). Cor por vértice (já em linear); uv0.x = coordenada lógica ao longo da aresta e
// uv1.x = 1 liga o tracejado, com período em células (_DashPeriod).
Shader "Pangea/GroundOverlay"
{
    Properties
    {
        _DashPeriod ("Período do tracejado (células)", Float) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _DashPeriod;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4  color      : COLOR;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float  along      : TEXCOORD0;
                float  dashed     : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.along = v.uv0.x;
                o.dashed = v.uv1.x;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (i.dashed > 0.5) clip(0.5 - frac(i.along / max(_DashPeriod, 0.01)));
                return i.color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
