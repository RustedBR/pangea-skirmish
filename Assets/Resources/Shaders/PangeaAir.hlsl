// Ar das magias (2026-12-26): fita de vento desenhada, folha, pétala, pena de luz e o ar que treme. Usado pelo Pangea/Fire, na mesma malha.
#ifndef PANGEA_AIR
#define PANGEA_AIR

// Fita de vento: traço branco de pincel, ponta redonda, cauda que afina e um sulco azulado por dentro. rough = quanto a beirada balança; asp = comprimento / largura.
half4 PaWind(float2 p, float seed, float k, float t, float rough, float asp, half3 o, half3 c, float a)
{
    float x = p.x * 0.5 + 0.5, w = min(1, pow(saturate(x / 0.62), 0.75)) * min(1, sqrt(saturate((1 - x) * asp * 0.9)));
    float n = PgNoise(float2(x * asp * 0.45 - t * 2.4 + seed * 7, seed * 3.1)), v = 1 - abs(p.y + (n - 0.5) * 0.35 * rough) / max(w, 0.02);
    float groove = smoothstep(0.16, 0.06, abs(p.y - 0.22 * sin(x * 5 + seed * 9))) * smoothstep(0.06, 0.22, x) * smoothstep(0.86, 0.62, x) * step(0.35, PgNoise(float2(x * 4 + seed, seed)));
    half3 col = lerp(o, c, smoothstep(0.10, 0.20, v)); col = lerp(col, lerp(o, c, 0.35), groove * 0.85);
    return half4(col, 1) * (Cut(v) * a * (1 - smoothstep(0.55, 1, k)));
}

// Folha (petal = 0) ou pétala (petal = 1): metade clara e metade na sombra, nervura no meio.
half4 PaLeaf(float2 p, float seed, float petal, half3 o, half3 c, float a)
{
    float y = p.y * 0.5 + 0.5, bend = 0.10 * sin(p.y * 2.2 + seed); p.x += bend;
    float leaf = 0.60 * pow(saturate(sin(3.14159 * saturate(y))), 0.85) * (1.15 - 0.55 * y), bud = 0.80 * sqrt(saturate(1 - pow(p.y * 0.95 - 0.12, 2))) * smoothstep(-0.02, 0.45, y);
    float v = 1 - abs(p.x) / max(lerp(leaf, bud, petal), 0.02) - petal * 0.9 * smoothstep(0.34, 0, abs(p.x)) * smoothstep(0.72, 1.0, y);
    half3 col = lerp(o * 0.70, o, smoothstep(-0.03, 0.03, p.x)); col = lerp(col, c, (1 - petal) * smoothstep(0.055, 0.025, abs(p.x)) * step(y, 0.92)); col = lerp(col, c, petal * smoothstep(0.55, 0.15, y));
    return half4(col, 1) * (Cut(v) * a);
}

// Pena de luz: haste curva, barbas com falhas, meio soma luz e meio cobre; some se desfazendo da ponta para o pé.
half4 PaFeather(float2 p, float seed, float k, float t, half3 o, half3 c, float a)
{
    p.x += 0.16 * p.y * p.y - 0.06; float y = p.y * 0.5 + 0.5, s = p.x < 0 ? -1 : 1, w = 0.36 * pow(saturate((1 - y) * 1.7), 0.5) * smoothstep(0.10, 0.34, y) * (s < 0 ? 0.72 : 1);
    float barb = PgNoise(float2(y * 15 - abs(p.x) * 11 + seed * 5, seed + s * 3)), v = 1 - abs(p.x) / max(w, 0.02) - smoothstep(0.70, 0.86, barb) * 0.75 - smoothstep(0.45, 1, k) * (0.2 + 1.3 * PgFbm(p * 3 + seed));
    float shaft = smoothstep(0.045, 0.018, abs(p.x)) * step(y, 0.93) * (1 - smoothstep(0.55, 0.9, k)), al = max(Cut(v) * 0.92, shaft);
    half3 col = lerp(o, c, saturate(0.35 + 0.9 * v)); col = lerp(col, half3(1, 1, 1), shaft * 0.8); float halo = exp2(-dot(p * float2(2.6, 1.1), p * float2(2.6, 1.1)) * 2.2) * (1 - k) * 0.35;
    return half4((col * al * 1.15 + o * halo) * a, al * 0.80 * a);
}

// Ar que treme: riscos claros e escuros que correm, como vidro. ring > 0 = anel de choque nesse raio; ring = 0 = disco.
half4 PaWarp(float2 p, float seed, float k, float t, float ring, half3 o, half3 c, float a)
{
    float r = length(p); if (r > 1) return 0; float2 q = p * 3.1 + seed * 7; q.y -= t * 0.9;
    float n = PgFbm(q), m = PgFbm(q + float2(0.10, 0.16)), d = (m - n) * 7;
    if (ring > 0) { float b = (r - ring + (n - 0.5) * 0.05) / 0.085; d = d * 0.45 * exp2(-b * b * 0.8) + (b > 0 ? 1.5 * exp2(-b * b * 1.6) : -0.9 * exp2(-b * b * 1.2)); d *= smoothstep(1, 0.92, r); }
    else d *= smoothstep(1, 0.45, r);
    float fade = a * (1 - k); return half4(c * saturate(d) * 0.55 * fade, saturate(-d) * 0.30 * fade + saturate(d) * 0.18 * fade);
}
#endif
