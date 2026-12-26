// Água desenhada das magias (2026-12-26, escolha do Marcus): faixas de azul bem definidas, borda de espuma branca e respingo com forma. Também a
// lama e os chicotes de Mana. Usado pelo Pangea/Fire: as peças de água e de fogo entram na mesma malha, na ordem certa.
#ifndef PANGEA_WATER
#define PANGEA_WATER

// Espuma: branca na água; na lama, a cor clara dela.
half3 PwFoam(half3 o, half3 c) { return lerp(c, half3(0.94, 0.98, 1), step(o.r, o.b) * 0.80); }
// v = 0 na beirada, 1 no miolo; s = listras que correm; foam = quanto de espuma na borda.
half3 PwBands(float v, float s, float foam, half3 o, half3 c)
{
    float u = v + (s - 0.5) * 0.55;
    half3 col = lerp(o * 0.40, o * 0.78, smoothstep(0.16, 0.20, u));
    col = lerp(col, o, smoothstep(0.34, 0.39, u)); col = lerp(col, lerp(o, c, 0.55), smoothstep(0.56, 0.61, u)); col = lerp(col, c, smoothstep(0.80, 0.85, u));
    float rim = 1 - smoothstep(0.09, 0.14, v - (s - 0.5) * 0.10);
    return lerp(col, PwFoam(o, c), saturate(rim * foam + smoothstep(0.80, 0.84, s) * foam * 0.55 * step(0.2, v)));
}

// Fita de água: x = -1 na cauda, 1 na ponta. heat = espuma; asp = comprimento / largura.
half4 PwStream(float2 p, float seed, float k, float t, float foam, float asp, half3 o, half3 c, float a)
{
    float x = p.x * 0.5 + 0.5, nose = sqrt(saturate((1 - x) * max(6, asp * 0.9))), tail = smoothstep(0, 0.22, x);
    float n = PgFbm(float2(x * asp * 0.9 - t * 6.0 + seed * 5, p.y * 1.1 + seed * 3)), s = PgNoise(float2(x * asp * 1.5 - t * 10.0 + seed * 3, p.y * 3.4 + seed * 9));
    float v = 1 - abs(p.y) / max(nose * lerp(0.30, 1, tail), 0.02) - (n - 0.38) * 0.62 * (1.1 - 0.7 * x) - smoothstep(0.50, 1, k) * (0.25 + 1.2 * n);
    float cut = smoothstep(0, max(fwidth(v) * 1.4, 0.02), v); return half4(PwBands(v, s, foam, o, c) * cut * a, cut * a * 0.96);
}

// Respingo: um borrão só, com braços de comprimentos sorteados que terminam em gota. half_ = 1: coroa em pé, com a base em baixo.
half4 PwSplash(float2 p, float seed, float k, float t, float foam, float half_, half3 o, half3 c, float a)
{
    float2 q = p; if (half_ > 0.5) q = float2(p.x, p.y * 0.5 + 0.5); float r = length(q), N = half_ > 0.5 ? 14 : 15, ang = atan2(q.y, q.x) / 6.28318 + 0.5, id = floor(ang * N);
    float neck = smoothstep(0.30, 0.75, k), v = -1, wob = (PgFbm(q * 3.1 + seed * 5) - 0.5) * 0.16;
    for (int i = -1; i <= 1; i++)
    {
        float n = fmod(id + i + N, N), h1 = PgHash(float2(n + 0.5, seed)), h2 = PgHash(float2(n + 7.5, seed * 1.7)), an = ((n + 0.5 + (h2 - 0.5) * 0.55) / N - 0.5) * 6.28318; float2 d = float2(cos(an), sin(an));
        float L = lerp(0.42, 0.88, h1 * h1 * 0.6 + h1 * 0.4); if (half_ > 0.5) { if (d.y < 0.16) continue; L *= saturate(d.y * 2.2) * (0.62 + 0.38 * d.y); } L = max(L, 0.16);
        float al = dot(q, d), pe = abs(q.x * d.y - q.y * d.x), w = lerp(0.150, 0.030, smoothstep(0.05, L, al)) * lerp(1, 1 - smoothstep(0.45, 1, al / max(L, 0.05)) , neck);
        float stem = min(w - pe, L - al), dr = 0.036 + 0.040 * h2, drop = dr - length(q - d * (L + 0.05 * neck)); v = max(v, max(stem * step(0, al), drop * step(0.08, L)));
    }
    float core = (half_ > 0.5 ? 0.34 - length(q * float2(0.62, 1.25)) : 0.36 - r) + wob; v = max(v, core * (1 - 0.7 * neck)); v += wob * 0.25;
    v = min(v, (r - smoothstep(0.35, 1, k) * (half_ > 0.5 ? 0.85 : 0.95) * (0.75 + wob * 2.5)) * 1.2);      // abre por dentro e some de dentro para fora
    if (half_ > 0.5) v = min(v, (q.y + 0.02 + wob * 0.5) * 1.4);
    float cut = smoothstep(0, max(fwidth(v) * 1.4, 0.006), v), st = PgNoise(float2(atan2(q.y, q.x) * 4.0 + seed, r * 5.0 - t * 2.0)); return half4(PwBands(v * 7.5, st * 0.8 + 0.1, foam, o, c) * cut * a, cut * a * 0.95);
}

