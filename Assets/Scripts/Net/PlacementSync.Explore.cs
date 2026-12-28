// Net/PlacementSync.Explore.cs
// Modo exploração (2026-12-27, Marcus): depois de vencer a camada, o grupo anda livre pelo mapa ao mesmo tempo.
// Cada jogador tem até duas ações (a que está acontecendo + a próxima). Não há timer, iniciativa nem "Confirmar".
// Ações: andar, abrir o baú, atacar e conjurar como na batalha, falar, interagir com o ambiente, descansar, mexer no inventário.
// Ação que custa mais de 3 ações (ExploreRules.LockAbove) prende o personagem: a próxima só entra quando ela acabar.
//
// Quem manda é o host:
//   cliente escolhe → ExploreOrderServerRpc(unidade, tipo, alvo, frase/magia)
//   → host põe na fila da unidade (ExploreQueue). Se nada rodava, resolve a ação (destino livre, caminho, alcance, Mana)
//   → ExploreStartClientRpc para TODOS: cada máquina executa a mesma ação, com o mesmo destino e alvo, na ordem de chegada.
//   → a máquina do host termina a ação → HostExploreDone → próxima da fila (ou o mesmo pedido continua, se a andada parou
//     no meio do caminho e o jogador não pediu outra coisa).
// Magias e ataques da exploração acertam o mapa (objetos, árvores, pedras) e o próprio conjurador, nunca os outros jogadores:
// assim o resultado não depende de onde um corpo que ainda anda em outra máquina está naquele quadro.

