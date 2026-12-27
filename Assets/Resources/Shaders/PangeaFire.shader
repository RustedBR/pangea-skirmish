// Efeitos das magias de fogo e de água (2026-12-26; a água está em PangeaWater.hlsl, a terra em PangeaEarth.hlsl e o ar em PangeaAir.hlsl): labareda, bola de fogo, fumaça, clarão, círculo mágico, lava, rastro, gota, fuligem,
// casca da explosão, lança e faísca, todos num sombreador só e numa malha só (DashFx.Fire.cs). O desenho sai de ruído, sem textura.
// uv0 = (x, y de -1 a 1; tipo; semente)  uv1 = (vida 0..1; segundos; calor; proporção)  uv2 = (cor do miolo; extra). Cor do vértice = borda, já em linear.
// Mistura pré-multiplicada: alfa 0 = soma luz; alfa 1 = cobre.
Shader "Pangea/Fire"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PangeaNoise.hlsl"
            #include "PangeaWater.hlsl"
            #include "PangeaEarth.hlsl"

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float4 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float4 uv0 : TEXCOORD0; float4 uv1 : TEXCOORD1; float4 uv2 : TEXCOORD2; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.color = v.color; o.uv0 = v.uv0; o.uv1 = v.uv1; o.uv2 = v.uv2; return o; }

            float Cut(float v) { return smoothstep(0, max(fwidth(v) * 1.4, 0.015), v); }
            #include "PangeaAir.hlsl"
            #include "PangeaArcane.hlsl"
            half4 Over(half3 c, float a) { return half4(c * a, a); }
            half4 Add(half3 c, float a) { return half4(c * a, 0); }

            half4 Flame(float2 p, float seed, float k, float t, float heat, float asp, half3 o, half3 c, float a)
            {   // envelope de gota, rasgado por um ruído esticado que sobe: em cima vira línguas soltas
                float y = p.y * 0.5 + 0.5, up = y * asp;
                p.x += (PgNoise(float2(seed * 9.1, up * 1.7 - t * 3.4)) - 0.5) * 1.1 * y + (PgNoise(float2(seed * 4.7 + p.x * 1.5, up * 3.9 - t * 5.1)) - 0.5) * 0.42 * y;
                float w = (0.62 + 0.20 * smoothstep(0, 0.30, y)) * pow(saturate(1.02 - y), 0.85) + 0.02;
                float n = PgFbm(float2(p.x * 2.3 + seed * 7.3, up * 1.9 - t * 4.4 + seed * 3.7)), m = PgNoise(float2(p.x * 6.5 + seed, up * 3.6 - t * 7.0));
                float v = (1 - abs(p.x) / w) * (0.95 - 0.25 * y) + (n - 0.55) * (0.55 + 1.75 * y) + (m - 0.5) * 0.30 * (0.3 + y);
                v -= smoothstep(0.30, 1, k) * (0.20 + 1.05 * n) * (0.45 + 1.1 * y) + smoothstep(0.70, 1, k) * 0.40;
                return Over(PgRamp(v * (0.62 + 0.30 * heat) + 0.10 * (1 - y) * step(0.001, v), o, c), Cut(v) * a * (1 - smoothstep(0.82, 1, k)) * smoothstep(0.0, 0.20, y + (n - 0.5) * 0.12));      // a base se desfaz: várias juntas viram um fogo só
            }

            half4 Ball(float2 p, float seed, float k, float t, float heat, float soot, half3 o, half3 c, float a)
            {
                float r = length(p); float2 q = p * 1.45 + seed * 11.3; q.y -= t * 0.55;
                float n = PgFbm(q), m = PgFbm(q * 2.3 + 4.1 + t * 0.3);
                float v = 1 - r - (n - 0.30) * 0.62 - (m - 0.5) * 0.18;
                float gone = smoothstep(0.50, 1, k); v -= gone * (0.15 + 0.95 * m);
                float T = heat * (0.98 - 1.45 * k) + (m - 0.5) * 0.75 + (0.50 - r) * 0.42;
                half lit = saturate(0.45 + 0.50 * p.y - 0.28 * p.x + (m - 0.5) * 1.1);
                half3 smoke = lerp(half3(0.030, 0.025, 0.026), half3(0.115, 0.092, 0.086), smoothstep(0.36, 0.66, lit));
                smoke = lerp(o * 0.30, smoke, soot); v -= (1 - soot) * smoothstep(0.30, 0.95, k) * (0.25 + 0.9 * n);
                half3 col = lerp(smoke, o * 0.34, smoothstep(0.06, 0.12, T));
                col = lerp(col, o, smoothstep(0.24, 0.30, T)); col = lerp(col, lerp(o, c, 0.55), smoothstep(0.44, 0.50, T));
                col = lerp(col, c, smoothstep(0.64, 0.70, T)); col = lerp(col, lerp(c, half3(1, 1, 1), 0.7), smoothstep(0.88, 0.95, T));
                float cold = soot * smoothstep(0.55, 0.92, k);      // a fumaça fria perde o contorno e some
                return Over(col, lerp(Cut(v), smoothstep(0, 0.30, v), cold) * a * (1 - 0.85 * cold));
            }

            half4 Smoke(float2 p, float seed, float k, float t, half3 o, half3 c, float a)
            {
                float r = length(p); float2 q = p * 1.35 + seed * 13.7; q.y -= t * 0.35;
                float n = PgFbm(q), m = PgFbm(q * 2.1 + 7.7);
                float v = 1 - r - (n - 0.28) * 0.62 - smoothstep(0.30, 1, k) * (0.05 + 0.80 * m); v = min(v, (1 - r) * 2.5);      // nunca encosta na beirada do quadro
                half lit = saturate(0.52 + 0.55 * p.y - 0.25 * p.x + (m - 0.5) * 0.55);
                half3 col = lerp(o, c, smoothstep(0.32, 0.62, lit)); col = lerp(col, o * 0.80, 1 - smoothstep(0.08, 0.28, lit));
                return Over(col, smoothstep(0, 0.26, v) * a);
            }

            float Tri(float2 p, float s) { p = abs(p.x) * float2(1, 0) + float2(0, p.y); return abs(max(p.x * 0.866 + p.y * 0.5, -p.y) - s * 0.5); }
            float2 Rot(float2 p, float a) { float s, c; sincos(a, s, c); return float2(c * p.x - s * p.y, s * p.x + c * p.y); }
            half4 Circle(float2 p, float seed, float k, float t, float open, half3 o, half3 c, float a)
            {
                float r = length(p), ang = atan2(p.y, p.x) / 6.28318 + 0.5; if (r > 1) return 0;
                float d = min(abs(r - 0.94), min(abs(r - 0.76), abs(r - 0.36)));
                float2 q = Rot(p, t * 1.1); d = min(d, max(Tri(q, 0.74), r - 0.77)); d = min(d, max(Tri(-q, 0.74), r - 0.77));
                // letras: tracinhos sorteados entre os dois anéis de fora
                float at = frac(ang - t * 0.09) * 26; float2 cell = float2(floor(at), 0), f = float2(frac(at), (r - 0.78) / 0.14);
                if (f.y > 0 && f.y < 1)
                {
                    float h = PgHash(cell + seed), g = PgHash(cell + seed + 7.7), e = 9;
                    e = min(e, abs(f.x - 0.5)); if (h > 0.35) e = min(e, abs(f.y - 0.25 - 0.5 * g) * 0.6); if (g > 0.5) e = min(e, abs(f.x - f.y) * 0.7);
                    d = min(d, (e < 0.13 && abs(f.x - 0.5) < 0.34) ? 0.0 : 1.0);
                }
                float ray = frac(ang * 3 + t * 0.35), show = step(frac(ang + 0.25), open * 1.02);
                float ln = 1 - smoothstep(0.008, 0.008 + max(fwidth(r) * 1.6, 0.012), d), halo = exp2(-d * 26);
                half3 col = lerp(o, c, ln) * (ln * 1.25 + halo * 0.55) + o * (0.10 + 0.10 * ray) * smoothstep(1, 0.4, r);
                return half4(col * a * show, 0.35 * saturate(ln + 0.35) * a * show);
            }

            half4 Lava(float2 p, float seed, float k, float t, float spread, float asp, half3 o, half3 c, float a)
            {
                float2 w = p * asp; float n = PgFbm(w * 0.8 + seed), n2 = PgFbm(w * 2.6 - t * 0.08);
                float2 s = p / max(spread, 0.02); float2 q = abs(s) - 0.46; float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - 0.44 + (n - 0.5) * 0.30 + (n2 - 0.5) * 0.14;
                if (d > 0.16) return 0;
                float2 flow = float2(PgFbm(w * 0.7 + t * 0.16), PgFbm(w * 0.7 + 9.3 - t * 0.13)) - 0.5;
                float2 big = PgCells(w * 0.85 + flow * 2.2 + seed, t * 0.45), fine = PgCells(w * 2.3 + flow * 2.0 + seed * 3, t * 0.8);
                float edge = saturate(-d / 0.30), melt = saturate(0.62 - 0.55 * k + 0.35 * (n - 0.5) * 2) * smoothstep(0.05, 0.75, edge);      // mais derretida no meio; a beirada esfria primeiro
                float crack = (1 - smoothstep(0.03, 0.10 + 0.42 * melt, big.y + (n2 - 0.5) * 0.22)), hair = (1 - smoothstep(0.02, 0.10, fine.y)) * 0.55;
                float T = max(crack * lerp(0.62, 1.05, edge), hair * (0.35 + 0.65 * melt)) + 0.30 * melt * (n2 - 0.25) + 0.05 * sin(t * 2.4 + n * 9);
                half3 col = lerp(half3(0.022, 0.009, 0.008) * (0.7 + 0.9 * n2), o * 0.22, smoothstep(0.06, 0.24, T)); col = lerp(col, o, smoothstep(0.30, 0.44, T));
                col = lerp(col, lerp(o, c, 0.6), smoothstep(0.54, 0.64, T)); col = lerp(col, c, smoothstep(0.76, 0.86, T)); col = lerp(col, lerp(c, half3(1, 1, 1), 0.6), smoothstep(1.02, 1.12, T));
                float rim = exp2(-abs(d + 0.02) * 60); col += o * rim * 0.9;
                float soot = smoothstep(0.16, 0.0, d) * 0.66, in_ = Cut(-d); half3 out_ = half3(0.010, 0.006, 0.005) * soot + o * rim * 0.30;
                return half4(lerp(out_, col, in_) * a, lerp(soot, 1, in_) * a);
            }

            half4 Ribbon(float2 p, float seed, float k, float t, float heat, float asp, half3 o, half3 c, float a)
            {
                float x = p.x * 0.5 + 0.5;      // 0 = cauda, 1 = ponta
                float n = PgFbm(float2(x * asp * 1.3 - t * 6.5 + seed * 5, p.y * 1.5 + seed * 3)); float nose = sqrt(saturate((1 - x) * 9));      // ponta redonda
                float v = (1 - abs(p.y) / max(nose, 0.02)) * (0.35 + 0.65 * x) - (n - 0.18) * 1.15 * (1 - x) * (1 - 0.35 * heat) - smoothstep(0, 1, k) * (0.25 + 0.9 * n);
                return Over(PgRamp(v * (0.52 + 0.40 * heat), o, c), Cut(v) * a);
            }

            half4 Drop(float2 p, float seed, float t, float heat, half3 o, half3 c, float a)
            {
                float ang = atan2(p.y, p.x), r = length(p) / (0.86 + 0.05 * sin(ang * 3 + t * 9 + seed) + 0.03 * sin(ang * 5 - t * 13) + 0.05 * heat * sin(ang * 7 + t * 41));
                float v = 1 - r; if (v < -0.1) return 0;
                float z = sqrt(saturate(1 - r * r)), wave = PgFbm(p * 1.6 + float2(seed, -t * 1.4)); float3 n = normalize(float3(p + (wave - 0.5) * 0.5, z + 0.05));
                float lit = dot(n, normalize(float3(-0.5, 0.7, 0.45)));
                // água: fundo escuro em cima, luz que atravessa embaixo, beirada clara e uma onda de brilho por dentro
                half3 col = lerp(o * 0.42, o, smoothstep(0.75, -0.35, lit)); col = lerp(col, c, 0.55 * smoothstep(0.35, 0.95, -lit)); col += c * exp2(-pow((wave - 0.50) * 16, 2)) * 0.28 * z; col += c * pow(1 - z, 2.4) * 0.70;
                // fervendo: brasa por dentro e bolhas que sobem
                half3 hot = lerp(half3(1, 0.16, 0.01), half3(1, 0.80, 0.34), saturate(1.3 - 1.7 * r + 0.8 * (wave - 0.5))); col = lerp(col, hot, saturate(heat * 1.5) * smoothstep(1.0, 0.35, r + 0.35 * (1 - heat)));
                float2 bp = p * 3.2 + float2(seed, -t * 3.4); float2 id = floor(bp), f = frac(bp) - 0.5; float b = length(f - (PgHash2(id) - 0.5) * 0.4), br = 0.10 + 0.24 * PgHash(id + 3.3);
                col = lerp(col, half3(1, 1, 1), saturate(heat * 2) * step(PgHash(id), 0.25 + 0.60 * heat) * (1 - smoothstep(0.02, 0.07, abs(b - br))) * step(r, 0.88));
                col += smoothstep(0.17, 0.12, length(p - float2(-0.30, 0.40))) + 0.6 * smoothstep(0.08, 0.05, length(p - float2(-0.04, 0.58)));
                return Over(col, Cut(v) * a * lerp(0.90, 1, heat));
            }

            half4 Scorch(float2 p, float seed, float k, float t, float heat, half3 o, half3 c, float a)
            {
                float r = length(p), ang = atan2(p.y, p.x), n = PgFbm(p * 2.2 + seed * 3), ray = PgNoise(float2(ang * 3.2 + seed, r * 1.2));
                float v = 1 - r * (1.05 + 0.45 * ray) - (n - 0.4) * 0.45; float soot = smoothstep(0, 0.42, v) * 0.72 * (1 - smoothstep(0.55, 1, k));
                float m = PgFbm(p * 9 + seed * 7), glow = heat * smoothstep(0.52, 0.66, m) * smoothstep(0.02, 0.4, v) * (1 - smoothstep(0.05, 0.75, k)) * (0.7 + 0.3 * sin(t * 7 + n * 20));
                return half4((half3(0.010, 0.007, 0.006) * soot + lerp(o, c, smoothstep(0.62, 0.80, m)) * glow) * a, soot * a);
            }

            half4 Shell(float2 p, float seed, float k, float t, half3 o, half3 c, float a)
            {   // casca que se rasga enquanto abre
                float r = length(p); if (r > 1) return 0; float n = PgFbm(p * 2.6 + seed * 5 - t), g = PgFbm(p * 5.5 + seed * 3);
                float rim = smoothstep(0.50 + 0.36 * k, 1, r) * smoothstep(1, 0.95, r + (g - 0.5) * 0.10), v = rim * (1 - k) * smoothstep(0.30 + 0.35 * k, 0.62 + 0.30 * k, n + 0.12);
                return half4(lerp(o, c, smoothstep(0.25, 0.70, v)) * v * a * 1.1, v * a * 0.35);
            }

            half4 Spear(float2 p, float seed, float k, float t, float heat, float asp, half3 o, half3 c, float a)
            {
                float x = p.x, tip = saturate((1 - x) / 0.42), tail = saturate((x + 1) / 1.5);
                float w = min(tip * (0.55 + 0.45 * smoothstep(0.60, 0.52, x)), 1) * (0.26 + 0.12 * sin(x * 9 - t * 26)) * pow(tail, 0.55) + 0.40 * exp2(-pow((x - 0.50) / 0.12, 2)) * tip;
                float n = PgFbm(float2(x * asp * 0.9 + t * 9 + seed, p.y * 1.6 + seed));
                float v = 1 - abs(p.y) / max(w, 0.01) - (n - 0.25) * 1.1 * (1 - tail * 0.85) - smoothstep(0.3, 1, k) * (0.2 + n);
                half4 body = Over(PgRamp(v * 1.05 + 0.10 * tail, o, c), Cut(v) * a);
                float halo = exp2(-abs(p.y) * 5.5) * tail * tip * (1 - k); body.rgb += o * halo * 0.55 * a * (1 - body.a); return body;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv0.xy; int kind = (int)(i.uv0.z + 0.5); float seed = i.uv0.w, k = i.uv1.x, t = i.uv1.y, heat = i.uv1.z, asp = i.uv1.w, a = i.color.a; half3 o = i.color.rgb, c = i.uv2.rgb;
                if (kind == 0) return Flame(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 1) return Ball(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 2) return Smoke(p, seed, k, t, o, c, a);
                if (kind == 3) { float g = saturate(1 - length(p)); g *= g; return Add(o * g + c * pow(g, 5) * heat, a); }
                if (kind == 4) return Circle(p, seed, k, t, heat, o, c, a);
                if (kind == 5) return Lava(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 6) return Ribbon(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 7) return Drop(p, seed, t, heat, o, c, a);
                if (kind == 8) return Scorch(p, seed, k, t, heat, o, c, a);
                if (kind == 9) return Shell(p, seed, k, t, o, c, a);
                if (kind == 10) return Spear(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 12) return PwStream(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 13) return PwSplash(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 14) return PwPool(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 15) return PwMud(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 16) return PwBubble(p, seed, k, t, o, c, a);
                if (kind == 17) return PwWhip(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 18) return PwCross(p, k, o, c, a);
                if (kind == 19) return PeGale(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 20) return PeDune(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 21) return PeCrack(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 22) return PeDust(p, seed, k, t, o, c, a);
                if (kind == 23) return PaWind(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 24) return PaLeaf(p, seed, heat, o, c, a);
                if (kind == 25) return PaFeather(p, seed, k, t, o, c, a);
                if (kind == 26) return PaWarp(p, seed, k, t, heat, o, c, a);
                if (kind == 27) return PyEye(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 28) return PyThread(p, seed, k, t, heat, asp, o, c, a);
                if (kind == 29) return PyRunes(p, seed, heat, t, asp, o, c, a);
                float v = 1 - length(p); half3 hot = lerp(c, half3(1, 1, 1), 0.6 * heat); half4 s = Over(lerp(o, hot, smoothstep(0.18, 0.62, v)), Cut(v) * a); return s;      // faísca
            }
            ENDHLSL
        }
    }
    Fallback Off
}
