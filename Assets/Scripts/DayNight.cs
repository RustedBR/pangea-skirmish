using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Ciclo de dia e noite (GDD-024; relógio contínuo em 2026-12-27, Marcus).
    ///
    /// O tempo é um relógio de 24 h. Ele só anda sozinho no modo exploração (tempo real, <see cref="GameTuning.dayRealMinutes"/>
    /// minutos reais por dia de jogo) e quando o grupo descansa (<see cref="ExploreRules.RestHours"/> horas de uma vez). Na batalha
    /// ele fica parado. Quem manda é o host: ele manda a hora nos RPCs de descanso e de descida e, na exploração, de tempos em
    /// tempos (PlacementSync.DayNight). As outras máquinas andam o relógio sozinhas entre um aviso e outro.
    ///
    /// As três fases antigas continuam (dia, entardecer, noite): o orçamento das feras e as telas usam a fase.
    ///
    /// Visual: os shaders do cenário e das unidades não usam a luz da cena (sombreamento fixo), então o escuro vem de uma cor
    /// global (<c>_PangeaNightTint</c>, PangeaNoise.hlsl) e a luz em volta dos jogadores de <c>_PangeaTorch</c>. Por enquanto o
    /// visual só aparece na exploração; na batalha o cenário fica como sempre foi (a batalha entra depois).
    /// </summary>
    public static class DayNight
    {
        public const int Day = 0, Dusk = 1, Night = 2;
        public const int MaxTorches = 4;

        /// <summary>Hora do dia em horas (0 ≤ Hour &lt; 24). Igual em toda máquina a cada aviso do host.</summary>
        public static float Hour { get; private set; } = 10f;

        /// <summary>Fase da hora atual (dia, entardecer, noite).</summary>
        public static int Current => PhaseAt(Hour);

        // ── Regras puras (testadas em DayNightTests) ──

        public static float Wrap(float h) { h %= 24f; return h < 0f ? h + 24f : h; }

        /// <summary>Dia 7h–17h; amanhecer (5h–7h) e entardecer (17h–20h) contam como entardecer; noite 20h–5h.</summary>
        public static int PhaseAt(float hour)
        {
            float h = Wrap(hour);
            if (h >= 7f && h < 17f) return Day;
            if ((h >= 17f && h < 20f) || (h >= 5f && h < 7f)) return Dusk;
            return Night;
        }

        public static string Name(int t) => t == Dusk ? "Entardecer" : t == Night ? "Noite" : "Dia";
        public static string Icon(int t) => t == Dusk ? "◐" : t == Night ? "☾" : "☀";

        /// <summary>Nome da hora para as telas: separa o amanhecer do entardecer.</summary>
        public static string NameAt(float hour)
        {
            float h = Wrap(hour);
            return h >= 5f && h < 7f ? "Amanhecer" : Name(PhaseAt(h));
        }

        public static string IconAt(float hour) => Icon(PhaseAt(hour));

        /// <summary>"14:05".</summary>
        public static string Clock(float hour)
        {
            int m = Mathf.FloorToInt(Wrap(hour) * 60f + 0.0001f) % (24 * 60);
            return $"{m / 60:00}:{m % 60:00}";
        }

        /// <summary>"☀ 14:05 Dia".</summary>
        public static string Label(float hour) => $"{IconAt(hour)} {Clock(hour)} {NameAt(hour)}";

        /// <summary>Horas de jogo que passam em <paramref name="realSeconds"/> segundos reais.</summary>
        public static float HoursFor(float realSeconds, float dayRealMinutes) =>
            dayRealMinutes <= 0f || realSeconds <= 0f ? 0f : realSeconds * 24f / (dayRealMinutes * 60f);

        /// <summary>Multiplicador do orçamento das feras pela fase.</summary>
        public static float BeastMult(int t) => t == Dusk ? 1.15f : t == Night ? 1.30f : 1f;

        /// <summary>Quanto escurece (0 = dia claro, 1 = noite fechada), sem degraus.</summary>
        public static float DarknessAt(float hour)
        {
            float h = Wrap(hour);
            if (h >= 7.5f && h <= 16.5f) return 0f;
            if (h >= 20.5f || h <= 4.5f) return 1f;
            if (h < 7.5f) return Mathf.SmoothStep(1f, 0f, (h - 4.5f) / 3f);   // 4h30 → 7h30
            return Mathf.SmoothStep(0f, 1f, (h - 16.5f) / 4f);                 // 16h30 → 20h30
        }

        private static readonly Color NightTint = new Color(0.33f, 0.40f, 0.70f);
        private static readonly Color DawnTint = new Color(0.92f, 0.70f, 0.62f);
        private static readonly Color DuskTint = new Color(1.00f, 0.66f, 0.46f);

        /// <summary>Cor que multiplica o cenário na hora (branco = sem mudança).</summary>
        public static Color TintAt(float hour)
        {
            float h = Wrap(hour), dark = DarknessAt(h);
            if (dark <= 0f) return Color.white;
            if (dark >= 1f) return NightTint;
            var warm = h < 12f ? DawnTint : DuskTint;
            // Meio da transição: tom quente; nas pontas, branco (dia) ou azul (noite).
            return dark < 0.5f ? Color.Lerp(Color.white, warm, dark * 2f) : Color.Lerp(warm, NightTint, (dark - 0.5f) * 2f);
        }

        // ── Estado ──

        /// <summary>Começo de partida: volta para a hora inicial e tira o escuro.</summary>
        public static void Reset()
        {
            Hour = Wrap(Tuning.Get().startHour);
            _shown = Hour; _forward = 0f; _visual = 0f; _visualOn = false;
            ClearTorches();
            Apply();
        }

        /// <summary>Compatibilidade (testes antigos): leva o relógio a uma hora típica da fase.</summary>
        public static void Set(int t) => SetHour(t == Dusk ? 18f : t == Night ? 2f : 10f);

        /// <summary>A hora oficial chegou do host.</summary>
        public static void SetHour(float hour)
        {
            float before = Hour;
            Hour = Wrap(hour);
            if (_forward > 0f) _forward = Mathf.Max(0f, _forward + Delta(before, Hour));   // o avanço do descanso segue até a hora nova
            else _shown = Hour;
            Apply();
        }

        /// <summary>O descanso: a hora pula, e o visual corre para a frente até ela em alguns segundos.</summary>
        public static void SetHourFastForward(float hour)
        {
            float from = _shown;
            Hour = Wrap(hour);
            _forward = Wrap(Hour - from);
            if (_forward < 0.01f) { _forward = 0f; _shown = Hour; }
            Apply();
        }

        /// <summary>A exploração anda o relógio (toda máquina, entre um aviso do host e outro).</summary>
        public static void Advance(float hours)
        {
            if (hours <= 0f) return;
            Hour = Wrap(Hour + hours);
            if (_forward > 0f) _forward += hours; else _shown = Hour;
        }

        /// <summary>Diferença com sinal, a menor volta: de 23h para 1h é +2.</summary>
        private static float Delta(float from, float to) { float d = Wrap(to - from); return d > 12f ? d - 24f : d; }

        /// <summary>A hora mostrada (corre na frente da oficial só durante o avanço rápido do descanso).</summary>
        public static float ShownHour => _shown;

        // ── Visual ──

        private static readonly int TintId = Shader.PropertyToID("_PangeaNightTint");
        private static readonly int TorchId = Shader.PropertyToID("_PangeaTorch");
        private static readonly int TorchColorId = Shader.PropertyToID("_PangeaTorchColor");
        private static readonly Vector4[] _torches = new Vector4[MaxTorches];
        private static float _shown = 10f, _forward, _visual;
        private static bool _visualOn, _bgSaved;
        private static Color _bg;

        /// <summary>Quanto o visual do dia e noite está ligado (0 na batalha, 1 na exploração).</summary>
        public static float VisualWeight => _visual;

        /// <summary>Liga o visual (exploração) ou desliga (batalha, menu). A troca leva 1,5 s.</summary>
        public static void SetVisualActive(bool on) => _visualOn = on;

        /// <summary>Escuro de agora, já com o peso do visual (0 fora da exploração).</summary>
        public static float ShownDarkness => DarknessAt(_shown) * _visual;

        /// <summary>Todo frame: anda o avanço rápido do descanso e a troca de visual, e atualiza o cenário.</summary>
        public static void Tick(float dt)
        {
            var T = Tuning.Get();
            if (_forward > 0f)
            {
                float speed = Mathf.Max(1f, ExploreRules.RestHours) / Mathf.Max(0.1f, T.restFastForwardSeconds);
                float step = Mathf.Min(_forward, dt * speed);
                _shown = Wrap(_shown + step);
                _forward -= step;
                if (_forward <= 0.0001f) { _forward = 0f; _shown = Hour; }
            }
            _visual = Mathf.MoveTowards(_visual, _visualOn ? 1f : 0f, dt / 1.5f);
            Apply();
        }

        /// <summary>Tochas dos jogadores (xyz no mundo, w = raio). Menos de <see cref="MaxTorches"/>: o resto apaga.</summary>
        public static void SetTorches(IReadOnlyList<Vector4> torches)
        {
            for (int i = 0; i < MaxTorches; i++) _torches[i] = torches != null && i < torches.Count ? torches[i] : Vector4.zero;
            Shader.SetGlobalVectorArray(TorchId, _torches);
        }

        public static void ClearTorches()
        {
            for (int i = 0; i < MaxTorches; i++) _torches[i] = Vector4.zero;
            Shader.SetGlobalVectorArray(TorchId, _torches);
        }

        /// <summary>Saindo da batalha (menu): nada do escuro pode ir junto para a tela seguinte.</summary>
        public static void ClearVisuals()
        {
            _visual = 0f; _visualOn = false; _forward = 0f; _shown = Hour;
            ClearTorches();
            Shader.SetGlobalVector(TintId, new Vector4(1f, 1f, 1f, 0f));
            Shader.SetGlobalVector(TorchColorId, Vector4.zero);
            var cam = Camera.main;
            if (_bgSaved && cam != null) cam.backgroundColor = _bg;
            _bgSaved = false;
        }

        // Objetos com material Lit da URP (o baú, modelos importados) seguem o sol: a mesma cor nele e na luz ambiente.
        private static Light _sun;
        private static Color _sunBase, _ambientBase;
        private static bool _sunSaved;
        private static float _nextSunSearch;

        private static void ApplySun(Color tint)
        {
            if (_sun == null)
            {
                _sunSaved = false;
                if (Time.realtimeSinceStartup < _nextSunSearch) return;
                _nextSunSearch = Time.realtimeSinceStartup + 2f;   // cena sem sol: não procura todo frame
                _sun = RenderSettings.sun;
                if (_sun == null)
                    foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                        if (l.type == LightType.Directional) { _sun = l; break; }
                if (_sun == null) return;
            }
            if (!_sunSaved) { _sunBase = _sun.color; _ambientBase = RenderSettings.ambientLight; _sunSaved = true; }
            _sun.color = _sunBase * tint;
            RenderSettings.ambientLight = _ambientBase * tint;
        }

        private static void Apply()
        {
            float w = _visual;
            var tint = Color.Lerp(Color.white, TintAt(_shown), w);
            Shader.SetGlobalVector(TintId, new Vector4(tint.r, tint.g, tint.b, w > 0f ? 1f : 0f));
            var T = Tuning.Get();
            Shader.SetGlobalVector(TorchColorId, new Vector4(T.torchColor.r, T.torchColor.g, T.torchColor.b, ShownDarkness * T.torchStrength));

            ApplySun(tint);

            var cam = Camera.main;
            if (cam == null) return;
            if (w > 0f)
            {
                if (!_bgSaved) { _bg = cam.backgroundColor; _bgSaved = true; }
                cam.backgroundColor = new Color(_bg.r * tint.r, _bg.g * tint.g, _bg.b * tint.b, _bg.a);
            }
            else if (_bgSaved) { cam.backgroundColor = _bg; _bgSaved = false; }
        }
    }
}
