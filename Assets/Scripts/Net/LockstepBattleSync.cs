// Net/LockstepBattleSync.cs
// Máquina de lockstep por round para batalha MP.
// Spawned pelo PlacementSync junto ao RoomManager após todos os posicionamentos.
//
// Fluxo por round:
//   1. PLANNING — cada cliente planeja normalmente via PlanningController.
//   2. ConfirmPlan (botão ou timeout) → SubmitPlanServerRpc(gz)
//   3. Host coleta planos de todos; timeout +5s → ausentes = plano vazio
//   4. Host monta RoundPlansWire { roundSeed, plans } → ExecuteRoundClientRpc(gz)
//   5. Cada cliente: ApplyToUnit em cada unidade, BattleRng.Seed(seed), RoundManager.RunActionPhaseMp()
//   6. Fim de round → ReportHashServerRpc(hash) → host compara → diverge = snapshot resync
//      (o estado, quem pede e quem recebe: LockstepBattleSync.Resync.cs)

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;

namespace PangeaSkirmish
{
    public partial class LockstepBattleSync : NetworkBehaviour
    {
        public static LockstepBattleSync Instance { get; private set; }

        // ---- Referências injetadas pelo PlacementSync / RoundManager ----
        private RoundManager  _round;
        private List<Unit>    _units;
        /// <summary>A batalha já entregou as unidades a este objeto?</summary>
        public bool HasUnits => _units != null && _units.Count > 0;

        // ---- Coleta de planos no host ----
        private readonly Dictionary<ulong, byte[]> _receivedPlans = new Dictionary<ulong, byte[]>();
        private bool _collectingPlans;
        private float _collectionTimer;
        // Cobre o teto de pausa do relógio de planejamento (planningPauseBudget = 12s) mais folga de rede.
        private const float HostExtraTimeout = 16f;
        private int _expectedCount;
        // Corrotina de timeout do round ATUAL — precisa ser cancelada quando a coleta fecha
        // cedo (AllSlotsHaveSubmitted). Sem isto, a corrotina antiga continua viva em segundo
        // plano e, ~35s depois (contados a partir do round em que nasceu), acorda e fecha
        // A RODADA SEGUINTE que estiver em coleta naquele instante — mesmo que ela ainda devesse
        // aguardar planos — porque o único sinal que ela olha (_collectingPlans) é compartilhado
        // entre rodadas. Isso causava "rounds pulados" (broadcast com 0 planos de 0 jogadores
        // bem antes do timeout real daquela rodada) e contribuiu para DESYNCs.
        private Coroutine _timeoutCoroutine;
        // Janela curta depois que TODOS confirmaram: o jogador ainda pode desfazer a confirmação
        // (pedido de 2026-12-05) antes de o host fechar a coleta e rodar o round.
        private Coroutine _graceCoroutine;
        private const float ConfirmGraceSeconds = 2.5f;

        // ---- Hash por round ----
        // Indexado por ROUND (não só por clientId): antes, um hash atrasado de um round
        // (latência de rede) se misturava com o hash do round SEGUINTE já calculado pelo
        // host (_myHash era um campo único, sobrescrito a cada round) — causava "DESYNC"
        // espúrio comparando hashes de rounds DIFERENTES entre si. Cada round agora tem seu
        // próprio "balde" de hashes, fechado e comparado só entre si, independente de atraso.
        private readonly Dictionary<int, Dictionary<ulong, ulong>> _hashesByRound = new Dictionary<int, Dictionary<ulong, ulong>>();
        /// <summary>Rounds que já foram fechados/liberados. Um round só pode avançar UMA vez.</summary>
        private readonly HashSet<int> _settledRounds = new HashSet<int>();
        private int _currentRound;
        public int CurrentRound => _currentRound;
        private int _hashesExpected;

        // ---- Resync (snapshot): LockstepBattleSync.Resync.cs ----
        private const int ChunkSize = 3000; // bytes por chunk (margem abaixo do MTU do Relay)

        // ---- AFK tracker ----
        private readonly Dictionary<ulong, int> _afkRounds = new Dictionary<ulong, int>();

        public override void OnNetworkSpawn()
        {
            Instance = this;
        }

        public override void OnNetworkDespawn()
        {
            CancelAi();   // 2026-12-06: a busca da IA não sobrevive ao objeto de rede
            if (DraftStream.HumanLockedOf == (Func<uint, bool>)IsUnitOwnerSubmitted) DraftStream.HumanLockedOf = null;
            if (Instance == this) Instance = null;
        }

        public void Init(RoundManager round, List<Unit> units)
        {
            _round = round;
            _units = units;
        }

        /// <summary>Id local REAL (NGO); RuntimeMultiplayerSession pode ter sido capturado cedo.</summary>
        private static ulong LocalId =>
            NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId
                                             : RuntimeMultiplayerSession.LocalClientId;

        /// <summary>
        /// Fiação preguiçosa: no CLIENTE este objeto pode ser replicado DEPOIS do
        /// PlacementSync.OnBattleStart (Init nunca roda) — sem isto, OnPlanningComplete
        /// estourava em _units==null, o plano do cliente nunca era enviado e o round
        /// rodava com o plano dele VAZIO ("comandos do jogador 2 não funcionam").
        /// </summary>
        private bool EnsureWired()
        {
            if (_round == null)
                _round = UnityEngine.Object.FindAnyObjectByType<RoundManager>();
            if (_units == null || _units.Count == 0)
            {
                _units = new List<Unit>(UnitRegistry.AllUnits);
                if (_units.Count > 0)
                    Debug.Log($"[Lockstep] fiação preguiçosa: {_units.Count} unidades via UnitRegistry");
            }
            if (_round == null || _units == null || _units.Count == 0)
            {
                Debug.LogError("[Lockstep] EnsureWired falhou: RoundManager/unidades indisponíveis");
                return false;
            }
            return true;
        }

        // =========================================================================
        // Chamado pelo RoundManager ao fim do PLANNING (somente em MP)
        // =========================================================================
        /// <param name="again">O plano confirmado não chegou ao anfitrião e vai de novo: não conta como round parado.</param>
        public void OnPlanningComplete(bool again = false)
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            if (!EnsureWired()) return;

