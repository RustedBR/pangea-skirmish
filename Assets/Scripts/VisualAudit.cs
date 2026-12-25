using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Auditoria 3D (2026-12-01, pedido do Marcus): escreve no GameLog ONDE ESTÃO o modelo 3D, o chão pintado, as
    /// flechas e as magias, ao lado de onde a lógica diz que deveriam estar. Foi assim que o "a fera teleporta"
    /// (feedback #71) apareceu: a regra dizia uma coisa e a tela mostrava outra. Com isto, o log do feedback já
    /// mostra o descompasso, sem precisar reproduzir.
    ///
    /// Linhas "[3D]":
    ///   tick N | unidade | célula lógica → mundo esperado | corpo (transform) | modelo 3D | chão pintado | Δ
    ///   fx: modelo, de → para, duração, e a chegada com o erro em relação ao destino
    /// Só leitura: não altera estado, então não entra no lockstep.
    /// </summary>
    public static class VisualAudit
    {
        /// <summary>Quanto o modelo pode estar longe do esperado, parado, antes de virar "DESALINHADO" (unidades de mundo).</summary>
        public const float Tolerance = 0.6f;

        /// <summary>Liga/desliga (padrão: ligado; o custo é uma linha por unidade por tick).</summary>
        public static bool Enabled = true;

        private class Fx { public string model; public Transform t; public Vector3 to; public Vector3 from; public float dur; public float born; }
        private static readonly List<Fx> _active = new List<Fx>();
        private static int _desync;

        /// <summary>Quantos "DESALINHADO" foram vistos desde o último reset (testes).</summary>
        public static int DesyncCount => _desync;
        public static void Reset() { _active.Clear(); _desync = 0; }

        // ───────────────────────────── unidades ─────────────────────────────

        /// <summary>Uma foto de todas as unidades: onde a regra diz e onde o modelo está.</summary>
        public static void Snapshot(string label, IList<Unit> units, GridManager grid)
        {
            if (!Enabled || units == null || grid == null || ArmyScenario.Running) return;   // 50 linhas por ação só pesavam o jogo
            foreach (var u in units)
            {
                if (u == null) continue;
                Debug.Log(UnitLine(label, u, grid));
            }
            if (_active.Count > 0) Debug.Log(FxLine(label));
        }

        public static string UnitLine(string label, Unit u, GridManager grid)
        {
            var expected = grid.AnchorToWorldCenter(u.anchor, u.stats.Footprint);
            var body = u.transform.position;
            var model = u.Model3D != null ? u.Model3D.RootWorld : body;
            var paint = u.PaintWorldCenter;
            float dModel = Flat(model, expected);
            float dPaint = paint.HasValue ? Flat(paint.Value, expected) : -1f;
            bool animating = u.IsVisualAnimating;
            bool bad = !u.IsDead && !animating && (dModel > Tolerance || dPaint > Tolerance);
            if (bad) _desync++;
            var sb = new StringBuilder(160);
            sb.Append("[3D] ").Append(label).Append(" | ").Append(u.unitName).Append(u.IsDead ? " (morto)" : "")
              .Append(" | célula ").Append(u.anchor.x).Append(',').Append(u.anchor.y)
              .Append(" → esperado ").Append(P(expected))
              .Append(" | corpo ").Append(P(body))
              .Append(" | modelo ").Append(P(model)).Append(" Δ").Append(dModel.ToString("0.0"))
              .Append(" | chão ").Append(paint.HasValue ? P(paint.Value) + " Δ" + dPaint.ToString("0.0") : "—");
            if (animating) sb.Append(" | animando");
            if (bad) sb.Append(" | ⚠ DESALINHADO");
            return sb.ToString();
        }

        // ───────────────────────────── flechas e magias ─────────────────────────────

        /// <summary>Um efeito (flecha, projétil, impacto, orbe) nasceu: de onde, para onde, quanto tempo.</summary>
        public static void FxStart(string model, Transform t, Vector3 from, Vector3 to, float dur)
        {
            if (!Enabled || t == null) return;
            _active.Add(new Fx { model = model, t = t, from = from, to = to, dur = dur, born = Time.time });
            Debug.Log($"[3D] fx {model} sai de {P(from)} para {P(to)} em {dur:0.00}s");
        }

        /// <summary>O efeito acabou: onde ele estava no fim, comparado com o destino.</summary>
        public static void FxEnd(string model, Transform t, Vector3 to)
        {
            if (!Enabled) return;
            Fx f = null;
            foreach (var a in _active) if (a.t == t) { f = a; break; }
            if (f != null) _active.Remove(f);
            if (t == null) return;
            float d = Flat(t.position, to);
            bool bad = d > Tolerance * 2f;
            if (bad) _desync++;
            Debug.Log($"[3D] fx {model} chegou em {P(t.position)} (destino {P(to)}, Δ{d:0.0}){(bad ? " | ⚠ FORA DO DESTINO" : "")}");
        }

        private static string FxLine(string label)
        {
            var sb = new StringBuilder("[3D] ").Append(label).Append(" | fx ativos: ");
            int n = 0;
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].t == null) { _active.RemoveAt(i); continue; }
                var f = _active[i];
                if (n++ > 0) sb.Append("; ");
                sb.Append(f.model).Append('@').Append(P(f.t.position)).Append("→").Append(P(f.to));
            }
            return n == 0 ? sb.Append("nenhum").ToString() : sb.ToString();
        }

        // ───────────────────────────── util ─────────────────────────────

        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        private static string P(Vector3 v) => $"({v.x:0.0},{v.z:0.0})";
    }
}
