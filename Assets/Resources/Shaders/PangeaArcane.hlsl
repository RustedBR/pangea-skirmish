// Visão arcana (2026-12-27): o olho de runas. Usado pelo Pangea/Fire, na mesma malha.
#ifndef PANGEA_ARCANE
#define PANGEA_ARCANE

// Olho: duas pálpebras em arco, íris raiada e pupila em estrela. open = quanto abriu; look = para onde olha, empacotado (x em -1..1, y em passos de 4); o = violeta, c = luz.
half4 PyEye(float2 p, float seed, float k, float t, float open, float look, half3 o, half3 c, float a)
{
    float ly = floor(look / 4 + 0.5), lx = look - ly * 4; float2 gaze = float2(lx, ly * 0.25) * float2(0.34, 0.16);
    float x = p.x / 0.92, arc = saturate(1 - x * x), up = 0.62 * pow(arc, 0.80) * open, down = 0.50 * pow(arc, 0.95) * open;
    float lid = p.y > 0 ? up - p.y : down + p.y, w = max(fwidth(p.y) * 1.5, 0.010); float in_ = smoothstep(0, w, lid) * step(abs(x), 1);
    float2 q = p - gaze; float r = length(q), ang = atan2(q.y, q.x);
    float rays = PgNoise(float2(ang * 7 + seed, r * 3 - t * 0.6)) * 0.6 + PgNoise(float2(ang * 17 - seed, r * 6 + t * 0.4)) * 0.4;
    float iris = smoothstep(0.40, 0.385, r), rim = exp2(-abs(r - 0.385) * 46), ring = exp2(-abs(r - 0.27) * 60) * 0.6;
    float2 st = abs(q) * float2(1.55, 0.95); float star = pow(st.x, 0.62) + pow(st.y, 0.62), beat = 0.45 + 0.03 * sin(t * 5), pupil = smoothstep(beat, beat - 0.05, star);
    half3 white = lerp(o * 0.16, o * 0.42, smoothstep(0.75, 0.1, length(p * float2(0.8, 1.3)))) + o * 0.10 * PgFbm(p * 5 + t * 0.2);
    half3 col = lerp(white, lerp(o * 0.55, c, smoothstep(0.30, 0.85, rays) * (0.45 + 0.75 * smoothstep(0.10, 0.34, r))), iris);
    col += (c * rim * 0.9 + c * ring * 0.5) * step(r, 0.46); col = lerp(col, half3(0.020, 0.006, 0.045), pupil * iris); col += half3(1, 1, 1) * smoothstep(0.050, 0.035, length(q - float2(-0.11, 0.13))) * iris;
    col *= lerp(0.55, 1, smoothstep(0, 0.16, lid));      // sombra da pálpebra
    // contorno das pálpebras e cílios de luz
    float edge = exp2(-abs(lid) * 26) * step(abs(x), 1.0) * smoothstep(1.0, 0.86, abs(x)); float corner = exp2(-abs(p.y) * 60) * smoothstep(1.12, 0.92, abs(p.x)) * smoothstep(0.80, 0.95, abs(p.x));
    float lash = p.y > 0 ? smoothstep(0.72, 1.0, sin(p.x * 21 + 1.57)) * exp2(-max(p.y - up, 0) * 9) * step(up, p.y) * smoothstep(0.95, 0.5, abs(x)) * open : 0;
    float glow = exp2(-max(-lid, 0) * 5.5) * (1 - in_) * smoothstep(1.0, 0.55, length(p)) * 0.40;
    float ln = saturate(edge + corner + lash * 0.8), al = in_ * 0.94;
    half3 rgb = col * al + (lerp(o, c, 0.6) * ln * 1.25 + o * glow) * (0.35 + 0.65 * open); return half4(rgb * a, saturate(al + ln * 0.55) * a);
}

