using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Espremer, lado do mapa (2026-12-20). Tudo aqui lê só estado de regra (colisão, altura, props, cristas): nada de
    /// IsCellDrawn nem de animação da expansão, para ser igual em todos os clientes.
    /// </summary>
    public partial class GridManager
    {
        /// <summary>Célula que um corpo comprimido atravessa "por dentro": prop vivo, objeto-parede ou crista de pé.</summary>
        public bool BlocksBody(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height || IsVoid(x, y)) return false;   // vazio e fora do mapa nunca se espreme
            if (IsPropBlocked(x, y)) return true;
            if (IsRidgeCell(x, y) && GetHeight(x, y) >= ForestGenerator.WallRise) return true;
            string o = GetObjectName(x, y);
            return !string.IsNullOrEmpty(o) && IsObjectWall(o);
        }

        /// <summary>Anchor do subcorpo (N−1) que ocupa o mapa quando o corpo N está espremido em <paramref name="a"/>.</summary>
        public bool SqueezedBody(Vector2Int a, int n, out Vector2Int subAnchor)
        {
            subAnchor = a;
            if (n < 2 || !SqueezeOn) return false;
            int i = SqueezeOffset(a, n);
            if (i < 0) return false;
            subAnchor = a + SqueezeRule.Offsets[i];
            return true;
        }

        /// <summary>Índice (0..3) do deslocamento do subcorpo N−1 que cabe quando o corpo N não cabe, ou −1.</summary>
        public int SqueezeOffset(Vector2Int a, int n)
        {
            if (n < 2 || a.x < 0 || a.y < 0 || a.x + n > width || a.y + n > height) return -1;
            if (IsAnchorInBounds(a, n)) return -1;
            for (int i = 0; i < SqueezeRule.Offsets.Length; i++)
            {
                var o = SqueezeRule.Offsets[i];
                if (!IsAnchorInBounds(a + o, n - 1)) continue;
                if (ExcessIsSqueezable(a, n, o)) return i;
            }
            return -1;
        }

        /// <summary>
        /// As células do corpo cheio que o subcorpo deixa de fora: vazio nunca; e nenhum degrau de penhasco entre células
        /// vizinhas da caixa, a menos que uma delas seja o próprio bloqueio (prop, parede, crista).
        /// </summary>
        private bool ExcessIsSqueezable(Vector2Int a, int n, Vector2Int off)
        {
            int max = MaxStepClimb;
            for (int dx = 0; dx < n; dx++)
                for (int dy = 0; dy < n; dy++)
                {
                    int x = a.x + dx, y = a.y + dy;
                    bool inSub = dx >= off.x && dx < off.x + n - 1 && dy >= off.y && dy < off.y + n - 1;
                    if (!inSub && IsVoid(x, y)) return false;
                    if (BlocksBody(x, y)) continue;
                    if (dx + 1 < n && !BlocksBody(x + 1, y) && Mathf.Abs(_heights[x + 1, y] - _heights[x, y]) > max) return false;
                    if (dy + 1 < n && !BlocksBody(x, y + 1) && Mathf.Abs(_heights[x, y + 1] - _heights[x, y]) > max) return false;
                }
            return true;
        }

        /// <summary>Código de encaixe do corpo n no anchor (SqueezeRule): 0 não, 1 inteiro, 2+ espremido.</summary>
        public int MoveFit(Vector2Int a, int n)
        {
            if (IsAnchorInBounds(a, n)) return SqueezeRule.FitFull;
            if (n < 2 || !SqueezeOn) return SqueezeRule.FitNo;
            int i = SqueezeOffset(a, n);
            return i < 0 ? SqueezeRule.FitNo : 2 + i;
        }

        public bool SqueezeOn => Tuning.Get().squeezeEnabled;

        /// <summary>Passo entre dois corpos (códigos de encaixe): as células de referência podem ficar a 2 de distância, então checa por etapas.</summary>
        public bool StepFit(Vector2Int from, int fromCode, Vector2Int to, int toCode)
        {
            var rf = SqueezeRule.RefCell(from, fromCode); var rt = SqueezeRule.RefCell(to, toCode);
            if (ReachSearch.Chebyshev(rf, rt) <= 1) return rf == rt || CanStepBetween(rf, rt);
            var mid = new Vector2Int(rf.x + System.Math.Sign(rt.x - rf.x), rf.y + System.Math.Sign(rt.y - rf.y));
            return CanStepBetween(rf, mid) && CanStepBetween(mid, rt);
        }

        public bool IsSqueezedAnchor(Vector2Int a, int n) => SqueezeRule.IsSqueezed(MoveFit(a, n));

        /// <summary>Rota da andada planejada, atravessando vãos. Sem espremer ligado (ou corpo 1×1) é igual a <see cref="GetRoute"/>.</summary>
        public List<Vector2Int> GetMoveRoute(Vector2Int from, Vector2Int to, int n, int maxSteps = 0)
        {
            if (n < 2 || !SqueezeOn) return GetRoute(from, to, n, maxSteps);
            return ReachSearch.PathFit(from, to, a => MoveFit(a, n), StepFit, maxSteps);
        }

        /// <summary>Vãos da andada de from até to (−1 = sem rota). 0 para corpo 1×1 ou espremer desligado.</summary>
        /// <remarks><paramref name="step"/> = passos de uma andada: se um caminho sem vão cabe nela, é ele que a unidade faz (WalkRoute, 2026-12-25) e não há custo. 0 = só o mais curto.</remarks>
        public int MoveGaps(Vector2Int from, Vector2Int to, int n, int step = 0)
        {
            if (n < 2 || !SqueezeOn || from == to) return 0;
            if (step > 0 && ReachSearch.Chebyshev(from, to) <= step && GetRoute(from, to, n, WalkRoute.Limit(step, n)) != null) return 0;
            var r = GetMoveRoute(from, to, n, SqueezeRule.CostSearchSteps);
            if (r == null) return -1;
            return SqueezeRule.CountGaps(r, a => IsSqueezedAnchor(a, n));
        }

        /// <summary>Anchors alcançáveis (onde o corpo PODE parar) com os passos até cada um, atravessando vãos.</summary>
        public Dictionary<Vector2Int, int> GetMoveDistances(Vector2Int from, int budget, int n)
        {
            if (n < 2 || !SqueezeOn) return ReachSearch.Distances(from, budget, a => IsAnchorInBounds(a, n), CanStepBetween);
            return ReachSearch.DistancesFit(from, budget, a => MoveFit(a, n), StepFit);
        }
    }
}
