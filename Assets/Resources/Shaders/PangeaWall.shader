// Blocos da Muralha (2026-12-26): placas de pedra facetada, frestas e runas que acendem em Mana e rachaduras que crescem com o dano.
// Malha de DashFx.Walls.cs. cor = tom, a = quina; uv0 = ponto no bloco + semente; uv1 = x: runa, y: altura no bloco (0 pé, 1 topo), z: Mana na pedra.
Shader "Pangea/Wall"
{
    Properties { _Crack ("Dano", Range(0,1)) = 0 _Glow ("Runas", Range(0,1)) = 0 _Flash ("Golpe", Range(0,1)) = 0 _Mana ("Mana", Color) = (0.3,0.4,1,1) _ManaCore ("Miolo", Color) = (0.8,0.9,1,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PangeaNoise.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Crack, _Glow, _Flash; half4 _Mana, _ManaCore;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float4 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float4 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; float3 positionWS : TEXCOORD2; float3 normalWS : TEXCOORD3; };
            Varyings vert(Attributes v)
            {
                Varyings o; o.positionWS = TransformObjectToWorld(v.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS); o.color = v.color; o.uv0 = v.uv0; o.uv1 = v.uv1; return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS); half lit = saturate(dot(n, normalize(float3(-0.45, 1.0, -0.55))));
                half shade = lerp(lit > 0.70 ? 1.14 : lit > 0.42 ? 0.86 : lit > 0.18 ? 0.66 : 0.48, 0.42 + 0.78 * lit, 0.45);   // três tons, com um pouco do ângulo de cada lasca
                float3 p = i.uv0.xyz; float3 an = abs(n); float2 q = an.y > 0.7 ? p.xz : an.x > an.z ? p.zy : p.xy; q += i.uv0.w * 1.7;
                float g = PgFbm(q * 0.9), grain = PgNoise(q * 5.0);
                half3 c = i.color.rgb * shade * (0.88 + 0.24 * step(0.52, g)) * (0.93 + 0.14 * grain);
                c = lerp(c, c * 1.45 + 0.045, i.color.a * (0.35 + 0.55 * lit));                                    // quinas claras
                c = lerp(c, half3(0.17, 0.12, 0.075) * (0.7 + 0.6 * lit), 0.55 * (1 - smoothstep(0.02, 0.34, i.uv1.y + 0.16 * (g - 0.5))));   // terra no pé
                c = PgDayNight(c, i.positionWS, n);   // escuro da noite (2026-12-27) antes da runa e da Mana, que brilham
                if (i.uv1.x > 0.5) return half4(lerp(c * 0.42, lerp(_Mana.rgb, _ManaCore.rgb, 0.65) * 1.25, saturate(_Glow)), 1);            // runa: entalhe escuro que acende
                // rachaduras: linhas contínuas no bloco inteiro; começam em manchas e se juntam conforme o dano
                float2 w = (an.y > 0.7 ? p.xz : an.x > an.z ? p.zy : p.xy) * 0.62 + 3.7; float ridge = PgCells(w * 1.15 + 0.35 * PgNoise(w * 2.1), 0).y, spot = PgNoise(w * 0.8 + 9.1);
                float wide = (0.022 + 0.055 * _Crack) * (0.45 + 0.9 * PgNoise(w * 3.3)), open = (1 - smoothstep(wide * 0.55, wide, ridge)) * smoothstep(-0.12, 0.10, _Crack * 1.25 - spot) * step(0.001, _Crack);
                c = lerp(c, c * 0.16, open);
                // Mana corre pelas frestas em pedaços, não num contorno liso
                half run = smoothstep(0.30, 0.62, PgNoise(p.xz * 1.3 + p.y * 1.1 + _Time.y * 0.9)), mana = saturate(_Glow * i.color.a * (0.08 + 0.80 * run) + _Flash * open + i.uv1.z * 0.42);
                c += lerp(_Mana.rgb, _ManaCore.rgb, 0.12 + 0.30 * mana * run) * mana * 0.75;
                c += PgFireLight(i.positionWS, n, i.color.rgb * shade); return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
