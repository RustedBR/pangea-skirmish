// Punho de magma (2026-12-26): pedra escura rachada com lava por dentro. O desenho sai da posição no próprio modelo, sem textura.
Shader "Pangea/Magma"
{
    Properties
    {
        _Heat ("Calor", Range(0,1)) = 1
        _Clock ("Segundos", Float) = 0
        _Scale ("Tamanho das placas", Float) = 6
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
            #include "PangeaNoise.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Heat, _Clock, _Scale;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 p : TEXCOORD0; float3 n : TEXCOORD1; half3 nv : TEXCOORD2; half lit : TEXCOORD3; float fold : TEXCOORD4; };
            Varyings vert(Attributes v)
            {
                Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.p = v.positionOS.xyz; o.n = v.normalOS; o.fold = v.uv.x; float3 n = normalize(TransformObjectToWorldNormal(v.normalOS));
                o.nv = mul((float3x3)UNITY_MATRIX_V, n); o.lit = 0.5 + 0.5 * saturate(dot(n, normalize(float3(-0.45, 1, -0.55)))); return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float3 p = i.p * _Scale, w = pow(abs(i.n), 4); w /= dot(w, 1);
                float2 q = w.x > w.y && w.x > w.z ? p.yz : w.y > w.z ? p.xz : p.xy;
                float2 wob = float2(PgFbm(q * 0.9), PgFbm(q * 0.9 + 7)) - 0.5, c = PgCells(q * 0.62 + wob * 1.5, _Clock * 0.9), e = PgCells(q * 1.7 + wob, _Clock * 1.4); float n = PgFbm(q * 1.4 - _Clock * 0.8);
                float groove = 1 - smoothstep(0.10, 0.75, i.fold + (n - 0.5) * 0.35);
                float T = max(max(1.12 * groove, 0.80 * (1 - smoothstep(0.02, 0.12, c.y))), 0.36 * (1 - smoothstep(0.02, 0.09, e.y))) + 0.30 * _Heat * smoothstep(0.58, 0.80, n); half rim = pow(1 - saturate(normalize(i.nv).z), 2.2);
                half3 o = half3(1, 0.085, 0.004), h = half3(1, 0.52, 0.07), col = lerp(half3(0.055, 0.020, 0.016) * (0.25 + 2.4 * i.lit * i.lit), o * 0.30, smoothstep(0.08, 0.26, T));
                col = lerp(col, o, smoothstep(0.34, 0.50, T)); col = lerp(col, h, smoothstep(0.72, 0.86, T)); col = lerp(col, half3(1, 0.88, 0.50), smoothstep(1.02, 1.14, T));
                return half4(col + lerp(o, h, 0.3) * rim * 0.95 * _Heat, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