float PySeg(float2 p, float2 a, float2 b) { float2 d = b - a; return length(p - a - d * saturate(dot(p - a, d) / max(dot(d, d), 1e-5))); }
// Roda de runas: anéis finos e letras feitas de traços, cada uma diferente. k = quanto já foi escrita, hot = quantas letras (0..1).
half4 PyRunes(float2 p, float seed, float k, float t, float hot, half3 o, half3 c, float a)
{
    float r = length(p), turn = t * 0.22, ang = atan2(p.y, p.x) / 6.2832 + 0.5, wr = max(fwidth(r), 1e-4), draw_ = step(ang, k);
    #define PY_L(d, w) smoothstep((w) + wr * 1.2, (w) - wr * 0.2, d)
    float v = PY_L(abs(r - 0.965), 0.006) + PY_L(abs(r - 0.79), 0.005) * 0.9 + PY_L(abs(r - 0.94), 0.003) * 0.5;
    float n = lerp(14, 26, hot), cell = frac(ang + turn / 6.2832) * n, id = floor(cell); float2 g = float2((frac(cell) - 0.5) * 6.2832 * 0.865 / n, r - 0.865) / 0.062;   // letra em -1..1
    float h1 = PgHash(float2(id, seed)), h2 = PgHash(float2(id + 7.3, seed)), h3 = PgHash(float2(id + 3.1, seed + 5)), sw = 0.10, d = PySeg(g, float2(0, -0.85), float2(0, 0.85));
    if (h1 < 0.7) d = min(d, PySeg(g, float2(0, 0.85), float2(h2 > 0.5 ? 0.6 : -0.6, 0.25))); if (h2 < 0.7) d = min(d, PySeg(g, float2(0, 0.05), float2(h3 > 0.5 ? 0.6 : -0.6, h1 > 0.5 ? 0.6 : -0.55)));
    if (h3 < 0.55) d = min(d, PySeg(g, float2(-0.5, -0.85), float2(0.5, -0.45))); if (h1 > 0.8) d = min(d, abs(length(g - float2(0, 0.3)) - 0.38));
    float gw = max(fwidth(g.y), 1e-3), glyph = smoothstep(sw + gw, sw - gw * 0.3, d); v += glyph * (0.55 + 0.45 * sin(t * 3 + id * 1.7));
    float tick = frac(ang * n * 3 - turn); v += step(tick, 0.16) * PY_L(abs(r - 0.755), 0.018) * 0.55;
    // dentro: dois triângulos finos que giram ao contrário
    float2x2 m = float2x2(cos(turn * 1.6), -sin(turn * 1.6), sin(turn * 1.6), cos(turn * 1.6)); float2 q = mul(m, p); float tri1 = max(dot(q, float2(0, -1)), max(dot(q, float2(0.866, 0.5)), dot(q, float2(-0.866, 0.5)))), tri2 = max(dot(q, float2(0, 1)), max(dot(q, float2(0.866, -0.5)), dot(q, float2(-0.866, -0.5))));
    v += (PY_L(abs(tri1 - 0.365), 0.004) + PY_L(abs(tri2 - 0.365), 0.004) + PY_L(abs(r - 0.36), 0.004)) * 0.7 * step(r, 0.76); v = saturate(v) * draw_;
    float glow = (exp2(-abs(r - 0.865) * 13) * 0.32 + exp2(-abs(ang - k) * 90) * step(k, 0.99) * step(r, 0.99) * 0.7) * smoothstep(1.0, 0.93, r); return half4((lerp(o, c, 0.55) * v * 1.25 + o * glow) * a, saturate(v * 0.75 + glow * 0.25) * a);
}

// Fio do fantasma: o caminho no chão ou a linha até o alvo. Traço fino e firme, com contas de luz que correm no sentido da ação.
half4 PyThread(float2 p, float seed, float k, float t, float hot, float asp, half3 o, half3 c, float a)
{
    float x = p.x * 0.5 + 0.5, u = x * asp, y = abs(p.y), core = smoothstep(0.30, 0.16, y), halo = exp2(-y * 5) * 0.28, dash = smoothstep(0.30, 0.38, abs(frac(u * 0.115 - t * 0.55) - 0.5) + 0.12);
    float bx = (frac(u * 0.045 - t * 0.42) - 0.5) / 0.045, bead = smoothstep(0.85, 0.25, length(float2(bx * 0.45, p.y))), ends = smoothstep(0, 0.02, x) * smoothstep(1, 0.985, x);
    float v = saturate(core * lerp(0.35, 1, dash) + bead) * ends; return half4((lerp(o, c, saturate(bead * 0.9 + core * dash * 0.15)) * v + o * halo * ends) * a, saturate(v * 0.85 + halo * 0.2 * ends) * a);
}
#endif
