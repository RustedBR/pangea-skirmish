using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// IA de multidão (2026-12-25, Marcus: "melhorar a IA, o pathfinding"). Rápida o bastante para 50 soldados:
    /// • o caminho é o REAL (campo de distância por rota: árvores, cristas, altura), não a linha reta — não fica preso atrás de um tronco;
    /// • cada um escolhe um lugar livre em volta do alvo, contando para onde os companheiros já vão — sem empilhar e "encostar e parar";
    /// • quem atira para de longe, com a linha de tiro livre;
    /// • o alvo é o que dá para alcançar antes e cair mais rápido, sem todos irem no mesmo.
    /// Na batalha dos exércitos cada soldado revê o resto da fila a cada ação (<see cref="Replan"/>).
    /// Determinística: só estado da batalha, contas inteiras e desempates fixos.
    /// </summary>
    public static class SoldierAI
    {
        private const int Nearest = 6;         // quantos inimigos mais perto entram na escolha
        private static SimTerrain _terrain; private static GridManager _grid; private static int _version, _w, _h;
        private static readonly Dictionary<Unit, Unit> _target = new Dictionary<Unit, Unit>();
        private const int Ahead = 4;           // ações do round
        private static readonly List<(Vector2Int[] at, int fp)> _taken = new List<(Vector2Int[], int)>();

        /// <summary>Terreno com cache, refeito quando algo cai ou o mapa cresce.</summary>
        internal static SimTerrain TerrainOf(GridManager grid)
        {
            if (_terrain == null || _grid != grid || _version != grid.TerrainVersion || _w != grid.width || _h != grid.height)
            {
                if (_grid != grid) _target.Clear();
                _fields.Clear();
                _terrain = new SimTerrain(grid); _grid = grid; _version = grid.TerrainVersion; _w = grid.width; _h = grid.height;
            }
            return _terrain;
        }

        /// <summary>Monta o plano para <paramref name="ticks"/> ações: chegar a um lugar bom, Fúria se sobrar tempo, golpes.</summary>
        public static bool Plan(Unit self, List<Unit> units, GridManager grid, int ticks)
        {
            if (self == null || self.IsDead || grid == null) return false;
            self.ResetPlan(); self.RecomputeTickBudget();
            ticks = Mathf.Min(ticks, self.remainingAP);
            var terrain = TerrainOf(grid);
            var target = Choose(self, units, terrain);
            if (target == null) { self.RecomputeTickBudget(); return false; }
            _target[self] = target;
            CollectTaken(self, self.plannedAnchor, units, (self.EffectiveMoveStep + 2) * Mathf.Max(1, ticks) + 8);
            int moveCost = Mathf.Max(1, TickRules.Duration(self, ActionType.Move, false)), atkCost = Mathf.Max(1, TickRules.Duration(self, ActionType.Attack, false));
            int act = 0;
            while (ticks >= moveCost && !CanStrike(self, self.plannedAnchor, target, terrain))
            {
                var next = Step(self, self.plannedAnchor, target, act++, terrain);
                if (next == self.plannedAnchor) break;
                IntentBuilder.AddMove(self, next); ticks -= moveCost;
            }
            if (CanStrike(self, self.plannedAnchor, target, terrain))
            {
                // Fúria antes do golpe. Arma de várias ações (arco, cajado): só na sobra, sem perder um tiro.
                int fury = Mathf.Max(1, TickRules.Duration(self, ActionType.Spell, false, SpellCatalog.Get("Fury")));
                bool spare = atkCost == 1 ? ticks > fury : ticks >= fury && (ticks - fury) / atkCost == ticks / atkCost;
                if (spare && self.furyReady <= 0f && IntentBuilder.TrySelfSpell(self, "Fury")) ticks -= fury;
                for (; ticks >= atkCost; ticks -= atkCost)
                {
                    self.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor });
                    self.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = self.plannedAttacks.Count - 1 });
                }
            }
            else for (; ticks >= atkCost && IntentBuilder.TryWall(self, target, grid); ticks -= atkCost) { }   // ele está no alto: derruba a Muralha, a crista ou o objeto
            self.RecomputeTickBudget();
            return self.actionSequence.Count > 0;
        }

        /// <summary>Refaz o resto da fila com o que está acontecendo agora. Não mexe em ação começada nem na espera de uma reação.</summary>
        public static void Replan(Unit u, List<Unit> units, GridManager grid, int ticks)
        {
            if (u == null || u.IsDead || ticks <= 0 || !BeastAI.Controls(u)) return;
            foreach (var q in u.queue) if (q.IsReaction || q.IsLost || q.Elapsed > 0 || q.Paid) return;
            u.carriedTicks = 0; u.queue.Clear();   // o plano novo parte de onde o corpo ESTÁ, não do fim da fila velha (Unit.PlanStartAnchor)
            Plan(u, units, grid, ticks);
            u.BuildQueueFromPlan();
            if (u.HoldingWalkPose && (u.queue.Count == 0 || u.queue[0].Type != ActionType.Move)) u.ReleaseWalkPose();
        }

        /// <summary>Uma andada na direção do alvo pelo caminho real, num lugar livre. Devolve <paramref name="pos"/> se não há para onde melhorar.</summary>
        public static Vector2Int StepToward(Unit self, Vector2Int pos, Unit target, List<Unit> others, GridManager grid)
        {
            CollectTaken(self, pos, others, self.EffectiveMoveStep + 8);
            return Step(self, pos, target, Ahead - 1, TerrainOf(grid));
        }

        private static int Gap(Vector2Int a, int fp, Unit o) => GridManager.FootprintGap(a, fp, o.anchor, o.stats.Footprint);

        private static bool CanStrike(Unit self, Vector2Int at, Unit target, SimTerrain terrain)
        {
            int fp = self.stats.Footprint, g = Gap(at, fp, target);
            return g <= self.RangeTo(at, target) && (g <= 1 || !terrain.ShotBlocked(at, fp, target.anchor, target.stats.Footprint));
        }

        /// <summary>O alvo está no alto de algo e a arma não o pega daqui nem de nenhum lugar do chão?</summary>
        internal static bool Above(Unit self, Vector2Int at, Unit target, GridManager grid)
        {
            int fp = self.stats.Footprint, tfp = target.stats.Footprint; if (!grid.OnTop(target.anchor, tfp)) return false; var t = TerrainOf(grid);
            return !CanStrike(self, at, target, t) && (t.Perched(target.anchor, tfp, fp, self.EffectiveAttackRange, self.IsRanged) || t.GoalDist(at, target.anchor, tfp, fp) >= SimTerrain.Unreachable);
        }

        /// <summary>Alvo: ações até alcançar, golpes para cair, quantos companheiros já vão nele; quem já era o alvo tem preferência.</summary>
        private static Unit Choose(Unit self, List<Unit> units, SimTerrain terrain)
        {
            int fp = self.stats.Footprint, step = Mathf.Max(1, self.EffectiveMoveStep), range = self.EffectiveAttackRange;
            var foes = new List<(int gap, uint id, Unit u)>();
            foreach (var o in units) if (o != null && o != self && !o.IsDead && o.IsHostileTo(self)) foes.Add((Gap(self.anchor, fp, o), UnitRegistry.GetId(o), o));
            foes.Sort((a, b) => a.gap != b.gap ? a.gap.CompareTo(b.gap) : a.id.CompareTo(b.id));
            Unit best = null; int bestScore = int.MaxValue;
            for (int i = 0; i < foes.Count && i < Nearest; i++)
            {
                var o = foes[i].u;
                int far = CanStrike(self, self.anchor, o, terrain) ? 0 : terrain.Perched(o.anchor, o.stats.Footprint, fp, range, self.IsRanged) ? SimTerrain.Unreachable   // no alto da crista, como na Muralha: só se não houver outro
                        : Mathf.Max(1, Far(terrain, self.anchor, o.anchor, o.stats.Footprint, fp) - (range - 1));
                int mates = 0;
                foreach (var m in units) if (m != null && m != self && !m.IsDead && !m.IsHostileTo(self) && _target.TryGetValue(m, out var mt) && mt == o) mates++;
                int score = (far + step - 1) / step * 12 + o.currentHP / 4 + mates * 4 + far / 4 - (_target.TryGetValue(self, out var old) && old == o ? 5 : 0);
                if (score < bestScore) { bestScore = score; best = o; }
            }
            return best;
        }

        /// <summary>Passos que faltam até colar no alvo, por caminho largo; se só há vão, pelos vãos.</summary>
        private static int Far(SimTerrain t, Vector2Int a, Vector2Int goal, int goalFp, int fp)
        {
            int d = WideField(t, goal, goalFp, fp)[a.y * t.W + a.x];
            return d >= 0 ? d : t.GoalDist(a, goal, goalFp, fp);
        }

        private static readonly Dictionary<long, short[]> _fields = new Dictionary<long, short[]>();
        private static Vector2Int[] _queue = new Vector2Int[0];

        /// <summary>Distância por rota até colar no alvo, de todo o mapa, sem se espremer (−1 = não chega). Uma busca serve a todos os que miram o mesmo alvo.</summary>
        private static short[] WideField(SimTerrain t, Vector2Int goal, int goalFp, int fp)
        {
            long key = ((long)goal.x << 40) | ((long)goal.y << 24) | ((long)goalFp << 16) | (long)fp;
            if (_fields.TryGetValue(key, out var hit)) return hit;
            int n = t.W * t.H, head = 0, tail = 0; var d = new short[n]; for (int i = 0; i < n; i++) d[i] = -1;
            if (_queue.Length < n) _queue = new Vector2Int[n];
            for (int x = goal.x - fp - 1; x <= goal.x + goalFp; x++)
            for (int y = goal.y - fp - 1; y <= goal.y + goalFp; y++)
            {
                var a = new Vector2Int(x, y);
                if (x < 0 || y < 0 || x >= t.W || y >= t.H || !t.InBounds(a, fp) || GridManager.FootprintGap(a, fp, goal, goalFp) > 1) continue;
                d[y * t.W + x] = 0; _queue[tail++] = a;
            }
            while (head < tail)
            {
                var c = _queue[head++]; int dc = d[c.y * t.W + c.x];
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int x = c.x + dx, y = c.y + dy;
                    if (x < 0 || y < 0 || x >= t.W || y >= t.H || d[y * t.W + x] >= 0) continue;
                    var a = new Vector2Int(x, y);
                    if (!t.InBounds(a, fp) || !t.CanStep(a, c) || t.WallBars(a, c, fp)) continue;
                    d[y * t.W + x] = (short)(dc + 1); _queue[tail++] = a;
                }
            }
            if (_fields.Count > 128) _fields.Clear();
            _fields[key] = d;
            return d;
        }

        /// <summary>Corpos por perto e onde cada um vai estar depois de cada ação: os inimigos onde estão, os companheiros nas paradas que já planejaram.</summary>
        private static void CollectTaken(Unit self, Vector2Int pos, List<Unit> units, int reach)
        {
            _taken.Clear();
            foreach (var o in units)
            {
                if (o == null || o == self || o.IsDead) continue;
                if (ReachSearch.Chebyshev(o.anchor, pos) > reach * 2) continue;
                var stops = new Vector2Int[Ahead]; var at = o.anchor; bool mate = !o.IsHostileTo(self);
                for (int k = 0; k < Ahead; k++) { if (mate && k < o.queue.Count && o.queue[k].Type == ActionType.Move) at = o.queue[k].Dest; stops[k] = at; }
                _taken.Add((stops, o.stats.Footprint));
            }
        }

        private static bool Free(Vector2Int a, int fp, int act)
        {
            act = Mathf.Min(act, Ahead - 1);
            foreach (var (at, ofp) in _taken) { var b = at[act]; if (a.x < b.x + ofp && a.x + fp > b.x && a.y < b.y + ofp && a.y + fp > b.y) return false; }
            return true;
        }

        private static readonly List<Vector2Int> _around = new List<Vector2Int>();
        private static readonly HashSet<Vector2Int> _seen = new HashSet<Vector2Int>();

        /// <summary>Lugares a que se chega em <paramref name="budget"/> passos SEM atravessar ninguém: quem está parado no caminho conta como obstáculo.</summary>
        private static List<Vector2Int> Around(SimTerrain t, Vector2Int from, int budget, int fp, int act)
        {
            _around.Clear(); _seen.Clear(); _around.Add(from); _seen.Add(from);
            int k = Mathf.Min(act, Ahead - 1), head = 0;
            for (int s = 0; s < budget; s++)
                for (int end = _around.Count; head < end; head++)
                {
                    var c = _around[head];
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var a = new Vector2Int(c.x + dx, c.y + dy);
                        if (_seen.Contains(a) || !t.InBounds(a, fp) || !t.CanStep(c, a) || t.WallBars(c, a, fp)) continue;
                        bool hits = false;
                        foreach (var (at, ofp) in _taken)
                        {
                            float pen = GridManager.FootprintPenetration(a, fp, at[k], ofp);
                            if (pen > WalkRoute.OverlapLimit(fp, ofp) + 0.001f && pen > GridManager.FootprintPenetration(from, fp, at[k], ofp) + 0.001f) { hits = true; break; }
                        }
                        if (hits) continue;
                        _seen.Add(a); _around.Add(a);
                    }
                }
            return _around;
        }

        private static Vector2Int Step(Unit self, Vector2Int pos, Unit target, int act, SimTerrain terrain)
        {
            int fp = self.stats.Footprint, range = self.EffectiveAttackRange, tfp = target.stats.Footprint; bool ranged = self.IsRanged;
            // Sem caminho largo até o alvo, vale atravessar os vãos.
            bool wide = WideField(terrain, target.anchor, tfp, fp)[pos.y * terrain.W + pos.x] >= 0;
            Vector2Int best = pos; int bestScore = Score(pos);
            foreach (var a in wide ? (IReadOnlyList<Vector2Int>)Around(terrain, pos, self.EffectiveMoveStep, fp, act) : terrain.ReachableMove(pos, self.EffectiveMoveStep, fp))
            {
                if (a == pos || !Free(a, fp, act)) continue;
                int s = Score(a);
                if (s < bestScore || (s == bestScore && best != pos && IntentBuilder.Before(a, best))) { bestScore = s; best = a; }
            }
            return best;

            // Menor = melhor. Lugar de onde já dá para golpear: o mais perto (corpo a corpo) ou o mais longe do inimigo (quem atira), e o alto
            // antes do baixo (o alcance é o que ESTE lugar dá). Sem alcance ainda: o que falta por rota.
            int Score(Vector2Int a)
            {
                int walk = ReachSearch.Chebyshev(pos, a), g = GridManager.FootprintGap(a, fp, target.anchor, tfp);
                int st = terrain.HighLevels(a, fp, target.anchor, tfp);
                if (g <= HighGround.Range(range, ranged, st) && (g <= 1 || !terrain.ShotBlocked(a, fp, target.anchor, tfp))) return ranged ? Mathf.Max(0, range - g) * 3 + walk - 4 * st : walk - 2 * st;
                int d = wide ? WideField(terrain, target.anchor, tfp, fp)[a.y * terrain.W + a.x] : terrain.GoalDist(a, target.anchor, tfp, fp);
                if (d < 0) d = SimTerrain.Unreachable;
                return 1000 + (d >= SimTerrain.Unreachable ? 4000 + g : d) * 8 + (a == pos ? 0 : 1);
            }
        }
    }
}
