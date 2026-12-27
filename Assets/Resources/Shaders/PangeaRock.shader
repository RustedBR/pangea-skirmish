// Pedras facetadas das magias de terra (2026-12-26): cada face com o seu tom, quinas claras e, se a pedra tem Mana, frestas que brilham.
// Malha única feita por DashFx.Rocks.cs. uv0 = coordenadas da face (quinas); uv1 = ponto na pedra + semente; cor = tom; uv2 = brilho (rgb) e força.
Shader "Pangea/Rock"
{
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
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float3 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float3 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; float3 positionWS : TEXCOORD3; float3 normalWS : TEXCOORD4; };
            Varyings vert(Attributes v) { Varyings o; o.positionWS = TransformObjectToWorld(v.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS); o.normalWS = TransformObjectToWorldNormal(v.normalOS); o.color = v.color; o.uv0 = v.uv0; o.uv1 = v.uv1; o.uv2 = v.uv2; return o; }
            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS); half lit = saturate(dot(n, normalize(float3(-0.45, 1.0, -0.55)))), shade = lit > 0.66 ? 1.12 : lit > 0.34 ? 0.84 : lit > 0.10 ? 0.62 : 0.44;      // três tons por face, como a pedra do cenário
                float g = PgFbm(i.uv1.xy * 3.1 + i.uv1.z * 2.3 + i.uv1.w * 7), grain = PgNoise(i.uv1.yz * 9 + i.uv1.xw * 4); half3 c = i.color.rgb * shade * (0.90 + 0.22 * step(0.52, g)) * (0.94 + 0.12 * grain); c = PgDayNight(c, i.positionWS, n);   // escuro da noite antes do brilho da Mana
                float e = min(i.uv0.x, min(i.uv0.y, i.uv0.z)), w = max(fwidth(e), 0.004); half edge = (1 - smoothstep(0.030, 0.030 + w * 1.5, e)) * saturate(1.25 - w * 6);      // só acende com Mana; pedra miúda na tela fica sem quina
                half p = i.uv2.w; if (p > 0.001)
                {   // Mana: as quinas e uma veia acendem
                    float v = abs(PgFbm(i.uv1.xy * 2.4 + i.uv1.zw * 1.7 + 3) * 2 - 1); half vein = 1 - smoothstep(0.03, 0.11, v), rim = pow(1 - saturate(abs(dot(n, normalize(_WorldSpaceCameraPos - i.positionWS)))), 2);
                    c = lerp(c, i.uv2.rgb * 0.55, 0.30 * p); c += i.uv2.rgb * (edge * 1.3 + vein * 1.5 + 0.35 * rim) * p;
                }
                c += PgFireLight(i.positionWS, n, i.color.rgb * shade); return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
