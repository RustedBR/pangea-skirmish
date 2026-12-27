// Ruído e luz de fogo usados pelos efeitos das magias (2026-12-26). Sem seno no sorteio: igual em celular e computador.
#ifndef PANGEA_NOISE
#define PANGEA_NOISE

float PgHash(float2 p) { float3 q = frac(float3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
float2 PgHash2(float2 p) { float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973)); q += dot(q, q.yzx + 33.33); return frac((q.xx + q.yz) * q.zy); }
float PgNoise(float2 p)
{
    float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    return lerp(lerp(PgHash(i), PgHash(i + float2(1, 0)), f.x), lerp(PgHash(i + float2(0, 1)), PgHash(i + float2(1, 1)), f.x), f.y);
}
float PgFbm(float2 p) { return PgNoise(p) * 0.55 + PgNoise(p * 2.03 + 17.1) * 0.29 + PgNoise(p * 4.1 + 5.7) * 0.16; }
// Placas: x = distância ao centro mais perto, y = distância até a rachadura (0 na rachadura).
float2 PgCells(float2 p, float t)
{
    float2 i = floor(p), f = p - i; float a = 9, b = 9;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 g = float2(x, y), h = PgHash2(i + g); float2 d = g + 0.5 + 0.38 * sin(t + 6.2831 * h) - f; float l = dot(d, d);
            if (l < a) { b = a; a = l; } else if (l < b) b = l;
        }
    a = sqrt(a); b = sqrt(b); return float2(a, b - a);
}
// Rampa de fogo em degraus: borda, meio, miolo e branco. v = 0 na beirada, 1 no miolo.
half3 PgRamp(float v, half3 outer, half3 core)
{
    half3 c = outer * lerp(0.62, 1, smoothstep(0.02, 0.10, v));
    c = lerp(c, lerp(outer, core, 0.48), smoothstep(0.20, 0.25, v));
    c = lerp(c, core, smoothstep(0.42, 0.48, v));
    return lerp(c, lerp(core, half3(1, 1, 1), 0.72), smoothstep(0.70, 0.78, v));
}

// Clarão das magias no cenário e nos corpos. Só desenho; zerado, não muda nada.
float4 _PangeaFirePos;     // mundo; w = raio
half4 _PangeaFireColor;
half3 PgFireLight(float3 ws, half3 n, half3 albedo)
{
    float3 d = _PangeaFirePos.xyz - ws; float len = max(length(d), 0.001);
    half a = saturate(1 - len / max(_PangeaFirePos.w, 0.001)); a *= a;
    return (albedo + 0.03) * _PangeaFireColor.rgb * a * saturate(dot(n, d / len) * 0.65 + 0.35);
}
// Dia e noite da exploração (2026-12-27). O cenário não usa a luz da cena, então o escuro é uma cor que multiplica a cor final,
// e cada jogador leva uma luz quente em volta (tocha). Sem valores (menu, batalha): a = 0 e nada muda.
half4 _PangeaNightTint;     // rgb = cor da hora; a = 1 liga
float4 _PangeaTorch[4];     // mundo; w = raio (0 = apagada)
half4 _PangeaTorchColor;    // rgb = cor; a = força (já pesada pelo escuro)
half3 PgDayNight(half3 c, float3 ws, half3 n)
{
    half3 lit = lerp(c, c * _PangeaNightTint.rgb, _PangeaNightTint.a);
    half glow = 0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        float3 d = _PangeaTorch[k].xyz - ws; float len = max(length(d), 0.001);
        half a = saturate(1 - len / max(_PangeaTorch[k].w, 0.001)); a *= a;
        glow += a * saturate(dot(n, d / len) * 0.5 + 0.5);
    }
    return lerp(lit, c * _PangeaTorchColor.rgb, saturate(glow) * saturate(_PangeaTorchColor.a));
}
#endif