// Poça no chão: heat = quanto já abriu; asp = força das ondinhas.
half4 PwPool(float2 p, float seed, float k, float t, float open, float rip, half3 o, half3 c, float a)
{
    float ang = atan2(p.y, p.x), n = PgFbm(p * 1.7 + seed * 5), r = length(p) / max(open, 0.02) * (1.24 + 0.36 * (n - 0.5) + 0.05 * sin(ang * 3 + seed * 9)); if (r > 1.0) return 0;
    float v = 1 - r - smoothstep(0.55, 1, k) * (0.10 + 0.9 * n), s = PgFbm(p * 2.6 + float2(t * 0.35, -t * 0.22) + seed);
    float wave = abs(frac(r * 1.9 - t * 0.8 + (n - 0.5) * 1.9 + (s - 0.5) * 0.8) - 0.5) * 2, ring = smoothstep(0.90, 0.96, wave) * rip * smoothstep(0.02, 0.2, v) * (1 - r * 0.6);
    half3 col = lerp(o * 0.30, o * 0.62, smoothstep(0.44, 0.50, s)); col = lerp(col, lerp(o, c, 0.5), smoothstep(0.62, 0.66, s)); col = lerp(lerp(o * 0.42, o * 0.62, smoothstep(0.40, 0.46, s)), col, saturate(rip * 4));      // sem ondinhas = barro liso col = lerp(col, PwFoam(o, c), max(ring, 1 - smoothstep(0.035, 0.065, v)) * 0.85);
    float cut = smoothstep(0, max(fwidth(v) * 1.5, 0.015), v); float thick = lerp(0.86, lerp(0.46, 0.88, saturate(ring + smoothstep(0.62, 0.66, s) + 1 - smoothstep(0.035, 0.065, v))), saturate(rip * 4)); return half4(col * cut * a * thick, cut * a * thick);      // rasa: vê-se o chão pelo meio
}

// Lama na área da regra (cantos redondos): grossa, com placas que giram devagar e luz molhada. open = quanto abriu; asp = tamanho em corpos.
half4 PwMud(float2 p, float seed, float dry, float t, float open, float asp, half3 o, half3 c, float a)
{
    float2 w = p * asp; float n = PgFbm(w * 0.8 + seed), n2 = PgFbm(w * 2.4 + seed * 3 - t * 0.05);
    float2 q = abs(p / max(open, 0.02)) - 0.46; float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.43 + (n - 0.5) * 0.26 + (n2 - 0.5) * 0.12; if (d > 0.18) return 0;
    float2 flow = float2(PgFbm(w * 0.6 + t * 0.10), PgFbm(w * 0.6 + 9.3 - t * 0.09)) - 0.5; float h = PgFbm(w * 1.05 + flow * 2.8 + seed), h2 = PgFbm(w * 1.05 + flow * 2.8 + seed + float2(0.05, 0.09));
    float lines = abs(frac(h * 5.5 + t * 0.06) - 0.5) * 2, edge = saturate(-d / 0.28);
    half3 col = lerp(o * 0.50, o * 0.85, smoothstep(0.36, 0.40, h)); col = lerp(col, lerp(o, c, 0.16), smoothstep(0.50, 0.54, h)); col = lerp(col, lerp(o, c, 0.42), smoothstep(0.62, 0.65, h));
    col *= lerp(0.72, 1, smoothstep(0.02, 0.10, edge)); col = lerp(col, o * 0.30, smoothstep(0.90, 0.97, lines) * 0.55);
    float wet = smoothstep(0.020, 0.034, h - h2) * smoothstep(0.50, 0.62, PgNoise(w * 3.1 + t * 0.25)) * (1 - dry); col = lerp(col, c, wet * 0.85);
    float rim = exp2(-abs(d + 0.035) * 46); col = lerp(col, c * 0.80, rim * 0.55);
    float damp = smoothstep(0.18, 0.0, d) * 0.55, in_ = smoothstep(0, max(fwidth(d) * 1.5, 0.01), -d);
    return half4(lerp(o * 0.10 * damp, col, in_) * a, lerp(damp, 1, in_) * a);
}

