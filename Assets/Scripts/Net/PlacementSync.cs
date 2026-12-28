// Net/PlacementSync.cs
// NetworkBehaviour responsável pelo posicionamento de unidades no início da batalha.
// Spawn: host cria junto do RoomManager (via NetBootstrap.SpawnRoomManager).
//
// Fluxo:
//   Cliente em fase Placement clica em célula válida da sua zona
//   → PlaceUnitServerRpc(x, y)
//   → host valida (zona, célula livre, não-void)
//   → atribui uint unitId sequencial
//   → SpawnUnitClientRpc para TODOS
//   → cada cliente instancia Unit LOCALMENTE e registra no UnitRegistry

using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace PangeaSkirmish
{
    public partial class PlacementSync : NetworkBehaviour
    {
        public static PlacementSync Instance { get; private set; }

        // ---- Referências injetadas pelo GameBootstrap -------------------------
        private GridManager _grid;
        private BattleHUD _hud;
        private Camera _cam;
        private CameraController _camCtrl;
        private RoundManager _round;
        private PlanningController _planner;
        private TileEffectManager _tileFx;
        private GameTuning _tuning;

        // ---- Estado servidor -------------------------------------------------
        private uint _nextUnitId = 1;
        private readonly HashSet<Vector2Int> _occupiedCells = new HashSet<Vector2Int>();
        private readonly List<(ulong clientId, uint unitId)> _placements = new List<(ulong, uint)>();

        // ---- Estado cliente local --------------------------------------------
        private bool _gridReady;
        private bool _placementDone;
        private List<Vector2Int> _myZoneHighlights = new List<Vector2Int>();
        private Vector2Int _lastHover = new Vector2Int(int.MinValue, int.MinValue);
        private GameObject _zoneOverlay;

        // ---- Todas as unidades de todos os clientes (ordenadas no spawn) -----
        private List<Unit> _allUnits = new List<Unit>();
        private Unit _controlled;

        // ---- Presets por unitId (host) — usado para reentregar unidades a um cliente
        // que RECONECTOU (ReconnectController). Só o host precisa ter; preenchido no spawn.
        private readonly Dictionary<uint, string> _unitPresets = new Dictionary<uint, string>();
        private Dictionary<uint, (ulong owner, int team, int x, int y)> _unitSpawn = new Dictionary<uint, (ulong, int, int, int)>();

        /// <summary>
        /// Host: reentrega TODAS as unidades + presets ao cliente <paramref name="targetClientId"/>
        /// que reconectou, via RPC direcionado. <paramref name="hostClientId"/> é o clientId do host
        /// (para não se auto-reexibir). Depois o host dispara o snapshot de estado do Lockstep.
        /// </summary>
        public void HostReplayUnitsTo(ulong targetClientId, ulong hostClientId)
        {
            if (!IsServer) return;
            if (_allUnits.Count == 0) return;
            var target = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { targetClientId } } };
            int sent = 0;
            foreach (var u in _allUnits)
            {
                uint id = UnitRegistry.GetId(u);
                if (u == null) continue;
                if (!_unitPresets.TryGetValue(id, out var presetJson) || string.IsNullOrEmpty(presetJson)) continue;
                if (!_unitSpawn.TryGetValue(id, out var sp)) sp = (u.ownerId, u.teamId, u.anchor.x, u.anchor.y);
                ReplayUnitClientRpc(id, u.ownerId, u.teamId, presetJson, sp.x, sp.y, target);
                sent++;
            }
            MpDiag.Log("Replay", $"Host reentregou {sent} unidades ao cliente {targetClientId} (de {_allUnits.Count}).");

            // Estado vivo (HP/mana/anchor/dano): o Lockstep re-aplica snapshot direcionado.
            if (LockstepBattleSync.Instance != null)
                LockstepBattleSync.Instance.HostAsked(targetClientId, SyncReason.Rejoin);
        }

        /// <summary>
        /// Host: troca o dono de todas as unidades do id antigo para o id novo (clientId trocado
        /// na reconexão). Atualiza _unitSpawn (para futuras reentregas usarem o id novo) e o
        /// ownerId efetivo de cada Unit. Team é preservado.
        /// </summary>
        public void RemapOwner(ulong oldOwner, ulong newOwner)
        {
            if (!IsServer) return;
            if (oldOwner == 0 || oldOwner == newOwner) return;

            // Serialize para poder localizar units por id (reconstruir o dicionário id→unit).
            var idToUnit = new Dictionary<uint, int>();  // unitId → índice no _allUnits
            var rootUnits = new SortedDictionary<uint, Unit>();
            int i = 0;
            foreach (var u in _allUnits)
            {
                if (u == null) { i++; continue; }
                uint id = UnitRegistry.GetId(u);
                rootUnits[id] = u;
                idToUnit[id] = i;
                i++;
            }

            // Reconstruir _unitSpawn trocando o owner.
            var spawn2 = new Dictionary<uint, (ulong owner, int team, int x, int y)>();
            foreach (var kv in _unitSpawn)
            {
                var sp = kv.Value;
                ulong owner = (sp.owner == oldOwner) ? newOwner : sp.owner;
                spawn2[kv.Key] = (owner, sp.team, sp.x, sp.y);
            }
            _unitSpawn = spawn2;
            // Quem já posicionou segue com o id novo (senão, reconectado, pareceria que ainda não posicionou).
            for (int k = 0; k < _placements.Count; k++)
                if (_placements[k].clientId == oldOwner) _placements[k] = (newOwner, _placements[k].unitId);

            // Trocar ownerId nas unidades vivas.
            foreach (var kv in rootUnits)
            {
                var u = kv.Value;
                if (u == null) continue;
                if (u.ownerId == oldOwner)
                {
                    u.ownerId = newOwner;
                    LockstepBattleSync.Instance?.HostDropperReturned(oldOwner);   // IA para no próximo round
                    LockstepBattleSync.Instance?.ForgetDraftRev(kv.Key);   // 2026-12-06: o contador de rev recomeça
                    MpDiag.Log("Replay", $"Unidade {kv.Key} remapeada: owner {oldOwner} -> {newOwner}");
                }
            }

            // UnitRegistry/team do slot: o slot novo já foi criado via AddSlot; nada mais a fazer
            // (hostilidade usa teamId/ownerId, ambos preservados na remap).
        }

        // ClientId REAL desta instância em runtime. NÃO usar RuntimeMultiplayerSession.LocalClientId,
        // que é capturado logo após StartClient (antes do NGO atribuir o id ao cliente → fica 0).
        private static ulong LocalId =>
            NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId
                                             : RuntimeMultiplayerSession.LocalClientId;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (!IsServer) AnnounceKeyServerRpc(PlayerKey);
        }

        /// <summary>
        /// O host conhece a chave do jogador desde a sala (2026-12-27). Antes só a recebia com a cena da batalha pronta: quem caía durante o
        /// carregamento voltava sem ser reconhecido. Com a partida em andamento não troca o dono: quem voltou é tratado no pedido de sincronização.
        /// </summary>
        [ServerRpc(RequireOwnership = false)]
        private void AnnounceKeyServerRpc(string playerKey, ServerRpcParams rpc = default)
        {
            if (string.IsNullOrEmpty(playerKey)) return;
            bool lobby = RoomManager.Instance != null && RoomManager.Instance.CurrentPhase == RoomPhase.Lobby;
            if (lobby || !_ownerByKey.ContainsKey(playerKey)) _ownerByKey[playerKey] = rpc.Receive.SenderClientId;
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        // =========================================================================
        // Chamado pelo GameBootstrap quando o grid da cena Battle está pronto
        // =========================================================================
        public void OnGridReady(GridManager grid, BattleHUD hud,
            Camera cam, CameraController camCtrl,
            RoundManager round, PlanningController planner,
            TileEffectManager tileFx, GameTuning tuning)
        {
            // _occupiedCells/_placements/_nextUnitId só cresciam (nunca eram limpos) — se o
            // host reiniciasse a fase de posicionamento (ex.: por desconexão), células e
            // unitIds de uma sessão anterior persistiam e rejeitavam posicionamentos válidos
            // com "célula ocupada". Reinicia o estado servidor toda vez que o grid fica pronto.
            if (IsServer) ResetPlacementState();

            // Estado do CLIENTE também recomeça. Este objeto sobrevive à troca de cena, então no
            // reinício da partida ele chegava aqui com _placementDone = true da batalha anterior
            // (o Update saía na primeira linha: a zona aparecia, mas nenhum clique era aceito),
            // com a lista de unidades apontando para objetos já destruídos e com o OnBattleStart
            // inscrito duas vezes.
            _placementDone = false;
            _battleJoined = false;
            _choosingLayer = false; _placingLayer = 0; _mapLayer = 1; _layerPlaced.Clear();
            // Descida e exploração também (2026-12-27): sem isto o "Jogar de novo" guardava a última camada que cresceu o mapa, e o
            // "Descer para a camada 2" seguinte não fazia nada.
            _continuedLayer = 0; _encounter = null; DescentVotes.Clear(); _descentLayer = 0; _campedLayer = 0; _absent.Clear();
            ExploreReset(); ExploreLayer = 0;
            _controlled = null;
            _allUnits.Clear();
            _myZoneHighlights.Clear();
            _lastHover = new Vector2Int(int.MinValue, int.MinValue);
            StopAllCoroutines();
            if (_chatRoom != null) { _chatRoom.OnChatMessage -= HandleChatMessage; _chatRoom = null; }
            if (RoomManager.Instance != null) RoomManager.Instance.OnBattleStart -= OnBattleStart;

            _grid    = grid;
            _hud     = hud;
            _cam     = cam;
            _camCtrl = camCtrl;
            _round   = round;
            _planner = planner;
            _tileFx  = tileFx;
            _tuning  = tuning;
            _gridReady = true;

            InvitePlacement();
            if (RoomManager.Instance != null) { RoomManager.Instance.OnSlotsChanged -= RezoneOnSlots; RoomManager.Instance.OnSlotsChanged += RezoneOnSlots; }
            Debug.Log($"[PlacementSync] OnGridReady: LocalClientId={LocalId}, grid {_grid.width}x{_grid.height}, zona local = {_myZoneHighlights.Count} celulas");

            // Escutar StartBattle
            if (RoomManager.Instance != null)
                RoomManager.Instance.OnBattleStart += OnBattleStart;

            // Spawns que chegaram antes da grade ficar pronta.
            var queued = new List<(uint id, ulong owner, int team, string json, int x, int y)>(_pendingSpawns);
            _pendingSpawns.Clear();
            foreach (var q in queued) CreateUnitLocally(q.id, q.owner, q.team, q.json, q.x, q.y);

            // Garantia: pede ao host tudo o que já existe (unidades já colocadas e, se a batalha
            // já começou, a reentrada nela). Duplicatas são ignoradas no CreateUnitLocally.
            if (!IsServer) RequestSyncServerRpc(PlayerKey);
        }

        /// <summary>Identidade estável do jogador entre conexões (o clientId muda ao reconectar).</summary>
        public static string PlayerKey
        {
            get
            {
                try
                {
                    var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                    if (auth != null && auth.IsSignedIn && !string.IsNullOrEmpty(auth.PlayerId)) return auth.PlayerId;
                }
                catch { }
                return "name:" + RuntimeMultiplayerSession.PlayerName;
            }
        }

        // ---- Fila de spawns que chegaram antes da grade (cliente) ----------------
        private readonly List<(uint id, ulong owner, int team, string json, int x, int y)> _pendingSpawns =
            new List<(uint, ulong, int, string, int, int)>();

        // ---- Host: playerKey → clientId que é dono das unidades dele -------------
        private readonly Dictionary<string, ulong> _ownerByKey = new Dictionary<string, ulong>();

        /// <summary>Host: o jogador com este clientId já posicionou a unidade dele?</summary>
        public bool HasPlaced(ulong clientId)
        {
            for (int i = 0; i < _placements.Count; i++)
                if (_placements[i].clientId == clientId) return true;
            return false;
        }

        /// <summary>Host: chave (PlayerId) do jogador que usa este clientId, ou null.</summary>
        public string KeyOf(ulong clientId)
        {
            foreach (var kv in _ownerByKey) if (kv.Value == clientId) return kv.Key;
            return null;
        }

        [ServerRpc(RequireOwnership = false)]
        private void RequestSyncServerRpc(string playerKey, ServerRpcParams rpc = default)
        {
            HostSyncClient(rpc.Receive.SenderClientId, playerKey);
        }

        /// <summary>
        /// Host: um cliente carregou a Battle (ou reconectou). Se ele é um jogador que caiu e voltou
        /// com outro clientId, devolve-lhe o slot e as unidades (RemapOwner). Depois reenvia todas as
        /// unidades; com a batalha rodando, também o põe dentro dela e manda o estado completo.
        /// </summary>
        public void HostSyncClient(ulong clientId, string playerKey)
        {
            if (!IsServer) return;
            var nm = NetworkManager.Singleton;
            if (!string.IsNullOrEmpty(playerKey))
            {
                // 2026-12-05: numa queda silenciosa o host só nota o id antigo cair depois de ~60s; o jogador volta em
                // segundos com id novo. A chave (PlayerId do Auth) identifica o mesmo jogador, então cede na hora e
                // solta o id antigo (libera a vaga do Relay) em vez de esperar o timeout.
                if (_ownerByKey.TryGetValue(playerKey, out var oldId) && oldId != clientId
                    && oldId != NetworkManager.ServerClientId)
                {
                    int team = -1;
                    foreach (var u in _allUnits) if (u != null && u.ownerId == oldId) { team = u.teamId; break; }
                    RemapOwner(oldId, clientId);
                    RoomManager.Instance?.TakeOverSlot(oldId, clientId, team);
                    MpDiag.Log("Replay", $"Jogador {playerKey} voltou: unidades de {oldId} passam para {clientId}.");
                    if (nm != null && nm.ConnectedClients.ContainsKey(oldId)) nm.DisconnectClient(oldId);
                }
                _ownerByKey[playerKey] = clientId;
            }
            HostSendAbsent();   // quem voltou deixa de estar fora, em todas as máquinas

            // Entrou com a montagem do time já em andamento e sem personagem: só assiste.
            if (RoomManager.Instance != null && RoomManager.Instance.IsLateJoinerInPlacement(clientId))
                RoomManager.Instance.MarkSpectator(clientId);
            bool inBattle = RoomManager.Instance != null && RoomManager.Instance.CurrentPhase == RoomPhase.Battle
                            && LockstepBattleSync.Instance != null;
            // 2026-12-05: entrou com a partida rodando e não é dono de nenhuma unidade (nem voltou de uma queda): assiste.
            if (inBattle && clientId != NetworkManager.ServerClientId)
            {
                bool owns = false;
                foreach (var u in _allUnits) if (u != null && u.ownerId == clientId) { owns = true; break; }
                if (!owns) RoomManager.Instance.MarkSpectator(clientId);
            }
            var target = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } };
            int sent = 0;
            if (_mapLayer > 1) LayerMapClientRpc(_mapLayer, target);
            foreach (var u in _allUnits)
            {
                if (u == null) continue;
                uint id = UnitRegistry.GetId(u);
                if (!_unitPresets.TryGetValue(id, out var presetJson) || string.IsNullOrEmpty(presetJson)) continue;
                if (!_unitSpawn.TryGetValue(id, out var sp)) sp = (u.ownerId, u.teamId, u.anchor.x, u.anchor.y);
                ReplayUnitClientRpc(id, u.ownerId, u.teamId, presetJson, sp.x, sp.y, target);
                sent++;
            }
            MpDiag.Log("Replay", $"Sync p/ cliente {clientId}: {sent} unidades, batalha={(inBattle ? "rodando" : "não")}.");
            if (inBattle)
            {
                JoinRunningBattleClientRpc(RuntimeMultiplayerSession.BattleSeed, target);
                LockstepBattleSync.Instance.HostAsked(clientId, SyncReason.Rejoin);   // agora, se o anfitrião está planejando; senão, no próximo planejamento
                HostSyncExplore(target);   // pós-batalha em curso: o baú da camada (PlacementSync.Explore)
            }
            // Por último: se só faltava resolver este jogador, a batalha começa com as unidades já entregues a ele.
            else RoomManager.Instance?.RecheckPlacement();
        }

        /// <summary>Cliente que entrou com a batalha já rodando: pula o posicionamento e entra nela.</summary>
        [ClientRpc]
        private void JoinRunningBattleClientRpc(int seed, ClientRpcParams target = default)
        {
            if (!_gridReady || _round == null) return;
            if (_battleJoined) return;
            _placementDone = true;
            Debug.Log("[PlacementSync] Entrando na batalha em andamento.");
            OnBattleStart(seed, inProgress: true);
        }

        /// <summary>Cliente que recebeu o estado do anfitrião: o mapa da camada dele, o baú do grupo e, com ele planejando, nada de escolher lugar.</summary>
        public void AlignWithHost(int layer, List<string> stash, bool planning)
        {
            LoadLayerMap(layer);
            Stash.Clear(); if (stash != null) Stash.AddRange(stash);
            if (!planning) return;
            _choosingLayer = false; _placementDone = true;
            _grid?.ClearHighlight();
        }

        /// <summary>Host: endereço da unidade para recriá-la num cliente que não a tem (resync).</summary>
        public bool TryGetSpawnInfo(uint unitId, out ulong owner, out int team, out string presetJson)
        {
            owner = 0; team = 0; presetJson = null;
            if (!_unitPresets.TryGetValue(unitId, out presetJson)) return false;
            var u = UnitRegistry.Get(unitId);
            if (u != null) { owner = u.ownerId; team = u.teamId; }
            else if (_unitSpawn.TryGetValue(unitId, out var sp)) { owner = sp.owner; team = sp.team; }
            return true;
        }

        /// <summary>Cliente: tira do jogo uma unidade que o host não tem (resync).</summary>
        public void RemoveUnitLocally(Unit u)
        {
            if (u == null) return;
            _allUnits.Remove(u);
            UnitRegistry.Unregister(u);
            Destroy(u.gameObject);
        }

        /// <summary>2026-12-05: "Aguardando: <personagens>" — quem ainda não posicionou (pelo nome do personagem).</summary>
        private void RefreshPlacementWaiting()
        {
            if (!_placementDone || _battleJoined || RoomManager.Instance == null || RuntimeMultiplayerSession.IsSpectator) return;
            ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
            var names = new System.Collections.Generic.List<string>();
            foreach (var slot in RoomManager.Instance.Slots)
            {
                if (slot.ClientId == me || slot.Placed) continue;
                string n = slot.CharName.ToString();
                names.Add(string.IsNullOrEmpty(n) ? slot.PlayerName.ToString() : n);
            }
            foreach (var d in RoomManager.Instance.Dropped)
                names.Add((d.CharName.Length > 0 ? d.CharName : d.PlayerName).ToString() + " (caiu, pode voltar)");
            _hud?.SetWaitingText(names.Count > 0
                ? $"Você posicionou.\n<size=80%>Aguardando</size> <color=#EDE6D6><b>{string.Join("</b>, <b>", names)}</b></color>"
                : "Você posicionou. Aguardando o início da batalha...");
        }

        /// <summary>Pinta a área de entrada e diz o que fazer.</summary>
        private void InvitePlacement()
        {
            ShowPlacementZone();
            _hud?.SetWaitingText(_myZoneHighlights.Count > 0
                ? (PointerInput.IsTouch || MobileHUD.Active
                    ? "Toque numa célula destacada para ver onde fica; toque de novo no mesmo lugar para posicionar"
                    : "Clique numa célula destacada para posicionar seu personagem")
                : RoomManager.Instance != null && RoomManager.Instance.Slots.Count > 0 && HasMySlot() ? "ERRO: sem zona de posicionamento (veja o console)" : "Entrando na partida...");
        }

        private bool HasMySlot() { foreach (var s in RoomManager.Instance.Slots) if (s.ClientId == LocalId) return true; return false; }

        /// <summary>
        /// Quem volta na montagem do time pode ter o mapa pronto antes de a lista de jogadores chegar, e o time dele ainda muda quando o anfitrião o
        /// reconhece (2026-12-28, visto com duas máquinas): a área ficava vazia ou no lugar errado, e ele não tinha onde clicar.
        /// </summary>
        private void RezoneOnSlots()
        {
            if (!_gridReady || _grid == null || _placementDone || _battleJoined || _choosingLayer || RuntimeMultiplayerSession.IsSpectator) return;
            if (RoomManager.Instance == null || RoomManager.Instance.CurrentPhase != RoomPhase.Placement || !HasMySlot()) return;
            var zone = GetMyZone();
            if (zone.Count == _myZoneHighlights.Count && (zone.Count == 0 || zone[0] == _myZoneHighlights[0])) return;
            InvitePlacement();
        }

        /// <summary>O lugar deste jogador está definido: tira a zona da tela e mostra quem ainda falta, atualizando a cada mudança.</summary>
        private void WaitForOthers()
        {
            _placementDone = true;
            _grid?.ClearHighlight();
            RefreshPlacementWaiting();
            if (RoomManager.Instance == null) return;
            RoomManager.Instance.OnSlotsChanged -= RefreshPlacementWaiting; RoomManager.Instance.OnSlotsChanged += RefreshPlacementWaiting;
        }

        /// <summary>Espectador: não há lugar para escolher, então a zona e o convite para clicar saem da tela.</summary>
        public void WatchOnly()
        {
            _placementDone = true;
            if (!_gridReady || _battleJoined) return;
            _grid?.ClearHighlight();
            _hud?.SetWaitingText("Você está assistindo.\n<size=80%>A batalha começa quando todos posicionarem</size>");
        }

        public override void OnDestroy()
        {
            // Ao fechar o Play Mode/aplicação, o NGO destrói NetworkObjects DontDestroyOnLoad
            // em ordem não-determinística; desinscrever eventos aqui pode acessar objetos já
            // destruídos e contribuir para NullReferenceException DENTRO do próprio pacote
            // Netcode (visto no console: NetworkObject.OnNetworkBehaviourDestroyed). É
            // cosmético (só no encerramento, não afeta o gameplay) — pulamos a limpeza manual
            // nesse caso específico e deixamos o motor destruir tudo.
            if (!ApplicationQuitTracker.IsQuitting)
            {
                if (RoomManager.Instance != null)
                {
                    RoomManager.Instance.OnBattleStart -= OnBattleStart;
                    RoomManager.Instance.OnSlotsChanged -= RezoneOnSlots; RoomManager.Instance.OnSlotsChanged -= RefreshPlacementWaiting;
                }
                if (_chatRoom != null) _chatRoom.OnChatMessage -= HandleChatMessage;
            }
            base.OnDestroy();
        }

        // =========================================================================
        // Zona de spawn
        // =========================================================================
        private void ShowPlacementZone()
        {
            if (_grid == null) return;

            var zone = GetMyZone();
            _myZoneHighlights = zone;

            // Highlight visual usando a infra do GridManager
            _grid.HighlightAnchors(zone, _grid.highlightColor, true, 0);   // são células: sem o deslocamento de centro
        }

        private List<Vector2Int> GetMyZone()
        {
            var result = new List<Vector2Int>();
            if (_grid == null || RoomManager.Instance == null) return result;

            var slots = RoomManager.Instance.Slots;
            int mySlotIdx = -1;
            ulong myId = LocalId;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ClientId == myId) { mySlotIdx = i; break; }
            if (mySlotIdx < 0) { Debug.LogWarning($"[PlacementSync] slot nao encontrado p/ LocalClientId={myId} (zona vazia)"); return result; }

            foreach (var zone in SpawnZone.Zones(_grid, IsFreeForAll, mySlotIdx, slots[mySlotIdx].Team))
            for (int x = zone.xMin; x < zone.xMax; x++)
            for (int y = zone.yMin; y < zone.yMax; y++)
                if (!_grid.IsVoid(x, y)) result.Add(new Vector2Int(x, y));

            return result;
        }

        // =========================================================================
        // Geometria da zona (a mesma no cliente e no host)
        // =========================================================================
        private static bool IsFreeForAll => RuntimeMultiplayerSession.CurrentConfig.gameMode == GameModes.PvpFreeForAll;

        /// <summary>A entrada do jogador que contém a célula apontada.</summary>
        private bool TryMyZone(Vector2Int hit, out RectInt zone)
        {
            zone = default;
            if (_grid == null || RoomManager.Instance == null) return false;
            var slots = RoomManager.Instance.Slots;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ClientId == LocalId)
                {
                    foreach (var z in SpawnZone.Zones(_grid, IsFreeForAll, i, slots[i].Team)) if (z.Contains(hit)) { zone = z; return true; }
                    return false;
                }
            return false;
        }

        /// <summary>Alguém já está em alguma das células (o host recusaria, e o cliente ficaria esperando).</summary>
        private bool TakenByOther(Vector2Int anchor, int fp)
        {
            foreach (var u in _allUnits)
            {
                if (u == null || u.stats == null) continue;
                if (_choosingLayer && !_layerPlaced.Contains(UnitRegistry.GetId(u))) continue;   // ainda não escolheu: só está de passagem
                int o = u.stats.Footprint;
                if (anchor.x < u.anchor.x + o && u.anchor.x < anchor.x + fp &&
                    anchor.y < u.anchor.y + o && u.anchor.y < anchor.y + fp) return true;
            }
            return false;
        }

        // =========================================================================
        // Verificação de zona (servidor)
        // =========================================================================
        private bool IsInSpawnZone(ulong clientId, Vector2Int anchor, int fp)
        {
            if (_grid == null || RoomManager.Instance == null) return false;

            var slots = RoomManager.Instance.Slots;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ClientId == clientId)
                    return SpawnZone.Zones(_grid, IsFreeForAll, i, slots[i].Team).Exists(z => SpawnZone.BodyInZone(z, anchor, fp));
            return false;
        }

        // =========================================================================
        // Footprint helpers (3x3 etc.) — item (A): tile de selecao representa o
        // tamanho real da unidade, nao so 1 celula.
        // =========================================================================
        private List<Vector2Int> FootprintCells(Vector2Int anchor, int fp)
        {
            var cells = new List<Vector2Int>();
            for (int dx = 0; dx < fp; dx++)
                for (int dy = 0; dy < fp; dy++)
                    cells.Add(new Vector2Int(anchor.x + dx, anchor.y + dy));
            return cells;
        }

        private int GetMyFootprint()
        {
            if (RoomManager.Instance != null &&
                RoomManager.Instance.SubmittedCharacters.TryGetValue(LocalId, out var p) &&
                p.stats != null)
                return p.stats.Footprint;
            return AttributeStats.DefaultFootprint;
        }

        // =========================================================================
        // PlaceUnit
        // =========================================================================
        /// <summary>Host: a posição não valeu. Avisa só quem tentou, para o cliente soltar o clique e escolher outro lugar.</summary>
        private void PlaceRefused(ulong sender, string motivo)
        {
            PlaceRefusedClientRpc(motivo, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { sender } } });
        }

        [ServerRpc(RequireOwnership = false)]
        public void PlaceUnitServerRpc(int x, int y, ServerRpcParams rpc = default)
        {
            ulong senderId = rpc.Receive.SenderClientId;
            Debug.Log($"[PlacementSync] PlaceUnitServerRpc (host): clientId={senderId} cell=({x},{y})");

            // Já posicionou? (o cliente já sabe: não precisa de aviso)
            for (int i = 0; i < _placements.Count; i++)
                if (_placements[i].clientId == senderId) { Debug.Log($"[PlacementSync] rejeitado: {senderId} ja posicionou"); return; }

            // Só na montagem do time: um clique atrasado não cria unidade com a batalha rodando.
            if (RoomManager.Instance == null || RoomManager.Instance.CurrentPhase != RoomPhase.Placement) { Debug.Log("[PlacementSync] rejeitado: fora da montagem do time"); return; }

            var anchor = new Vector2Int(x, y);

            // Buscar preset do jogador (precisa do Footprint p/ validar 3x3)
            if (!RoomManager.Instance.SubmittedCharacters.TryGetValue(senderId, out var preset))
            { Debug.LogWarning($"[PlacementSync] sem personagem submetido para {senderId} — posicionamento ignorado"); PlaceRefused(senderId, "Você não tem personagem nesta partida: só pode assistir."); return; }
            int fp = (preset.stats != null) ? preset.stats.Footprint : AttributeStats.DefaultFootprint;

            // Validações (footprint-aware — item A)
            if (x < 0 || y < 0 || x >= _grid.width || y >= _grid.height) { Debug.Log("[PlacementSync] rejeitado: fora do grid"); PlaceRefused(senderId, "Esse lugar está fora do mapa. Escolha outro."); return; }
            if (!_grid.IsAnchorInBounds(anchor, fp)) { Debug.Log($"[PlacementSync] rejeitado: footprint {fp}x{fp} em ({x},{y}) fora dos limites ou em celula void"); PlaceRefused(senderId, "Esse corpo não cabe aqui. Escolha outro lugar."); return; }
            if (!IsInSpawnZone(senderId, anchor, fp)) { Debug.Log($"[PlacementSync] rejeitado: ({x},{y}) fora da zona de {senderId}"); PlaceRefused(senderId, "Esse lugar está fora da sua área de entrada."); return; }

            // Ocupação: TODAS as células do footprint devem estar livres
            var cells = FootprintCells(anchor, fp);
            for (int i = 0; i < cells.Count; i++)
                if (_occupiedCells.Contains(cells[i])) { Debug.Log($"[PlacementSync] rejeitado: celula {cells[i]} do footprint ocupada"); PlaceRefused(senderId, "Esse lugar já está ocupado. Escolha outro."); return; }

            // Buscar slot para team
            var slots = RoomManager.Instance.Slots;
            int slotTeam = 0;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ClientId == senderId) { slotTeam = slots[i].Team; break; }

            uint unitId = _nextUnitId++;
            foreach (var c in cells) _occupiedCells.Add(c);
            _placements.Add((senderId, unitId));

            string presetJson = JsonUtility.ToJson(preset);
            _unitPresets[unitId] = presetJson;
            _unitSpawn[unitId] = (senderId, slotTeam, x, y);
            SpawnUnitClientRpc(unitId, senderId, slotTeam, presetJson, x, y);

            // Marcar Placed no slot (chamada DIRETA — já estamos no host; via RPC o NGO
            // sobrescreveria o senderId pelo do host e marcaria sempre o slot errado)
            RoomManager.Instance.MarkPlaced(senderId);
        }

        // =========================================================================
        // Coop: descida entre camadas (GDD-015 §3)
        // =========================================================================
        private const float LayerHealFraction = 0.30f, LayerManaFraction = 0.50f, LayerReviveFraction = 0.25f;

        // Hora do dia (GDD-024): o relógio é DayNight.Hour, e o do host é o oficial; vai nos RPCs (PlacementSync.DayNight).

        /// <summary>Host: o grupo decidiu descer. Prepara as unidades, cria as feras e inicia a camada.
        /// <paramref name="rest"/>: descansar antes (cura tudo, o relógio avança as horas do descanso).</summary>
        public void HostDescend(int layer, bool rest = false)
        {
            if (!IsServer) return;
            LockstepBattleSync.Instance?.HostFlushSettling();   // quem pediu o estado agora há pouco recebe antes de o mapa mudar
            ExploreReset();   // o pós-batalha acaba aqui: nenhuma ordem de andar chega no mapa novo
            float clock = rest ? DayNight.Wrap(DayNight.Hour + ExploreRules.RestHours) : DayNight.Hour;
            // Cartas (GDD-021 §7) saíram em 2026-11-30 (Marcus): a recompensa é o baú por votação.
            PrepareLayerClientRpc(layer, rest, clock);

            // Mapa contínuo (2026-12-27): ninguém escolhe lugar; o grupo segue de onde está e as feras entram quando o RPC acima rodar
            // aqui (ContinueLayer), para não serem apagadas pela limpeza das feras mortas que ele faz.
            if (ContinuousDescent) return;
            // Mapa novo e todo mundo escolhe de novo onde nascer (2026-12-24, Marcus). As feras só entram quando o último escolher.
            LoadLayerMap(layer);   // o host valida os cliques no mapa novo, mesmo que o RPC acima ainda não tenha rodado aqui
            _occupiedCells.Clear();
            _hostPlaced.Clear();
            _placingLayer = layer;
            _placingUntil = Time.realtimeSinceStartup + LayerPlacementSeconds;
        }

        // ── Escolha do lugar a cada camada ──
        /// <summary>Quem não escolher neste tempo (ou caiu) entra num lugar livre da entrada.</summary>
        private const float LayerPlacementSeconds = 60f;
        private int _placingLayer;                                             // host: camada esperando as escolhas (0 = nenhuma)
        private float _placingUntil;
        private readonly HashSet<uint> _hostPlaced = new HashSet<uint>();      // host: quem já tem lugar
        private readonly HashSet<uint> _layerPlaced = new HashSet<uint>();     // toda máquina: quem já aparece no lugar escolhido
        private bool _choosingLayer;                                           // toda máquina: o grupo está escolhendo
        private int _mapLayer = 1;                                             // camada do mapa carregado nesta máquina

        private void LoadLayerMap(int layer)
        {
            if (_grid == null || _mapLayer == layer) return;
            _mapLayer = layer;
            // Mapa contínuo (2026-12-27): a camada nova é o mesmo mapa, mais adiante. Quem reconecta recebe o crescimento pelo estado do host.
            if (ContinuousDescent) return;
            _grid.LoadNewMap(GameBootstrap.LayerMap(layer));
            GameBootstrap.FrameMap(_grid, _camCtrl);
        }

        /// <summary>Lugares livres nas entradas do grupo, em ordem fixa.</summary>
        private IEnumerable<Vector2Int> EntrySpots(int fp)
        {
            foreach (var z in SpawnZone.Zones(_grid, false, 0, 0))
                for (int x = z.xMin; x + fp <= z.xMax; x += fp + 1)
                    for (int y = z.yMin; y + fp <= z.yMax; y += fp + 1)
                        if (_grid.IsAnchorInBounds(new Vector2Int(x, y), fp)) yield return new Vector2Int(x, y);
        }

        private bool AllFree(List<Vector2Int> cells) { foreach (var c in cells) if (_occupiedCells.Contains(c)) return false; return true; }

        [ServerRpc(RequireOwnership = false)]
        private void RePlaceServerRpc(int x, int y, ServerRpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (_placingLayer == 0) return;
            var u = _allUnits.Find(o => o != null && !BeastAI.Controls(o) && o.ownerId == sender);
            if (u == null || _hostPlaced.Contains(UnitRegistry.GetId(u))) return;
            var at = new Vector2Int(x, y); int fp = u.stats.Footprint;
            if (_grid.IsAnchorInBounds(at, fp) && IsInSpawnZone(sender, at, fp) && AllFree(FootprintCells(at, fp))) { HostRePlace(u, at); return; }
            Debug.Log($"[PlacementSync] camada {_placingLayer}: ({x},{y}) recusado para {sender}");
            RePlaceRefusedClientRpc(new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { sender } } });
        }

        private void HostRePlace(Unit u, Vector2Int at)
        {
            uint id = UnitRegistry.GetId(u);
            foreach (var c in FootprintCells(at, u.stats.Footprint)) _occupiedCells.Add(c);
            _hostPlaced.Add(id);
            _unitSpawn[id] = (u.ownerId, u.teamId, at.x, at.y);
            RePlaceClientRpc(id, at.x, at.y);
            int players = 0;
            foreach (var o in _allUnits) if (o != null && !BeastAI.Controls(o)) { players++; if (!_hostPlaced.Contains(UnitRegistry.GetId(o))) return; }
            int layer = _placingLayer; _placingLayer = 0;
            SpawnBeastsForCoop(players, layer);
            StartLayerClientRpc(layer);
        }

        /// <summary>Host: põe num lugar livre quem caiu, ou todos os que faltam quando o tempo acaba.</summary>
        private void HostFillMissing()
        {
            bool late = Time.realtimeSinceStartup >= _placingUntil; var nm = NetworkManager.Singleton;
            foreach (var u in new List<Unit>(_allUnits))
            {
                if (_placingLayer == 0) return;
                if (u == null || BeastAI.Controls(u) || _hostPlaced.Contains(UnitRegistry.GetId(u))) continue;
                if (!late && nm != null && nm.ConnectedClients.ContainsKey(u.ownerId)) continue;
                int fp = u.stats.Footprint; var at = new Vector2Int(-1, -1);
                foreach (var s in EntrySpots(fp)) if (AllFree(FootprintCells(s, fp))) { at = s; break; }
                HostRePlace(u, at.x >= 0 ? at : _grid.NearestFreeAnchor(u.spawnAnchor, fp));
            }
        }

        [ClientRpc]
        private void RePlaceClientRpc(uint unitId, int x, int y)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            _layerPlaced.Add(unitId);
            u.spawnAnchor = new Vector2Int(x, y);
            u.TeleportTo(u.spawnAnchor);
            if (u.ownerId == LocalId) { _placementDone = true; _grid.ClearHighlight(); }
            RefreshLayerWaiting();
        }

        [ClientRpc]
        private void PlaceRefusedClientRpc(string motivo, ClientRpcParams target = default)
        {
            if (_battleJoined) return;
            _placementDone = false;   // o clique não valeu: volta a aceitar outro lugar
            ShowPlacementZone();
            _hud?.SetWaitingText(motivo);
        }

        [ClientRpc]
        private void RePlaceRefusedClientRpc(ClientRpcParams target = default)
        {
            if (!_choosingLayer) return;
            _placementDone = false;
            ShowPlacementZone();
            _hud?.SetWaitingText("Outro jogador pegou esse lugar. Escolha outro.");
        }

        /// <summary>Quem reconecta depois da primeira descida precisa do mapa da camada atual antes de receber as unidades.</summary>
        [ClientRpc]
        private void LayerMapClientRpc(int layer, ClientRpcParams target = default)
        {
            LoadLayerMap(layer);
            if (_round != null) _round.SetLayer(layer);
        }

        private void RefreshLayerWaiting()
        {
            if (!_choosingLayer || !_placementDone) return;
            var names = new List<string>();
            foreach (var u in _allUnits) if (u != null && !BeastAI.Controls(u) && !_layerPlaced.Contains(UnitRegistry.GetId(u))) names.Add(u.unitName);
            _hud?.SetWaitingText(names.Count > 0 ? $"Você já escolheu.\n<size=80%>Aguardando</size> <color=#EDE6D6><b>{string.Join("</b>, <b>", names)}</b></color>" : "Todos prontos. O node vai começar...");
        }

        // ── Cartas da descida (GDD-021 §7): cada jogador escolhe 1 de 3; o host repassa para todos ──
        private readonly HashSet<(int layer, uint unit)> _cardPicked = new HashSet<(int, uint)>();

        [ServerRpc(RequireOwnership = false)]
        public void PickCardServerRpc(int layer, uint unitId, int index, ServerRpcParams rpc = default)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || u.ownerId != rpc.Receive.SenderClientId || index < 0 || index > 2) return;
            if (!_cardPicked.Add((layer, unitId))) return;   // já escolheu (ou o host já deu a primeira)
            ApplyCardClientRpc(layer, unitId, index);
        }

        [ClientRpc]
        private void ApplyCardClientRpc(int layer, uint unitId, int index)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            var cards = Equipment.DrawCards(layer, unitId, u);   // mesmo sorteio em toda máquina
            if (index < 0 || index >= cards.Count) return;
            Equipment.ApplyCard(u, cards[index]);
            var c = cards[index];
            string what = c.IsAttr ? $"+{c.points} {c.attr}" : c.item.displayName;
            Debug.Log($"[Coop] {u.unitName} pegou a carta {index + 1}: {what}");
            if (_round != null) _round.OnCardApplied(u, what);
        }

        // ── Baú do grupo (GDD-024 etapa B): o host guarda a cópia oficial e valida; todos aplicam na mesma ordem ──
        /// <summary>Itens do grupo nesta máquina (espelho; muda só pelos ClientRpc abaixo).</summary>
        public readonly List<string> Stash = new List<string>();

        /// <summary>Host: camada vencida → gera as recompensas e põe todas no baú do grupo (2026-12-28, Marcus; antes cada item ia a voto).</summary>
        public void HostGenerateLoot(int layer)
        {
            if (!IsServer) return;
            int killed = 0, players = 0, seed = 0;
            foreach (var u in _allUnits)
            {
                if (u == null) continue;
                if (BeastAI.Controls(u)) { if (u.IsDead) killed++; seed = unchecked(seed * 17 + (int)UnitRegistry.GetId(u)); }
                else players++;
            }
            var items = Loot.Generate(layer, killed, players, seed);
            LootClientRpc(layer, string.Join(",", items));
        }

        [ClientRpc]
        private void LootClientRpc(int layer, string csv)
        {
            if (layer <= 1) Stash.Clear();
            var items = string.IsNullOrEmpty(csv) ? new string[0] : csv.Split(',');
            Stash.AddRange(items);
            if (_round != null) _round.OnLootChanged(null, items.Length == 1 ? "1 recompensa no baú do grupo" : $"{items.Length} recompensas no baú do grupo");
        }

        /// <summary>Unidades de jogador que votam (vivas ou não: quem caiu também divide o baú).</summary>
        private List<uint> Voters()
        {
            var l = new List<uint>();
            foreach (var u in _allUnits) if (u != null && !BeastAI.Controls(u)) l.Add(UnitRegistry.GetId(u));
            return l;
        }

        // ── Inventário (2026-11-30): ações da mochila e do baú, validadas no host e aplicadas em todas na mesma ordem ──
        public enum InvAction { Equip, Sell, Give, Drop, Take, Unequip, Use }

        [ServerRpc(RequireOwnership = false)]
        public void InvServerRpc(uint unitId, int action, int index, string itemId, uint target, ServerRpcParams rpc = default)
        {
            if (!OwnsUnit(unitId, rpc.Receive.SenderClientId, out var u)) return;
            if (!InvValid(u, (InvAction)action, index, itemId, target)) return;
            InvClientRpc(unitId, action, index, itemId, target);
        }

        private bool InvValid(Unit u, InvAction a, int index, string itemId, uint target)
        {
            switch (a)
            {
                case InvAction.Take:
                    return index >= 0 && index < Stash.Count && Stash[index] == itemId && (Loot.AppliesOnWin(itemId) ? !u.IsDead : Loot.BagHasRoom(u));
                case InvAction.Unequip:
                    return Loot.BagHasRoom(u) && Loot.IsBagItem(Loot.Current(u, (ItemSlot)index));
                default:
                    if (index < 0 || index >= u.backpack.Count || u.backpack[index] != itemId) return false;
                    if (a == InvAction.Equip) return Loot.CanEquipId(u, itemId, out _);
                    if (a == InvAction.Use) return Loot.IsPotion(itemId) && !u.IsDead;
                    if (a == InvAction.Give)
                    {
                        var t = UnitRegistry.Get(target);
                        return t != null && t != u && !BeastAI.Controls(t) && Loot.BagHasRoom(t);
                    }
                    return true;
            }
        }

        [ClientRpc]
        private void InvClientRpc(uint unitId, int action, int index, string itemId, uint target)
        {
            var u = UnitRegistry.Get(unitId);
            var a = (InvAction)action;
            if (u == null || !InvValid(u, a, index, itemId, target)) return;
            string name = Loot.NameOf(itemId);
            string what = null;
            switch (a)
            {
                case InvAction.Equip: Loot.BagEquip(u, index); what = $"equipou {name}"; break;
                case InvAction.Use: u.backpack.RemoveAt(index); Loot.ApplyEffect(u, itemId); what = $"usou {name}"; break;
                case InvAction.Sell:
                {
                    u.backpack.RemoveAt(index);
                    int price = Loot.SellPrice(itemId);
                    if (u.ownerId == LocalId) { PlayerProfile.AddGold(price); PlayerProfile.Save(); }
                    what = $"vendeu {name} por {price} moedas"; break;
                }
                case InvAction.Give:
                {
                    var t = UnitRegistry.Get(target);
                    u.backpack.RemoveAt(index); t.backpack.Add(itemId);
                    what = $"deu {name} para {t.unitName}"; break;
                }
                case InvAction.Drop: u.backpack.RemoveAt(index); Stash.Add(itemId); what = $"deixou {name} no baú do grupo"; break;
                case InvAction.Take:
                    Stash.RemoveAt(index);
                    if (Loot.AppliesOnWin(itemId)) { Loot.ApplyEffect(u, itemId); what = $"usou {name} do baú"; }   // atributo e efeito imediato não vão para a mochila
                    else { u.backpack.Add(itemId); what = $"pegou {name} do baú"; }
                    break;
                case InvAction.Unequip:
                {
                    string cur = Loot.Current(u, (ItemSlot)index);
                    Loot.Unequip(u, (ItemSlot)index);
                    what = $"guardou {Loot.NameOf(cur)} na mochila"; break;
                }
            }
            if (_round != null) _round.OnLootChanged(u, what);
        }

        // ── Descida por votação (2026-11-30): cada jogador escolhe; quando todos os presentes escolheram, o host aplica ──
        public enum DescentChoice { None, Descend, Rest, Retreat }
        public readonly Dictionary<uint, DescentChoice> DescentVotes = new Dictionary<uint, DescentChoice>();
        private int _descentLayer;
        private int _campedLayer;                                        // host: camada em que o grupo já acampou
        private readonly HashSet<uint> _absent = new HashSet<uint>();   // toda máquina: unidades de quem caiu (o anfitrião avisa)

        [ServerRpc(RequireOwnership = false)]
        public void DescentVoteServerRpc(uint unitId, int layer, int choice, ServerRpcParams rpc = default)
        {
            if (!OwnsUnit(unitId, rpc.Receive.SenderClientId, out _)) return;
            // Só vale a votação desta camada: um clique repetido ou atrasado não reabre o que já foi decidido. Um cliente pode
            // terminar o último round antes do anfitrião, então o voto dele entra também com o round ainda resolvendo aqui.
            if (_round == null || layer != _round.Layer || _round.Stage == HostStage.Planning || _round.Stage == HostStage.Over) return;
            var c = (DescentChoice)choice;
            if (c == DescentChoice.None || (c == DescentChoice.Rest && _campedLayer == layer)) return;
            DescentVoteClientRpc(unitId, layer, choice);
            HostTryDescent();
        }

        /// <summary>Host: se todos os presentes já escolheram, aplica o resultado (ExploreRules.DescentTally).</summary>
        private void HostTryDescent()
        {
            if (_round == null || _round.Stage != HostStage.BetweenLayers || _descentLayer != _round.Layer) return;
            var votes = new List<DescentChoice>();
            foreach (var id in Voters())
                if (Present(id)) votes.Add(DescentVotes.TryGetValue(id, out var v) ? v : DescentChoice.None);   // quem caiu não vota nem segura o grupo
            var result = ExploreRules.DescentTally(votes);
            if (result == DescentChoice.None) return;
            int layer = _descentLayer;
            DescentVotes.Clear();
            DescentClearClientRpc();
            if (result == DescentChoice.Retreat) HostRetreat(layer);
            else if (result == DescentChoice.Rest) HostRest(layer);
            else HostDescend(layer + 1);
        }

        /// <summary>Host: o dono da unidade está na partida agora?</summary>
        private bool Present(uint unitId)
        {
            var u = UnitRegistry.Get(unitId);
            return u != null && (LockstepBattleSync.Instance == null || LockstepBattleSync.Instance.IsReachable(u.ownerId));
        }

        /// <summary>Host: um jogador caiu. O que só esperava por ele é decidido no quadro seguinte, com a queda já tratada pela sala.</summary>
        public void HostVoterGone()
        {
            if (IsServer && IsSpawned) StartCoroutine(HostRecountNextFrame());
        }

        private System.Collections.IEnumerator HostRecountNextFrame()
        {
            yield return null;
            if (!IsSpawned) yield break;
            HostSendAbsent();
            HostTryDescent();     // antes do relógio: se a queda fecha a votação em "Acampar", é o acampamento que passa as horas
            HostTryRestClock();   // PlacementSync.DayNight
        }

        /// <summary>Host: avisa todas as máquinas de quem está fora: a tela não espera por eles e o voto deles sai.</summary>
        private void HostSendAbsent()
        {
            var l = new List<uint>();
            foreach (var id in Voters()) if (!Present(id)) l.Add(id);
            AbsentVotersClientRpc(l.ToArray());
        }

        [ClientRpc]
        private void AbsentVotersClientRpc(uint[] unitIds)
        {
            _absent.Clear();
            foreach (var id in unitIds) { _absent.Add(id); DescentVotes.Remove(id); }
            if (_round != null) _round.OnDescentVotesChanged();
        }

        /// <summary>Host: a votação aberta vai no estado, para quem reconecta saber quem já escolheu.</summary>
        public void StampVotes(StateSnapshot s)
        {
            foreach (var kv in DescentVotes) { s.voteUnits.Add(kv.Key); s.voteChoices.Add((int)kv.Value); }
            s.absentUnits.AddRange(_absent);
            s.camped = _round != null && _campedLayer == _round.Layer;
        }

        /// <summary>Recebe a votação do anfitrião.</summary>
        public void AdoptVotes(StateSnapshot s)
        {
            DescentVotes.Clear(); _absent.Clear(); _descentLayer = s.layer;
            for (int i = 0; i < s.voteUnits.Count && i < s.voteChoices.Count; i++) DescentVotes[s.voteUnits[i]] = (DescentChoice)s.voteChoices[i];
            foreach (var id in s.absentUnits) _absent.Add(id);
            if (_round == null) return;
            if (s.camped) _round.AdoptRested();   // o grupo já acampou: o botão não volta
            _round.OnDescentVotesChanged();
        }

        [ClientRpc]
        private void DescentVoteClientRpc(uint unitId, int layer, int choice)
        {
            if (layer != _descentLayer) { DescentVotes.Clear(); _descentLayer = layer; }
            DescentVotes[unitId] = (DescentChoice)choice;
            if (_round != null) _round.OnDescentVotesChanged();
        }

        [ClientRpc]
        private void DescentClearClientRpc()
        {
            DescentVotes.Clear();
            if (_round != null) _round.OnDescentVotesChanged();
        }

        /// <summary>Quem vota agora: os jogadores do grupo que não caíram, na mesma ordem em todas as máquinas.</summary>
        public List<uint> DescentVoters() { var l = new List<uint>(); foreach (var id in Voters()) if (!_absent.Contains(id)) l.Add(id); return l; }

        /// <summary>Quem ainda não escolheu (para a tela de votação).</summary>
        public List<Unit> DescentPending()
        {
            var l = new List<Unit>();
            foreach (var id in Voters()) if (!_absent.Contains(id) && !DescentVotes.ContainsKey(id)) { var u = UnitRegistry.Get(id); if (u != null) l.Add(u); }
            return l;
        }

        private bool OwnsUnit(uint unitId, ulong sender, out Unit u)
        {
            u = UnitRegistry.Get(unitId);
            return u != null && !BeastAI.Controls(u) && u.ownerId == sender;
        }

        // ── Descanso (2026-11-14): cura tudo, passa o tempo e abre a ficha para somar os pontos de nível ──
        /// <summary>Host: o grupo descansa (uma vez por camada vencida). A descida segue depois, por HostDescend.</summary>
        public void HostRest(int layer)
        {
            if (!IsServer || _campedLayer == layer) return;
            _campedLayer = layer;
            if (_hostRested.Count > 0) _hostRestClockPassed = true;   // as horas do acampamento já valem para quem tinha ido descansar
            RestClientRpc(layer, DayNight.Wrap(DayNight.Hour + ExploreRules.RestHours));   // 2026-12-27: descansar passa ~8 h
        }

        [ClientRpc]
        private void RestClientRpc(int layer, float clock)
        {
            DayNight.SetHourFastForward(clock);   // o relógio corre na tela até a hora nova
            foreach (var u in _allUnits)
                if (u != null && !BeastAI.Controls(u))
                {
                    if (ContinuousDescent) u.spawnAnchor = u.anchor;   // mapa contínuo: acampa onde está, a cura não teleporta ninguém
                    u.RestoreForNextLayer(1f, 1f, 1f);
                }
            if (_round != null) _round.OnRested(layer);
        }

        /// <summary>Jogador soma 1 ponto de nível num atributo durante o descanso; todos aplicam.
        /// Os pontos vêm do perfil de quem pede (a máquina dele já conferiu que sobram).</summary>
        [ServerRpc(RequireOwnership = false)]
        public void RestAttrServerRpc(uint unitId, int attr, ServerRpcParams rpc = default)
        {
            if (!OwnsUnit(unitId, rpc.Receive.SenderClientId, out _) || attr < 0 || attr > 5) return;
            RestAttrClientRpc(unitId, attr);
        }

        [ClientRpc]
        private void RestAttrClientRpc(uint unitId, int attr)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            Equipment.AddAttr(u.stats, (Attr)attr, 1f);
            u.ReapplyEquipment();
            if (_round != null) _round.OnLootChanged(u, $"somou +1 {(Attr)attr} no descanso");
        }

        /// <summary>Pontos de atributo médios das unidades de jogador (orçamento das feras).</summary>
        private float GroupAveragePoints()
        {
            float sum = 0f; int n = 0;
            foreach (var u in _allUnits)
            {
                if (u == null || BeastAI.Controls(u)) continue;
                var s = u.stats;
                sum += s.STR + s.VIT + s.DEX + s.AGI + s.INT + s.WIS; n++;
            }
            return n > 0 ? sum / n : PlayerProfile.AttributeBudget;
        }

        /// <summary>Host: o grupo decidiu recuar com o que conquistou.</summary>
        public void HostRetreat(int layersCleared)
        {
            if (!IsServer) return;
            ExploreReset();
            EndDescentClientRpc(layersCleared);
        }

        [ClientRpc]
        private void PrepareLayerClientRpc(int layer, bool rest, float clock)
        {
            DayNight.SetHour(clock);
            if (_round != null) _round.EnterLayerPlacement(layer);
            LoadLayerMap(layer);
            _layerPlaced.Clear();
            bool continuous = ContinuousDescent;
            if (continuous)
            {   // mapa contínuo: cada um continua onde terminou a luta (a cura não teleporta ninguém)
                foreach (var u in _allUnits) if (u != null && !BeastAI.Controls(u)) u.spawnAnchor = u.anchor;
            }
            else
            // Enquanto escolhem, os personagens esperam lado a lado na primeira entrada do mapa novo.
            using (var spots = EntrySpots(AttributeStats.DefaultFootprint).GetEnumerator())
                foreach (var u in _allUnits) if (u != null && !BeastAI.Controls(u)) u.spawnAnchor = spots.MoveNext() ? spots.Current : _grid.NearestFreeAnchor(new Vector2Int(_grid.width / 2, _grid.height / 2), u.stats.Footprint);
            // Feras mortas saem de cena; jogadores voltam ao ponto de partida com cura parcial.
            for (int i = _allUnits.Count - 1; i >= 0; i--)
            {
                var u = _allUnits[i];
                if (u == null) { _allUnits.RemoveAt(i); continue; }
                if (BeastAI.Controls(u))
                {
                    UnitRegistry.Unregister(u);
                    _allUnits.RemoveAt(i);
                    Destroy(u.gameObject);
                }
                else if (rest) u.RestoreForNextLayer(1f, 1f, 1f);   // descanso (GDD-024): tudo de volta
                else u.RestoreForNextLayer(LayerHealFraction, LayerManaFraction, LayerReviveFraction);
            }
            Debug.Log($"[PlacementSync] Coop: preparando camada {layer} ({_allUnits.Count} unidades de jogadores)");
            if (continuous) { ContinueLayer(layer); return; }

            _choosingLayer = true;
            _placementDone = !_allUnits.Exists(u => u != null && u.ownerId == LocalId);   // quem só assiste não escolhe
            _lastHover = new Vector2Int(int.MinValue, int.MinValue);
            _hud?.ShowWaitingForPlacement();
            if (_placementDone) { RefreshLayerWaiting(); return; }
            ShowPlacementZone();
            _hud?.SetWaitingText($"Node {layer}: escolha onde nascer nas entradas destacadas");
        }

        // ── Mapa contínuo (2026-12-27, Marcus): as camadas viram trechos do mesmo mapa ──
        /// <summary>A descida do cooperativo segue no mesmo mapa (GameTuning.coopContinuousMap).</summary>
        private static bool ContinuousDescent => GameModes.IsCoop && Tuning.Get() != null && Tuning.Get().coopContinuousMap;
        private int _continuedLayer;                  // toda máquina: última camada cujo encontro já cresceu o mapa
        private Vector2Int? _encounter;               // centro das feras da camada que está entrando (coordenada do mapa atual)

        /// <summary>
        /// Toda máquina, dentro do PrepareLayerClientRpc: acha o encontro da camada adiante do grupo e faz o mapa crescer até ele. Mesmo
        /// estado (posições depois da luta, semente da sala) = mesmo crescimento em todas; vai para GridManager.Growths como os outros.
        /// No host, depois disso, as feras entram ali e a camada começa.
        /// </summary>
        private void ContinueLayer(int layer)
        {
            _choosingLayer = false; _placementDone = true;
            _grid?.ClearHighlight();
            _hud?.ShowWaitingForPlacement();
            _hud?.SetWaitingText($"Node {layer}: o grupo segue pela floresta...");
            if (_grid == null || _continuedLayer == layer) return;
            _continuedLayer = layer;
            var bodies = new List<(Vector2Int, int)>();
            foreach (var u in _allUnits) if (u != null && !BeastAI.Controls(u)) bodies.Add((u.anchor, u.stats.Footprint));
            var party = MapExpansion.PartyCenter(bodies, new Vector2Int(_grid.width / 2, _grid.height / 2));
            int seed = BattlePlan.LayerSeed(RuntimeMultiplayerSession.JoinCode, layer);
            var t = Tuning.Get();
            int distance = t != null ? t.coopEncounterDistance : 40;
            // A planta do node entra inteira ao lado do grupo (2026-12-28). Só um mapa que não veio do gerador ainda cresce em faixas.
            if (!MapExpansion.Dock(_grid, BattlePlan.PickLayer(RuntimeMultiplayerSession.JoinCode, layer), seed, party, distance, _tileFx, out var shift, out var there))
            {
                var center = MapExpansion.EncounterCenter(party, seed, layer, distance);
                shift = MapExpansion.EnsureArea(_grid, MapExpansion.EncounterArea(center, t != null ? t.mapExpandTrigger : 9), _tileFx); there = center + shift;
            }
            _encounter = there;
            Debug.Log($"[PlacementSync] Coop contínuo: camada {layer}, encontro em {_encounter} (grupo em {party + shift}, mapa {_grid.width}x{_grid.height})");
            if (!IsServer) return;
            // Host: lugares ocupados = os jogadores onde estão; as feras entram no encontro e a camada começa.
            _occupiedCells.Clear();
            int players = 0;
            foreach (var u in _allUnits)
                if (u != null && !BeastAI.Controls(u)) { players++; foreach (var c in FootprintCells(u.anchor, u.stats.Footprint)) _occupiedCells.Add(c); }
            SpawnBeastsForCoop(players, layer);
            _encounter = null;
            StartLayerClientRpc(layer);
        }

        /// <summary>Lugares das feras em volta do encontro, em anéis de 2 em 2 casas (o resto do BeastSpots é a reserva).</summary>
        private IEnumerable<Vector2Int> EncounterSpots(Vector2Int c, int fp)
        {
            for (int r = 0; r <= MapExpansion.EncounterHalf + 6; r += 2)
                for (int dx = -r; dx <= r; dx += 2)
                    for (int dy = -r; dy <= r; dy += 2)
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) == r) yield return new Vector2Int(c.x + dx - fp / 2, c.y + dy - fp / 2);
        }

        [ClientRpc]
        private void StartLayerClientRpc(int layer)
        {
            _choosingLayer = false; _placementDone = true;
            _grid?.ClearHighlight();
            _hud?.HideWaitingForPlacement();
            if (_round != null) _round.BeginNextLayer(layer);
        }

        [ClientRpc]
        private void EndDescentClientRpc(int layersCleared)
        {
            if (_round != null) _round.EndDescent(layersCleared);
        }

        /// <summary>
        /// Coop (host): posiciona as feras na metade direita do mapa, em células livres, e as
        /// replica pelo mesmo RPC dos jogadores. Quantidade = jogadores + camada − 1 (GDD-015 §3.3).
        /// </summary>
        /// <summary>
        /// Onde pôr a fera nº <paramref name="index"/>: primeiro nas tocas da planta (uma de cada vez), depois, como sempre foi, da borda
        /// direita para o centro, alternando em torno do meio.
        /// </summary>
        private IEnumerable<Vector2Int> BeastSpots(int index, int fp)
        {
            int w = _grid.width, h = _grid.height;
            if (_encounter.HasValue) foreach (var a in EncounterSpots(_encounter.Value, fp)) yield return a;   // mapa contínuo: adiante do grupo
            var dens = new List<RectInt>();
            foreach (var z in _grid.Spawns) if (z.team == BeastAI.TeamId) dens.Add(z.Rect);
            for (int i = 0; i < dens.Count; i++)
            {
                var z = dens[(index + i) % dens.Count];
                for (int x = z.xMin; x + fp <= z.xMax; x += fp + 1) for (int y = z.yMin; y + fp <= z.yMax; y += fp + 1) yield return new Vector2Int(x, y);
            }
            for (int x = w - fp; x >= w / 2; x -= fp + 1)
                for (int k = 0; k < h; k++)
                {
                    int step = (k + 1) / 2 * (fp + 1);
                    yield return new Vector2Int(x, h / 2 - fp / 2 + ((k % 2 == 0) ? step : -step));
                }
        }

        /// <summary>Sandbox: põe o personagem do jogador na primeira célula que serve. true quando ele entrou agora.</summary>
        public bool SandboxPlace()
        {
            if (!IsServer || !_gridReady || HasPlaced(LocalId)) return false;
            foreach (var c in new List<Vector2Int>(_myZoneHighlights)) { PlaceUnitServerRpc(c.x, c.y); if (HasPlaced(LocalId)) return true; }
            return false;
        }

        /// <summary>Sandbox: uma fera ou um herói da IA perto do jogador, do lado pedido. Aliado nasce mais perto que inimigo.</summary>
        public void SandboxSpawn(SandboxMatch.Extra e, Unit me, int team)
        {
            if (!IsServer || _grid == null || me == null) return;
            int budget = Mathf.RoundToInt(GroupAveragePoints());
            var p = e.Hero >= 0 && e.Hero < QuickBuilds.All.Length ? BeastAI.BuildRivalPreset(QuickBuilds.All[e.Hero], e.Level, budget)
                                                                    : BeastAI.BuildPreset(0, e.Level, budget, e.Size, BeastAI.FootprintOf(e.Size), 0, e.Role);
            if (e.Hero >= 0) p.presetName = QuickBuilds.All[e.Hero].Name;
            p.presetName += e.Ally && team == me.teamId ? " (aliado)" : "";
            int fp = p.stats.Footprint > 0 ? p.stats.Footprint : AttributeStats.DefaultFootprint; p.stats.Footprint = fp;
            bool Free(Vector2Int a)
            {
                if (!_grid.IsAnchorInBounds(a, fp)) return false;
                foreach (var u in _allUnits) if (u != null && !u.IsDead && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, fp)) return false;
                return _grid.GetMoveRoute(me.anchor, a, Mathf.Min(fp, me.stats.Footprint)) != null;   // nada de nascer ilhado atrás de um penhasco
            }
            var mid = new Vector2Int(_grid.width / 2, _grid.height / 2) - me.anchor; var dir = new Vector2Int(System.Math.Sign(mid.x), System.Math.Sign(mid.y)); if (dir == Vector2Int.zero) dir = Vector2Int.right;
            int away = me.stats.Footprint + (team == me.teamId ? 2 : 8);
            var at = ExploreRules.Nearest(me.anchor + dir * away, 14, Free);
            if (at == null) { _hud?.LogAction($"<color=#a82c2c>✕</color> Sem lugar para {p.presetName}"); return; }
            uint id = _nextUnitId++; string json = JsonUtility.ToJson(p);
            _unitPresets[id] = json; _unitSpawn[id] = (BeastAI.OwnerId, team, at.Value.x, at.Value.y);
            SpawnUnitClientRpc(id, BeastAI.OwnerId, team, json, at.Value.x, at.Value.y);
        }

        public void SpawnBeastsForCoop(int playerCount, int layer)
        {
            if (!IsServer || _grid == null) return;
            int count = Mathf.Max(1, Mathf.Max(1, playerCount) + layer - 1); // camada 1: uma fera por jogador
            // GDD-024: as feras acompanham os pontos médios do grupo (níveis) e ficam mais fortes à noite.
            int budget = Mathf.RoundToInt(GroupAveragePoints() * DayNight.BeastMult(DayNight.Current));
            int spawned = 0;

            // Tamanhos (teste 2026-11-13): Pequena 1x1 fraca, Media 2x2 ~2x, Grande 4x4 ~4x + alcance.
            // Cada fera tenta o tamanho do seu slot; se nao couber, tenta os menores antes de desistir.
            // 2026-12-06: às vezes a última vaga é de um herói pronto (só o host sorteia; o preset viaja no spawn).
            var rival = BeastAI.RivalAppears(layer, UnityEngine.Random.Range(0, Mathf.Max(1, Tuning.Get().coopRivalOneIn)))
                ? QuickBuilds.All[UnityEngine.Random.Range(0, QuickBuilds.All.Length)] : null;
            while (spawned < count)
            {
                var size = BeastAI.SizeFor(spawned, layer);
                bool isRival = rival != null && spawned == count - 1;
                int wanted = isRival ? AttributeStats.DefaultFootprint : BeastAI.FootprintOf(size);
                var fps = new List<int>();
                foreach (int c in new[] { wanted, 3, 2 })   // 2026-12-06: o menor corpo é 2 (antes {wanted,2,1})
                    if (c <= wanted && !fps.Contains(c)) fps.Add(c);

                bool placed = false;
                foreach (int fp in fps)
                {
                    foreach (var anchor in BeastSpots(spawned, fp))
                    {
                        int x = anchor.x, y = anchor.y;
                        if (y < 0 || !_grid.IsAnchorInBounds(anchor, fp)) continue;
                        var cells = FootprintCells(anchor, fp);
                        bool free = true;
                        foreach (var c2 in cells) if (_occupiedCells.Contains(c2)) { free = false; break; }
                        if (!free) continue;

                        foreach (var c2 in cells) _occupiedCells.Add(c2);
                        uint unitId = _nextUnitId++;
                        var preset = isRival ? BeastAI.BuildRivalPreset(rival, layer, budget)
                                             : BeastAI.BuildPreset(spawned, layer, budget, size, fp, count);
                        preset.stats.Footprint = fp;
                        string json = JsonUtility.ToJson(preset);
                        _unitPresets[unitId] = json;
                        _unitSpawn[unitId] = (BeastAI.OwnerId, BeastAI.TeamId, x, y);
                        SpawnUnitClientRpc(unitId, BeastAI.OwnerId, BeastAI.TeamId, json, x, y);
                        spawned++;
                        placed = true;
                        break;
                    }
                    if (placed) break;
                }
                if (!placed) break; // nao coube mais nenhuma fera no mapa
            }
            Debug.Log($"[PlacementSync] Coop: {spawned}/{count} feras posicionadas (camada {layer})");
        }

        [ClientRpc]
        private void SpawnUnitClientRpc(uint unitId, ulong ownerId, int team, string presetJson, int x, int y)
        {
            _ = CreateUnitLocally(unitId, ownerId, team, presetJson, x, y);
        }

        /// <summary>
        /// Host reenvia UMA unidade para o cliente que RECONECTOU (clientId alvo) via RPC
        /// direcionado (não broadcast), para não duplicar nos clientes que ficaram conectados.
        /// O preset é o que o host guardou no spawn original.
        /// </summary>
        [ClientRpc]
        private void ReplayUnitClientRpc(uint unitId, ulong ownerId, int team, string presetJson, int x, int y, ClientRpcParams target = default)
        {
            _ = CreateUnitLocally(unitId, ownerId, team, presetJson, x, y);
            MpDiag.Log("Replay", $"Unidade {unitId} reentregue (owner={ownerId} team={team} at ({x},{y})).");
        }

        /// <summary>
        /// Versão local da criação de unidade (sem NetworkObject). Após criar, dispara a
        /// (re)sinálnização do RoundManager/UnitRegistry se a batalha já rola.
        /// </summary>
        internal Unit CreateUnitLocally(uint unitId, ulong ownerId, int team, string presetJson, int x, int y)
        {
            // Playtest 2026-11-30: o spawn de uma unidade chegou antes da cena Battle terminar de
            // carregar e era descartado aqui — o cliente jogava a partida inteira sem ela (DESYNC
            // todo round). Agora fica numa fila e é aplicado no OnGridReady.
            if (_grid == null)
            {
                _pendingSpawns.RemoveAll(p => p.id == unitId);
                _pendingSpawns.Add((unitId, ownerId, team, presetJson, x, y));
                Debug.Log($"[PlacementSync] spawn {unitId} chegou antes da grade — na fila");
                return null;
            }
            // Fila + replay do host podem entregar a mesma unidade duas vezes.
            var existing = UnitRegistry.Get(unitId);
            if (existing != null && _allUnits.Contains(existing)) return existing;

            CharacterPreset preset;
            try { preset = JsonUtility.FromJson<CharacterPreset>(presetJson); }
            catch { Debug.LogError("[PlacementSync] Falha ao desserializar preset"); return null; }

            // Cores/lado RELATIVOS ao jogador LOCAL (cada cliente vê o próprio lado como
            // aliado): FFA = só a minha unidade é aliada; TDM = meu time é aliado.
            // unit.team em MP é APENAS visual — a hostilidade real usa IsHostileTo
            // (teamId/ownerId), então essa divergência por cliente é segura.
            bool isAlly;
            if (GameModes.IsTeamBased) // PvP Times e Coop
            {
                int localTeam = 0;
                var slots = RoomManager.Instance != null ? RoomManager.Instance.Slots : null;
                if (slots != null)
                    for (int i = 0; i < slots.Count; i++)
                        if (slots[i].ClientId == LocalId) { localTeam = slots[i].Team; break; }
                isAlly = team == localTeam;
            }
            else // FFA: cada um por si
            {
                isAlly = ownerId == LocalId;
            }

            var tuning = _tuning ?? Tuning.Get();
            var color  = isAlly ? tuning.playerTeamColor : tuning.enemyTeamColor;

            // Criar unidade localmente (sem NetworkObject)
            var go = new GameObject(preset.presetName);
            var unit = go.AddComponent<Unit>();
            unit.unitName = preset.presetName;
            unit.team     = isAlly ? Team.Player : Team.Enemy; // visual local (HUD/footprint/tint)
            unit.ownerId  = ownerId;
            unit.teamId   = team;
            unit.isPlayerCharacter = (ownerId == LocalId);
            unit.weaponId = !string.IsNullOrEmpty(preset.weaponId) ? preset.weaponId : "Hatchet";
            if (!BeastAI.Controls(unit)) Equipment.EnsureKit(preset);   // feras não usam equipamento (GDD-021 §10)
            unit.offhandId = preset.offhandId ?? ""; unit.headId = preset.headId ?? "";
            unit.torsoId = preset.torsoId ?? ""; unit.legsId = preset.legsId ?? "";
            if (Equipment.IsTwoHanded(unit.weaponId)) unit.offhandId = "";
            if (!BeastAI.Controls(unit) && preset.backpack != null)   // 2026-12-01: a mochila do personagem salvo desce junto
                foreach (var id in preset.backpack) if (Loot.IsBagItem(id) && unit.backpack.Count < Unit.BackpackSize) unit.backpack.Add(id);
            if (BeastAI.Controls(unit) && string.IsNullOrEmpty(preset.modelId)) unit.definitionId = "monster"; // fera usa o modelo 3D da fera; herói rival, o dele
            unit.modelId  = preset.modelId ?? "";                        // aparência escolhida na criação
            unit.stats    = (preset.stats ?? new UnitStatBlock()).ToAttributeStats();
            // IA nova das feras (2026-12-06): grimório, dificuldade e papel vêm do preset (iguais em toda máquina).
            unit.grimoire = preset.grimoire != null ? new List<string>(preset.grimoire) : new List<string>();
            unit.aiTier   = preset.aiTier;
            unit.aiRole   = preset.aiRole;
            unit.Init(_grid, new Vector2Int(x, y), color,
                !string.IsNullOrEmpty(preset.spritePath) ? preset.spritePath : CharacterSpriteCatalog.Default);

            UnitRegistry.Register(unitId, unit);
            // Ordem por unitId em toda máquina: uma unidade que chega atrasada (replay/resync)
            // não pode mudar a ordem de resolução em relação aos outros jogadores.
            int at = 0;
            while (at < _allUnits.Count && _allUnits[at] != null && UnitRegistry.GetId(_allUnits[at]) < unitId) at++;
            _allUnits.Insert(at, unit);

            // A primeira unidade controlada é a local do jogador
            if (unit.isPlayerCharacter && _controlled == null)
                _controlled = unit;

            if (_gridReady && ownerId == LocalId)
            {
                // Quem voltou depois de posicionar recebe a unidade pronta: sem isto a zona e o "clique para posicionar" ficavam na tela.
                if (!_placementDone && !_battleJoined && RoomManager.Instance != null && RoomManager.Instance.CurrentPhase == RoomPhase.Placement) WaitForOthers();
                _placementDone = true;
            }

            Debug.Log($"[PlacementSync] Unidade {preset.presetName} spawnada em ({x},{y}), team={team}, owner={ownerId}");
            return unit;
        }

        // =========================================================================
        // Input de placement (cliente local)
        // =========================================================================
        private void Update()
        {
            if (_placingLayer != 0 && IsServer) HostFillMissing();
            if (!_gridReady || _placementDone) return;
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            if (_grid == null || _cam == null) return;
            if (!PointerInput.Available || SandboxLauncher.MenuOpen) return;

            Vector2 screen = PointerInput.Position;
            // Migração XY→XZ (2026-07-20): raycast no plano y=0 (ScreenToGround),
            // NÃO ScreenToWorldPoint (2D, plano Z=0 que não existe mais).
            Vector3 world;
            if (!_grid.ScreenToGround(_cam, screen, out world)) world = Vector3.zero;
            // Sem prender à borda do mapa: apontar para fora dele não pode valer como célula da beirada.
            var at = _grid.WorldToCellContinuous(world);
            var hit = new Vector2Int(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y));
            // O cursor fica no CENTRO do footprint (a âncora é o canto). Na beirada o corpo encosta para dentro.
            int fp = GetMyFootprint();
            bool inZone = TryMyZone(hit, out var zone);
            var cell = SpawnZone.SnapAnchor(zone, hit, fp);
            bool validTarget = inZone && SpawnZone.BodyInZone(zone, cell, fp) && _grid.IsAnchorInBounds(cell, fp) && !TakenByOther(cell, fp);

            // Preview do footprint sob o cursor — só redesenha quando a célula muda, e restaura o
            // highlight da zona quando fora do alvo.
            if (hit != _lastHover)
            {
                _lastHover = hit;
                if (validTarget)
                    _grid.HighlightAnchors(FootprintCells(cell, fp),
                        _tuning != null ? _tuning.playerFootprintColor : Color.cyan, true, 0);   // células reais do footprint
                else
                    _grid.HighlightAnchors(_myZoneHighlights, _grid.highlightColor, true, 0);
            }

            if (PointerInput.ClickThisFrame)
            {
                Debug.Log($"[PlacementSync] clique em {hit} (âncora {cell}) — válido={validTarget}");
                if (validTarget)
                {
                    _grid.ClearHighlight();
                    _placementDone = true;
                    if (_choosingLayer) { RePlaceServerRpc(cell.x, cell.y); RefreshLayerWaiting(); return; }
                    WaitForOthers();   // antes do pedido: no anfitrião a recusa responde na hora e não pode ser coberta por este texto
                    PlaceUnitServerRpc(cell.x, cell.y);
                }
            }
        }

        // =========================================================================
        // StartBattle → Begin()
        // =========================================================================
        private bool _battleJoined;

        private void OnBattleStart(int seed) => OnBattleStart(seed, false);

        private void OnBattleStart(int seed, bool inProgress)
        {
            if (_battleJoined) return;
            _battleJoined = true;
            if (_hud != null) _hud.HideWaitingForPlacement();

            if (_round == null || _planner == null) return;

            // Configurar PlanningController e RoundManager com todas as unidades
            _planner.Setup(_grid, _cam, _allUnits);
            _round.Setup(_grid, _planner, _hud, _cam, _camCtrl,
                _allUnits, _controlled, _tileFx);

            // Chat na batalha: mensagens do RoomManager aparecem no log do BattleHUD.
            // Método nomeado (não lambda anônima) para poder desinscrever em OnDestroy —
            // senão a captura de _hud vira dangling se a cena recarregar sem descarregar.
            if (RoomManager.Instance != null && _hud != null)
            {
                _chatRoom = RoomManager.Instance;
                _chatRoom.OnChatMessage += HandleChatMessage;
            }

            // O LockstepBattleSync é spawnado pelo HOST no RoomManager.CheckAllPlaced
            // (prefab registrado, antes do StartBattle). Aqui só vinculamos — com retry,
            // pois no cliente a replicação pode chegar alguns frames depois.
            if (LockstepBattleSync.Instance != null)
                LockstepBattleSync.Instance.Init(_round, _allUnits);
            else
                StartCoroutine(InitLockstepWhenReady());

            if (inProgress) _round.JoinInProgress(); else _round.Begin();

            Debug.Log($"[PlacementSync] Batalha iniciada. Seed={seed}. Unidades={_allUnits.Count}");
        }

        private void ResetPlacementState()
        {
            _occupiedCells.Clear();
            _placements.Clear();
            _nextUnitId = 1;
        }

        private RoomManager _chatRoom;
        private void HandleChatMessage(string name, string msg) =>
            _hud?.LogAction($"<color=#2456a8>[Chat] {name}: {msg}</color>");

        private System.Collections.IEnumerator InitLockstepWhenReady()
        {
            float t = 10f;
            while (LockstepBattleSync.Instance == null && t > 0f)
            {
                t -= Time.deltaTime;
                yield return null;
            }
            if (LockstepBattleSync.Instance != null)
            {
                LockstepBattleSync.Instance.Init(_round, _allUnits);
                Debug.Log("[PlacementSync] LockstepBattleSync vinculado no cliente");
            }
            else
                Debug.LogError("[PlacementSync] LockstepBattleSync NUNCA replicou no cliente (timeout)");
        }
    }
}
