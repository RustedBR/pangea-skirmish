// Terreno em malha por chunk (2026-11-29): substitui um bloco + sprite de grade + sprite de destaque
// por sub-tile. Cor por vértice (topo/lado do terreno), mesmo sombreamento lambert fixo do
// Pangea/LowPoly, e no TOPO desenha a grade e os destaques a partir da coordenada lógica da célula:
//   uv0 = coordenada lógica contínua (célula x,y ocupa [x,x+1]×[y,y+1]); uv1.x = 1 no topo, 0 na lateral.
//   _HighlightTex: 1 pixel por célula (rgb = cor, a = intensidade); _GridSize = (largura, altura).
//   uv1.y = slot do _TileAtlas (atlas 8×4; −1 = cor lisa; + 32 × orientação no topo). Topo: tile inteiro na célula. Lateral: uv0 = (posição ao
//   longo da borda em células, profundidade em mundo) na faixa de terra da linha de baixo (2026-12-19).
Shader "Pangea/TerrainChunk"
{
    Properties
    {
        _HighlightTex ("Destaques (1 px por célula)", 2D) = "black" {}
        _TileAtlas ("Atlas de tiles (8×4)", 2D) = "white" {}
        _SideDepth ("Profundidade da faixa de terra (mundo)", Float) = 1.6
        _GridSize ("Tamanho do grid", Vector) = (1,1,0,0)
        _LineColor ("Cor da grade", Color) = (1,1,1,0.25)
        _LineWidth ("Espessura da grade (fração da célula)", Float) = 0.035
        _BorderColor ("Contorno do destaque", Color) = (0.42,0.58,1,1)
        _BorderWidth ("Espessura do contorno (fração da célula)", Float) = 0.09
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

            TEXTURE2D(_HighlightTex);
            SAMPLER(sampler_point_clamp);
            TEXTURE2D(_TileAtlas);
            SAMPLER(sampler_linear_clamp);

            CBUFFER_START(UnityPerMaterial)
                float4 _HighlightTex_ST;
                float4 _GridSize;
                half4  _LineColor;
                float  _LineWidth;
                half4  _BorderColor;
                float  _BorderWidth;
                float4 _TileAtlas_ST;
                float  _SideDepth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4  color      : COLOR;
                float2 cell       : TEXCOORD0;
                float  isTop      : TEXCOORD1;
                float  slot       : TEXCOORD2;
                float3 positionWS : TEXCOORD3;
                half3  normalWS   : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                float3 n = normalize(TransformObjectToWorldNormal(v.normalOS));
                float3 l = normalize(float3(-0.45, 1.0, -0.55));   // mesma luz fixa do Pangea/LowPoly
                half shade = 0.50 + 0.50 * saturate(dot(n, l));
                o.color = half4(v.color.rgb * shade, 1);
                o.cell = v.uv0;
                o.isTop = v.uv1.x;
                o.slot = v.uv1.y;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalWS = n;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 col = i.color.rgb;
                float slot = round(i.slot);
                if (slot >= 0)
                {
                    float2 uvA;
                    if (i.isTop > 0.5)
                    {
                        // Tile inteiro na célula (borda recuada meio texel para não pegar o vizinho do atlas).
                        float2 f = clamp(i.cell - floor(i.cell), 0.004, 0.996);
                        // slot = tile + 32 × orientação: giro de 90° (bits 0–1) e espelho (bit 2), sorteados por célula.
                        float orient = floor(slot / 32);
                        slot -= orient * 32;
                        if (orient >= 4) { f.x = 1 - f.x; orient -= 4; }
                        if (orient >= 2) { f = 1 - f; orient -= 2; }
                        if (orient >= 1) f = float2(f.y, 1 - f.x);
                        float colI = fmod(slot, 8), rowI = floor(slot / 8);
                        uvA = float2((colI + f.x) * 0.125, 1 - (rowI + 1 - f.y) * 0.25);
                    }
                    else
                    {
                        // Faixa de terra: repete a cada 4 células ao longo da borda; profundidade presa à altura da faixa.
                        float u = frac(i.cell.x * 0.125);
                        // Parede alta: a faixa se repete espelhada (vai e volta) em vez de esticar a última linha.
                        float d = 1 - abs(frac(i.cell.y / (2 * _SideDepth)) * 2 - 1);
                        uvA = float2(u, clamp(0.25 - d * 0.25, 0.003, 0.247));
                    }
                    col *= SAMPLE_TEXTURE2D(_TileAtlas, sampler_linear_clamp, uvA).rgb;
                }
                if (i.isTop > 0.5)
                {
                    float2 cellId = floor(i.cell);
                    float2 f = i.cell - cellId;
                    float edge = min(min(f.x, 1 - f.x), min(f.y, 1 - f.y));
                    float aa = max(fwidth(edge), 1e-4);

                    half4 hl = SAMPLE_TEXTURE2D(_HighlightTex, sampler_point_clamp, (cellId + 0.5) / _GridSize.xy);
                    if (hl.a > 0.004)
                    {
                        col = lerp(col, hl.rgb, hl.a);
                        float border = 1 - smoothstep(_BorderWidth, _BorderWidth + aa, edge);
                        col = lerp(col, _BorderColor.rgb, border * _BorderColor.a);
                    }

                    float gridLine = 1 - smoothstep(_LineWidth, _LineWidth + aa, edge);
                    col = lerp(col, _LineColor.rgb, gridLine * _LineColor.a);
                }
                return half4(PgDayNight(col, i.positionWS, i.normalWS) + PgFireLight(i.positionWS, i.normalWS, col), 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