            // Serializa o plano das unidades do jogador local e envia
            var wire = new RoundPlansWire();
            bool hasAnyAction = false;
            int nMoves = 0, nAtks = 0;
            foreach (var u in _units)
            {
                if (u.ownerId != LocalId) continue;
                wire.plans.Add(UnitPlanWire.FromUnit(u));
                if (u.actionSequence.Count > 0 || u.IsBusy) hasAnyAction = true; // ocupada não é AFK
                nMoves += u.plannedMoveCount; nAtks += u.plannedAttacks.Count;
            }
            Debug.Log($"[Lockstep] enviando plano (clientId={LocalId}): unidades={wire.plans.Count} moves={nMoves} atks={nAtks}");

            // Track AFK
            ulong myId = LocalId;
            if (again) { }
            else if (!hasAnyAction)
            {
                _afkRounds.TryGetValue(myId, out int cnt);
                _afkRounds[myId] = cnt + 1;
                if (_afkRounds[myId] >= 3)
                    ChatAfkWarningServerRpc(myId);
            }
            else
            {
                _afkRounds[myId] = 0;
            }

            // 2026-12-06: rascunho final (sem limite de frequência) ANTES do plano — quem tem Visão arcana vê o
            // plano completo, e o "travado" vem do SubmittedStatus que o plano dispara.
            foreach (var u in _units)
                if (u != null && u.ownerId == LocalId && !u.IsDead) DraftStream.FlushNow(u);

            string json = JsonUtility.ToJson(wire);
            byte[] gz   = NetCompression.GzipCompress(Encoding.UTF8.GetBytes(json));
            SubmitPlanServerRpc(gz);
        }

        [ServerRpc(RequireOwnership = false)]
        private void SubmitPlanServerRpc(byte[] gz, ServerRpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (RoomManager.Instance != null && RoomManager.Instance.IsSpectator(sender)) return;   // espectador não joga
            if (!_collectingPlans)
            {
                Debug.LogWarning($"[Lockstep] plano de clientId={sender} chegou FORA da janela de coleta — ignorado");
                return;
            }
            if (!_receivedPlans.ContainsKey(sender))
                _receivedPlans[sender] = gz;
            BroadcastSubmitted();   // 2026-12-05: todos sabem quem já enviou (o "aguardando: …" mostra quem falta)

            Debug.Log($"[Lockstep] plano recebido de clientId={sender} ({gz.Length} bytes) — {_receivedPlans.Count}/{PlayerCount()}");

            if (AllSlotsHaveSubmitted())
            {
                // Fechamento antecipado: cancela o timeout pendente desta coleta ANTES de
                // broadcastar — senão ele fica vivo e pode fechar a rodada seguinte cedo demais.
                // Mantém o timeout vivo durante a janela de desfazer (abaixo) como rede de segurança.
                if (_graceCoroutine != null) { StopCoroutine(_graceCoroutine); _graceCoroutine = null; }
                _graceCoroutine = StartCoroutine(CloseCollectionAfterGrace());
            }
        }

        /// <summary>Host: a lista de jogadores mudou (ex.: um espectador perdeu o slot). Se os que sobraram já enviaram, fecha a coleta.</summary>
        public void NotifySlotsChanged()
        {
            if (!IsServer || !_collectingPlans || _receivedPlans.Count == 0 || _graceCoroutine != null) return;
            if (AllSlotsHaveSubmitted()) _graceCoroutine = StartCoroutine(CloseCollectionAfterGrace());
        }

        /// <summary>
        /// Todos confirmaram, mas o round espera alguns segundos: dá tempo de um jogador desfazer
        /// a confirmação (RetractPlanServerRpc) sem o round já ter começado.
        /// </summary>
        private IEnumerator CloseCollectionAfterGrace()
        {
            yield return new WaitForSecondsRealtime(ConfirmGraceSeconds);
            _graceCoroutine = null;
            if (!_collectingPlans || !AllSlotsHaveSubmitted()) yield break;   // alguém desconfirmou
            if (_timeoutCoroutine != null) { StopCoroutine(_timeoutCoroutine); _timeoutCoroutine = null; }
            yield return BroadcastRound();
        }

        /// <summary>Cliente desfez a confirmação: tira o plano da coleta e reabre a janela.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void RetractPlanServerRpc(ServerRpcParams rpc = default)
        {
            if (!_collectingPlans) return;   // o round já saiu — o plano original vale
            ulong sender = rpc.Receive.SenderClientId;
            if (!_receivedPlans.Remove(sender)) return;
            BroadcastSubmitted();
            if (_graceCoroutine != null) { StopCoroutine(_graceCoroutine); _graceCoroutine = null; }
            Debug.Log($"[Lockstep] plano de clientId={sender} retirado — jogador voltou ao planejamento");
        }

        // ── Quem já enviou o plano (2026-12-05: "Aguardando: <personagens>") ──
        private readonly HashSet<ulong> _submittedOnClient = new HashSet<ulong>();

        /// <summary>Host avisa todos quem já enviou o plano nesta coleta.</summary>
        private void BroadcastSubmitted()
        {
            if (!IsServer) return;
            var ids = new ulong[_receivedPlans.Count];
            _receivedPlans.Keys.CopyTo(ids, 0);
            SubmittedStatusClientRpc(ids);
        }

        [ClientRpc]
        private void SubmittedStatusClientRpc(ulong[] submitted)
        {
            _submittedOnClient.Clear();
            foreach (var id in submitted) _submittedOnClient.Add(id);
            _round?.RefreshWaitingNames();
            // Rascunhos humanos: "travado" = o dono já confirmou (derivado aqui, não viaja no rascunho).
            DraftStream.HumanLockedOf = IsUnitOwnerSubmitted;
            DraftStream.RefreshHumanLocks();
        }

        /// <summary>Esta máquina já tem o plano confirmado na coleta atual? (2026-12-06)</summary>
        public bool IsLocalSubmitted => IsServer ? _receivedPlans.ContainsKey(LocalId) : _submittedOnClient.Contains(LocalId);