// Bolha meio enterrada: incha, treme e estoura num anel.
half4 PwBubble(float2 p, float seed, float k, float t, half3 o, half3 c, float a)
{
    float pop = smoothstep(0.80, 0.86, k), r = length(p * float2(1, 1.12)) / 0.86; float base = smoothstep(-0.42, -0.36, p.y + 0.06 * p.x * p.x);
    float z = sqrt(saturate(1 - r * r)), lit = saturate(0.55 * p.y - 0.45 * p.x + 0.42 * z + 0.10);
    half3 col = lerp(o * 0.45, o, smoothstep(0.26, 0.32, lit)); col = lerp(col, lerp(o, c, 0.5), smoothstep(0.56, 0.61, lit)); col = lerp(col, half3(1, 1, 1), smoothstep(0.17, 0.12, length(p - float2(-0.30, 0.34))) * 0.9);
    float body = smoothstep(0, 0.05, 1 - r) * base * (1 - pop), rr = lerp(0.86, 1.0, pop), ring = smoothstep(0.10, 0.05, abs(length(p * float2(1, 2.0)) - rr * 0.9)) * pop * (1 - smoothstep(0.9, 1, k));
    return half4(lerp(col, c, ring) * max(body, ring) * a, max(body, ring) * a);
}

// Chicote de Mana: fita luminosa com contas de luz que correm da ponta para a cauda. heat = quanto elas brilham.
half4 PwWhip(float2 p, float seed, float k, float t, float beads, float asp, half3 o, half3 c, float a)
{
    float x = p.x * 0.5 + 0.5, nose = sqrt(saturate((1 - x) * 12)), n = PgFbm(float2(x * asp * 0.7 + t * 3.0 + seed * 5, p.y + seed * 3));
    float v = 1 - abs(p.y) / max(nose * lerp(0.45, 1, smoothstep(0, 0.12, x)), 0.02) - (n - 0.40) * 0.55 - smoothstep(0.55, 1, k) * (0.2 + 1.1 * n);
    float cut = smoothstep(0, max(fwidth(v) * 1.4, 0.02), v), bead = pow(saturate(0.5 + 0.5 * sin((x * asp * 0.55 + t * 2.6 + seed) * 6.2832)), 5) * beads;
    half3 col = lerp(o * 0.55, o, smoothstep(0.14, 0.19, v)); col = lerp(col, lerp(o, c, 0.6), smoothstep(0.44, 0.50, v)); col = lerp(col, half3(1, 1, 1), saturate(bead * smoothstep(0.10, 0.5, v) + smoothstep(0.78, 0.84, v) * 0.6));
    float halo = exp2(-abs(p.y) * 3.2) * (0.20 + 0.55 * bead) * nose * (1 - k); return half4(col * cut * a + o * halo * a * (1 - cut), cut * a * 0.92);
}


// Cruz de cura: braços arredondados, miolo claro e um halo; nasce com um pulinho e some afinando.
half4 PwCross(float2 p, float k, half3 o, half3 c, float a)
{
    float pop = smoothstep(0, 0.12, k) * (1 + 0.25 * exp2(-pow((k - 0.14) * 14, 2))), thin = 1 - 0.6 * smoothstep(0.70, 1, k); p /= max(0.72 * pop, 0.05); float2 q = abs(p);
    float2 b1 = q - float2(0.74, 0.17 * thin), b2 = q - float2(0.17 * thin, 0.74); float d = min(length(max(b1, 0)) + min(max(b1.x, b1.y), 0), length(max(b2, 0)) + min(max(b2.x, b2.y), 0)) - 0.10 * thin;
    float cut = smoothstep(0, max(fwidth(d) * 1.4, 0.02), -d), fade = 1 - smoothstep(0.72, 1, k); half3 col = lerp(o, lerp(c, half3(1, 1, 1), 0.55), smoothstep(0.03, 0.10, -d));
    float halo = exp2(-max(d, 0) * 5.5) * 0.45 * saturate(1.25 - length(p) * 0.72); return half4((col * cut + o * halo * (1 - cut)) * a * fade, cut * a * fade);
}
#endif
