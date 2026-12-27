// DashRule.cs
// A regra do Dash (SpellEffect.Leap) numa conta só (2026-12-20). Antes o laço estava copiado em três lugares
// (SpellResolver.Resolve, SimExecutor.Leap, PlanPreview.Dash) e a IA nem o usava para planejar: ela assumia pousar
// no ponto mirado e planejava o resto do round a partir de uma posição que o jogo nunca dava (Dash que "atravessa
// parede"). Agora jogo, simulador, prévia do planejamento e busca da IA chamam DashRule.Trace.
//
// O corpo anda célula a célula na reta from→target (SpellResolver.DashCell, só inteiros) e PARA antes de:
//   • passar do alcance;
//   • um corpo (o bloqueador é empurrado pelo jogo);
//   • uma célula que o corpo não pode ocupar (fora do mapa, prop, penhasco que o corpo montaria, Muralha);
//   • um degrau maior que maxStepClimb entre a célula atual e a próxima (parede de terreno, penhasco, mesa).
// Subir rampa (degrau pequeno por célula) passa; o Passo do vento (Teleport) não usa esta regra.

using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Por que o Dash parou.</summary>
    public enum DashStop : byte
    {
        NoMove,    // nem o primeiro passo coube (ou from == target)
        Arrived,   // chegou ao ponto mirado
        Reach,     // acabou o alcance
        Body,      // outro corpo na frente
        Blocked,   // célula que o corpo não ocupa (parede, prop, buraco, Muralha)
        Step,      // degrau acima de maxStepClimb (parede de terreno, penhasco)
    }

    public struct DashTrace
    {
        /// <summary>Âncora em que o corpo para (== from se não andou).</summary>
        public Vector2Int End;
        /// <summary>Células andadas (Chebyshev de from a End).</summary>
        public int Steps;
        /// <summary>Índice (do <see cref="IDashWorld"/>) do corpo que barrou; −1 se não foi corpo.</summary>
        public int Blocker;
        public DashStop Stop;
        public bool Moved => Steps > 0;
    }

    /// <summary>O mundo por onde o Dash anda: jogo (Unit + GridManager + SpellField), simulador da IA ou prévia.</summary>
    public interface IDashWorld
    {
        /// <summary>Degrau máximo entre duas células vizinhas do trajeto (GameTuning.maxStepClimb).</summary>
        int MaxStepClimb { get; }
        /// <summary>Índice do primeiro corpo vivo, que não seja quem dá o Dash, em cima de <paramref name="fp"/>×<paramref name="fp"/> em
        /// <paramref name="anchor"/>; −1 = nenhum. Quem planeja sem saber onde os corpos vão estar devolve sempre −1.</summary>
        int BodyAt(Vector2Int anchor, int fp);
        /// <summary>O corpo cabe aqui? Dentro do mapa, andável, sem montar em beira de penhasco e fora de Muralha. Sem olhar corpos.</summary>
        bool CellFree(Vector2Int anchor, int fp);
        /// <summary>GridManager.AvgHeight: altura média (arredondada) do corpo. 0 para tabuleiro plano.</summary>
        int AvgHeight(Vector2Int anchor, int fp);
    }

    public static class DashRule
    {
        public const int MaxSteps = 64;

        /// <summary>
        /// Anda o Dash de <paramref name="from"/> rumo a <paramref name="target"/> (reta de SpellResolver.DashCell) com
        /// <paramref name="reach"/> células de alcance (deslocamento do corpo) e devolve onde o corpo para.
        /// </summary>
        public static DashTrace Trace(Vector2Int from, Vector2Int target, int fp, int reach, IDashWorld world)
        {
            var tr = new DashTrace { End = from, Steps = 0, Blocker = -1, Stop = DashStop.NoMove };
            if (target == from) return tr;
            int climb = world.MaxStepClimb;
            var end = from;
            int endH = world.AvgHeight(end, fp);
            for (int step = 1; step <= MaxSteps; step++)
            {
                var next = SpellResolver.DashCell(from, target, step);
                // Alcance medido pelo corpo (2026-12-20, Marcus): o deslocamento do corpo é no máximo `reach` células.
                // Antes media o vazio entre os corpos e um 4×4 ganhava 4 células a mais.
                if (Mathf.Max(Mathf.Abs(next.x - from.x), Mathf.Abs(next.y - from.y)) > reach) { tr.Stop = DashStop.Reach; break; }
                int body = world.BodyAt(next, fp);
                if (body >= 0) { tr.Blocker = body; tr.Stop = DashStop.Body; break; }
                if (!world.CellFree(next, fp)) { tr.Stop = DashStop.Blocked; break; }
                int nextH = world.AvgHeight(next, fp);
                if (Mathf.Abs(nextH - endH) > climb) { tr.Stop = DashStop.Step; break; }
                end = next; endH = nextH;
                if (end == target) { tr.Stop = DashStop.Arrived; break; }
            }
            tr.End = end;
            tr.Steps = Mathf.Max(Mathf.Abs(end.x - from.x), Mathf.Abs(end.y - from.y));
            if (tr.Steps > 0 && tr.Stop == DashStop.NoMove) tr.Stop = DashStop.Reach;   // passou do limite de passos sem parar por nada
            return tr;
        }
    }

    /// <summary>
    /// O mundo do jogo: unidades vivas, GridManager e Muralhas (SpellField). Cabe no lugar (chão ou o topo em que já se está),
    /// sem corpos e sem entrar na Muralha.
    /// </summary>
    public sealed class GameDashWorld : IDashWorld
    {
        private readonly Unit _mover;
        private readonly System.Collections.Generic.IReadOnlyList<Unit> _all;
        private readonly GridManager _grid;
        private readonly SpellField _field;

        private readonly Vector2Int? _from;
        /// <param name="from">De onde o Dash parte, se não é de onde a unidade está (planejamento).</param>
        public GameDashWorld(Unit mover, System.Collections.Generic.IReadOnlyList<Unit> all, GridManager grid, SpellField field, Vector2Int? from = null)
        { _mover = mover; _all = all; _grid = grid; _field = field; _from = from; }

        public int MaxStepClimb => Tuning.Get().maxStepClimb;

        public int BodyAt(Vector2Int anchor, int fp)
        {
            if (_all == null) return -1;
            for (int i = 0; i < _all.Count; i++)
            {
                var e = _all[i];
                if (e == null || e == _mover || e.IsDead) continue;
                if (GridManager.FootprintsOverlap(e.anchor, e.stats.Footprint, anchor, fp)) return i;
            }
            return -1;
        }

        public bool CellFree(Vector2Int anchor, int fp)
        {
            if (_grid != null && !_grid.Stands(anchor, fp)) return false;
            return _grid == null || _mover == null || !_grid.TopBars(_from ?? _mover.anchor, anchor, fp);   // em cima da Muralha ou de um tronco dá para deslizar; de fora ninguém entra
        }

        public int AvgHeight(Vector2Int anchor, int fp) => _grid != null ? _grid.AvgHeight(anchor, fp) : 0;
    }
}
