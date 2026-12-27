// Net/PlacementSync.Explore.cs
// Pós-batalha em tempo real (2026-12-27, Marcus): depois de vencer a camada, o grupo anda livre pelo mapa ao mesmo tempo.
// Cada jogador tem até duas ações (a que está acontecendo + a próxima). Não há timer, iniciativa nem "Confirmar".
//
// Quem manda é o host:
//   cliente clica → ExploreOrderServerRpc(unidade, tipo, alvo)
//   → host põe na fila da unidade (ExploreQueue). Se nada rodava, resolve o trecho (destino livre, caminho, limite de casas)
//   → ExploreStartClientRpc para TODOS: cada máquina anda a unidade até o MESMO destino, do anchor onde ela está.
//   → a máquina do host termina a andada → HostExploreDone → próxima ação da fila (ou o mesmo pedido continua, se o trecho
//     não chegou ao destino e o jogador não pediu outra coisa).
// Como o destino vai pronto no RPC e cada máquina executa os começos em ordem, todo mundo termina no mesmo lugar, mesmo que
// uma máquina ande um pouco atrasada.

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
        /// <summary>Camada do pós-batalha em curso (ordens de outra camada são ignoradas).</summary>
        public int ExploreLayer { get; private set; }

        // ── Host ──
        private bool _hostExploring;
        private readonly Dictionary<uint, ExploreQueue> _hostQueues = new Dictionary<uint, ExploreQueue>();
        private readonly Dictionary<uint, Vector2Int> _hostReserved = new Dictionary<uint, Vector2Int>();   // onde o corpo está ou vai parar
        private readonly Dictionary<uint, int> _hostSeq = new Dictionary<uint, int>();
        private readonly Dictionary<uint, bool> _hostFinal = new Dictionary<uint, bool>();                  // o trecho em curso chega ao destino?

        private ExploreQueue HostQueue(uint id)
        {
            if (!_hostQueues.TryGetValue(id, out var q)) { q = new ExploreQueue(); _hostQueues[id] = q; }
            return q;
        }

        private static ClientRpcParams To(ulong clientId) =>
            new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };

        /// <summary>Host: camada vencida. Abre o pós-batalha e põe o baú perto do grupo.</summary>
        public void HostBeginExplore(int layer)
        {
            if (!IsServer || _grid == null) return;
            _hostExploring = true;
            ExploreLayer = layer;
            _hostQueues.Clear(); _hostReserved.Clear(); _hostSeq.Clear(); _hostFinal.Clear();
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

        /// <summary>Host: o pós-batalha acabou (desceu, recuou ou fim de jogo). Toda máquina: esquece o baú.</summary>
        public void ExploreReset()
        {
            _hostExploring = false;
            _hostQueues.Clear(); _hostReserved.Clear(); _hostSeq.Clear(); _hostFinal.Clear();
            ExploreHasChest = false;
        }

        /// <summary>Quem reconecta no pós-batalha recebe o baú (as posições se acertam na próxima ação de cada um).</summary>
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
                if (o == null || o.IsDead || BeastAI.Controls(o)) continue;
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
        public void ExploreOrderServerRpc(uint unitId, int layer, int kind, int x, int y, ServerRpcParams rpc = default)
        {
            if (!_hostExploring || layer != ExploreLayer) return;
            if (kind < (int)ExploreKind.None || kind > (int)ExploreKind.OpenChest) return;
            if (!OwnsUnit(unitId, rpc.Receive.SenderClientId, out var u) || u.IsDead) return;
            var q = HostQueue(unitId);
            var o = new ExploreOrder((ExploreKind)kind, new Vector2Int(x, y));
            if (o.Kind == ExploreKind.OpenChest) o.Target = ExploreChest;   // o host não confia na posição que veio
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
                if (HostResolveLeg(u, id, o, out var dest, out bool final, out string why))
                {
                    _hostReserved[id] = dest;
                    _hostFinal[id] = final;
                    int seq = (_hostSeq.TryGetValue(id, out int s) ? s : 0) + 1;
                    _hostSeq[id] = seq;
                    var w = q.Waiting;
                    ExploreStartClientRpc(id, seq, (int)o.Kind, dest.x, dest.y, final,
                                          (int)(w?.Kind ?? ExploreKind.None), w?.Target.x ?? 0, w?.Target.y ?? 0);
                    return;
                }
                if (!string.IsNullOrEmpty(why)) ExploreRefusedClientRpc(id, why, To(u.ownerId));
                q.Drop();
            }
            _hostReserved[id] = u.anchor;
            BroadcastQueue(id, q);
        }

        /// <summary>
        /// Host: até onde vai o trecho desta ordem, a partir de onde a unidade está agora. false = não acontece
        /// (<paramref name="why"/> vazio quando não há o que avisar, ex.: clicou onde já está).
        /// </summary>
        private bool HostResolveLeg(Unit u, uint id, ExploreOrder o, out Vector2Int dest, out bool final, out string why)
        {
            dest = u.anchor; final = true; why = null;
            int fp = u.stats.Footprint;
            System.Func<Vector2Int, bool> free = a => _grid.IsAnchorInBounds(a, fp) && !HostTaken(a, fp, id);
            Vector2Int goal;
            List<Vector2Int> route = null;

            if (o.Kind == ExploreKind.OpenChest)
            {
                if (!ExploreHasChest) { why = "O baú ainda não apareceu."; return false; }
                if (ExploreRules.InChestReach(u.anchor, fp, ExploreChest)) return true;   // já está do lado: só abre
                goal = u.anchor; int tries = 0;
                foreach (var spot in ExploreRules.ChestSpots(ExploreChest, fp, u.anchor))
                {
                    if (!free(spot)) continue;
                    route = _grid.GetMoveRoute(u.anchor, spot, fp);
                    if (route != null) { goal = spot; break; }
                    if (++tries >= 8) break;   // cada tentativa é uma busca no mapa: chega de 8
                }
                if (route == null) { why = "Não há caminho até o baú."; return false; }
            }
            else
            {
                var g = ExploreRules.Nearest(o.Target, ExploreRules.FreeSearchRadius, free);
                if (!g.HasValue) { why = "Não há lugar livre aí."; return false; }
                goal = g.Value;
                if (goal == u.anchor) return false;   // já está lá
                route = _grid.GetMoveRoute(u.anchor, goal, fp);
                if (route == null) { why = "Não há caminho até lá."; return false; }
            }

            if (route.Count == 0) return true;
            int end = ExploreRules.LegEnd(route, ExploreRules.LegTiles(u.stats.MoveStep), free);
            if (end < 0) { why = "O caminho está tomado."; return false; }
            dest = route[end];
            final = end == route.Count - 1;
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
        private void ExploreStartClientRpc(uint unitId, int seq, int kind, int dx, int dy, bool final, int waitKind, int wx, int wy)
        {
            if (_round != null)
                _round.OnExploreStart(unitId, seq, (ExploreKind)kind, new Vector2Int(dx, dy), final,
                                      (ExploreKind)waitKind, new Vector2Int(wx, wy));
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
