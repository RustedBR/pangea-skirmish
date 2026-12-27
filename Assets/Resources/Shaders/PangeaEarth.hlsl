// Terra das magias (2026-12-26): areia que gira, chão varrido em espiral, rachaduras e poeira desenhada. Usado pelo Pangea/Fire, na mesma malha.
#ifndef PANGEA_EARTH
#define PANGEA_EARTH

// Faixa de areia soprada: riscos compridos que correm, miolo denso e beirada esfarrapada. dense = quanto cobre; asp = comprimento / largura.
half4 PeGale(float2 p, float seed, float k, float t, float dense, float asp, half3 o, half3 c, float a)
{
    float x = p.x * 0.5 + 0.5, ends = smoothstep(0, 0.22, x) * smoothstep(1, 0.80, x);
    float n = PgFbm(float2(x * asp * 0.55 - t * 3.6 + seed * 5, p.y * 1.5 + seed * 3)), s = PgNoise(float2(x * asp * 0.9 - t * 6.2 + seed * 7, p.y * 7.5 + seed)), g = PgHash(floor(float2(x * asp * 9 - t * 46, p.y * 13 + seed * 31)));
    float v = (1 - abs(p.y)) * ends * (0.75 + 0.45 * dense) - (n - 0.34) * 0.95 - smoothstep(0.45, 1, k) * (0.2 + n);
    half3 col = lerp(o * 0.62, o, smoothstep(0.30, 0.36, s)); col = lerp(col, lerp(o, c, 0.55), smoothstep(0.50, 0.56, s)); col = lerp(col, c, smoothstep(0.70, 0.76, s)); col = lerp(col, c * 1.12, step(0.965, g) * step(0.1, v));
    float al = smoothstep(0, 0.22, v) * lerp(0.42, 0.90, dense) * (0.62 + 0.38 * smoothstep(0.25, 0.55, s)); return half4(col * al * a, al * a);
}

// Chão da tempestade: areia varrida em espiral, mais funda no meio. open = quanto abriu; quadrada nas bordas, como as células da regra.
half4 PeDune(float2 p, float seed, float dry, float t, float open, float asp, half3 o, half3 c, float a)
{
    float2 q = abs(p / max(open, 0.02)) - 0.52; float n = PgFbm(p * asp * 0.9 + seed), d = length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.40 + (n - 0.5) * 0.22; if (d > 0.14) return 0;
    float r = length(p), ang = atan2(p.y, p.x), swirl = ang * 3 / 6.28318 + r * asp * 0.62 - t * 0.55, w = PgNoise(float2(swirl * 2.0 + n * 1.2, r * asp * 1.1 - t * 0.2 + seed)), fine = PgNoise(float2(swirl * 9.0, r * asp * 3.4 + t * 0.4));
    half3 col = lerp(o * 0.58, o * 0.86, smoothstep(0.34, 0.40, w)); col = lerp(col, lerp(o, c, 0.40), smoothstep(0.54, 0.60, w)); col = lerp(col, c, smoothstep(0.76, 0.82, w) * 0.8); col *= 0.90 + 0.20 * fine;
    float al = smoothstep(0.02, -0.16, d) * (0.62 + 0.24 * smoothstep(0.3, 0.7, w)) * (1 - dry); return half4(col * al * a, al * a);
}

// Rachaduras que saem de um ponto: linhas escuras quebradas, com a quina de cá clara. open = até onde chegaram; glow = Mana nas frestas.
half4 PeCrack(float2 p, float seed, float k, float t, float open, float glow, half3 o, half3 c, float a)
{
    float r = length(p), ang = atan2(p.y, p.x) / 6.28318 + 0.5, N = 6, best = 9, side = 0; if (r > 1) return 0;
    for (int i = -1; i <= 1; i++)
    {
        float id = fmod(floor(ang * N) + i + N, N), h = PgHash(float2(id + 0.5, seed)), h2 = PgHash(float2(id + 3.5, seed * 1.9)), at = (id + 0.5 + (h - 0.5) * 0.7) / N - 0.5; float2 d = float2(cos(at * 6.28318), sin(at * 6.28318));
        float al = dot(p, d), L = lerp(0.45, 0.98, h2) * open, jag = (PgNoise(float2(al * 7 + id * 9.1, seed)) - 0.5) * 0.24 * smoothstep(0, 0.3, al) + (PgNoise(float2(al * 21 + id * 3.7, seed)) - 0.5) * 0.06;
        float pe = p.x * d.y - p.y * d.x + jag, w = 0.062 * (1 - al / max(L, 0.05)) + 0.004, m = al > 0 && al < L ? abs(pe) - w : 9; if (m < best) { best = m; side = pe; }
    }
    float core = 0.15 * open - r + (PgNoise(p * 9 + seed) - 0.5) * 0.08; best = min(best, -core);
    float e = 0.012, ln = smoothstep(e, -e, best), lip = smoothstep(0.045, 0.015, best) * step(0, side) * (1 - ln), fade = 1 - smoothstep(0.60, 1, k);
    half3 dark = lerp(half3(0.020, 0.015, 0.012), c, saturate(glow) * (0.65 + 0.35 * sin(t * 9 + r * 14))); float halo = exp2(-max(best, 0) * 34) * glow * 0.55;
    return half4((dark * ln + o * lip * 0.55 + c * halo * (1 - ln)) * a * fade, (ln * 0.92 + lip * 0.55) * a * fade);
}

// Poeira em tufos desenhados: três tons, contorno redondo, some esfarelando.
half4 PeDust(float2 p, float seed, float k, float t, half3 o, half3 c, float a)
{
    float2 q = p * 1.25 + seed * 9.7; float n = PgFbm(q + float2(0, -t * 0.25)), b = PgCells(p * 2.1 + seed * 5, t * 0.5 + seed).x, r = length(p), v = min(1 - r - (n - 0.30) * 0.55 - b * 0.16, (1 - r) * 2.5) - smoothstep(0.35, 1, k) * (0.05 + 0.85 * n);
    half lit = saturate(0.50 + 0.55 * p.y - 0.30 * p.x + (0.45 - b) * 0.55); half3 col = lerp(o * 0.62, o, smoothstep(0.34, 0.40, lit)); col = lerp(col, c, smoothstep(0.62, 0.69, lit));
    float al = smoothstep(0, 0.10, v) * (1 - 0.55 * k); return half4(col * al * a, al * a);
}
#endif
