// Modelos texturizados do Tripo (personagens e armas) com a mesma luz fixa do Pangea/LowPoly:
// o 2D Renderer da URP não ilumina malhas, então o sombreamento lambert é calculado aqui.
// _Shade dosa a luz por material: textura de cor chapada usa 1; textura que já vem com luz e
// sombra pintadas (Tanque, Arqueira) usa menos, para todos lerem com o mesmo volume.
Shader "Pangea/Textured"
{
    Properties
    {
        [MainTexture] _BaseMap ("Textura", 2D) = "white" {}
        [MainColor] _BaseColor ("Cor", Color) = (1,1,1,1)
        _Tint ("Tint (multiplica)", Color) = (1,1,1,1)
        _Shade ("Força da luz", Range(0,1)) = 1
        // Metal das magias físicas (2026-12-26): 0 = desligado, e o corpo é desenhado como sempre.
        _MetalBody ("Metal no corpo", Range(0,1)) = 0
        _MetalArm ("Metal nas mãos", Range(0,1)) = 0
        _MetalGlow ("Brilho do metal", Range(0,2)) = 0
        _MetalPhase ("Reflexo que corre", Float) = 0
        _MetalColor ("Cor do metal", Color) = (0.08,0.08,0.10,1)
        _MetalRim ("Cor da borda", Color) = (0.8,0.8,0.9,1)
        _MetalFront ("Frente (mundo; w = raio)", Vector) = (0,0,0,1000)
        _HandA ("Mão direita (mundo; w = raio)", Vector) = (0,0,0,0)
        _HandB ("Mão esquerda (mundo; w = raio)", Vector) = (0,0,0,0)
        // Fogo no corpo (2026-12-26): Queimando (borda em brasa) e o braço que vira magma. 0 = desligado.
        _BurnBody ("Brasa no corpo", Range(0,1)) = 0
        _BurnArm ("Magma no braço", Range(0,1)) = 0
        _BurnFlash ("Clarão do dano", Range(0,1)) = 0
        _BurnClock ("Segundos", Float) = 0
        _BurnHeat ("Metal incandescente (Lâmina em brasa)", Range(0,1.5)) = 0
        _BurnHand ("Mão de magma (mundo; w = raio)", Vector) = (0,0,0,0)
        _WetBody ("Corpo encharcado", Range(0,1)) = 0
        _WetClock ("Segundos (água)", Float) = 0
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

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Tint;
                half  _Shade;
                half  _MetalBody, _MetalArm, _MetalGlow;
                float _MetalPhase;
                half4 _MetalColor, _MetalRim;
                float4 _MetalFront, _HandA, _HandB;
                half  _BurnBody, _BurnArm, _BurnFlash, _BurnHeat;
                float _BurnClock;
                float4 _BurnHand;
                half  _WetBody;
                float _WetClock;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half shade : TEXCOORD1; float3 positionWS : TEXCOORD2; half3 normalVS : TEXCOORD3; half3 normalWS : TEXCOORD4; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                float3 n = normalize(TransformObjectToWorldNormal(v.normalOS));
                // Mesma luz do Pangea/LowPoly: de cima, vindo da frente-esquerda.
                float3 l = normalize(float3(-0.45, 1.0, -0.55));
                half lit = 0.55 + 0.55 * saturate(dot(n, l));
                o.shade = lerp(1.0, lit, _Shade);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.normalVS = mul((float3x3)UNITY_MATRIX_V, n);
                o.normalWS = n;
                return o;
            }

            // Metal polido sem luz de cena: o reflexo sai da direção da superfície em relação à câmera (céu claro em cima,
            // horizonte num risco fino, chão escuro). Cresce a partir de um ponto, com a beirada acesa.
            half3 Metal(half3 c, Varyings i)
            {
                half near = max(saturate((_HandA.w - distance(i.positionWS, _HandA.xyz)) / max(0.4 * _HandA.w, 0.001)),
                                saturate((_HandB.w - distance(i.positionWS, _HandB.xyz)) / max(0.4 * _HandB.w, 0.001)));
                half amount = lerp(_MetalBody, max(_MetalBody, _MetalArm), near);
                float ahead = _MetalFront.w - distance(i.positionWS, _MetalFront.xyz);
                half inside = saturate(ahead / 0.25 + 0.5);
                half edge = saturate(1 - abs(ahead) / 0.28) * step(_MetalFront.w, 900);
                half3 n = normalize(i.normalVS);
                half lum = dot(c, half3(0.30, 0.59, 0.11));
                half y = n.y + 0.22 * n.x;
                half sky = smoothstep(0.35, 0.95, y);
                half band = exp2(-110 * (y - 0.18) * (y - 0.18));
                half spec = pow(saturate(dot(n, normalize(half3(-0.42, 0.60, 0.68)))), 30);
                half rim = pow(1 - saturate(n.z), 3.2);
                // um reflexo que corre pela peça de tempos em tempos
                half run = frac(dot(i.positionWS, float3(0.09, 0.13, 0.05)) - _MetalPhase);
                half glint = exp2(-900 * (run - 0.5) * (run - 0.5)) * amount * amount;
                half3 m = _MetalColor.rgb * (0.30 + 1.3 * lum + 2.2 * sky);
                m += _MetalRim.rgb * (0.55 * rim + 0.38 * band * (0.6 + 0.8 * lum) + 0.55 * glint + _MetalGlow * (0.08 + 0.75 * rim + 0.35 * band));
                m += lerp(_MetalRim.rgb, half3(1, 1, 1), 0.65) * spec * (0.95 + _MetalGlow);
                c = lerp(c, m, amount * inside);
                return c + lerp(_MetalRim.rgb, half3(1, 1, 1), 0.35) * edge * saturate(amount * 1.6) * 0.9;
            }

            // Brasa: a borda acende e tremula; no braço de magma a pele vira pedra rachada com lava por dentro. O ruído anda com o corpo (uv).
            half3 Burn(half3 c, Varyings i)
            {
                half3 o = half3(1, 0.13, 0.008), h = half3(1, 0.66, 0.14); half3 n = normalize(i.normalVS); half rim = 1 - saturate(n.z);
                half flick = 0.62 + 0.55 * PgNoise(i.positionWS.xy * 1.6 + float2(i.positionWS.z, -_BurnClock * 3.4));
                float crack = PgFbm(i.uv * 21 + 3.1); crack = 1 - abs(crack * 2 - 1);
                half vein = smoothstep(0.86, 0.97, crack) * (0.55 + 0.45 * sin(_BurnClock * 5 + i.uv.x * 40)), hot = _BurnBody * (1 + 1.6 * _BurnFlash);
                c = lerp(c, c * half3(0.62, 0.50, 0.46), _BurnBody * 0.55);
                c += lerp(o, h, saturate(pow(rim, 5) + 0.5 * _BurnFlash)) * pow(rim, 2.2) * flick * hot * 1.05 + o * vein * hot * 0.55;
                c = lerp(c, lerp(o, h, 0.35 + 0.65 * rim), _BurnFlash * _BurnBody * 0.42);
                if (_BurnHeat > 0.001)
                {   // metal em brasa: laranja no miolo, amarelo e branco nas beiradas, com ondas de calor correndo pela lâmina
                    half wave = PgNoise(i.positionWS.xy * 2.3 + float2(0, -_BurnClock * 4.5)), lum = dot(c, half3(0.3, 0.59, 0.11)); half t = saturate(0.30 + 0.55 * rim + 0.75 * lum + 0.45 * (wave - 0.45)) * min(_BurnHeat, 1) + 0.35 * max(_BurnHeat - 1, 0) * 2;
                    half3 hot = lerp(half3(0.55, 0.03, 0.002), o, smoothstep(0.10, 0.36, t)); hot = lerp(hot, h, smoothstep(0.42, 0.66, t)); hot = lerp(hot, half3(1, 0.94, 0.74), smoothstep(0.74, 0.95, t)); c = lerp(c, hot, saturate(_BurnHeat * 1.15));
                }
                half near = saturate((_BurnHand.w - distance(i.positionWS, _BurnHand.xyz)) / max(0.30 * _BurnHand.w, 0.001)) * _BurnArm;
                if (near > 0.001)
                {
                    float2 u = i.uv * 20, wob = float2(PgFbm(u), PgFbm(u + 7)) - 0.5, cell = PgCells(u * 0.9 + wob * 1.5, _BurnClock * 0.9), e = PgCells(u * 2.4 + wob, _BurnClock * 1.4); float g = PgFbm(u * 1.6 - _BurnClock * 0.8);
                    float T = max(1.05 * (1 - smoothstep(0.02, 0.10 + 0.24 * g, cell.y)), 0.50 * (1 - smoothstep(0.02, 0.10, e.y))) + 0.45 * near * smoothstep(0.50, 0.78, g);
                    half3 m = lerp(half3(0.055, 0.020, 0.016) * (0.3 + 1.7 * i.shade * i.shade), o * 0.30, smoothstep(0.08, 0.26, T)); m = lerp(m, o, smoothstep(0.34, 0.50, T)); m = lerp(m, h, smoothstep(0.72, 0.86, T)); m = lerp(m, half3(1, 0.88, 0.50), smoothstep(1.02, 1.14, T));
                    m += lerp(o, h, 0.3) * pow(rim, 2.4) * 0.8; c = lerp(c, m, smoothstep(0, 0.35, near)); c += lerp(o, h, 0.4) * saturate(1 - abs(near - 0.16) / 0.16) * step(near, 0.99) * 0.6;
                }
                return c;
            }

            // Encharcado: a cor escurece e puxa para o azul, com brilho de molhado e fios de água que descem pelo corpo.
            half3 Wet(half3 c, Varyings i)
            {
                half3 n = normalize(i.normalVS); half rim = 1 - saturate(n.z); float side = (i.positionWS.x - i.positionWS.z) * 1.9, y = i.positionWS.y;
                half3 w = c * half3(0.54, 0.62, 0.74); half patch_ = PgFbm(float2(side * 0.7, y * 0.8 + _WetClock * 0.25));
                half spec = pow(saturate(dot(n, normalize(half3(-0.42, 0.60, 0.68)))), 22), low = pow(saturate(dot(n, normalize(half3(0.55, 0.10, 0.80)))), 34);
                float col = floor(side * 3.2); half run = PgNoise(float2(col * 3.7, y * 0.9 + _WetClock * (1.6 + 1.2 * PgHash(float2(col, 3))))), line_ = smoothstep(0.30, 0.05, abs(frac(side * 3.2) - 0.5)) * smoothstep(0.74, 0.90, run) * saturate(n.z * 1.6);
                w += half3(0.55, 0.80, 1) * (spec * 0.60 + low * 0.16) * smoothstep(0.38, 0.56, patch_ + spec * 0.25) + half3(0.10, 0.34, 0.72) * pow(rim, 3.4) * 0.45 + half3(0.34, 0.64, 0.95) * line_ * 0.13;
                return lerp(c, w, _WetBody);
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb * _Tint.rgb;
                c *= i.shade;
                half3 plain = c;
                if (_MetalBody + _MetalArm > 0.001) c = Metal(c, i);
                if (_WetBody > 0.001) c = Wet(c, i);
                if (_BurnBody + _BurnArm + _BurnHeat > 0.001) c = Burn(c, i);
                c = PgDayNight(c, i.positionWS, i.normalWS);
                c += PgFireLight(i.positionWS, i.normalWS, plain);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