using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace PangeaSkirmish
{
    public partial class PlacementSync
    {
        // ── Toda máquina ──
        /// <summary>O baú da camada vencida já está no mapa?</summary>
        public bool ExploreHasChest { get; private set; }
        /// <summary>Âncora do baú (ocupa <see cref="ExploreRules.ChestFootprint"/>² células).</summary>
        public Vector2Int ExploreChest { get; private set; }
        /// <summary>Camada da exploração em curso (ordens de outra camada são ignoradas).</summary>
        public int ExploreLayer { get; private set; }

        // ── Host ──
        private bool _hostExploring;
        private readonly Dictionary<uint, ExploreQueue> _hostQueues = new Dictionary<uint, ExploreQueue>();
        private readonly Dictionary<uint, Vector2Int> _hostReserved = new Dictionary<uint, Vector2Int>();   // onde o corpo está ou vai parar
        private readonly Dictionary<uint, int> _hostSeq = new Dictionary<uint, int>();
        private readonly Dictionary<uint, bool> _hostFinal = new Dictionary<uint, bool>();                  // a andada em curso chega ao destino?
        private readonly Dictionary<uint, int> _hostCost = new Dictionary<uint, int>();                     // custo (ações) da ação em curso
        private readonly HashSet<uint> _hostRested = new HashSet<uint>();                                   // já descansou nesta camada

        /// <summary>Quem está com a mão estendida, para quem e até quando (aperto de mão: os dois precisam interagir um com o outro).</summary>
        private readonly Dictionary<uint, (uint to, float until)> _hostHands = new Dictionary<uint, (uint, float)>();

        /// <summary>O outro jogador do aperto de mão, se ainda dá para cumprimentar.</summary>
        private static Unit ShakePartner(uint me, int param)
        {
            var o = UnitRegistry.Get((uint)param);
            return o != null && (uint)param != me && !o.IsDead && !BeastAI.Controls(o) ? o : null;
        }

        /// <summary>Host: esta unidade vai agir. A mão dela se recolhe, e a de quem a esperava também, a não ser que ela venha apertar.</summary>
        private void HostHandsMove(uint id, ExploreOrder o)
        {
            _hostHands.Remove(id);
            var gone = new List<uint>();
            foreach (var kv in _hostHands) if (kv.Value.to == id && !(o.Kind == ExploreKind.Shake && (uint)o.Param == kv.Key)) gone.Add(kv.Key);
            foreach (var g in gone) _hostHands.Remove(g);
        }

        /// <summary>Host: chegou do lado do outro. Se ele já estava com a mão estendida para cá, os dois apertam; senão, espera.</summary>
        private void HostShake(Unit u, uint id, int param)
        {
            var o = ShakePartner(id, param); if (o == null) return;
            uint other = (uint)param; var at = _hostReserved.TryGetValue(other, out var r) ? r : o.anchor;
            if (!ExploreRules.InReach(u.anchor, u.stats.Footprint, at, o.stats.Footprint)) { ExploreRefusedClientRpc(id, $"{o.unitName} saiu de perto.", To(u.ownerId)); return; }
            bool both = _hostHands.TryGetValue(other, out var h) && h.to == id && Time.time <= h.until && !HostQueue(other).Running.HasValue;
            if (both) { _hostHands.Remove(other); _hostHands.Remove(id); }
            else _hostHands[id] = (other, Time.time + UnitModel3D.GreetHold);
            ExploreHandClientRpc(id, other, both);
        }

        [ClientRpc]
        private void ExploreHandClientRpc(uint unitId, uint otherId, bool both) { if (_round != null) _round.OnExploreHand(unitId, otherId, both); }

        /// <summary>O que o host decidiu para a ação da vez.</summary>
        private struct ExploreStep
        {
            public Vector2Int Dest, Target;
            public bool Final;
            public int Cost, Param;
            public string SpellId; public uint Who;
        }

        private ExploreQueue HostQueue(uint id)
        {
            if (!_hostQueues.TryGetValue(id, out var q)) { q = new ExploreQueue(); _hostQueues[id] = q; }
            return q;
        }

        private bool InGrid(Vector2Int c) => _grid != null && c.x >= 0 && c.y >= 0 && c.x < _grid.width && c.y < _grid.height;

        private static ClientRpcParams To(ulong clientId) =>
            new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };

        /// <summary>Host: camada vencida. Abre a exploração e põe o baú perto do grupo.</summary>
        public void HostBeginExplore(int layer)
        {
            if (!IsServer || _grid == null) return;
            ClearHostExplore();
            _hostExploring = true;
            ExploreLayer = layer;
            ExploreHasChest = false;   // o lugar do baú novo não pode contar o baú da camada anterior

            var sum = Vector2Int.zero; int n = 0;
            foreach (var u in _allUnits)
            {
                if (u == null || BeastAI.Controls(u) || u.IsDead) continue;
                _hostReserved[UnitRegistry.GetId(u)] = u.anchor;
                int half = u.stats.Footprint / 2;
                sum += u.anchor + new Vector2Int(half, half); n++;
            }
            var center = n > 0 ? new Vector2Int(sum.x / n, sum.y / n) : new Vector2Int(_grid.width / 2, _grid.height / 2);
            int cf = ExploreRules.ChestFootprint;
            var start = ExploreRules.CenteredAnchor(center, cf);
            var chest = ExploreRules.Nearest(start, ExploreRules.FreeSearchRadius * 3,
                            a => _grid.IsAnchorInBounds(a, cf) && !HostTaken(a, cf, 0, withChest: false)) ?? start;
            ExploreBeginClientRpc(layer, chest.x, chest.y);
        }

        private void ClearHostExplore()
        {
            _hostQueues.Clear(); _hostReserved.Clear(); _hostSeq.Clear(); _hostFinal.Clear(); _hostCost.Clear(); _hostRested.Clear(); _hostHands.Clear();
            ClearHostRestClock();   // PlacementSync.DayNight
        }

        /// <summary>Host: a exploração acabou (desceu, recuou ou fim de jogo). Esquece o baú.</summary>
        public void ExploreReset()
        {
            _hostExploring = false;
            ClearHostExplore();
            ExploreHasChest = false;
        }

        /// <summary>Host: na exploração, o estado leva onde cada corpo está ou vai parar e quem já descansou.</summary>
        public void StampExplore(StateSnapshot s)
        {
            if (!_hostExploring) return;
            foreach (var kv in _hostReserved) { s.exploreUnits.Add(kv.Key); s.exploreXY.Add(kv.Value.x); s.exploreXY.Add(kv.Value.y); }
            s.exploreRested.AddRange(_hostRested);
        }

        /// <summary>Quem reconecta na exploração recebe o baú (as posições vêm no estado, StampExplore).</summary>
        private void HostSyncExplore(ClientRpcParams target)
        {
            if (!_hostExploring || !ExploreHasChest) return;
            ExploreBeginClientRpc(ExploreLayer, ExploreChest.x, ExploreChest.y, target);
        }

        /// <summary>A âncora <paramref name="a"/> (corpo <paramref name="fp"/>) bate no lugar de outro jogador ou no baú?</summary>
        private bool HostTaken(Vector2Int a, int fp, uint self, bool withChest = true)
        {
            if (withChest && ExploreHasChest && ExploreRules.Overlaps(a, fp, ExploreChest, ExploreRules.ChestFootprint)) return true;
            foreach (var o in _allUnits)
            {
                if (o == null || BeastAI.Controls(o)) continue;   // o caído também ocupa o lugar: ele levanta ali no descanso ou na descida
                uint id = UnitRegistry.GetId(o);
                if (id == self) continue;
                // Onde o corpo vai parar (andando) ou está (parado, ou de pé de novo depois do descanso).
                var at = _hostReserved.TryGetValue(id, out var r) ? r : o.anchor;
                if (ExploreRules.Overlaps(a, fp, at, o.stats.Footprint)) return true;
            }
            return false;
        }

        /// <summary>Cliente → host: uma ordem nova para a minha unidade. <paramref name="kind"/> 0 = limpar a próxima ação.</summary>
        [ServerRpc(RequireOwnership = false)]
        public void ExploreOrderServerRpc(uint unitId, int layer, int kind, int x, int y, int param, string spellId, uint who, ServerRpcParams rpc = default)
        {
            if (!_hostExploring || layer != ExploreLayer) return;
            if (kind < (int)ExploreKind.None || kind > (int)ExploreKind.Shake) return;
            if (!OwnsUnit(unitId, rpc.Receive.SenderClientId, out var u) || u.IsDead) return;
            var q = HostQueue(unitId);
            var o = new ExploreOrder((ExploreKind)kind, new Vector2Int(x, y), param, spellId, who);
            if (o.Kind == ExploreKind.OpenChest) o.Target = ExploreChest;   // o host não confia na posição que veio
            // Ação longa (mais de 3 ações) em curso: o personagem está preso nela, nada entra na fila até ela acabar.
            if (o.Kind != ExploreKind.None && q.Running.HasValue && _hostCost.TryGetValue(unitId, out int busy) && ExploreRules.Locks(busy))
            {
                ExploreRefusedClientRpc(unitId, $"Preso em {ExploreRules.Label(q.Running.Value.Kind)} até terminar.", To(u.ownerId));
                return;
            }
            if (q.Push(o)) HostStartNext(u, q);
            else BroadcastQueue(unitId, q);
        }

        private void BroadcastQueue(uint id, ExploreQueue q)
        {
            var r = q.Running; var w = q.Waiting;
            ExploreQueueClientRpc(id, (int)(r?.Kind ?? ExploreKind.None), (int)(w?.Kind ?? ExploreKind.None),
                                  w?.Target.x ?? 0, w?.Target.y ?? 0);
        }

        /// <summary>Host: começa a ação da vez da unidade (ou a seguinte, se esta não tiver como acontecer).</summary>
        private void HostStartNext(Unit u, ExploreQueue q)
        {
            uint id = UnitRegistry.GetId(u);
            while (q.Running.HasValue)
            {
                var o = q.Running.Value;
                if (HostResolve(u, id, o, out var step, out string why))
                {
                    _hostReserved[id] = step.Dest;
                    _hostFinal[id] = step.Final;
                    _hostCost[id] = step.Cost;
                    if (o.Kind == ExploreKind.Rest) _hostRested.Add(id);
                    HostHandsMove(id, o);
                    int seq = (_hostSeq.TryGetValue(id, out int s) ? s : 0) + 1;
                    _hostSeq[id] = seq;
                    var w = q.Waiting;
                    ExploreStartClientRpc(id, seq, (int)o.Kind, step.Dest.x, step.Dest.y, step.Final, step.Target.x, step.Target.y,
                                          step.Cost, step.Param, step.SpellId ?? "", step.Who,
                                          (int)(w?.Kind ?? ExploreKind.None), w?.Target.x ?? 0, w?.Target.y ?? 0);
                    return;
                }
                if (!string.IsNullOrEmpty(why)) ExploreRefusedClientRpc(id, why, To(u.ownerId));
                q.Drop();
            }
            _hostReserved[id] = u.anchor;
            _hostCost.Remove(id);
            BroadcastQueue(id, q);
        }

        /// <summary>
        /// Host: como a ordem acontece, a partir de onde a unidade está agora. false = não acontece
        /// (<paramref name="why"/> vazio quando não há o que avisar, ex.: clicou onde já está).
        /// </summary>
        private bool HostResolve(Unit u, uint id, ExploreOrder o, out ExploreStep step, out string why)
        {
            step = new ExploreStep { Dest = u.anchor, Target = o.Target, Final = true, Cost = 1, Param = o.Param, SpellId = o.SpellId, Who = o.Who };
            why = null;
            int fp = u.stats.Footprint;
            switch (o.Kind)
            {
                case ExploreKind.Walk:
                case ExploreKind.OpenChest:
                case ExploreKind.Interact:
                case ExploreKind.Shake:
                    return HostResolveWalk(u, id, o, ref step, out why);

                case ExploreKind.Attack:
                {
                    if (!InGrid(o.Target)) { why = "Mira fora do mapa."; return false; }
                    if (GridManager.FootprintGap(u.anchor, fp, o.Target, 1) > u.AimRangeTo(u.anchor, o.Target)) { why = "Fora de alcance: chegue mais perto."; return false; }
                    step.Cost = Mathf.Max(1, u.stats.AttackTicks);
                    return true;
                }
                case ExploreKind.Spell:
                {
                    var plain = SpellCatalog.Get(o.SpellId); if (plain != null) step.Param = SpellBoosts.Clamp(plain, o.Param);
                    var d = plain != null ? SpellBoosts.Apply(plain, step.Param) : null;
                    if (d == null || !ExploreSpellAllowed(d)) { why = "Essa magia não vale na exploração."; return false; }
                    if (u.currentMana < d.ManaPart || u.currentStamina < d.StaminaPart) { why = $"Sem recurso para {d.displayName} ({d.CostText})."; return false; }
                    if (o.Who != 0)
                    {   // cura num companheiro
                        var mate = d.effect == SpellEffect.Heal ? ShakePartner(id, (int)o.Who) : null;
                        if (mate == null) { why = "Não dá para mirar em outro jogador."; return false; }
                        var at = _hostReserved.TryGetValue(o.Who, out var there) ? there : mate.anchor; step.Target = at;
                        if (GridManager.FootprintGap(u.anchor, fp, at, mate.stats.Footprint) > SpellResolver.ReachTo(u, d, u.anchor, at, mate.stats.Footprint)) { why = "Fora de alcance: chegue mais perto."; return false; }
                    }
                    else if (ExploreSpellAimed(d))
                    {
                        bool moves = ExploreSpellMoves(d);
                        var aim = ExploreRules.SpellClicked(o.Target, fp, moves);   // o alvo vem como âncora; alcance e borda se medem na célula clicada
                        if (!InGrid(aim)) { why = "Mira fora do mapa."; return false; }
                        // No chão, a mesma conta da área que a mira mostra (PlanningController.RefreshSpellZone): até o corpo que caberia ali. Num objeto, até a célula.
                        int body = HighGround.Range(SpellResolver.Reach(u, d), true, SpellResolver.UsesHeight(d) ? HighGround.Levels(_grid, u.anchor, fp, o.Target, fp) : 0);
                        if (!moves && GridManager.FootprintGap(u.anchor, fp, o.Target, fp) > body && GridManager.FootprintGap(u.anchor, fp, aim, 1) > SpellResolver.AimReachTo(u, d, u.anchor, aim))
                        { why = "Fora de alcance: chegue mais perto."; return false; }
                        if (moves) step.Target = ExploreRules.Clamp(o.Target, fp, _grid.width, _grid.height);
                        step.Dest = SpellLanding(u, d, step.Target);
                    }
                    step.Cost = Mathf.Max(1, TickRules.Duration(u, ActionType.Spell, false, d));
                    return true;
                }
                case ExploreKind.Talk:
                    step.Param = Mathf.Clamp(o.Param, 0, ExploreRules.Phrases.Length - 1);
                    return true;
                case ExploreKind.Rest:
                    if (_hostRested.Contains(id)) { why = "Você já descansou neste node."; return false; }
                    step.Cost = ExploreRules.RestCost;
                    return true;
                case ExploreKind.Inventory:
                    return true;
            }
            return false;
        }

        /// <summary>A magia leva o corpo até o alvo (Dash, Passo do vento).</summary>
        public static bool ExploreSpellMoves(SpellDef d) => d != null && (d.effect == SpellEffect.Leap || d.effect == SpellEffect.Teleport);

        /// <summary>
        /// Host: onde o corpo fica depois da magia, pela mesma conta que a resolve. É o destino do começo: quando a exploração acaba, cada
        /// máquina põe a unidade ali, e sem isto o Dash e o Passo do vento eram desfeitos na descida.
        /// </summary>
        private Vector2Int SpellLanding(Unit u, SpellDef d, Vector2Int target)
        {
            var only = new List<Unit> { u };
            if (d.effect == SpellEffect.Leap) return DashRule.Trace(u.anchor, target, u.stats.Footprint, SpellResolver.Reach(u, d), new GameDashWorld(u, only, _grid, SpellField.Current)).End;
            if (d.effect == SpellEffect.Teleport) return SpellResolver.WindLanding(u, new PlannedSpell { SpellId = d.id, TargetTile = target }, only, _grid) ?? u.anchor;
            return u.anchor;
        }

        /// <summary>Magias que fazem sentido sem inimigos: fora a Muralha (precisa dos blocos planejados) e a Visão arcana (vê a fila inimiga).</summary>
        public static bool ExploreSpellAllowed(SpellDef d) =>
            d != null && d.effect != SpellEffect.Barrier && d.effect != SpellEffect.Foresight;

        /// <summary>A magia precisa de um ponto no mapa? (as de preparo e as sem alcance caem em quem conjura; o Dash mira a direção)</summary>
        public static bool ExploreSpellAimed(SpellDef d) =>
            d != null && !SpellResolver.IsPrep(d.effect) && (d.range > 0 || d.effect == SpellEffect.Leap || d.effect == SpellEffect.Teleport);

        /// <summary>Host: até onde vai a andada (andar, ir ao baú, ir até um objeto para interagir).</summary>
        private bool HostResolveWalk(Unit u, uint id, ExploreOrder o, ref ExploreStep step, out string why)
        {
            why = null;
            int fp = u.stats.Footprint;
            System.Func<Vector2Int, bool> free = a => _grid.IsAnchorInBounds(a, fp) && !HostTaken(a, fp, id);
            Vector2Int goal;
            List<Vector2Int> route = null;

            if (o.Kind == ExploreKind.Walk)
            {
                var g = ExploreRules.Nearest(o.Target, ExploreRules.FreeSearchRadius, free);
                if (!g.HasValue) { why = "Não há lugar livre aí."; return false; }
                goal = g.Value;
                if (goal == u.anchor) return false;   // já está lá
                route = _grid.GetMoveRoute(u.anchor, goal, fp);
                if (route == null) { why = "Não há caminho até lá."; return false; }
            }
            else
            {
                RectInt box;
                if (o.Kind == ExploreKind.OpenChest)
                {
                    if (!ExploreHasChest) { why = "O baú ainda não apareceu."; return false; }
                    box = new RectInt(ExploreChest.x, ExploreChest.y, ExploreRules.ChestFootprint, ExploreRules.ChestFootprint);
                }
                else if (o.Kind == ExploreKind.Shake)
                {
                    var other = ShakePartner(id, o.Param);
                    if (other == null) { why = "Não dá para cumprimentar agora."; return false; }
                    var at = _hostReserved.TryGetValue((uint)o.Param, out var r) ? r : other.anchor;   // andando: vai até onde ele vai parar
                    box = new RectInt(at.x, at.y, other.stats.Footprint, other.stats.Footprint);
                    step.Target = at;
                }
                else
                {
                    if (_grid.ObjectIdAt(o.Target.x, o.Target.y) == null) { why = "Não há nada para interagir aí."; return false; }
                    var p = _grid.PropAt(o.Target.x, o.Target.y);
                    box = p != null ? new RectInt(p.x, p.y, p.Size.x, p.Size.y) : new RectInt(o.Target.x, o.Target.y, 1, 1);
                }
                if (ExploreRules.InReach(u.anchor, fp, box)) return true;   // já está do lado: só faz
                goal = u.anchor; int tries = 0;
                foreach (var spot in ExploreRules.SpotsAround(box, fp, u.anchor))
                {
                    if (!free(spot)) continue;
                    route = _grid.GetMoveRoute(u.anchor, spot, fp);
                    if (route != null) { goal = spot; break; }
                    if (++tries >= 8) break;   // cada tentativa é uma busca no mapa: chega de 8
                }
                if (route == null) { why = o.Kind == ExploreKind.OpenChest ? "Não há caminho até o baú." : "Não há caminho até lá."; return false; }
            }

            if (route.Count == 0) return true;
            int end = ExploreRules.LegEnd(route, ExploreRules.LegTiles(u.stats.MoveStep), free);
            if (end < 0) { why = "O caminho está tomado."; return false; }
            step.Dest = route[end];
            step.Final = end == route.Count - 1;
            return true;
        }

        /// <summary>Host: a máquina do host terminou a ação <paramref name="seq"/> da unidade. Segue a fila.</summary>
        public void HostExploreDone(uint unitId, int seq)
        {
            if (!IsServer || !_hostExploring) return;
            if (!_hostSeq.TryGetValue(unitId, out int cur) || cur != seq) return;
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            var q = HostQueue(unitId);
            bool arrived = !_hostFinal.TryGetValue(unitId, out bool f) || f;
            _hostCost.Remove(unitId);
            if (q.Running.HasValue && q.Running.Value.Kind == ExploreKind.Rest && !u.IsDead)
            {
                HostRestFinished(unitId);   // PlacementSync.DayNight
                ExploreRestedClientRpc(unitId);
            }
            var done = q.Running;
            if (!u.IsDead && arrived && done.HasValue && done.Value.Kind == ExploreKind.Shake && !q.Waiting.HasValue) HostShake(u, unitId, done.Value.Param);
            if (!u.IsDead && q.Advance(arrived)) { HostStartNext(u, q); return; }
            q.Clear();
            _hostReserved[unitId] = u.anchor;
            BroadcastQueue(unitId, q);
        }

        [ClientRpc]
        private void ExploreBeginClientRpc(int layer, int cx, int cy, ClientRpcParams target = default)
        {
            ExploreLayer = layer;
            ExploreChest = new Vector2Int(cx, cy);
            ExploreHasChest = true;
            if (_round != null) _round.OnExploreChest();
        }

        [ClientRpc]
        private void ExploreStartClientRpc(uint unitId, int seq, int kind, int dx, int dy, bool final, int tx, int ty,
                                           int cost, int param, string spellId, uint who, int waitKind, int wx, int wy)
        {
            if (_round != null)
                _round.OnExploreStart(unitId, new RoundManager.ExploreRun
                {
                    Seq = seq, Kind = (ExploreKind)kind, Dest = new Vector2Int(dx, dy), Final = final,
                    Target = new Vector2Int(tx, ty), Cost = cost, Param = param, SpellId = spellId, Who = who,
                }, (ExploreKind)waitKind, new Vector2Int(wx, wy));
        }

        [ClientRpc]
        private void ExploreRestedClientRpc(uint unitId)
        {
            if (_round != null) _round.OnExploreRested(unitId);
        }

        [ClientRpc]
        private void ExploreQueueClientRpc(uint unitId, int runKind, int waitKind, int wx, int wy)
        {
            if (_round != null) _round.OnExploreQueue(unitId, (ExploreKind)runKind, (ExploreKind)waitKind, new Vector2Int(wx, wy));
        }

        [ClientRpc]
        private void ExploreRefusedClientRpc(uint unitId, string why, ClientRpcParams target = default)
        {
            if (_round != null) _round.OnExploreRefused(unitId, why);
        }
    }
}
