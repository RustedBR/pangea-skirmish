// Fantasma do plano (Visão arcana, 2026-12-27): corpo violeta translúcido com o contorno na cor do time. Faixas de luz sobem por ele, aparece e some de baixo para
// cima e, na dúvida da fera, treme em fatias. O corpo (SRPDefaultUnlit, que o renderizador 2D desenha primeiro) grava a
// profundidade; depois uma casca virada do avesso (Universal2D) só aparece na silhueta.
Shader "Pangea/PlanGhost"
{
    Properties
    {
        [MainTexture] _BaseMap ("Textura", 2D) = "white" {}
        _Tint ("Violeta", Color) = (0.50,0.30,1,1)
        _Rim ("Contorno do time", Color) = (1,0.35,0.35,1)
        _Alpha ("Opacidade", Range(0,1)) = 0.5
        _Edge ("Força do contorno", Range(0,1)) = 1
        _Show ("Quanto já apareceu", Range(0,1)) = 1
        _Shake ("Dúvida", Range(0,1)) = 0
        _Foot ("Pé e altura", Vector) = (0,3,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST; half4 _Tint, _Rim; float4 _Foot; half _Alpha, _Edge, _Show, _Shake;
        CBUFFER_END
        float H1(float n) { return frac(sin(n * 91.3458) * 47453.5453); }
        float3 Trembles(float3 w)
        {   // fatias do corpo que escorregam de lado, sorteadas várias vezes por segundo
            float band = floor(w.y * 3.2), beat = floor(_Time.y * 14), s = H1(band + beat * 7.1) - 0.5, on = step(0.55, H1(band * 3.7 + beat));
            w += UNITY_MATRIX_V[0].xyz * (s * on * 0.55 + sin(_Time.y * 23 + w.y * 6) * 0.06) * _Shake; return w;
        }
        float Up(float3 w) { return saturate((w.y - _Foot.x) / max(_Foot.y, 0.1)); }
        float Hidden(float3 w) { return _Show * 1.12 - Up(w); }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On ZTest LEqual Blend One OneMinusSrcAlpha Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float3 w : TEXCOORD0; float3 n : TEXCOORD1; float2 uv : TEXCOORD2; float hid : TEXCOORD3; };
            V vert(A v) { V o; float3 w = TransformObjectToWorld(v.p.xyz); o.hid = Hidden(w); o.w = w; o.n = TransformObjectToWorldNormal(v.n); o.uv = TRANSFORM_TEX(v.uv, _BaseMap); o.cs = TransformWorldToHClip(Trembles(w)); return o; }
            half4 frag(V i) : SV_Target
            {
                clip(i.hid); half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb; half lum = dot(tex, half3(0.35, 0.5, 0.15)), shade = 0.70 + 0.30 * saturate(dot(normalize(i.n), normalize(float3(-0.45, 1.0, -0.55)))), y = Up(i.w);
                half band = smoothstep(0.92, 1.0, sin(i.w.y * 6.5 - _Time.y * 3.0)), front = smoothstep(0.10, 0.0, i.hid) * step(_Show, 0.999);
                half3 c = _Tint.rgb * (0.42 + 1.10 * lum) * shade; c = lerp(c, _Tint.rgb * 1.25 + 0.10, 0.45 * y) + _Tint.rgb * band * 0.35 + (_Tint.rgb * 0.8 + 0.35) * front;
                half a = saturate(_Alpha * (0.62 + 0.38 * y + 0.15 * band) + front * 0.5 * _Alpha); return half4(c * a, a);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            ZWrite Off ZTest LEqual Blend One OneMinusSrcAlpha Cull Front
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 p : POSITION; float3 n : NORMAL; };
            struct V { float4 cs : SV_POSITION; float hid : TEXCOORD0; };
            V vert(A v)
            {
                V o; float3 w = TransformObjectToWorld(v.p.xyz); o.hid = Hidden(w); o.cs = TransformWorldToHClip(Trembles(w) - UNITY_MATRIX_V[2].xyz * 0.9); float2 n = mul((float3x3)UNITY_MATRIX_VP, TransformObjectToWorldNormal(v.n)).xy; n.x *= _ScreenParams.x / _ScreenParams.y;
                n = n / max(length(n), 1e-4); n.x *= _ScreenParams.y / _ScreenParams.x; o.cs.xy += n * 0.0062 * o.cs.w; return o;   // espessura em fração da altura da tela; recuada no fundo, some nas dobras de dentro (pelo, roupa)
            }
            half4 frag(V i) : SV_Target { clip(i.hid); half a = saturate(_Alpha * 1.5) * _Edge; clip(a - 0.01); return half4(_Rim.rgb * 1.1 * a, a); }
            ENDHLSL
        }
    }
    Fallback Off
}