        /// <summary>Nomes dos personagens dos jogadores (não dos bots/feras) que ainda não enviaram o plano. Exclui o seu.</summary>
        public List<string> MissingCharacterNames(bool includeSelf = false)
        {
            var submitted = IsServer ? new HashSet<ulong>(_receivedPlans.Keys) : _submittedOnClient;
            var alive = AliveOwnerIds();
            ulong me = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0;
            var names = new List<string>();
            foreach (var u in UnitRegistry.AllUnits)
            {
                if (u == null || u.IsDead || u.team != Team.Player) continue;
                if ((!includeSelf && u.ownerId == me) || !alive.Contains(u.ownerId) || submitted.Contains(u.ownerId)) continue;
                names.Add(u.unitName);
            }
            return names;
        }

        /// <summary>Chamado pelo RoundManager quando o jogador desfaz a confirmação.</summary>
        public void RetractPlan()
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            RetractPlanServerRpc();
        }

        /// <summary>
        /// Verdade mais forte que "contagem >= N": confere que TODO clientId presente em
        /// RoomManager.Slots (a lista de jogadores da sala) está em _receivedPlans — não só
        /// que o NÚMERO de planos recebidos bate com uma contagem qualquer. Protege contra
        /// qualquer cenário onde a contagem coincida mas os remetentes reais não sejam os
        /// jogadores esperados (ex.: duplicidade). Ver PlayerCount() para o porquê de não
        /// usar NetworkManager.ConnectedClientsIds aqui.
        /// Jogadores já eliminados (sem unidades vivas) são IGNORADOS — a fase de
        /// planejamento não deve esperar por quem já morreu.
        /// </summary>
        private bool AllSlotsHaveSubmitted()
        {
            if (RoomManager.Instance == null) return _receivedPlans.Count >= PlayerCount();
            var slots = RoomManager.Instance.Slots;
            if (slots.Count == 0) return false;
            var alive = AliveOwnerIds();
            if (alive.Count == 0) return true; // ninguém vivo: fecha o round
            foreach (var slot in slots)
                if (alive.Contains(slot.ClientId) && !_receivedPlans.ContainsKey(slot.ClientId))
                    return false;
            return true;
        }

        /// <summary>Donos (clientIds) que ainda têm ao menos uma unidade viva.</summary>
        private HashSet<ulong> AliveOwnerIds()
        {
            var alive = new HashSet<ulong>();
            if (_units != null)
                foreach (var u in _units)
                    if (!u.IsDead && !BeastAI.Controls(u)) alive.Add(u.ownerId); // feras não enviam plano
            return alive;
        }

        /// <summary>Fonte de verdade para "quantos jogadores esperar" — donos de unidades
        /// vivas (ignora jogadores já eliminados). Fallback para Slots.Count se _units nulo.</summary>
        private int PlayerCount()
        {
            if (_units != null && _units.Count > 0) return AliveOwnerIds().Count;
            if (RoomManager.Instance != null) return RoomManager.Instance.Slots.Count;
            return NetworkManager.Singleton != null ? NetworkManager.Singleton.ConnectedClientsIds.Count : 1;
        }

        // =========================================================================
        // Início da coleta (chamado pelo RoundManager ao entrar em Planning em MP)
        // =========================================================================
        /// <summary>Contagem de jogadores ainda vivos (com pelo menos uma unidade viva).
        /// Usado pelo RoundManager para iniciar a coleta de planos sem esperar eliminados.</summary>
        public int AlivePlayerCount()
        {
            if (_units != null && _units.Count > 0) return AliveOwnerIds().Count;
            if (RoomManager.Instance != null) return RoomManager.Instance.Slots.Count;
            return 1;
        }
        public void BeginCollection(int expectedPlayers)
        {
            if (!IsServer) return;
            // Rascunhos de rounds já fechados não interessam mais (os do round planejado ficam: chegaram cedo).
            var stale = new List<uint>();
            foreach (var kv in _hostDrafts) if (kv.Value.RoundNum <= _currentRound) stale.Add(kv.Key);
            foreach (var id in stale) _hostDrafts.Remove(id);
            _receivedPlans.Clear();
            BroadcastSubmitted();   // zera o "quem já enviou" nos clientes a cada coleta
            _collectingPlans = true;
            _broadcasting    = false;   // 2026-12-06: rede de segurança (um broadcast morto nunca trava a coleta nova)
            _collectionStart = Time.time;
            _expectedCount   = expectedPlayers;
            _collectionTimer = 0f;
            // Defensivo: se por algum motivo ainda houver um timeout pendente de uma coleta
            // anterior (não deveria, já que fechamento antecipado cancela o dele), cancela antes
            // de iniciar um novo — nunca mais de um CollectionTimeout vivo por vez.
            if (_timeoutCoroutine != null) StopCoroutine(_timeoutCoroutine);
            _timeoutCoroutine = StartCoroutine(CollectionTimeout());
            // 2026-12-06: IA esperta das feras — busca durante todo o planejamento (cancela a anterior).
            StartAiSearch();
            AnswerWaiting();   // quem pediu o estado no meio do round recebe agora: o anfitrião está planejando
        }

        private IEnumerator CollectionTimeout()
        {
            // Aguarda planningTime + HostExtraTimeout — a mesma duração que os clientes esperam
            float planningTime = RuntimeMultiplayerSession.CurrentConfig.planningTime;
            float startedAt = Time.realtimeSinceStartup;
            Debug.Log($"[Lockstep] CollectionTimeout iniciado: planningTime={planningTime}s (+{HostExtraTimeout}s extra) — dispara em {planningTime + HostExtraTimeout}s");
            yield return new WaitForSeconds(planningTime + HostExtraTimeout);
            float elapsed = Time.realtimeSinceStartup - startedAt;
            if (_collectingPlans)
            {
                Debug.Log($"[Lockstep] CollectionTimeout disparou após {elapsed:0.0}s real (esperado {planningTime + HostExtraTimeout}s) — fechando coleta por timeout");
                _timeoutCoroutine = null;
                yield return BroadcastRound();
            }
            else
            {
                Debug.Log($"[Lockstep] CollectionTimeout acordou após {elapsed:0.0}s mas a coleta já tinha fechado antes (todos confirmaram)");
            }
        }

        private bool _broadcasting;

        private IEnumerator BroadcastRound()
        {
            // Guarda: timeout e janela de desfazer não podem fechar o mesmo round duas vezes (agora o broadcast espera a IA).
            if (_broadcasting || !_collectingPlans) yield break;
            _broadcasting = true;
            _collectingPlans = false;
            // 2026-12-06: try/finally — uma exceção em qualquer ponto (IA, HUD da Visão arcana, RPC) NUNCA pode deixar
            // _broadcasting preso em true (todo round seguinte voltaria na guarda e a partida congelaria).
            try
            {
                float closeTime = Time.realtimeSinceStartup;

                // 2026-12-06: coleta fechada → todos escondem o Desfazer (o plano enviado é o que vale); se a IA das feras
                // ainda pensa, "Inimigos pensando…" para todo mundo enquanto o host espera (teto duro de 4 s).
                bool thinking = _ai != null && !_ai.Cancelled && !_ai.Done;
                try { AiStatusClientRpc(thinking); }
                catch (Exception e) { Debug.LogWarning($"[Lockstep] falha no aviso de coleta fechada: {e.Message}"); }
                if (thinking) yield return WaitAi(closeTime);
                else SafeForceFinishAi();   // já terminou: no-op (foto travada já saiu)

                // 2026-12-06: o round só avança DEPOIS da espera da IA — durante WaitAi o round planejado no host
                // (DraftStream.PlannedRound = CurrentRound + 1) continua igual ao dos clientes.
                _currentRound++;
                try { RoomManager.Instance?.PublishLobbyState(); }   // selo "Em partida" com o round atual
                catch (Exception e) { Debug.LogWarning($"[Lockstep] falha ao publicar o estado do lobby: {e.Message}"); }

                // Seed novo para o round
                int seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);

                // Monta envelope
                var envelope = new RoundPlansWire { roundSeed = seed, roundNum = _currentRound };
                foreach (var kv in _receivedPlans)
                {
                    try
                    {
                        string json = Encoding.UTF8.GetString(NetCompression.GzipDecompress(kv.Value));
                        var partial = JsonUtility.FromJson<RoundPlansWire>(json);
                        if (partial?.plans != null)
                        {
                            // Um cliente não manda plano de fera esperta nem marca hostAi (só o host calcula).
                            foreach (var p in partial.plans) p.hostAi = false;
                            envelope.plans.AddRange(partial.plans);
                            int m = 0, a = 0;
                            foreach (var p in partial.plans) { m += p.plannedMoveCount; a += p.attacks.Count; }
                            Debug.Log($"[Lockstep] plano de clientId={kv.Key}: unidades={partial.plans.Count} moves={m} atks={a}");
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Lockstep] Falha ao desserializar plano do client {kv.Key}: {e.Message}");
                    }
                }
                // Feras espertas (IA do host), ANTES dos planos de quem caiu. Falha → nenhuma fera no envelope
                // (legado BeastAI.Plan em toda máquina); o envelope sai de qualquer jeito.
                int before = envelope.plans.Count;
                try { AppendBeastPlans(envelope); }
                catch (Exception e)
                {
                    if (envelope.plans.Count > before) envelope.plans.RemoveRange(before, envelope.plans.Count - before);
                    Debug.LogWarning($"[IA] falha ao montar os planos das feras: {e} — feras no legado neste round.");
                }
                AppendAiPlans(envelope);
                CancelAi();                   // resultado já usado; a busca deste round acabou
                Debug.Log($"[Lockstep] broadcast round {_currentRound}: {envelope.plans.Count} planos de {_receivedPlans.Count} jogadores (seed={seed})");

                string envJson = JsonUtility.ToJson(envelope);
                byte[] gz = NetCompression.GzipCompress(Encoding.UTF8.GetBytes(envJson));
                Debug.Log($"[Lockstep] envelope do round {_currentRound}: {gz.Length} bytes gz ({envJson.Length} json)");
                _broadcasting = false;
                SendRoundEnvelope(_currentRound, gz);
            }
            finally
            {
                _broadcasting = false;
            }
        }

        /// <summary>ForceFinish protegido: exceção vira "sem plano de fera" (legado), nunca derruba o broadcast.</summary>
        private void SafeForceFinishAi()
        {
            var ai = _ai;
            if (ai == null || ai.Cancelled) return;
            try { ai.ForceFinish(); }
            catch (Exception e)
            {
                Debug.LogWarning($"[IA] falha ao fechar a busca: {e} — feras no legado neste round.");
                CancelAi();
            }
        }

        [ClientRpc]
        private void ExecuteRoundClientRpc(byte[] gz)
        {
            ExecuteRoundFromGz(gz);
        }

        /// <summary>
        /// Corpo único do envelope do round (ExecuteRoundClientRpc e o envelope em pedaços, em TODA máquina,
        /// inclusive o host): aplica os planos, marca hostPlanned e roda a fase de ação.
        /// </summary>
        private void ExecuteRoundFromGz(byte[] gz)
        {
            _submittedOnClient.Clear();
            try
            {
                if (!EnsureWired()) return;
                string json     = Encoding.UTF8.GetString(NetCompression.GzipDecompress(gz));
                var envelope    = JsonUtility.FromJson<RoundPlansWire>(json);
                if (envelope == null) { Debug.LogError("[Lockstep] envelope nulo"); return; }
                // Esta máquina ainda não chegou ao planejamento deste round (quem só assiste ou já caiu não segura os outros): o envelope espera.
                // Rodar agora punha duas execuções ao mesmo tempo, e o planejamento atrasado zerava a fila no meio da ação.
                if (_round != null && _round.NotReadyForRound) { _heldRounds.Enqueue(envelope); return; }
                RunRound(envelope);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Lockstep] Falha ao processar ExecuteRound: {e}");
            }
        }

        private readonly Queue<RoundPlansWire> _heldRounds = new Queue<RoundPlansWire>();

        /// <summary>RoundManager: o planejamento abriu nesta máquina. O envelope que chegou antes roda agora.</summary>
        public void RunHeldRound()
        {
            if (_heldRounds.Count > 0) RunRound(_heldRounds.Dequeue());
        }

        private void RunRound(RoundPlansWire envelope)
        {
            try
            {
                // Sincroniza o contador local de round com o do host (ver comentário em
                // RoundPlansWire.roundNum) — sem isto, o cliente sempre reportava "round 0".
                _currentRound = envelope.roundNum; _served.Clear();
                // Rascunhos deste round viraram plano: some da barra (os do próximo round, se já chegaram, ficam).
                DraftStream.Clear(envelope.roundNum + 1);

                int applied = ApplyEnvelope(envelope, out int hostAi);
                Debug.Log($"[Lockstep] executando round: {applied}/{envelope.plans.Count} planos aplicados, {hostAi} de fera pelo host (seed={envelope.roundSeed})");

                // Semeia RNG e manda o RoundManager executar a fase de ação
                _round?.RunActionPhaseMp(envelope.roundSeed);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Lockstep] Falha ao processar ExecuteRound: {e}");
            }
        }

        /// <summary>
        /// Aplica os planos de TODAS as unidades do envelope (mesma regra em toda máquina). 2026-12-06: plano da IA
        /// esperta (hostAi) só marca hostPlanned se o predicado ÚNICO BeastAI.IsSmartPlanned valer AQUI, avaliado
        /// antes de aplicar (estado do planejamento). Devolve quantos planos foram aplicados.
        /// </summary>
        public static int ApplyEnvelope(RoundPlansWire envelope, out int hostAi)
        {
            hostAi = 0;
            int applied = 0;
            if (envelope?.plans == null) return 0;
            // Jogador sem plano no envelope (não confirmou a tempo): vale o começo do planejamento, igual nas outras máquinas. O que ele montou só
            // existe na dele, e rodava só ali.
            var planned = new HashSet<uint>(); foreach (var pw in envelope.plans) planned.Add(pw.unitId);
            foreach (var u in UnitRegistry.AllUnits) if (u != null && !BeastAI.Controls(u) && !planned.Contains(UnitRegistry.GetId(u))) u.RewindPlan();
            foreach (var pw in envelope.plans)
            {
                var unit = UnitRegistry.Get(pw.unitId);
                if (unit == null) { Debug.LogWarning($"[Lockstep] plano p/ unitId={pw.unitId} sem unidade local"); continue; }
                bool smart = pw.hostAi && BeastAI.IsSmartPlanned(unit);
                UnitPlanWire.ApplyToUnit(pw, unit);
                if (pw.aiPlanned) { unit.physDamageTaken = 0; unit.magicDamageTaken = 0; }
                if (smart) { unit.hostPlanned = true; hostAi++; }
                applied++;
            }
            return applied;
        }

        // =========================================================================
        // Hash de estado por round
        // =========================================================================
        public void ReportRoundHash(ulong hash)
        {
            LogPlayerStats();
            if (IsServer) _hostDoneRound = _currentRound;
            ReportHashServerRpc(hash, _currentRound);
            if (IsServer) TrySettle(_currentRound);   // o anfitrião pode ser o último, ou já ter caído (o hash dele não conta)
        }

        /// <summary>Último round que o anfitrião terminou de resolver: antes disso o estado dele é o de uma ação pela metade.</summary>
        private int _hostDoneRound = -1;

        /// <summary>[MP-STATS] — estado de cada unidade por dono ao fim do round (console).</summary>
        private void LogPlayerStats()
        {
            if (_units == null) return;
            var sb = new StringBuilder();
            sb.Append($"[MP-STATS] fim do round {_currentRound} (visão de clientId={LocalId}):\n");
            var sorted = new List<Unit>(_units);
            sorted.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var u in sorted)
            {
                sb.Append($"  uid={UnitRegistry.GetId(u)} '{u.unitName}' dono={u.ownerId} " +
                          $"HP={u.currentHP}/{u.stats.MaxHP} MP={u.currentMana}/{u.stats.MaxMana} " +
                          $"pos=({u.anchor.x},{u.anchor.y}){(u.IsDead ? " MORTO" : "")}\n");
            }
            Debug.Log(sb.ToString());
        }

        [ServerRpc(RequireOwnership = false)]
        private void ReportHashServerRpc(ulong hash, int roundNum, ServerRpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;

            // 2026-12-02: um round só pode ser fechado UMA vez. Com um jogador eliminado, o relatório
            // dele ainda chega, mas PlayerCount() cai para os donos vivos — então o primeiro hash já
            // fechava o round e o hash atrasado do eliminado fechava DE NOVO. Resultado nos logs:
            // "hash OK round N" duplicado e dois "[MP] Planejamento" no mesmo round (o segundo
            // resetava o plano que o jogador já estava montando). A guarda corta o relatório tardio.
            if (_settledRounds.Contains(roundNum)) return;

            // Eliminado (sem nenhuma unidade viva) não participa da verificação: PlayerCount() conta
            // só donos vivos. Sem este filtro, o hash de quem morreu podia fechar o round antes de
            // um jogador vivo reportar e mascarar um desync real.
            if (!AliveOwnerIds().Contains(sender)) return;

            if (!_hashesByRound.TryGetValue(roundNum, out var bucket))
            {
                bucket = new Dictionary<ulong, ulong>();
                _hashesByRound[roundNum] = bucket;
            }
            bucket[sender] = hash;

            TrySettle(roundNum);
        }

        /// <summary>
        /// Host: fecha o round se já dá. Espera o próprio anfitrião terminar e o hash de cada dono vivo e conectado que não está esperando o estado
        /// (<see cref="ResyncRules.Reporters"/>). Chamado a cada hash, a cada pedido de ressincronia e quando alguém cai.
        /// </summary>
        private void TrySettle(int roundNum)
        {
            if (!IsServer || roundNum <= 0 || _settledRounds.Contains(roundNum)) return;
            // Aguarda todos os hashes DESTE round específico (outros rounds pendentes,
            // se houver, ficam em seus próprios baldes e não interferem)
            _hashesByRound.TryGetValue(roundNum, out var bucket);
            var expected = ResyncRules.Reporters(AliveOwnerIds(), IsReachable, NotReporting());
            if (!ResyncRules.CanSettle(_hostDoneRound == roundNum, expected, bucket?.Keys)) return;

            // Fecha o round já aqui, antes de comparar/enviar: relatórios que cheguem depois
            // (ex.: do jogador eliminado) são ignorados pela guarda acima.
            _settledRounds.Add(roundNum);

            bool allMatch = ResyncRules.AllMatch(bucket, expected);
            if (allMatch)
            {
                Debug.Log($"[Lockstep] hash OK round {roundNum} ({expected.Count} máquina(s))");
                HashResultClientRpc(true, roundNum);
                // BARREIRA: só agora, com o hash de TODOS os jogadores confirmado, é seguro
                // liberar o próximo round para todo mundo (ver RoundManager.ProceedToNextRoundMp).
                AdvanceRoundClientRpc(roundNum);
            }
            else
            {
                // Log de breakdown
                var sb = new StringBuilder();
                sb.Append($"[Lockstep] DESYNC round {roundNum}:\n");
                foreach (var kv in bucket)
                    if (expected.Contains(kv.Key)) sb.Append($"  client {kv.Key}: {kv.Value:X16}\n");
                Debug.LogError(sb.ToString());

                // Broadcast hash result para logar nos clientes também
                HashResultClientRpc(false, roundNum);

                // Resync: serializa o estado canônico do host e envia; o próximo round só é liberado depois
                // (os RPCs chegam na ordem em que saem).
                SendState(null, SyncReason.Mismatch);
                AdvanceRoundClientRpc(roundNum);
            }
            _hashesByRound.Remove(roundNum); // limpa só este round — outros pendentes seguem intactos
            // Não deixa o conjunto de rounds fechados crescer indefinidamente numa descida longa.
            _settledRounds.RemoveWhere(r => r < roundNum - 16);
        }

        [ClientRpc]
        private void AdvanceRoundClientRpc(int roundNum)
        {
            EnsureWired();
            _round?.ProceedToNextRoundMp(roundNum);
        }

        [ClientRpc]
        private void HashResultClientRpc(bool ok, int roundNum)
        {
            if (!ok)
            {
                // Dump local para debug
                var sb = new StringBuilder();
                sb.Append($"[Lockstep] DESYNC round {roundNum} — estado local:\n");
                var sorted = new List<Unit>(_units);
                sorted.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
                foreach (var u in sorted)
                    sb.Append($"  uid={UnitRegistry.GetId(u)} HP={u.currentHP} MP={u.currentMana} anchor=({u.anchor.x},{u.anchor.y})\n");
                Debug.LogError(sb.ToString());
            }
        }

        // =========================================================================
        // Hash FNV-1a do estado (unitId/HP/mana/anchor/isDead) — ordem por unitId
        // =========================================================================
        public static ulong ComputeStateHash(List<Unit> units, GridManager grid = null)
        {
            const ulong FnvOffsetBasis = 14695981039346656037UL;
            const ulong FnvPrime       = 1099511628211UL;

            var sorted = new List<Unit>(units);
            sorted.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));

            ulong hash = FnvOffsetBasis;
            foreach (var u in sorted)
            {
                hash = FnvMix(hash, FnvPrime, (ulong)UnitRegistry.GetId(u));
                hash = FnvMix(hash, FnvPrime, (ulong)u.currentHP);
                hash = FnvMix(hash, FnvPrime, (ulong)u.currentMana);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)u.anchor.x);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)u.anchor.y);
                hash = FnvMix(hash, FnvPrime, u.IsDead ? 1UL : 0UL);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)u.currentStamina);
                hash = FnvMix(hash, FnvPrime, (ulong)u.statusEffects.Count);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)u.physDamageTaken);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)u.magicDamageTaken);
                // 2026-12-06: postura aplicada (feras trocam todo round) — divergência aparece já, não depois pelo HP.
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)(int)u.posture);
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)(u.foresightRounds * 64 + u.foresightReactions));   // Premonição: muda quantas reações ele tem no round seguinte
                hash = FnvMix(hash, FnvPrime, (ulong)(uint)(u.hasteRounds * 64 + u.hasteStep));   // Pressa: muda até onde ele anda no round seguinte
            }
            // 2026-12-20: terreno destrutível — blocos feridos/mortos em ordem total (id global + vida).
            if (grid != null) hash = grid.MixTerrainHash(hash, FnvPrime);
            return hash;
        }

        private static ulong FnvMix(ulong hash, ulong prime, ulong val)
        {
            hash ^= val;
            hash *= prime;
            return hash;
        }

        // =========================================================================
        // AFK warning
        // =========================================================================
        [ServerRpc(RequireOwnership = false)]
        private void ChatAfkWarningServerRpc(ulong clientId)
        {
            string name = "Jogador";
            if (RoomManager.Instance != null)
            {
                var slots = RoomManager.Instance.Slots;
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i].ClientId == clientId) { name = slots[i].PlayerName.ToString(); break; }
            }
            ChatAfkWarningClientRpc(name);
        }

        [ClientRpc]
        private void ChatAfkWarningClientRpc(string playerName)
        {
            // Loga no BattleHUD se disponível
            var hud = UnityEngine.Object.FindObjectOfType<BattleHUD>();
            hud?.LogAction($"<color=#a4541a>[Chat] {playerName} parece ausente (3 rounds sem ação)</color>");
        }

        // =========================================================================
        // Desconexão de jogador durante batalha
        // =========================================================================
        // =========================================================================
        // Votação: quem caiu — esperar voltar ou IA assume (2026-12-05, etapa 5)
        // =========================================================================
        private const float VoteSeconds = 20f;
        private int _voteId;
        private ulong _voteDropped;
        private readonly Dictionary<ulong, bool> _votes = new Dictionary<ulong, bool>();   // clientId -> IA assume
        private readonly HashSet<ulong> _aiOwners = new HashSet<ulong>();                   // só no host
        private Coroutine _voteCo;
        private List<ulong> _voteEligible = new List<ulong>();

        private DropVoteResult TallyNow(List<ulong> eligible, bool timedOut)
        {
            int ai = 0, wait = 0;
            foreach (var v in _votes) { if (!eligible.Contains(v.Key)) continue; if (v.Value) ai++; else wait++; }
            return RejoinPolicy.Tally(ai, wait, eligible.Count, timedOut);
        }

        public bool IsAiOwner(ulong ownerId) => _aiOwners.Contains(ownerId);

        /// <summary>Host: abre a votação entre os jogadores vivos e conectados (sem o caído nem espectadores).</summary>
        public void HostBeginDropVote(ulong droppedId, string playerName)
        {
            if (!IsServer || RoomManager.Instance == null) return;
            var alive = AliveOwnerIds();
            var eligible = new List<ulong>();
            foreach (var slot in RoomManager.Instance.Slots)
                if (slot.ClientId != droppedId && alive.Contains(slot.ClientId) && !RoomManager.Instance.IsSpectator(slot.ClientId))
                    eligible.Add(slot.ClientId);
            if (eligible.Count == 0) return;   // ninguém para votar: segue o padrão (esperar)
            if (_voteCo != null)
            {
                // Segunda queda com a votação anterior aberta: encerra a anterior com os votos que já existem.
                StopCoroutine(_voteCo); _voteCo = null;
                var r0 = TallyNow(_voteEligible, true);
                if (r0 == DropVoteResult.IA) _aiOwners.Add(_voteDropped);
                CloseDropVoteClientRpc(_voteId, r0 == DropVoteResult.IA);
            }
            _voteEligible = eligible;
            _voteId++; _voteDropped = droppedId; _votes.Clear();
            var target = new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = eligible.ToArray() } };
            OpenDropVoteClientRpc(_voteId, playerName, (int)VoteSeconds, target);
            _voteCo = StartCoroutine(DropVoteRoutine(_voteId, droppedId, eligible));
        }

        private IEnumerator DropVoteRoutine(int id, ulong dropped, List<ulong> eligible)
        {
            float end = Time.realtimeSinceStartup + VoteSeconds;
            DropVoteResult res;
            while (true)
            {
                res = TallyNow(eligible, Time.realtimeSinceStartup >= end);
                if (res != DropVoteResult.Pendente) break;
                yield return null;
            }
            _voteCo = null;
            if (id != _voteId) yield break;   // já fechada (o jogador voltou)
            if (res == DropVoteResult.IA) _aiOwners.Add(dropped);
            MpDiag.Log("DropVote", $"votação {id} de {dropped}: {res}");
            CloseDropVoteClientRpc(id, res == DropVoteResult.IA);
        }

        [ServerRpc(RequireOwnership = false)]
        public void CastDropVoteServerRpc(int voteId, bool aiTakeover, ServerRpcParams rpc = default)
        {
            if (voteId != _voteId || _voteCo == null) return;
            _votes[rpc.Receive.SenderClientId] = aiTakeover;
        }

        /// <summary>Host: o jogador voltou. Fecha a votação aberta e tira a IA — vale a partir do próximo round.</summary>
        public void HostDropperReturned(ulong oldOwner)
        {
            if (!IsServer) return;
            bool wasAi = _aiOwners.Remove(oldOwner);
            if (_voteCo != null && _voteDropped == oldOwner)
            {
                StopCoroutine(_voteCo); _voteCo = null;
                CloseDropVoteClientRpc(_voteId, false);
            }
            if (wasAi) MpDiag.Log("DropVote", $"{oldOwner} voltou — IA solta o controle no próximo round.");
        }

        /// <summary>Host: planos da IA para as unidades de quem caiu (mesma fonte para todos: vão no envelope).</summary>
        private void AppendAiPlans(RoundPlansWire envelope)
        {
            if (_aiOwners.Count == 0 || !EnsureWired() || _round.Grid == null) return;
            var list = new List<Unit>(_units);
            list.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var u in list)
            {
                if (u == null || u.IsDead || !u.CanPlanThisRound || !_aiOwners.Contains(u.ownerId)) continue;
                // preview:true não zera o dano registrado só no host; o zeramento vai por aiPlanned, igual em todas as máquinas.
                BeastAI.Plan(u, _units, _round.Grid, preview: true);
                var w = UnitPlanWire.FromUnit(u);
                w.aiPlanned = true;
                envelope.plans.Add(w);
            }
        }

        [ClientRpc]
        private void OpenDropVoteClientRpc(int voteId, string playerName, int seconds, ClientRpcParams p = default)
        {
            var hud = UnityEngine.Object.FindAnyObjectByType<BattleHUD>();
            hud?.ShowDropVote(playerName, seconds, ai => CastDropVoteServerRpc(voteId, ai));
        }

        [ClientRpc]
        private void CloseDropVoteClientRpc(int voteId, bool ai)
        {
            var hud = UnityEngine.Object.FindAnyObjectByType<BattleHUD>();
            hud?.HideDropVote(ai ? "IA assumiu o personagem." : null);
        }

        public void EliminateDisconnectedPlayer(ulong clientId)
        {
            if (!IsServer) return;
            EliminatePlayerClientRpc(clientId);
        }

        [ClientRpc]
        private void EliminatePlayerClientRpc(ulong clientId)
        {
            foreach (var u in _units)
            {
                if (u.ownerId != clientId) continue;
                if (!u.IsDead)
                {
                    u.TakeDamage(u.currentHP + 9999); // elimina garantido
                    Debug.Log($"[Lockstep] Unidade {u.unitName} eliminada por desconexão de {clientId}");
                }
            }
        }

        // =========================================================================
        // Reação (Ações Bônus rework) — escolha do jogador dono sincronizada via RPC
        // =========================================================================
        // 2026-12-05: removidos SubmitReactionServerRpc/ApplyReactionClientRpc (legado, sem chamadores): deixavam o dono
        // aplicar reação a qualquer hora, sem janela nem Stamina. Reação só entra pela janela do host (HostTakeReaction).

        // ---- Janela de REAÇÃO (2026-11-13): o host abre, aceita a 1ª escolha e fecha para todos ----
        private int _openReactSeq, _closedReactSeq;
        private readonly HashSet<uint> _reactPending = new HashSet<uint>();
        private readonly List<(int seq, uint unit, int kind, ulong sender)> _earlyReact = new List<(int, uint, int, ulong)>();

        /// <summary>Host: abre a janela de reação <paramref name="seq"/> para as unidades que podem reagir.</summary>
        public void HostOpenReactionWindow(int seq, float seconds, List<uint> eligible)
        {
            if (!IsServer) return;
            _openReactSeq = seq;
            _reactPending.Clear();
            foreach (var id in eligible) _reactPending.Add(id);
            StartCoroutine(CloseReactAfter(seq, seconds));
            // Escolhas que chegaram antes do host alcançar este ponto da resolução.
            var early = _earlyReact.FindAll(e => e.seq == seq);
            _earlyReact.RemoveAll(e => e.seq <= seq);
            foreach (var e in early) HostTakeReaction(e.seq, e.unit, e.kind, e.sender);
        }

        private IEnumerator CloseReactAfter(int seq, float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            HostCloseReact(seq, true);
        }

        private void HostCloseReact(int seq, bool timedOut)
        {
            if (_openReactSeq != seq) return;
            _openReactSeq = 0; _closedReactSeq = Mathf.Max(_closedReactSeq, seq);
            CloseReactionWindowClientRpc(seq, timedOut);
        }

        /// <summary>Dono de uma unidade escolheu a reação (0 = não reagir). A primeira escolha real vale e fecha.</summary>
        [ServerRpc(RequireOwnership = false)]
        public void SubmitReactionChoiceServerRpc(int seq, uint unitId, int kind, ServerRpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (seq <= _closedReactSeq) return;                       // janela já fechou: chegou tarde
            if (seq != _openReactSeq) { _earlyReact.Add((seq, unitId, kind, sender)); return; }
            HostTakeReaction(seq, unitId, kind, sender);
        }

        private void HostTakeReaction(int seq, uint unitId, int kind, ulong sender)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || u.ownerId != sender || seq != _openReactSeq || !_reactPending.Remove(unitId)) return;
            if (kind != 0)
            {
                ReactionChosenClientRpc(seq, unitId, kind);   // a primeira que chega vale (dois não reagem juntos)
                HostCloseReact(seq, false);
            }
            else if (_reactPending.Count == 0) HostCloseReact(seq, false);   // todos recusaram
        }

        /// <summary>Tela de reação v3 (2026-11-29): o hover de quem escolhe aparece para todos.</summary>
        [ServerRpc(RequireOwnership = false)]
        public void SubmitReactionHoverServerRpc(int seq, uint unitId, int index, ServerRpcParams rpcParams = default)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || u.ownerId != rpcParams.Receive.SenderClientId || seq != _openReactSeq) return;
            ReactionHoverClientRpc(seq, unitId, index);
        }

        [ClientRpc]
        private void ReactionHoverClientRpc(int seq, uint unitId, int index)
        {
            var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
            if (rm != null) rm.OnReactionHover(seq, unitId, index);
        }

        [ClientRpc]
        private void ReactionChosenClientRpc(int seq, uint unitId, int kind)
        {
            var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
            if (rm != null) rm.BufferReaction(seq, unitId, kind);
        }

        [ClientRpc]
        private void CloseReactionWindowClientRpc(int seq, bool timedOut)
        {
            var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
            if (rm != null) rm.OnReactionWindowClosed(seq, timedOut);
        }

        // ---- Janela de incremento entre ticks (GDD-016): o host ordena, todos aplicam igual ----
        private int _openWindowSeq;      // janela aberta no host (0 = fechada)

        /// <summary>Host: abre a janela <paramref name="seq"/> e a fecha para todos após <paramref name="seconds"/>.</summary>
        public void HostOpenIncrementWindow(int seq, float seconds, List<uint> eligible = null)
        {
            if (!IsServer) return;
            _openWindowSeq = seq;
            _windowPending.Clear();
            if (eligible != null) foreach (var id in eligible) _windowPending.Add(id);
            StartCoroutine(CloseWindowAfter(seq, seconds));
        }
        private readonly HashSet<uint> _windowPending = new HashSet<uint>();   // unidades que ainda não decidiram

        private IEnumerator CloseWindowAfter(int seq, float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            HostCloseWindow(seq);
        }

        private void HostCloseWindow(int seq)
        {
            if (_openWindowSeq != seq) return;   // já fechou (todos decidiram antes do tempo)
            _openWindowSeq = 0;
            CloseIncrementWindowClientRpc(seq);
        }

        /// <summary>O dono decidiu o incremento (inclusive "não"): quando todos decidem, a janela fecha já.</summary>
        [ServerRpc(RequireOwnership = false)]
        public void IncrementDoneServerRpc(uint unitId, ServerRpcParams rpcParams = default)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || u.ownerId != rpcParams.Receive.SenderClientId || _openWindowSeq == 0) return;
            _windowPending.Remove(unitId);
            if (_windowPending.Count == 0) HostCloseWindow(_openWindowSeq);
        }

        [ServerRpc(RequireOwnership = false)]
        public void SubmitIncrementServerRpc(uint unitId, int kind, ServerRpcParams rpcParams = default)
        {
            var u = UnitRegistry.Get(unitId);
            ulong sender = rpcParams.Receive.SenderClientId;
            if (u == null || u.ownerId != sender || _openWindowSeq == 0) return; // só o dono, e só com a janela aberta
            ApplyIncrementClientRpc(_openWindowSeq, unitId, kind);
        }

        [ClientRpc]
        private void ApplyIncrementClientRpc(int seq, uint unitId, int kind)
        {
            var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
            if (rm != null) rm.BufferIncrement(seq, unitId, kind);
        }

        [ClientRpc]
        private void CloseIncrementWindowClientRpc(int seq)
        {
            var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
            if (rm != null) rm.OnIncrementWindowClosed(seq);
        }
    }
}
