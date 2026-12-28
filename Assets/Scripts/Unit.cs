using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Unidade isométrica 2D (TinyTactics). SpriteRenderer com 4 direções (NE/SE + flip
    /// horizontal para NW/SW) e animações walking/attack + poses. A lógica de grid/turnos
    /// é independente; aqui só o render/movimento isométrico.
    /// </summary>
    public class Unit : MonoBehaviour
    {
        public string unitName = "Unit";
        public string definitionId = ""; // unitId da UnitDefinition (se spawnada via SpawnUnit)
        /// <summary>Corpo 3D escolhido na criação (Warrior, Tank, Archer, Mage, Character). Vazio = decide pela definição/arma.</summary>
        public string modelId = "";
        public Team team = Team.Player;
        public bool isPlayerCharacter = false;
        /// <summary>Tutorial (GDD-027): o elenco de treino nunca cai a 0 de HP. Game over não existe no tutorial.</summary>
        public bool tutorialSafe = false;
        /// <summary>Aliado de treino do tutorial (Cap. 4, Interpor): só espera; nunca age nem planeja.</summary>
        public bool tutorialAlly = false;
        public string weaponId = ""; // id da arma equipada (setado antes de Init) — mão direita
        // Equipamento (GDD-021): mão esquerda, cabeça, torso, pernas.
        public string offhandId = "", headId = "", torsoId = "", legsId = "";
        private readonly int[] _itemAttrBonus = new int[6];

        /// <summary>Reaplica o equipamento (troca de item na descida do Coop) sem acumular bônus.</summary>
        public void ReapplyEquipment()
        {
            var tuning = RuntimeTuning.Active ?? Resources.Load<GameTuning>("GameTuning");
            Equipment.ApplyTo(stats, Equipment.Of(this), tuning, _itemAttrBonus);
            currentHP = Mathf.Min(currentHP, stats.MaxHP); currentMana = Mathf.Min(currentMana, stats.MaxMana);
            // 2026-11-30: mãos trocadas no inventário aparecem no boneco.
            RefreshHands();
        }
        private void RefreshHands()
        {
            string hands = weaponId + "|" + offhandId;
            if (_model != null && _lastHands != null && hands != _lastHands) _model.RebuildEquipment(WeaponCatalog.Get(weaponId), offhandId);
            _lastHands = hands;
        }
        /// <summary>Equipamento e atributos prontos do anfitrião (ressincronia): os números já vêm somados, então nada é recalculado aqui.</summary>
        public void TakeGear(string right, string left, string head, string torso, string legs, AttributeStats ready, List<int> itemBonus)
        {
            weaponId = right ?? ""; offhandId = left ?? ""; headId = head ?? ""; torsoId = torso ?? ""; legsId = legs ?? "";
            if (ready != null) { if (stats == null) stats = new AttributeStats(); JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(ready), stats); }
            for (int i = 0; i < _itemAttrBonus.Length; i++) _itemAttrBonus[i] = itemBonus != null && i < itemBonus.Count ? itemBonus[i] : 0;
            RefreshHands();
        }
        /// <summary>Quanto dos atributos veio dos itens: sem isto a próxima troca de item somaria duas vezes.</summary>
        public List<int> ItemBonus => new List<int>(_itemAttrBonus);
        private string _lastHands;

        // ---- Campos de identidade MP (Fase 5 — preenchidos no SpawnUnitClientRpc) ----
        // Não usados pela lógica SP. Fase 6 substituirá IsHostileTo usando estes campos.
        /// <summary>ClientId NGO do dono desta unidade (0 em SP).</summary>
        public ulong ownerId = 0;
        /// <summary>Time numérico (TDM: 0 ou 1; FFA: índice do slot; SP: irrelevante).</summary>
        public int teamId = 0;
        /// <summary>Cor do exército (cenário "Batalha dos exércitos"); null = azul do jogador ou vermelho do inimigo.</summary>
        [System.NonSerialized] public Color? armyColor;
        public AttributeStats stats = new AttributeStats();

        public Vector2Int anchor;
        /// <summary>Onde a unidade foi posicionada no início (volta para cá a cada camada do Coop).</summary>
        public Vector2Int spawnAnchor;
        public Vector2Int plannedAnchor;
        public Vector2Int plannedBonusAnchor;
        public int plannedMoveCount;
        public readonly List<Vector2Int>    plannedPath    = new List<Vector2Int>();
        /// <summary>2026-11-30: orientação do golpe (R no planejamento); na ação vale a do ataque em curso.</summary>
        public bool swingVertical;
        /// <summary>Mochila do coop (2026-11-30): itens guardados, só durante a descida. Muda só pelas RPCs do PlacementSync.</summary>
        public readonly List<string> backpack = new List<string>();
        /// <summary>Poções planejadas neste round (ScheduledAction.Index de UseItem aponta aqui).</summary>
        public readonly List<string> plannedItems = new List<string>();
        public const int BackpackSize = 12;
        public readonly List<PlannedAttack>   plannedAttacks  = new List<PlannedAttack>();
        public readonly List<ScheduledAction> actionSequence  = new List<ScheduledAction>();
        public int plannedAttackCount => plannedAttacks.Count;
        public bool bonusDamageThisAttack;
        public bool aimBonusThisAttack;
        public bool hasPlannedBonus;
        /// <summary>Ticks livres na fila deste ponto de decisão (GDD-014; antigo PA).</summary>
        public int remainingAP;
        /// <summary>Stamina ainda livre NESTE plano (currentStamina − custo planejado). Antigo PAB.</summary>
        public int remainingBAP;
        /// <summary>Stamina atual: reserva do Corpo, paga ações bônus e reações (GDD-016 §3).</summary>
        public int currentStamina;

        // ── Semi-turno por ticks (GDD-014) ──
        /// <summary>Fila comprometida. Não vazia = unidade ocupada (não decide neste ponto).</summary>
        public readonly List<QueuedAction> queue = new List<QueuedAction>();
        public bool IsBusy => queue.Count > 0;

        // ── Ação que atravessa o round (2026-11-14): continua, e a unidade planeja os ticks que sobram ──
        /// <summary>Ticks do round já tomados pela fila que veio do round anterior (fixado ao entrar no planejamento).</summary>
        public int carriedTicks;
        /// <summary>Ainda cabe alguma ação neste round depois do que veio do anterior?</summary>
        public bool CanPlanThisRound => carriedTicks < Tuning.Get().maxQueueTicks;

        /// <summary>Onde a unidade vai estar quando a fila que veio do round anterior terminar: o plano novo parte daqui.</summary>
        public Vector2Int PlanStartAnchor
        {
            get
            {
                var at = anchor;
                foreach (var q in queue)
                {
                    if (q.Type == ActionType.Move) at = q.Dest;
                    else if (q.Type == ActionType.Spell) { var d = SpellMoveDest(q.Spell); if (d.HasValue) at = q.Spell.Def.effect == SpellEffect.Teleport ? WindRule.Aim(at, d.Value, SpellResolver.Reach(this, q.Spell.Def)) : d.Value; }
                }
                return at;
            }
        }

        /// <summary>
        /// O que a unidade trazia ao entrar neste planejamento. Dali em diante o dono mexe nela (tira a ação herdada, troca a postura, gira o golpe)
        /// e só a máquina dele vê: o estado que vai pela rede e o plano de quem não confirmou a tempo saem daqui.
        /// </summary>
        public sealed class PlanStartState
        {
            public readonly List<QueuedAction> Queue = new List<QueuedAction>();
            public Posture Posture; public ReactionKind Reaction; public bool Swing;
        }
        /// <summary>null fora do planejamento.</summary>
        public PlanStartState PlanStart { get; private set; }
        /// <summary>A fila que atravessou o round, inteira, também com o planejamento aberto.</summary>
        public List<QueuedAction> CarriedQueue => PlanStart != null ? PlanStart.Queue : queue;
        /// <summary>O round começou: o que foi planejado agora é de todos.</summary>
        public void ClosePlanning() => PlanStart = null;
        /// <summary>Volta ao começo deste planejamento: o plano que o anfitrião não recebeu não pode valer só nesta máquina.</summary>
        public void RewindPlan()
        {
            var was = PlanStart; if (was == null || IsDead) return;
            PlanStart = null; queue.Clear(); queue.AddRange(was.Queue); carriedTicks = 0;
            plannedPosture = was.Posture; defaultReaction = was.Reaction; swingVertical = was.Swing;
            BeginPlanning();
        }

        /// <summary>Começo do planejamento: guarda quanto do round a fila antiga ocupa e zera o plano.</summary>
        public void BeginPlanning()
        {
            PlanStart = new PlanStartState { Posture = plannedPosture, Reaction = defaultReaction, Swing = swingVertical };
            foreach (var q in queue) PlanStart.Queue.Add(q.Clone());
            // 2026-11-30: o que veio do round anterior volta para o PLANO (editável: trocar, mover, remover),
            // nada fica travado. Só ficam na fila as marcas de custo (espera da reação, tempo perdido).
            // Feras e o aliado de treino seguem a fila como antes (a IA não replaneja o que está fazendo).
            List<QueuedAction> carried = null;
            carriedStash.Clear();
            if (!tutorialAlly && !BeastAI.Controls(this) && queue.Count > 0)
            {
                int keep = 0;
                while (keep < queue.Count && (queue[keep].IsReaction || queue[keep].IsLost)) keep++;
                if (keep < queue.Count)
                {
                    carried = queue.GetRange(keep, queue.Count - keep);
                    queue.RemoveRange(keep, queue.Count - keep);
                }
            }
            carriedTicks = Mathf.Min(QueueTicksRemaining, Tuning.Get().maxQueueTicks);
            ResetPlan();
            if (carried != null) AppendCarriedToPlan(carried);
        }

        // ── Ação herdada editável (2026-12-19, Marcus: "editável mantendo o progresso") ──
        /// <summary>
        /// Ações que vieram do round anterior e saíram do plano (Desfazer/Limpar): guardam o tick já gasto e o que já
        /// foi pago. Quem puser de volta uma ação do mesmo tipo (a mesma magia, com qualquer incremento) segue de onde
        /// ela parou, sem pagar de novo. Zera a cada planejamento.
        /// </summary>
        public readonly List<(string key, ScheduledAction a)> carriedStash = new List<(string, ScheduledAction)>();

        /// <summary>Chave de "mesma ação" para a herdada: tipo, e a magia/poção quando houver.</summary>
        public string CarriedKey(ScheduledAction a)
        {
            switch (a.Type)
            {
                case ActionType.Spell:   return a.Index >= 0 && a.Index < plannedSpells.Count ? "S:" + plannedSpells[a.Index].SpellId + (WallPlan.Reuses(plannedSpells[a.Index].WallAct) ? ":" + plannedSpells[a.Index].WallAct : "") : "S:";   // erguer, empurrar e explodir são ações diferentes
                case ActionType.UseItem: return a.Index >= 0 && a.Index < plannedItems.Count ? "I:" + plannedItems[a.Index] : "I:";
                default:                 return a.Type.ToString();
            }
        }

        /// <summary>Guarda o progresso de uma ação herdada que vai sair do plano (chamar antes de tirar os dados dela).</summary>
        public void StashCarried(ScheduledAction a)
        {
            if (a.Carried) carriedStash.Add((CarriedKey(a), a));
        }

        /// <summary>Ação nova igual a uma herdada guardada: recebe o progresso dela.</summary>
        private void AdoptCarried()
        {
            if (carriedStash.Count == 0) return;
            for (int i = 0; i < actionSequence.Count && carriedStash.Count > 0; i++)
            {
                var a = actionSequence[i];
                if (a.Carried) continue;
                string key = CarriedKey(a);
                int k = carriedStash.FindIndex(e => e.key == key);
                if (k < 0) continue;
                var c = carriedStash[k].a;
                a.Carried = true; a.CarriedElapsed = c.CarriedElapsed; a.CarriedPaid = c.CarriedPaid;
                a.CarriedPaidStamina = c.CarriedPaidStamina; a.CarriedDuration = c.CarriedDuration;
                // Andada: o destino novo pode ter outros vãos; a duração herdada era do destino antigo. Recalcula (guarda só o progresso).
                if (a.Type == ActionType.Move) a.CarriedDuration = 0;
                actionSequence[i] = a;
                carriedStash.RemoveAt(k);
            }
        }

        /// <summary>Põe a fila que veio do round anterior no começo do plano, marcada como carregada.</summary>
        private void AppendCarriedToPlan(List<QueuedAction> carried)
        {
            foreach (var q in carried)
            {
                var a = new ScheduledAction { Type = q.Type, IsBonus = q.IsBonus, IsAimed = q.IsAimed, BonusStep = Vector2Int.zero,
                                              Carried = true, CarriedElapsed = q.Elapsed, CarriedPaid = q.Paid, CarriedDuration = q.Duration };
                switch (q.Type)
                {
                    case ActionType.Move:
                        a.Index = plannedMoveCount;
                        plannedPath.Add(q.Dest); plannedMoveCount++; plannedAnchor = q.Dest; plannedBonusAnchor = q.Dest;
                        break;
                    case ActionType.Attack:
                        a.Index = plannedAttacks.Count; plannedAttacks.Add(q.Attack);
                        break;
                    case ActionType.Spell:
                        var spell = q.Spell; spell.Seen = null;   // o que vale agora é onde ela ia parar no fim do round passado
                        a.Index = plannedSpells.Count; plannedSpells.Add(spell);
                        var dst = SpellMoveDest(q.Spell); if (dst.HasValue) { plannedAnchor = dst.Value; plannedBonusAnchor = dst.Value; }
                        break;
                    case ActionType.Concentrate:
                        plannedConcentrations++;
                        break;
                    case ActionType.UseItem:
                        a.Index = plannedItems.Count; plannedItems.Add(q.ItemId);
                        break;
                }
                var paid = a; paid.Carried = false;
                a.CarriedPaidStamina = TickRules.StaminaCost(paid);   // golpe poderoso/mirar já cobrados
                actionSequence.Add(a);
            }
            if (PlanSimulator.HasWall(this)) { RecomputePlannedAnchor(); plannedBonusAnchor = plannedAnchor; }
            RecomputeTickBudget();
        }
        /// <summary>Inimigos em cujo alcance esta unidade ENTROU andando e ainda não atacou (gatilho de AoO ao sair).</summary>
        public readonly HashSet<Unit> enteredReach = new HashSet<Unit>();
        public int QueueTicksRemaining
        {
            get { int t = 0; foreach (var q in queue) t += q.Remaining; return t; }
        }

        /// <summary>Ticks que o plano atual (actionSequence) ocupa.</summary>
        public int PlannedTicks()
        {
            int t = 0;
            foreach (var a in actionSequence) t += TickRules.Duration(this, a);
            return t;
        }

        /// <summary>
        /// Espremer (2026-12-20): recalcula, para cada andada do plano, os ticks extras por atravessar vãos (1 por vão).
        /// Espelha PlanSimulator.Run: cada andada parte de onde a anterior (ou o Salto/Passo do vento) deixou. Corpo 1×1,
        /// passo bônus, andada carregada do round anterior e espremer desligado pagam 0.
        /// </summary>
        public void RefreshSqueeze(List<ScheduledAction> seq = null)
        {
            seq = seq ?? actionSequence;
            var g = _grid;
            int fp = stats.Footprint;
            bool on = g != null && fp >= 2 && g.SqueezeOn;
            if (!on)
            {
                for (int i = 0; i < seq.Count; i++)
                    if (seq[i].SqueezeExtra != 0) { var z = seq[i]; z.SqueezeExtra = 0; seq[i] = z; }
                return;
            }
            var pos = PlanStartAnchor;
            for (int i = 0; i < seq.Count; i++)
            {
                var a = seq[i];
                int k = 0;
                if (a.Type == ActionType.Move)
                {
                    var dest = a.Index >= 0 && a.Index < plannedPath.Count ? plannedPath[a.Index] : pos;
                    if (!a.IsBonus && !(a.Carried && a.CarriedDuration > 0) && dest != pos) k = Mathf.Max(0, g.MoveGaps(pos, dest, fp, PlannedMoveStep(i, pos, seq)));
                    pos = dest;
                }
                else if (a.Type == ActionType.Spell && a.Index >= 0 && a.Index < plannedSpells.Count)
                {
                    var d = SpellMoveDest(plannedSpells[a.Index]);
                    if (d.HasValue) pos = d.Value;
                }
                if (a.SqueezeExtra != k) { a.SqueezeExtra = k; seq[i] = a; }
            }
        }

        /// <summary>Recalcula remainingAP = maxQueueTicks − ticks planejados.</summary>
        public void RecomputeTickBudget()
        {
            AdoptCarried();
            RefreshSqueeze();
            remainingAP  = Tuning.Get().maxQueueTicks - carriedTicks - PlannedTicks();
            var p = ProjectPlan();
            // Custos imediatos (golpe poderoso, mirar, passo) saem no começo: valem pelo ponto mais baixo da fila.
            remainingBAP = p.staminaLow;
            ProjectedStaminaEnd = p.staminaEnd;
            ProjectedManaEnd = p.manaEnd;
            reservedMana = currentMana - p.manaEnd;   // AvailableMana = Mana no fim do plano
        }

        /// <summary>Destino de uma magia que move quem conjura (Salto, Passo do vento); null nas outras.</summary>
        public static Vector2Int? SpellMoveDest(PlannedSpell sp)
        {
            var d = sp.Def;
            return d != null && (d.effect == SpellEffect.Leap || d.effect == SpellEffect.Teleport) ? sp.PlanEnd ?? sp.TargetTile : (Vector2Int?)null;
        }

        /// <summary>Paradas do plano na ordem: cada andada e cada magia de movimento.</summary>
        public List<Vector2Int> PlannedStops()
        {
            var stops = new List<Vector2Int>();
            foreach (var a in actionSequence)
            {
                if (a.Type == ActionType.Move && a.Index < plannedPath.Count) stops.Add(plannedPath[a.Index]);
                else if (a.Type == ActionType.Spell && a.Index < plannedSpells.Count)
                {
                    var dst = SpellMoveDest(plannedSpells[a.Index]);
                    if (dst.HasValue) stops.Add(dst.Value);
                }
            }
            return stops;
        }

        /// <summary>Posição no fim do plano, contando Salto/Passo do vento (2026-11-14).</summary>
        public void RecomputePlannedAnchor()
        {
            if (PlanSimulator.HasWall(this)) { plannedAnchor = PlanSimulator.EndOf(this); return; }   // a própria Muralha pode levar você junto
            var stops = PlannedStops();
            plannedAnchor = stops.Count > 0 ? stops[stops.Count - 1] : PlanStartAnchor;
        }

        /// <summary>Andada termina neste tick (marcado pelo RoundManager antes das magias) e se uma
        /// Lasca de pedra a cancelou. Zerados a cada tick.</summary>
        [System.NonSerialized] public bool pendingMoveThisTick, moveCancelledThisTick;
        /// <summary>Um Dash ou Passo do vento desta unidade termina NESTE tick e ainda não saiu: já deixou a fila, mas as andadas seguintes partem de onde ele cai,
        /// então um empurrão antes dele não as desloca (<see cref="SpellResolver.ShiftQueuedMoves"/>). O RoundManager liga ao tirá-lo da fila e desliga ao resolver.</summary>
        [System.NonSerialized] public bool pendingLeapThisTick;

        /// <summary>
        /// Destino da andada que esta unidade faz NESTE tick (o RoundManager grava junto de <see cref="pendingMoveThisTick"/>). O empurrão
        /// no meio do tick o desloca (<see cref="SpellResolver.ShiftQueuedMoves"/>), e a andada segue o valor daqui. Antes o jogo lia o Dest do
        /// PRÓXIMO Move da fila: com dois Moves seguidos o primeiro passava a andar para o destino do segundo.
        /// </summary>
        [System.NonSerialized] public Vector2Int pendingMoveDest;

        /// <summary>Mana/Stamina no fim do plano (projeção do planejamento, 2026-11-14).</summary>
        /// <summary>Atributos, Mana e Stamina já com a postura planejada (ela vale desde o primeiro tick do plano).</summary>
        private AttributeStats PlanBase(out int mana, out int stamina) =>
            PlanMaterializer.PlannedStats(this, plannedPosture, out mana, out stamina, out _);
        public int PlanMaxMana => PlanBase(out _, out _).MaxMana;
        public int PlanMaxStamina => PlanBase(out _, out _).MaxStamina;
        public int PlanMaxHP => PlanBase(out _, out _).MaxHP;

        /// <summary>
        /// Vida, Mana e Stamina no fim do plano para MOSTRAR (cartão e resumo): as da projeção mais o que as poções
        /// da fila devolvem. Não muda a regra do que cabe no plano, que continua sem contar poção.
        /// </summary>
        public (int hp, int mana, int stamina) ProjectCard()
        {
            var p = ProjectPlan(true);
            int maxHp = PlanMaxHP, hp = PlanStartHP, m = 0, s = 0;   // o ganho de máximo da postura entra na Vida
            foreach (var a in actionSequence)
                if (a.Type == ActionType.UseItem && a.Index < plannedItems.Count)
                    Loot.PotionGain(plannedItems[a.Index], maxHp, 0, 0, ref hp, ref m, ref s);
            return (hp, p.manaEnd, p.staminaEnd);
        }
        public int PlanStartHP { get { PlanMaterializer.PlannedStats(this, plannedPosture, out _, out _, out int hp); return hp; } }
        public int PlanStartMana { get { PlanBase(out int m, out _); return m; } }
        public int PlanStartStamina { get { PlanBase(out _, out int s); return s; } }

        public int ProjectedManaEnd { get => actionSequence.Count == 0 ? PlanStartMana : _projMana; private set => _projMana = value; }
        public int ProjectedStaminaEnd { get => actionSequence.Count == 0 ? PlanStartStamina : _projStamina; private set => _projStamina = value; }
        private int _projMana, _projStamina;

        /// <summary>
        /// Simula o plano tick a tick como o jogo resolve: custos imediatos (golpe poderoso, mirar, passo)
        /// no começo; cada magia paga ao começar; Concentrar/Respirar devolvem ao terminar; regeneração
        /// natural conta só o mínimo garantido (1 a cada N ticks decorridos). Devolve o fim, o ponto mais
        /// baixo e se algum pagamento faltou.
        /// </summary>
        public (int manaEnd, int staminaEnd, int manaLow, int staminaLow, bool ok) ProjectPlan(bool potions = false)
        {
            var ps = PlanBase(out int mana, out int st);
            int maxM = ps.MaxMana, maxS = ps.MaxStamina;
            foreach (var a in actionSequence) st -= TickRules.StaminaCost(a);   // imediatos (não-magia)
            // Magia que veio do round anterior e ainda não começou vai cobrar antes do plano novo.
            if (carriedTicks > 0)
                foreach (var q in queue)
                    if (q.Type == ActionType.Spell && !q.Paid) { var cd = q.Spell.Def; if (cd != null) { mana -= cd.ManaPart; st -= cd.StaminaPart; } }
            int lowM = mana, lowS = st, t = carriedTicks, regM = 0, regS = 0;
            bool ok = st >= 0 && mana >= 0;
            // Reações v2: a regeneração vem no fim do round, então não entra na projeção de dentro do round.
            int rm = int.MaxValue, rs = int.MaxValue;
            foreach (var a in actionSequence)
            {
                var s = TickRules.SpellOf(this, a);
                if (s != null && !(a.Carried && a.CarriedPaid))
                {
                    mana -= s.ManaPart; st -= s.StaminaPart;
                    if (mana < 0 || st < 0) ok = false;
                }
                lowM = Mathf.Min(lowM, mana); lowS = Mathf.Min(lowS, st);
                t += TickRules.Duration(this, a);
                int gm = maxM > 0 ? t / rm - regM : 0, gs = t / rs - regS;
                regM += gm; regS += gs;
                mana = Mathf.Min(maxM, mana + gm); st = Mathf.Min(maxS, st + gs);
                if (a.Type == ActionType.Concentrate) mana = Mathf.Min(maxM, mana + ps.ConcentrateMana);
                if (a.Type == ActionType.Breathe) st = Mathf.Min(maxS, st + Mathf.Max(0, Tuning.Get().breatheStamina));
                if (potions && a.Type == ActionType.UseItem && a.Index < plannedItems.Count)
                {
                    int hp = 0;
                    Loot.PotionGain(plannedItems[a.Index], 0, maxM, maxS, ref hp, ref mana, ref st);
                }
            }
            return (mana, st, lowM, lowS, ok);
        }

        /// <summary>Stamina que o plano atual gasta (derivado do plano: igual em toda máquina).</summary>
        public int PlannedStaminaCost()
        {
            int c = 0;
            foreach (var a in actionSequence) c += TickRules.StaminaCost(this, a);
            return c;
        }

        /// <summary>Mana que o plano atual gasta (magias Elementais). Derivado do plano: igual em toda máquina.</summary>
        public int PlannedManaCost()
        {
            int c = 0;
            foreach (var a in actionSequence) c += TickRules.ManaCost(this, a);
            return c;
        }

        /// <summary>Cabe esta magia no orçamento de ticks e no recurso dela? (motivo em 'why' quando não cabe)</summary>
        public bool CanFitSpell(SpellDef s, out string why)
        {
            why = null;
            if (s == null) { why = "magia desconhecida"; return false; }
            // Basta 1 tick livre: a magia começa neste round e o resto atravessa para o próximo (2026-11-15).
            if (remainingAP <= 0) { why = "sem ação livre neste round"; return false; }
            if (s.StaminaPart > 0 && ProjectedStaminaEnd < s.StaminaPart) { why = $"Stamina insuficiente ({ProjectedStaminaEnd}/{s.StaminaPart})"; return false; }
            if (s.ManaPart > 0 && AvailableMana < s.ManaPart) { why = $"Mana insuficiente ({AvailableMana}/{s.ManaPart})"; return false; }
            return true;
        }

        /// <summary>Recupera Stamina (regeneração por tick), até o máximo.</summary>
        public void GainStamina(int amount) =>
            currentStamina = Mathf.Clamp(currentStamina + amount, 0, stats.MaxStamina);

        /// <summary>
        /// Cabe mais uma ação? Basta 1 tick livre no round: a última ação pode começar neste round e terminar no
        /// próximo (2026-11-15, "↷"). Depois dela não entra mais nada.
        /// </summary>
        public bool CanFit(ActionType type, bool isBonus = false) => remainingAP > 0;

        /// <summary>Toda ação do plano começa dentro do round? (só a última pode passar da linha)</summary>
        public bool PlanStartsInRound(List<ScheduledAction> seq = null)
        {
            int cap = Tuning.Get().maxQueueTicks, at = carriedTicks;
            RefreshSqueeze(seq);   // a ordem nova muda de onde cada andada parte, e com ela os vãos
            foreach (var a in seq ?? actionSequence)
            {
                if (at >= cap) return false;
                at += TickRules.Duration(this, a);
            }
            return true;
        }

        /// <summary>Converte o plano (actionSequence + listas) na fila de ticks. Plano vazio = Esperar.</summary>
        public void BuildQueueFromPlan()
        {
            // A fila que veio do round anterior fica na frente; o plano novo entra depois dela (2026-11-14).
            if (carriedTicks <= 0) queue.Clear();
            RefreshSqueeze();   // a fila nasce com a duração 1 + vãos de cada andada
            // Postura do plano vale desde o primeiro tick (GDD-020 §8.1); antes dos custos, que leem os máximos.
            SetPosture(plannedPosture);
            // Compromete a Stamina do plano (ações bônus). Feito aqui, a partir do plano,
            // para valer igual em todas as máquinas do lockstep.
            int upfront = 0;
            foreach (var a in actionSequence) upfront += TickRules.StaminaCost(a);
            currentStamina = Mathf.Max(0, currentStamina - upfront);
            // Magias pagam no tick em que começam (RoundManager), não aqui: assim Concentrar/Respirar
            // antes delas contam (2026-11-14). Ainda gasta mesmo se interrompida (GDD-019 §1).
            reservedMana = 0;
            foreach (var a in actionSequence)
            {
                var q = new QueuedAction { Type = a.Type, IsBonus = a.IsBonus, IsAimed = a.IsAimed,
                                           Duration = TickRules.FullDuration(this, a) };
                if (a.Carried) { q.Elapsed = Mathf.Min(a.CarriedElapsed, Mathf.Max(0, q.Duration - 1)); q.Paid = a.CarriedPaid; }
                if (a.Type == ActionType.Spell)
                {
                    if (a.Index >= plannedSpells.Count) continue;
                    q.Spell = plannedSpells[a.Index];
                }
                if (a.Type == ActionType.Move)
                {
                    if (a.Index >= plannedPath.Count) continue;
                    q.Dest = plannedPath[a.Index];
                }
                else if (a.Type == ActionType.Attack)
                {
                    if (a.Index >= plannedAttacks.Count) continue;
                    q.Attack = plannedAttacks[a.Index];
                }
                else if (a.Type == ActionType.UseItem)
                {
                    if (a.Index >= plannedItems.Count) continue;
                    q.ItemId = plannedItems[a.Index];
                }
                queue.Add(q);
            }
            if (queue.Count == 0)
                queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = TickRules.Duration(this, ActionType.Wait, false) });
        }

        /// <summary>Custo em Stamina de um incremento: 0 = golpe poderoso, 1 = mirar.</summary>
        public static int IncrementCost(int kind) =>
            kind == 0 ? Tuning.Get().staminaPowerStrike : Tuning.Get().staminaAim;

        /// <summary>
        /// A próxima ação da fila (que ainda não começou) pode receber o incremento?
        /// Só ataques; golpe poderoso uma vez, mirar uma vez; exige Stamina.
        /// </summary>
        public bool CanIncrementNext(int kind)
        {
            if (IsDead || queue.Count == 0) return false;
            var q = queue[0];
            if (q.Type != ActionType.Attack || q.Elapsed > 0) return false;
            if (kind == 0 && q.IsBonus) return false;
            if (kind == 1 && q.IsAimed) return false;
            return currentStamina >= IncrementCost(kind);
        }

        /// <summary>Aplica o incremento (golpe poderoso alonga o ataque em ticks). Determinístico.</summary>
        public bool TryIncrementNext(int kind)
        {
            if (!CanIncrementNext(kind)) return false;
            var q = queue[0];
            if (kind == 0) { q.IsBonus = true; q.Duration = TickRules.Duration(this, ActionType.Attack, true); }
            else q.IsAimed = true;
            currentStamina -= IncrementCost(kind);
            return true;
        }

        /// <summary>
        /// Custo de reagir (2026-11-13): a fila anda 1 tick. A ação em andamento recomeça do zero;
        /// se nada estava em andamento, entra 1 tick de espera na frente.
        /// </summary>
        public void ReactionPushQueue()
        {
            // Marcas para a barra (2026-11-30): o pedaço perdido e/ou o tick da reação, e quem foi empurrado.
            int tick = RoundManager.CurrentGlobalTick;
            foreach (var w in queue) w.PushedAtTick = tick;
            if (queue.Count > 0 && queue[0].Elapsed > 0) { queue[0].LostTicks += queue[0].Elapsed; queue[0].Elapsed = 0; return; }
            queue.Insert(0, new QueuedAction { Type = ActionType.Wait, Duration = 1, IsReaction = true, PushedAtTick = tick });   // a barra anima o empurrão
        }

        /// <summary>Insere uma espera no início da fila (custo de reação).</summary>
        public void DelayQueue(int ticks)
        {
            if (ticks <= 0) return;
            queue.Insert(0, new QueuedAction { Type = ActionType.Wait, Duration = ticks });
        }

        // ── Ações Bônus (rework): reações ──
        /// <summary>Reações disponíveis neste round (1/round, renova em StartRound).</summary>
        public int remainingReactions = 1;
        /// <summary>Bônus de dodge temporário desta reação (somado ao DodgeChance no RollHit).</summary>
        public float dodgeReactBonus;
        /// <summary>Redução de dano da reação de Bloqueio (0..1, aplicada no dano final).</summary>
        public int blockFlat;

        /// <summary>Tiles que a reação Esquivar tira do próximo golpe (garantido, GDD-020 §8).</summary>
        public int dodgeReactTiles;
        /// <summary>Golpe de oportunidade acertou: a ação atingida atrasa 1 tick (2026-12-01; antes era cortada).</summary>
        public bool counterInterrupted;
        /// <summary>Tick em que a ação atrasada sai: nele esta unidade não provoca de novo (senão o tiro nunca sairia).</summary>
        public int provokeImmuneTick = -1;

        /// <summary>Golpe de oportunidade (2026-12-01): a fila inteira anda 1 tick para trás (o tick vira tempo perdido).</summary>
        public void DelayOneTick(int tick)
        {
            foreach (var w in queue) w.PushedAtTick = tick;
            queue.Insert(0, new QueuedAction { Type = ActionType.Wait, Duration = 1, IsLost = true, PushedAtTick = tick });
        }

        /// <summary>Volta para a frente da fila uma ação que ia resolver agora (o tiro atrasado), empurrando o resto.</summary>
        public void DelayAction(QueuedAction q, int tick)
        {
            foreach (var w in queue) w.PushedAtTick = tick;
            q.PushedAtTick = tick;
            queue.Insert(0, q);
        }
        /// <summary>O bloqueio do alvo absorveu o golpe inteiro: perde o resto da fila no fim do tick.</summary>
        /// <summary>Iniciativa do round (2026-12-05): rolagem, posição na ordem (0 = age primeiro) e se ainda espera a vez. −1 = fora do round.</summary>
        public int initiativeRoll = -1, initiativeRank = -1;
        public bool initiativeWaiting, initiativeRevealed; public float initiativeRevealTime;   // revealed = a rolagem parou e mostra a posição
        /// <summary>Postura escolhida no plano; aplicada ao comprometer a fila (vai no PlanWire).</summary>
        public Posture plannedPosture = Posture.Neutral;
        /// <summary>Reação usada se o tempo do menu acabar (marcada no plano; None = não reagir).</summary>
        public ReactionKind defaultReaction = ReactionKind.None;

        // ── IA nova das feras + Visão arcana ao vivo (2026-12-06) ──
        /// <summary>Magias que a IA desta unidade conhece (vem do CharacterPreset). Vazio = conhece tudo (jogadores).
        /// Só o gerador de candidatos da IA consulta (Knows); jogadores nunca são limitados.</summary>
        public List<string> grimoire = new List<string>();
        /// <summary>Dificuldade da IA esperta: 0 = legado (tutorial, BeastAI.Plan/IntentBuilder.BeastCharge); 1..5 = camada.</summary>
        public int aiTier;
        /// <summary>Papel da fera (BeastRole como int): 0 nenhum, 1 Bruto, 2 Conjurador, 3 Suporte, 4 Escaramuçador.</summary>
        public int aiRole;
        /// <summary>A IA pode usar esta magia? (grimório vazio = todas)</summary>
        public bool Knows(string id) => grimoire == null || grimoire.Count == 0 || (id != null && grimoire.Contains(id));
        /// <summary>Plano desta rodada veio do host (UnitPlanWire.hostAi) e BeastAI.IsSmartPlanned valia aqui: o
        /// ActionRoutine NÃO replaneja. Limpo em EnterPlanning em toda máquina; marcado só pelo envelope.</summary>
        [System.NonSerialized] public bool hostPlanned;
        /// <summary>Fases de planejamento restantes com Visão arcana (vê feras pensando e rascunhos). Muda só em código
        /// determinístico: SpellResolver (Visão arcana) e o começo do ActionRoutine (−1).</summary>
        [System.NonSerialized] public int foresightPlans;
        /// <summary>Vê o planejamento (rascunhos/pensamento) nesta fase.</summary>
        public bool HasPlanningVision => foresightPlans > 0;
        /// <summary>Intenção de reação da fera (vem no wire junto do defaultReaction; BeastReactionPolicy lê).</summary>
        public BeastReactionMode reactionMode = BeastReactionMode.Default;

        /// <summary>Stamina de cada reação (GDD-020 §8). Sem limite de frequência: a Stamina é o limite.</summary>
        public static int ReactionCost(ReactionKind k)
        {
            var T = Tuning.Get();
            switch (k)
            {
                case ReactionKind.HitAgain:       return T.reactCostTrueAim;
                case ReactionKind.Dodge:         return T.reactCostDodge;
                case ReactionKind.Block:         return T.reactCostBlock;
                case ReactionKind.CounterAttack: return T.reactCostCounter;
                case ReactionKind.Intercept:     return T.reactCostIntercept;
                default:                         return T.staminaReaction;
            }
        }
        /// <summary>Tem Stamina para alguma reação (a mais barata)?</summary>
        public bool CanReact() => !IsDead && currentStamina >= Mathf.Min(ReactionCost(ReactionKind.Dodge), ReactionCost(ReactionKind.Block));
        /// <summary>Custo real: o Hit Again do Teleguiado já vem no custo do tiro (sem Stamina).</summary>
        public int ReactionCostNow(ReactionKind k) => (k == ReactionKind.HitAgain && teleguiadoOrigin.HasValue) ? 0 : ReactionCost(k);
        public bool CanReact(ReactionKind k) => !IsDead && remainingReactions > 0 && currentStamina >= ReactionCostNow(k)
            && !(k == ReactionKind.Dodge && perfectDodges > 0);   // Esquiva perfeita (2026-12-06): é automática, não oferece Esquivar (1 reação por round)
        public void ConsumeReaction(ReactionKind k = ReactionKind.None)
        {
            currentStamina = Mathf.Max(0, currentStamina - ReactionCostNow(k));
            remainingReactions = Mathf.Max(0, remainingReactions - 1);
        }

        // ── Postura (GDD-020 §8.1): bônus de atributo com troca, escolhido por ponto de decisão ──
        public Posture posture = Posture.Neutral;

        /// <summary>
        /// Troca a postura. Os máximos (Vida, Mana, Stamina) mudam junto: ganho de máximo entra
        /// também no atual; ao perder máximo, o atual só é cortado se passar do novo máximo.
        /// Determinístico (só stats + tuning): roda igual em toda máquina.
        /// O ganho de máximo somado ao atual é INTENCIONAL (decisão de design, 2026-12-02):
        /// alternar posturas pode recuperar vida/mana/stamina — não "corrigir" para preservar
        /// o dano sofrido.
        /// </summary>
        public void SetPosture(Posture p)
        {
            if (p == posture || stats == null) return;
            int hp0 = stats.MaxHP, mp0 = stats.MaxMana, st0 = stats.MaxStamina;
            PostureRules.Apply(stats, posture, -1);
            posture = p;
            PostureRules.Apply(stats, posture, +1);
            int hp1 = stats.MaxHP, mp1 = stats.MaxMana, st1 = stats.MaxStamina;
            if (hp1 > hp0 && !IsDead) currentHP += hp1 - hp0;
            if (mp1 > mp0) currentMana += mp1 - mp0;
            if (st1 > st0) currentStamina += st1 - st0;
            currentHP = Mathf.Min(currentHP, hp1);
            currentMana = Mathf.Min(currentMana, mp1);
            currentStamina = Mathf.Min(currentStamina, st1);
        }
        /// <summary>
        /// Põe a postura SEM somar ganhos de máximo ao atual (resync/reconexão: o estado atual já veio do host).
        /// Igual ao SetPosture menos o "ganho de máximo entra no atual"; só corta o atual se passar do novo máximo.
        /// </summary>
        public void SetPostureSilently(Posture p)
        {
            if (p == posture || stats == null) return;
            PostureRules.Apply(stats, posture, -1);
            posture = p;
            PostureRules.Apply(stats, posture, +1);
            currentHP = Mathf.Min(currentHP, stats.MaxHP);
            currentMana = Mathf.Min(currentMana, stats.MaxMana);
            currentStamina = Mathf.Min(currentStamina, stats.MaxStamina);
        }
        public void ResetReactionsForRound() => remainingReactions = 1 + (foresightRounds > 0 ? foresightReactions : 0);

        public bool hasPlannedMove   => plannedMoveCount   > 0;
        public bool hasPlannedAttack => plannedAttackCount > 0;
        public int currentHP;
        public int currentMana;
        public int reservedMana;
        public int rolledInitiative;
        public int plannedConcentrations;
        /// <summary>Magias planejadas (GDD-019). ScheduledAction.Index aponta aqui quando Type == Spell.</summary>
        public readonly List<PlannedSpell>   plannedSpells = new List<PlannedSpell>();
        public readonly List<StatusEffect>   statusEffects = new List<StatusEffect>();

        public int AvailableMana => currentMana - reservedMana;

        // ---- Estado de magia (GDD-019). Por ticks, sobrevive entre pontos de decisão. ----
        [System.NonSerialized] public float furyReady;      // Fúria: multiplicador do próximo ataque (0 = nada)
        /// <summary>Curva preparada: o próximo ataque à distância segue o alvo e contorna obstáculos.</summary>
        [System.NonSerialized] public bool curveReady;
        /// <summary>Incremento Eco (2026-12-01): ataques extras que a Fúria/Curva ainda cobre depois do primeiro.</summary>
        [System.NonSerialized] public int furyCharges, curveCharges;
        /// <summary>Incrementos da combinação (2026-12-01): Lâmina em brasa, Ricochete, Espinhos, Absorver, Correnteza.</summary>
        [System.NonSerialized] public bool furyBurn, curveRicochet, shieldAbsorb;
        [System.NonSerialized] public int thornsDamage, flowDodgeBonus;
        /// <summary>Gasta uma carga da Fúria; sem Eco, apaga.</summary>
        public void SpendFury() { if (furyCharges > 0) furyCharges--; else { furyReady = 0f; furyBurn = false; } }
        /// <summary>Gasta uma carga da Curva; sem Eco, apaga.</summary>
        public void SpendCurve() { if (curveCharges > 0) curveCharges--; else { curveReady = false; curveRicochet = false; } }
        /// <summary>Teleguiado (2026-12-04): onde o último tiro armado errou. Com valor, o re-tiro (Hit Again) é de graça e sai dali com alcance DEX+INT.</summary>
        [System.NonSerialized] public Vector2Int? teleguiadoOrigin;
        public bool curveReadyForSpell => curveReady;
        [System.NonSerialized] public float trueAimCrit;    // Olho certeiro: bônus de crítico do próximo ataque (0 = nada)
        /// <summary>
        /// Efeitos que duram ROUNDS (2026-12-25, Marcus: "era para durar rounds"). Antes contavam ações, e o round em cascata tem mais de 4: o
        /// escudo de "2 rounds" acabava antes. O round em que o efeito entra não conta; cada fim de round tira 1 (<see cref="EndRoundBuffs"/>).
        /// Queimando e lava seguem por ação: causam dano a cada uma.
        /// </summary>
        [System.Flags] public enum RoundBuff { None = 0, Stone = 1, Magic = 2, Dodge = 4, Sight = 8, Soaked = 16, Flow = 32, Haste = 64 }
        /// <summary>Efeitos que entraram neste round: o fim dele não os gasta.</summary>
        [System.NonSerialized] public RoundBuff freshBuffs;

        /// <summary>Quantos rounds sobram no fim deste: quem entrou agora não perde nada.</summary>
        public static int RoundsLeft(int rounds, RoundBuff fresh, RoundBuff which) => rounds <= 0 ? 0 : (fresh & which) != 0 ? rounds : rounds - 1;

        public void EndRoundBuffs()
        {
            bool stone = stoneSkinRounds > 0, magic = magicShieldRounds > 0, dodge = perfectRounds > 0; var f = freshBuffs;
            stoneSkinRounds = RoundsLeft(stoneSkinRounds, f, RoundBuff.Stone); magicShieldRounds = RoundsLeft(magicShieldRounds, f, RoundBuff.Magic); perfectRounds = RoundsLeft(perfectRounds, f, RoundBuff.Dodge);
            foresightRounds = RoundsLeft(foresightRounds, f, RoundBuff.Sight); if (foresightRounds == 0) foresightReactions = 0; soakedRounds = RoundsLeft(soakedRounds, f, RoundBuff.Soaked); flowRounds = RoundsLeft(flowRounds, f, RoundBuff.Flow); hasteRounds = RoundsLeft(hasteRounds, f, RoundBuff.Haste); if (hasteRounds == 0) hasteStep = 0;
            freshBuffs = RoundBuff.None;
            if (stone && stoneSkinRounds == 0) { thornsDamage = 0; physBarrier = 0; }
            if (magic && magicShieldRounds == 0) { shieldAbsorb = false; magicBarrier = 0; }
            if (dodge && perfectRounds == 0) { perfectDodges = 0; flowDodgeBonus = 0; }
        }

        [System.NonSerialized] public int   stoneSkinRounds; // Pele de pedra (agora: tempo da barreira física)
        /// <summary>Barreira física (2026-12-04, Escudo físico): absorve dano físico ANTES da vida. Some quando acaba o tempo ou quando quebra.</summary>
        [System.NonSerialized] public int   physBarrier;
        /// <summary>Barreira mágica (2026-12-04, Escudo mágico): absorve dano mágico antes da vida. Some com o tempo ou ao quebrar.</summary>
        [System.NonSerialized] public int   magicBarrier;
        public int AbsorbMagBarrier(int dmg)
        {
            if (dmg <= 0 || magicBarrier <= 0) return dmg;
            int used = Mathf.Min(dmg, magicBarrier);
            magicBarrier -= used;
            return dmg - used;
        }
        /// <summary>Absorve dano físico com a barreira e devolve o que passou (vai para a vida).</summary>
        public int AbsorbPhysBarrier(int dmg)
        {
            if (dmg <= 0 || physBarrier <= 0) return dmg;
            int used = Mathf.Min(dmg, physBarrier);
            physBarrier -= used;
            return dmg - used;
        }
        [System.NonSerialized] public float stoneSkinMult = 1f;
        [System.NonSerialized] public int   magicShieldRounds; // Escudo mágico (Física + Mágico)
        [System.NonSerialized] public float magicShieldMult = 1f;
        [System.NonSerialized] public int   flowRounds;
        /// <summary>Esquiva perfeita (2026-12-04, antes Fluxo): esquivas automáticas restantes e o tempo delas.</summary>
        [System.NonSerialized] public int   perfectDodges, perfectRounds;
        /// <summary>Tiles extras na próxima esquiva automática (AGI+DEX da Esquiva perfeita). Zera depois de andar.</summary>
        [System.NonSerialized] public int   autoDodgeExtraTiles;
        /// <summary>A Esquiva perfeita já tirou o corpo antes deste golpe: o dano vem só do que ficou na forma.</summary>
        [System.NonSerialized] public bool  perfectDodged;
        [System.NonSerialized] public int   physDamageTaken, magicDamageTaken;   // desde o último plano (IA das feras)        // Fluxo (Física + Água): +1 andada e Esquiva
        [System.NonSerialized] public int   burningTicks, burningDamage; // Queimando
        [System.NonSerialized] public int   soakedRounds;    // Encharcado: −1 tile de andada
        [System.NonSerialized] public int   hasteRounds, hasteStep;    // Pressa (Passo do vento): +hasteStep casas de andada
        [System.NonSerialized] public int   foresightRounds; // Visão arcana
        [System.NonSerialized] public int   foresightReactions; // Premonição (Visão arcana): reações a mais por round enquanto a visão durar

        /// <summary>Andada com Lama (= 1), Encharcado (−1), Fluxo (+1) e Pressa. GDD-019 §3.</summary>
        public int EffectiveMoveStep => MoveStepWith(hasteRounds > 0 ? hasteStep : 0, anchor);
        /// <summary>Quanto ele anda saindo de <paramref name="at"/> com esta Pressa.</summary>
        public int WalkFrom(int haste, Vector2Int at) => MoveStepWith(haste, at);
        private int MoveStepWith(int haste, Vector2Int at)
        {
            if (SpellField.Current != null && SpellField.Current.InZone(at, stats.Footprint, SpellEffect.ZoneMud)) return 1;
            return Mathf.Max(1, stats.MoveStep - (soakedRounds > 0 ? 1 : 0) + (flowRounds > 0 ? 1 : 0) + haste);
        }

        /// <summary>
        /// A andada contando a Pressa de um Passo do vento que já está na fila, antes da ação <paramref name="upTo"/> (−1 = depois de todas). Só o planejamento usa.
        /// <paramref name="at"/>: de onde ela parte (null = onde o corpo está agora). A Lama vale nesse lugar: o Passo do vento pode tirar você dela, ou pôr.
        /// </summary>
        public int PlannedMoveStep(int upTo = -1, Vector2Int? at = null, List<ScheduledAction> seq = null)
        {
            seq = seq ?? actionSequence; int best = hasteRounds > 0 ? hasteStep : 0, n = upTo < 0 ? seq.Count : Mathf.Min(upTo, seq.Count);
            for (int i = 0; i < n; i++) if (seq[i].Type == ActionType.Spell && seq[i].Index >= 0 && seq[i].Index < plannedSpells.Count) best = Mathf.Max(best, WindRule.HasteOf(plannedSpells[seq[i].Index].Def));
            return MoveStepWith(best, at ?? anchor);
        }

        /// <summary>Texto curto dos estados de magia ativos, para a ficha da HUD.</summary>
        public string SpellStateSummary()
        {
            var p = new System.Collections.Generic.List<string>();
            if (posture != Posture.Neutral) p.Add($"Postura {PostureRules.Name(posture)} ({PostureRules.Effect(posture)})");
            if (furyReady > 0f) p.Add($"Fúria ({(furyCharges > 0 ? $"próximos {furyCharges + 1} golpes" : "próximo golpe")} +{Mathf.RoundToInt((stats.STR + stats.VIT) * furyReady)})");
            if (trueAimCrit > 0f) p.Add("Olho certeiro (próximo golpe não erra)");
            if (curveReady) p.Add($"Teleguiado ({(curveCharges > 0 ? $"próximos {curveCharges + 1} tiros" : "próximo tiro")})");
            if (stoneSkinRounds > 0) p.Add($"Pele de pedra {stoneSkinRounds}r (defesa física ×{stoneSkinMult:0.#})");
            if (burningTicks > 0) p.Add($"Queimando {burningTicks}t (−{burningDamage}/ação)");
            if (soakedRounds > 0) p.Add($"Encharcado {soakedRounds}r (−1 andada)");
            if (hasteRounds > 0) p.Add($"Pressa {hasteRounds}r (+{hasteStep} casas por andada)");
            if (foresightRounds > 0) p.Add($"Visão arcana {foresightRounds}r" + (foresightReactions > 0 ? $" · +{foresightReactions} reação" : ""));
            if (foresightPlans > 0) p.Add(foresightPlans > 1 ? $"Visão arcana: vê o planejamento ({foresightPlans} rounds)" : "Visão arcana: vê o planejamento");
            if (dodgeReactTiles > 0) p.Add("Esquivando");
            if (blockFlat > 0) p.Add($"Bloqueando ({blockFlat})");
            if (IsDulled) p.Add($"Embotado (pouca Mana: −{Tuning.Get().dullRangePenalty} alcance, −{Tuning.Get().dullHitPenalty * 100:0}% acerto)");
            return string.Join(" · ", p);
        }

        /// <summary>Recupera Mana (regeneração por tick / Concentrar), até o máximo.</summary>
        public void GainMana(int amount) =>
            currentMana = Mathf.Clamp(currentMana + amount, 0, stats.MaxMana);

        /// <summary>
        /// Embotamento dos sentidos (GDD-013 §3, GDD-019 §4): com Mana abaixo de dullManaFraction do máximo,
        /// a mente — onde ficam os sentidos — perde alcance e acerto. Só afeta a unidade, não a tela.
        /// </summary>
        public bool IsDulled
        {
            get
            {
                int max = stats.MaxMana;
                if (max <= 0) return false;
                return currentMana < Mathf.CeilToInt(max * Tuning.Get().dullManaFraction);
            }
        }

        /// <summary>Alcance de ataque com o embotamento aplicado. Corpo a corpo (1) nunca cai.</summary>
        public int EffectiveAttackRange =>
            IsDulled ? Mathf.Max(1, stats.AttackRange - Tuning.Get().dullRangePenalty) : stats.AttackRange;

        /// <summary>
        /// Alcance do golpe de oportunidade (2026-12-20): só o alcance da arma, sem bônus de corpo a corpo nem de tamanho.
        /// </summary>
        public int OpportunityRange
        {
            get
            {
                int r = stats.WeaponReach > 0 ? stats.WeaponReach : stats.AttackRange;
                return IsDulled ? Mathf.Max(1, r - Tuning.Get().dullRangePenalty) : r;
            }
        }

        /// <summary>Arma à distância, pelo TIPO (não pelo número: a espada alcança 7). A mesma pergunta do golpe de oportunidade.</summary>
        public bool IsRanged => !RoundManager.CanCounterWith(this);

        /// <summary>Alcance do golpe até um corpo de tamanho <paramref name="fp"/> em <paramref name="at"/>, com o terreno alto (HighGround, 2026-12-27): os pés dos dois.</summary>
        public int RangeTo(Vector2Int fromAnchor, Vector2Int at, int fp) =>
            HighGround.Range(EffectiveAttackRange, IsRanged, HighGround.Levels(_grid, fromAnchor, stats.Footprint, at, fp));
        public int RangeTo(Vector2Int fromAnchor, Unit t) => RangeTo(fromAnchor, t.anchor, t.stats.Footprint);
        /// <summary>Alcance de uma mira em célula: chão, ou Muralha, crista e objeto do pé ao topo.</summary>
        public int AimRangeTo(Vector2Int fromAnchor, Vector2Int cell) =>
            HighGround.Range(EffectiveAttackRange, IsRanged, HighGround.AimLevels(_grid, fromAnchor, stats.Footprint, cell));
        /// <summary>Alcance do golpe de oportunidade até um corpo parado em <paramref name="at"/>.</summary>
        public int OpportunityRangeTo(Vector2Int at, int fp) => HighGround.Range(OpportunityRange, false, HighGround.Levels(_grid, anchor, stats.Footprint, at, fp));

        /// <summary>Chance de acerto com o embotamento aplicado.</summary>
        public float EffectiveHitChance =>
            Mathf.Clamp01(stats.HitChance - (IsDulled ? Tuning.Get().dullHitPenalty : 0f)
                          - (SpellField.Current != null && SpellField.Current.InZone(this, SpellEffect.ZoneSteam) ? 0.10f : 0f));

        public Vector2Int FinalAnchor => hasPlannedBonus ? plannedBonusAnchor : plannedAnchor;

        /// <summary>
        /// Atributo efetivo = base + bônus de buffs ativos (AttrBuff).
        /// Atributo efetivo (base + buffs de status).
        /// </summary>
        public int EffectiveStat(Attr attr)
        {
            int baseVal;
            switch (attr)
            {
                case Attr.STR: baseVal = Mathf.RoundToInt(stats.STR); break;
                case Attr.VIT: baseVal = Mathf.RoundToInt(stats.VIT); break;
                case Attr.DEX: baseVal = Mathf.RoundToInt(stats.DEX); break;
                case Attr.AGI: baseVal = Mathf.RoundToInt(stats.AGI); break;
                case Attr.INT: baseVal = Mathf.RoundToInt(stats.INT); break;
                case Attr.WIS: baseVal = Mathf.RoundToInt(stats.WIS); break;
                default: baseVal = 0; break;
            }
            return baseVal + StatusEffectSystem.AttrBonus(statusEffects, attr);
        }

        public static event System.Action<Unit, int, bool> OnDamageTaken;

        private GridManager _grid;
        public GridManager Grid => _grid;
        private SpriteRenderer _sr;
        private WeaponOverlay _weapon;
        private UnitModel3D _model;   // corpo 3D (mundo 3D); o sprite vira só estado
        /// <summary>Corpo 3D da unidade (null se o modelo não carregou).</summary>
        public UnitModel3D Model3D => _model;

        /// <summary>Animação de uma reação defensiva (GDD-017): Bloquear ergue o escudo, Esquiva e Passo desviam.</summary>
        public void PlayReactionAnim(ReactionKind kind)
        {
            if (_model == null) return;
            if (kind == ReactionKind.Block || kind == ReactionKind.Intercept) _model.PlayBlock(intercept: kind == ReactionKind.Intercept);
            else if (kind == ReactionKind.Dodge || kind == ReactionKind.Step) _model.PlayDodge();
        }
        private readonly Dictionary<string, Sprite> _frames = new Dictionary<string, Sprite>();
        private Color _baseTint = Color.white;
        private string _baseDir = "SE";  // NE ou SE
        private bool _flip;               // espelha p/ NW/SW
        private string _currentState = "idle";
        private int    _currentFrame = 0;
        private Coroutine _idleCoroutine;

        public bool IsDead => currentHP <= 0;

        /// <summary>
        /// Retorna true se <paramref name="other"/> é inimigo desta unidade.
        /// SP: team != other.team  |  MP-TDM: teamId != other.teamId  |  MP-FFA: ownerId != other.ownerId
        /// </summary>
        public bool IsHostileTo(Unit other)
        {
            if (other == null) return false;
            if (ArmyScenario.Running) return teamId != other.teamId;   // cenário dos exércitos: cada um contra os outros quatro
            if (BattleScenario.Running) return other != this;   // cenário "Batalha grande": todos contra todos
            if (!RuntimeMultiplayerSession.IsMultiplayer)
                return team != other.team;
            // Times (PvP Times e Coop) → por teamId; todos contra todos → por dono.
            if (GameModes.IsTeamBased || SandboxMatch.Active)   // no Sandbox todos contra todos, cada unidade da IA tem o próprio time (o dono é o mesmo)
                return teamId != other.teamId;
            return ownerId != other.ownerId;
        }
        /// <summary>
        /// Mesmo lado (Compartilhar, Dash): o contrário de <see cref="IsHostileTo"/>, e nunca o campo team. Em rede ele é só a cor na tela de cada um:
        /// no todos contra todos, os outros dois jogadores pareciam do mesmo time para quem olhava, e o Dash de um no outro dava um resultado em cada máquina.
        /// </summary>
        public bool IsSameSide(Unit other) => other != null && (other == this || !IsHostileTo(other));
        public Vector2Int CenterCell => anchor;

        public Sprite CurrentSprite => _sr != null ? _sr.sprite : null;

        private float _spriteH = 1f;
        public Vector3 HeadWorld => transform.position + new Vector3(0f, _spriteH * Tuning.Get().headHeightRatio, 0f);

        // Escalas/cores de unidade agora vivem no GameTuning (seção Unidades: visual).
        private Color _footprintBaseColor = Color.white;
        private bool _attackMarked; // alvo de um ataque confirmado

        /// <summary>
        /// Unidade viva cujo collider 2D está sob o ponto do mundo (a da frente, por sortingOrder).
        /// Os colliders ficam em filhos (Sprite/Footprint), então o SpriteRenderer também — por isso
        /// GetComponentInChildren (GetComponent no raiz retornaria null).
        /// </summary>
        public static Unit PickAtWorld(Camera cam, Vector2 screen)
        {
            if (cam == null) return null;
            Ray ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray);
            Unit best = null;
            int bestOrder = int.MinValue;
            foreach (var h in hits)
            {
                var u = h.collider.GetComponentInParent<Unit>();
                if (u == null || u.IsDead) continue;
                var sr = u.GetComponentInChildren<SpriteRenderer>();
                int order = sr != null ? sr.sortingOrder : 0;
                if (order > bestOrder) { best = u; bestOrder = order; }
            }
            return best;
        }

        // ------------------------------------------------------------------ INIT

        public void Init(GridManager grid, Vector2Int startAnchor, Color teamColor, string resourcePath)
        {
            _grid      = grid;
            anchor     = startAnchor;
            spawnAnchor = startAnchor;
            plannedAnchor      = startAnchor;
            plannedBonusAnchor = startAnchor;
            currentHP    = stats.MaxHP;
            currentMana  = stats.MaxMana;
            remainingAP  = Tuning.Get().maxQueueTicks;
            currentStamina = stats.MaxStamina;
            remainingBAP = currentStamina;

            // A unidade vira filha do _gridRig (organização/pivot; ele não gira
            // mais fisicamente — ver GridManager _viewOrientation).
            if (grid != null && grid.GridRig != null)
                transform.SetParent(grid.GridRig, true);

            // Fix (2026-07-20): BillboardFace nunca era de fato adicionado a
            // nenhum GameObject de unidade (só existia como classe, citada em
            // comentário) — por isso footprint/sprite/mira nunca apareciam com
            // a câmera reto de cima. Aplicado no objeto principal da Unit: como
            // footprint/sprite/barras são filhos com rotação local identity,
            // todos herdam o alinhamento com a câmera automaticamente.
            gameObject.AddComponent<BillboardFace>();

            // Fix (2026-07-29): rastreio independente do id de rede, para que a
            // rotação de vista alcance também as unidades do Sandbox/editor de mapa
            // (que nunca passam por PlacementSync e portanto não têm unitId).
            UnitRegistry.Track(this);

            // Inimigos: tom escurecido para diferenciar (reuso de classe heroica).
            _baseTint = team == Team.Enemy ? Tuning.Get().enemyTint : Color.white;

            BuildVisual(resourcePath);
            _model = UnitModel3D.Attach(this, _sr, _footprint, teamColor, resourcePath, _spriteH,
                                        WeaponCatalog.Get(weaponId));
            if (_model != null) _model.EquipOffhand(offhandId);   // GDD-021: escudo ou 2ª arma na mão esquerda
            _lastHands = weaponId + "|" + offhandId;
            RefreshFacing();
            SnapToAnchor();
            StartIdleAnim();
        }

        private void BuildVisual(string resourcePath)
        {
            var loaded = Resources.LoadAll<Sprite>(resourcePath);
            foreach (var s in loaded)
                if (!_frames.ContainsKey(s.name)) _frames.Add(s.name, s);

            var T = Tuning.Get();
            float footprintScale = stats.Footprint * T.footprintScalePerFootprint;
            float spriteScale    = stats.Footprint * T.spriteScalePerFootprint * T.unitVisualScale;
            _spriteH = spriteScale;

            // Footprint (diamante BRANCO tingido pela cor do time — tem o tamanho do footprint;
            // a cor pode ser trocada por SetTargeted para a mira de ataque).
            var footprintGo = new GameObject("Footprint");
            footprintGo.transform.SetParent(transform, false);
            _footprint = footprintGo.AddComponent<SpriteRenderer>();
            _footprint.sprite = BuildFootprintSprite();
            _footprintBaseColor = armyColor ?? (team == Team.Player
                ? T.playerFootprintColor
                : T.enemyFootprintColor);
            // O slider footprintAlpha do GameTuning é a fonte de verdade do alpha do
            // losango (a cor do time define só o RGB). Antes o alpha vinha embutido na
            // cor e o slider não fazia nada.
            _footprintBaseColor.a = T.footprintAlpha;
            _footprint.color = _footprintBaseColor;
            _footprint.enabled = false;   // 2026-11-29: a placa deu lugar aos sub-tiles pintados (PaintBody)
            footprintGo.transform.localScale = new Vector3(footprintScale, footprintScale, 1f);
            footprintGo.transform.localPosition = Vector3.zero;

            // Sombra escura sob a placa: separa a cor do time da grama e desenha a divisa entre
            // unidades coladas (as duas sombras se encostam, as placas não).
            var shadowGo = new GameObject("FootprintShadow");
            shadowGo.transform.SetParent(footprintGo.transform, false);
            shadowGo.transform.localScale = new Vector3(1.07f, 1.07f, 1f);
            _footprintShadow = shadowGo.AddComponent<SpriteRenderer>();
            _footprintShadow.sprite = BuildFootprintShadowSprite();
            _footprintShadow.color = new Color(0f, 0f, 0f, 0.38f);
            _footprintShadow.enabled = false;   // 2026-11-30: a borda preta sob os personagens saiu (pedido do Marcus)

            var spriteGo = new GameObject("Sprite");
            spriteGo.transform.SetParent(transform, false);
            spriteGo.transform.localScale = new Vector3(spriteScale, spriteScale, 1f);
            // O footprint passou a ser centrado na célula (subiu 0.5*footprintScale vs. o layout
            // antigo); o personagem sobe a mesma medida para manter a relação aprovada.
            spriteGo.transform.localPosition =
                new Vector3(0f, T.spriteFootOffsetRatio * spriteScale + 0.5f * footprintScale, 0f);
            _sr = spriteGo.AddComponent<SpriteRenderer>();
            _sr.color = _baseTint;

            // Collider 3D no corpo (sprite) para seleção (migração XY→XZ: mundo é 3D)
            var bodyCollider = spriteGo.AddComponent<BoxCollider>();
            bodyCollider.size = new Vector3(T.bodyColliderSize.x, T.bodyColliderSize.y, 0.5f);
            bodyCollider.center = new Vector3(T.bodyColliderOffset.x, T.bodyColliderOffset.y, 0f);

            // Collider 3D achatado na base (footprint) para seleção
            var footprintCollider = footprintGo.AddComponent<BoxCollider>();
            footprintCollider.size = new Vector3(T.footprintColliderSize.x, T.footprintColliderSize.y, 0.5f);
            footprintCollider.center = new Vector3(T.footprintColliderOffset.x, T.footprintColliderOffset.y, 0f);

            // Equipar arma e aplicar dano/alcance
            EquipWeapon(spriteGo.transform);

            BuildHealthBars();

            ShowFrame("walking", 0);
        }

        // ------------------------------------------------------------------ BARRAS HP/MP (mundo)

        private Transform _barsRoot;
        private SpriteRenderer _hpFill, _mpFill, _hpTrail, _castBg, _castFill;
        private float _hpFillY, _mpFillY, _pipY, _castY;
        private float _hpTrailRatio = 1f, _hpTrailHold;
        private readonly List<SpriteRenderer> _staminaPips = new List<SpriteRenderer>();
        private TextMesh _statusText;
        private string _statusShown = "";

        /// <summary>Quantos pips de Stamina estão acesos acima da cabeça (testes).</summary>
        public int WorldStaminaPipsLit { get; private set; }
        /// <summary>A barra de conjuração acima da cabeça está visível? (testes)</summary>
        public bool WorldCastBarVisible => _castBg != null && _castBg.enabled;
        /// <summary>Texto de estados mostrado acima da cabeça (testes).</summary>
        public string WorldStatusText => _statusShown;
        private static Sprite _sharedWhite;

        private static Sprite WhiteSprite()
        {
            if (_sharedWhite != null) return _sharedWhite;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = Color.white;
            tex.SetPixels(px); tex.Apply();
            _sharedWhite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            return _sharedWhite;
        }

        // ---- Placa sobre a unidade (2026-11-13): nome + Vida com número; Mana e Stamina só no hover
        //      (ou quando estão acabando, piscando); ícones de estado e da postura; conjuração fina.
        private TextMesh _nameText, _hpText;
        private SpriteRenderer _plateBg, _postureIcon;
        private readonly List<SpriteRenderer> _stateIcons = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _manaRow = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _staminaRow = new List<SpriteRenderer>();
        private bool _selectedNow;
        public bool IsSelectedNow => _selectedNow;
        /// <summary>Placas desenhadas pela interface (UnitPlates) estão ativas: a barra no mundo fica escondida.</summary>
        public static bool ScreenPlatesActive;
        private static readonly Dictionary<string, Sprite> _iconSprites = new Dictionary<string, Sprite>();

        /// <summary>Ícone 16×16 desenhado (Resources/UI/Icons, gerado por scripts/gen_icons.py) como Sprite do mundo.</summary>
        public static Sprite IconSprite(string name)
        {
            if (_iconSprites.TryGetValue(name, out var sp) && sp != null && sp.texture != null) return sp;
            var tex = Resources.Load<Texture2D>("UI/Icons/" + name);
            if (tex == null) return null;
            tex.filterMode = FilterMode.Point;
            sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width / 0.22f);
            _iconSprites[name] = sp;
            return sp;
        }

        /// <summary>Unidade sob o mouse neste quadro (calculado uma vez por quadro, para todas as placas).</summary>
        public static Unit HoveredUnit
        {
            get
            {
                if (_hoverFrame == Time.frameCount) return _hovered;
                _hoverFrame = Time.frameCount; _hovered = null;
                var cam = Camera.main;
                if (cam != null && PointerInput.Available) _hovered = PickAtWorld(cam, PointerInput.Position);
                return _hovered;
            }
        }
        private static int _hoverFrame = -1;
        private static Unit _hovered;

        /// <summary>A placa está mostrando Mana e Stamina (hover, selecionada ou recurso acabando)? (testes)</summary>
        public bool WorldDetailVisible { get; private set; }

        private TextMesh MakeText(string name, Vector3 pos, float charSize, TextAnchor anchor, Color col, int sort)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_barsRoot, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font; tm.fontSize = 48; tm.characterSize = charSize;
            tm.anchor = anchor; tm.alignment = TextAlignment.Center; tm.color = col; tm.fontStyle = FontStyle.Bold;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = font.material; mr.sortingOrder = sort;
            return tm;
        }

        private SpriteRenderer MakeIcon(string name, Vector3 pos, int sort)
        {
            var go = new GameObject("Icon_" + name);
            go.transform.SetParent(_barsRoot, false);
            go.transform.localPosition = pos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = IconSprite(name); sr.sortingOrder = sort;
            return sr;
        }

        private void BuildHealthBars()
        {
            var T = Tuning.Get();
            if (!T.worldBarsEnabled) return;

            var rootGo = new GameObject("WorldBars");
            rootGo.transform.SetParent(transform, false);
            float y = _spriteH * T.headHeightRatio + T.worldBarYOffset;
            rootGo.transform.localPosition = new Vector3(0f, y, 0f);
            _barsRoot = rootGo.transform;

            Vector2 sz = new Vector2(T.worldBarSize.x, T.worldBarSize.y * 1.45f);   // vida mais grossa
            int sortBg = T.worldBarSortingBase;
            _hpFillY = 0f;

            // Placa escura atrás de nome + vida.
            _plateBg = MakeBar(_barsRoot, "PlateBg", 0.10f, new Vector2(sz.x + 0.16f, sz.y + 0.34f), new Color(0.05f, 0.07f, 0.13f, 0.82f), sortBg - 1);

            Color team = armyColor ?? (this.team == Team.Player ? T.playerTeamColor : T.enemyTeamColor);
            _nameText = MakeText("Name", new Vector3(0.06f, sz.y * 0.5f + 0.13f, 0f), 0.034f, TextAnchor.MiddleCenter,
                                 Color.Lerp(team, Color.white, 0.55f), sortBg + 3);
            _nameText.text = unitName ?? "";
            _postureIcon = MakeIcon("p_neutral", new Vector3(-sz.x * 0.5f + 0.02f, sz.y * 0.5f + 0.13f, 0f), sortBg + 3);
            _postureIcon.transform.localScale = Vector3.one * 0.62f;

            MakeBar(_barsRoot, "HpBg", _hpFillY, sz, T.worldBarBgColor, sortBg);
            // Rastro do dano: fica um instante onde a vida estava e depois escorre até a barra real.
            _hpTrail = MakeBar(_barsRoot, "HpTrail", _hpFillY, new Vector2(sz.x, sz.y * 0.8f), new Color(1f, 0.95f, 0.80f, 0.95f), sortBg + 1);
            _hpFill = MakeBar(_barsRoot, "HpFill", _hpFillY, new Vector2(sz.x, sz.y * 0.8f), T.worldHpHighColor, sortBg + 2);
            _hpTrailRatio = stats.MaxHP > 0 ? Mathf.Clamp01((float)currentHP / stats.MaxHP) : 1f;
            _hpText = MakeText("HpNum", new Vector3(0f, _hpFillY, 0f), 0.032f, TextAnchor.MiddleCenter, Color.white, sortBg + 4);

            // Detalhe (hover): Mana numa barra fina e Stamina em pontos, sob a vida.
            _mpFillY = -(sz.y * 0.5f + 0.09f);
            Vector2 thin = new Vector2(sz.x, T.worldBarSize.y * 0.7f);
            var mpBg = MakeBar(_barsRoot, "MpBg", _mpFillY, thin, T.worldBarBgColor, sortBg);
            _mpFill = MakeBar(_barsRoot, "MpFill", _mpFillY, new Vector2(thin.x, thin.y * 0.8f), T.worldMpColor, sortBg + 1);
            _manaRow.Add(mpBg); _manaRow.Add(_mpFill);
            var mpIcon = MakeIcon("mana", new Vector3(-sz.x * 0.5f - 0.13f, _mpFillY, 0f), sortBg + 2);
            mpIcon.transform.localScale = Vector3.one * 0.5f; _manaRow.Add(mpIcon);

            _pipY = _mpFillY - (thin.y + T.worldBarGap + 0.02f);
            int maxPips = Mathf.Clamp(stats.MaxStamina, 0, 12);
            float pipW = Mathf.Min(0.14f, (sz.x - 0.03f * (maxPips - 1)) / Mathf.Max(1, maxPips));
            float total = maxPips * pipW + (maxPips - 1) * 0.03f;
            for (int i = 0; i < maxPips; i++)
            {
                var go = new GameObject("Pip" + i);
                go.transform.SetParent(_barsRoot, false);
                go.transform.localPosition = new Vector3(-total * 0.5f + pipW * 0.5f + i * (pipW + 0.03f), _pipY, 0f);
                go.transform.localScale = new Vector3(pipW, thin.y * 0.9f, 1f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = WhiteSprite(); sr.sortingOrder = sortBg + 1;
                _staminaPips.Add(sr); _staminaRow.Add(sr);
            }
            var stIcon = MakeIcon("stamina", new Vector3(-sz.x * 0.5f - 0.13f, _pipY, 0f), sortBg + 2);
            stIcon.transform.localScale = Vector3.one * 0.5f; _staminaRow.Add(stIcon);

            // Conjuração: barra fina logo acima da placa, só enquanto conjura.
            _castY = sz.y * 0.5f + 0.30f;
            _castBg = MakeBar(_barsRoot, "CastBg", _castY, new Vector2(sz.x, thin.y), T.worldBarBgColor, sortBg);
            _castFill = MakeBar(_barsRoot, "CastFill", _castY, new Vector2(sz.x, thin.y * 0.8f), new Color(0.72f, 0.48f, 1f), sortBg + 1);
            _castBg.enabled = _castFill.enabled = false;

            // Ícones de estado à direita da placa (até 4).
            for (int i = 0; i < 4; i++)
            {
                var ic = MakeIcon("burn", new Vector3(sz.x * 0.5f + 0.17f + i * 0.2f, _hpFillY, 0f), sortBg + 3);
                ic.transform.localScale = Vector3.one * 0.8f; ic.enabled = false;
                _stateIcons.Add(ic);
            }

            UpdateBars();
        }

        /// <summary>Ícones de estado ativos, na ordem em que aparecem na placa.</summary>
        public List<string> WorldStateIcons()
        {
            var l = new List<string>();
            if (IsDead) return l;
            if (burningTicks > 0) l.Add("burn");
            if (soakedRounds > 0) l.Add("soaked");
            if (hasteRounds > 0) l.Add("boots");
            if (stoneSkinRounds > 0) l.Add("stone");
            if (furyReady > 0f) l.Add("fury");
            if (curveReady || trueAimCrit > 0f) l.Add("eye");
            if (foresightRounds > 0 || foresightPlans > 0) l.Add("cast");
            if (blockFlat > 0) l.Add("def");
            if (dodgeReactTiles > 0) l.Add("dodge");
            if (IsDulled) l.Add("dulled");
            return l;
        }

        private static string PostureIconName(Posture p)
        {
            switch (p)
            {
                case Posture.Aggressive:   return "p_aggressive";
                case Posture.Defensive:    return "p_defensive";
                case Posture.Agile:        return "p_agile";
                case Posture.Focused:      return "p_focused";
                case Posture.Concentrated: return "p_concentrated";
                case Posture.Serene:       return "p_serene";
                default:                   return null;
            }
        }

        /// <summary>Pílula 9-slice do BDragon1727 p/ barras de HP/MP; null se skin desligada/sem asset (usa fallback branco).</summary>
        private static Sprite BarPillSprite()
        {
            var T = Tuning.Get();
            if (!T.uiSkinEnabled) return null;
            return UiSkin.SliceSliced(T.uiSheetPath, T.worldBarPillRect, T.worldBarPillBorder);
        }

        private SpriteRenderer MakeBar(Transform parent, string name, float y, Vector2 size, Color color, int sorting)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, y, 0f);
            var sr = go.AddComponent<SpriteRenderer>();
            var pill = BarPillSprite();
            if (pill != null)
            {
                sr.sprite = pill;
                sr.drawMode = SpriteDrawMode.Sliced;
                sr.size = size;
            }
            else
            {
                sr.sprite = WhiteSprite();
                go.transform.localScale = new Vector3(size.x, size.y, 1f);
            }
            sr.color = color;
            sr.sortingOrder = sorting;
            return sr;
        }

        private void UpdateBars()
        {
            if (_barsRoot == null) return;
            var T = Tuning.Get();
            float w = T.worldBarSize.x;
            float h = T.worldBarSize.y * 1.45f * 0.8f;
            bool sliced = _hpFill != null && _hpFill.drawMode == SpriteDrawMode.Sliced;

            float hpRatio = stats.MaxHP   > 0 ? Mathf.Clamp01((float)currentHP   / stats.MaxHP)   : 0f;
            float mpRatio = stats.MaxMana > 0 ? Mathf.Clamp01((float)currentMana / stats.MaxMana) : 0f;

            if (_hpFill != null)
            {
                float fw = w * hpRatio;
                if (sliced) _hpFill.size = new Vector2(fw, h);
                else _hpFill.transform.localScale = new Vector3(fw, h, 1f);
                _hpFill.transform.localPosition = new Vector3(-w * 0.5f + fw * 0.5f, _hpFillY, 0f);
                _hpFill.color = Color.Lerp(T.worldHpLowColor, T.worldHpHighColor, hpRatio);
            }
            if (_mpFill != null)
            {
                float fw = w * mpRatio, mh = T.worldBarSize.y * 0.7f * 0.8f;
                if (sliced) _mpFill.size = new Vector2(fw, mh);
                else _mpFill.transform.localScale = new Vector3(fw, mh, 1f);
                _mpFill.transform.localPosition = new Vector3(-w * 0.5f + fw * 0.5f, _mpFillY, 0f);
                // Embotado (Mana < 25%): a barra de Mana fica roxa e pulsa.
                _mpFill.color = IsDulled ? Color.Lerp(new Color(0.75f, 0.45f, 1f), T.worldMpColor, 0.5f + 0.5f * Mathf.Sin(Time.time * 6f)) : T.worldMpColor;
            }

            // Rastro do dano: segura 0,35 s onde a vida estava e depois escorre.
            if (_hpTrail != null)
            {
                if (_hpTrailShownTarget >= 0f && hpRatio < _hpTrailShownTarget) _hpTrailHold = 0.35f;   // novo golpe: segura de novo
                _hpTrailShownTarget = hpRatio;
                if (hpRatio >= _hpTrailRatio) _hpTrailRatio = hpRatio;                // cura: acompanha na hora
                else if (_hpTrailHold > 0f) _hpTrailHold -= Time.deltaTime;
                else _hpTrailRatio = Mathf.MoveTowards(_hpTrailRatio, hpRatio, Time.deltaTime * 0.9f);
                float tw = w * _hpTrailRatio;
                if (sliced) _hpTrail.size = new Vector2(tw, h);
                else _hpTrail.transform.localScale = new Vector3(tw, h, 1f);
                _hpTrail.transform.localPosition = new Vector3(-w * 0.5f + tw * 0.5f, _hpFillY, 0f);
                _hpTrail.enabled = _hpTrailRatio > hpRatio + 0.001f;
            }

            // Número da vida dentro da barra; a vida pisca quando está acabando.
            float blink = 0.55f + 0.45f * Mathf.Sin(Time.time * 9f);
            if (_hpText != null) { string ht = IsDead ? "" : currentHP.ToString(); if (_hpText.text != ht) _hpText.text = ht; }
            if (_hpFill != null && hpRatio <= 0.25f && !IsDead)
                _hpFill.color = Color.Lerp(T.worldHpLowColor, Color.white, 0.35f * (1f - blink));
            if (_nameText != null && _nameText.text != unitName) _nameText.text = unitName ?? "";

            // Mana e Stamina só no hover / selecionada; quando estão acabando aparecem sozinhas, piscando.
            bool detail = !IsDead && (_selectedNow || HoveredUnit == this);
            bool manaLow = !IsDead && stats.MaxMana > 0 && currentMana <= Mathf.CeilToInt(stats.MaxMana * 0.25f);
            bool stLow = !IsDead && currentStamina <= 1;
            WorldDetailVisible = detail;
            foreach (var r in _manaRow) { r.enabled = detail || manaLow; if (manaLow && !detail) { var c = r.color; c.a = blink; r.color = c; } }
            foreach (var r in _staminaRow) r.enabled = detail || stLow;

            // Postura e estados como ícones.
            if (_postureIcon != null)
            {
                string pn = IsDead ? null : PostureIconName(posture);
                _postureIcon.enabled = pn != null;
                if (pn != null) _postureIcon.sprite = IconSprite(pn);
            }
            var icons = WorldStateIcons();
            for (int i = 0; i < _stateIcons.Count; i++)
            {
                bool on = i < icons.Count;
                _stateIcons[i].enabled = on;
                if (on) _stateIcons[i].sprite = IconSprite(icons[i]);
            }

            // Stamina em pips.
            int lit = 0;
            for (int i = 0; i < _staminaPips.Count; i++)
            {
                bool on = i < currentStamina;
                if (on) lit++;
                var pc = on ? new Color(1f, 0.82f, 0.30f) : new Color(0.22f, 0.20f, 0.16f, 0.85f);
                if (stLow && !detail) pc.a *= blink;
                _staminaPips[i].color = pc;
            }
            WorldStaminaPipsLit = lit;

            // Barra de conjuração (só magia Elemental: é o que pode ser interrompido).
            if (_castBg != null)
            {
                bool casting = false; float prog = 0f; Color cc = new Color(0.72f, 0.48f, 1f);
                if (!IsDead && queue.Count > 0 && queue[0].Type == ActionType.Spell)
                {
                    var d = queue[0].Spell.Def;
                    if (d != null && !d.IsPhysical)
                    {
                        casting = true;
                        prog = queue[0].Duration > 0 ? Mathf.Clamp01((float)queue[0].Elapsed / queue[0].Duration) : 1f;
                        cc = ElementInfo.Color(d.PrimaryElement);
                    }
                }
                _castBg.enabled = _castFill.enabled = casting;
                if (casting)
                {
                    float cw = Mathf.Max(0.04f, w * prog);
                    float ch = T.worldBarSize.y * 0.7f * 0.8f;
                    if (sliced) _castFill.size = new Vector2(cw, ch);
                    else _castFill.transform.localScale = new Vector3(cw, ch, 1f);
                    _castFill.transform.localPosition = new Vector3(-w * 0.5f + cw * 0.5f, _castY, 0f);
                    _castFill.color = cc;
                }
            }

            // Estados: agora são ícones; o texto fica só para leitura (testes, inspeção).
            _statusShown = IsDead ? "" : WorldStatusLine();
            // Com as placas da interface (UnitPlates), a barra no mundo só calcula, não aparece.
            bool shown = !ScreenPlatesActive && !(_model != null && _model.InSky);   // no meio do Passo do vento o corpo sumiu: a barra vai junto
            if (_barsRoot.gameObject.activeSelf != shown) _barsRoot.gameObject.SetActive(shown);
        }

        private float _hpTrailShownTarget = -1f;   // última razão de vida vista pela barra

        /// <summary>Estados visíveis acima da cabeça, curtos: "Queimando 3 · Encharcado 2".</summary>
        private string WorldStatusLine()
        {
            var p = new List<string>();
            if (burningTicks > 0) p.Add($"Queimando {burningTicks}");
            if (soakedRounds > 0) p.Add($"Encharcado {soakedRounds}");
            if (hasteRounds > 0) p.Add($"Pressa {hasteRounds}");
            if (stoneSkinRounds > 0) p.Add($"Pele de pedra {stoneSkinRounds}");
            if (furyReady > 0f) p.Add("Fúria");
            if (trueAimCrit > 0f) p.Add("Olho certeiro");
            if (curveReady) p.Add("Curva");
            if (foresightRounds > 0) p.Add($"Visão {foresightRounds}");
            else if (foresightPlans > 0) p.Add("Visão (plano)");
            if (blockFlat > 0) p.Add($"Escudo {blockFlat}");
            if (dodgeReactTiles > 0) p.Add("Esquivando");
            if (IsDulled) p.Add("Embotado");
            if (posture != Posture.Neutral) p.Add(PostureRules.Glyph(posture) + " " + PostureRules.Name(posture));
            return string.Join(" · ", p);
        }

        private void LateUpdate()
        {
            if (_barsRoot != null) UpdateBars();
            // A andada seguinte não veio (foi cortada ou bloqueada): sai da pose de caminhada e volta ao idle.
            if (_holdWalkUntil > 0f && !_bodyMoving && Time.time > _holdWalkUntil) { _holdWalkUntil = 0f; if (!IsDead) { ShowFrame("walking", 0); StartIdleAnim(); } }
            if (IsDead) { if (_moveMarks.Count > 0) ClearBodyPaint(); }
            // 2026-12-03: o anchor anda junto do corpo (WalkClock), inclusive no Salto — o chão pinta sempre nele.
            else if (_grid != null) PaintBody(anchor, stats.Footprint);
            BobMarker(_activeMarker);
            BobMarker(_targetMarker);
        }


        /// <summary>Centro do chão pintado (null se não há), para a auditoria 3D.</summary>
        public Vector3? PaintWorldCenter
        {
            get
            {
                Vector3 sum = Vector3.zero; int n = 0;
                foreach (var o in _moveMarks) if (o != null) { sum += o.transform.position; n++; }
                return n > 0 ? sum / n : (Vector3?)null;
            }
        }

        /// <summary>Andando, saltando ou empurrado: o corpo está em trânsito e é normal ele não estar no anchor.</summary>
        public bool IsVisualAnimating => _bodyMoving || (_model != null && _model.IsLeaping);

        private void OnDestroy() { UnitRegistry.Untrack(this); ClearBodyPaint(); }
        private void OnDisable() => ClearBodyPaint();

        // ------------------------------------------------------------------ MARCADORES NO MUNDO

        private GameObject _activeMarker, _targetMarker;

        private GameObject EnsureMarker(ref GameObject marker, string name, Color color)
        {
            if (marker != null) return marker;
            var T = Tuning.Get();
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            var s = UiSkin.Slice(T.uiSheetPath, T.markerArrowRect);
            sr.sprite = s != null ? s : UiSkin.FallbackDownArrow();
            sr.color = color;
            sr.sortingOrder = T.markerSortingOrder;
            float y = _spriteH * T.headHeightRatio + T.markerYOffset;
            go.transform.localPosition = new Vector3(0f, y, 0f);
            go.transform.localScale = Vector3.one * T.markerScale;
            marker = go;
            return go;
        }

        private void ShowMarker(ref GameObject marker, string name, bool on, Color color)
        {
            if (!Tuning.Get().worldIndicatorsEnabled || !on)
            {
                if (marker != null) marker.SetActive(false);
                return;
            }
            var m = EnsureMarker(ref marker, name, color);
            m.GetComponent<SpriteRenderer>().color = color;
            m.SetActive(true);
        }

        private void BobMarker(GameObject m)
        {
            if (m == null || !m.activeSelf) return;
            var T = Tuning.Get();
            float baseY = _spriteH * T.headHeightRatio + T.markerYOffset;
            var p = m.transform.localPosition;
            p.y = baseY + Mathf.Sin(Time.time * T.markerBobSpeed) * T.markerBobAmplitude;
            m.transform.localPosition = p;
        }

        private void EquipWeapon(Transform spriteGoTransform)
        {
            // Resolver a arma via WeaponCatalog
            var w = WeaponCatalog.Get(weaponId); // null = desarmado

            // Dano, peso, alcance e atributo que escala: regra única em WeaponDef.ApplyTo
            // (a criação de personagem mostra os mesmos números).
            var tuning = RuntimeTuning.Active ?? Resources.Load<GameTuning>("GameTuning");
            Equipment.ApplyTo(stats, Equipment.Of(this), tuning, _itemAttrBonus);   // GDD-021: mãos, armadura, peso

            // Criar overlay apenas se houver arma E o overlay estiver ligado no GameTuning.
            // Os sprites TinyTactics JÁ trazem a arma desenhada e animada nos frames de corpo;
            // com o overlay desligado (padrão), a arma do próprio corpo é usada e não fica desalinhada.
            if (w != null && (tuning == null || tuning.weaponOverlayEnabled))
            {
                _weapon = gameObject.AddComponent<WeaponOverlay>();
                _weapon.Init(w.id, spriteGoTransform);
            }
        }

        private SpriteRenderer _footprint;

        private SpriteRenderer _footprintShadow;
        private static Sprite _sharedFootprintShadow;
        /// <summary>Losango cheio (mesma proporção do footprint) usado como sombra/contorno escuro.</summary>
        private static Sprite BuildFootprintShadowSprite()
        {
            if (_sharedFootprintShadow != null) return _sharedFootprintShadow;
            const int W = 64, H = 32;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float d = Mathf.Abs(x - 32) / 32f + Mathf.Abs(y - 16) / 16f;
                tex.SetPixel(x, y, d <= 0.90f ? Color.white : Color.clear);
            }
            tex.Apply();
            _sharedFootprintShadow = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 32);
            return _sharedFootprintShadow;
        }

        private static Sprite _sharedFootprint;
        private static Sprite BuildFootprintSprite()
        {
            if (_sharedFootprint != null) return _sharedFootprint;

            // Textura 64x32 (proporção do losango isométrico) com o diamante CENTRADO e o pivot
            // no centro (0.5,0.5) → posicionado em AnchorToWorldCenter, cobre a célula exata.
            const int W = 64, H = 32;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float dx = Mathf.Abs(x + 0.5f - 32) / 32f;
                float dy = Mathf.Abs(y + 0.5f - 16) / 16f;
                // 2026-11-29: o corpo é um CÍRCULO no chão (elipse na vista isométrica), não mais o losango.
                float d = dx + dy;
                Color px = Color.clear;
                // Aro grosso e cheio + miolo leve. O aro termina em 0.90 (não 0.95): duas unidades
                // coladas ficam com uma faixa de chão visível entre as placas.
                if (d <= 0.90f) px = new Color(1f, 1f, 1f, d >= 0.72f ? 1f : 0.20f);
                tex.SetPixel(x, y, px);
            }
            tex.Apply();
            _sharedFootprint = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 32);
            return _sharedFootprint;
        }

        // ------------------------------------------------------------------ FRAMES

        private void ShowFrame(string state, int frame)
        {
            _currentState = state;
            _currentFrame = frame;
            if (_sr == null) return;
            string key = $"{state}{_baseDir}_{frame}";
            if (_frames.TryGetValue(key, out var sp)) _sr.sprite = sp;
            _sr.flipX = _flip;

            if (_weapon == null) return;
            if (state == "walking")
                _weapon.ShowCarry(_baseDir, _flip);
            else if (state == "damage" || state == "dead")
                _weapon.Hide();
            // "attack"/"charging"/"release": a arma é dirigida pelo Animator (PlayAttack).
        }

        private int FrameCount(string state)
        {
            int n = 0;
            while (_frames.ContainsKey($"{state}{_baseDir}_{n}")) n++;
            return n;
        }

        public void SetSelected(bool selected)
        {
            _selectedNow = selected;
            var T = Tuning.Get();
            RefreshTint();
            ShowMarker(ref _activeMarker, "ActiveMarker", selected, T.activeMarkerColor);
        }

        // Mira de ataque (hover): destaca footprint + sprite. Ao sair, volta para a marca de
        // alvo confirmado (se houver) ou para o estado normal.
        public void SetTargeted(bool on)
        {
            _targetedNow = on;
            RefreshTint();
        }

        // Marca persistente: "esta unidade será atacada" (footprint + sprite em vermelho).
        public bool IsAttackMarked => _attackMarked;
        public void SetAttackMarked(bool on)
        {
            _attackMarked = on;
            RefreshTint();
            ShowMarker(ref _targetMarker, "TargetMarker", on, Tuning.Get().targetMarkerColor);
        }

        private int _flashCount;     // flashes sobrepostos: só o último restaura a cor
        private bool _targetedNow;   // mira do mouse em cima
        private bool _flashing;      // flash de dano em andamento

        /// <summary>
        /// 2026-12-05 (Marcus: "personagens trocando de cores nos turnos"): a cor do corpo é DERIVADA dos estados, numa
        /// ordem fixa (flash &gt; mira &gt; marca de ataque &gt; seleção &gt; cor-base). Antes cada evento escrevia a cor direto
        /// e um apagava o outro (Begin selecionava e logo depois limpava a marca, devolvendo a cor-base).
        /// A marca/mira no corpo 3D é uma mistura leve; o chão (footprint) mostra a cor cheia.
        /// </summary>
        private void RefreshTint()
        {
            var T = Tuning.Get();
            Color? ground = _targetedNow ? (Color?)T.targetHoverColor : (_attackMarked ? (Color?)T.attackMarkColor : null);
            if (_footprint != null) _footprint.color = ground ?? _footprintBaseColor;
            if (_sr != null)
            {
                Color body;
                if (_flashing) body = T.hitFlashColor;
                else if (_targetedNow) body = Color.Lerp(_baseTint, T.targetHoverColor, 0.35f);
                else if (_attackMarked) body = Color.Lerp(_baseTint, T.attackMarkColor, 0.35f);
                else if (_selectedNow) body = Color.Lerp(_baseTint, T.selectedTintColor, T.selectedTintStrength);
                else body = _baseTint;
                if (_sr.color != body) _sr.color = body;
            }
            bool groundChanged = !System.Nullable.Equals(_bodyTint, ground);
            _bodyTint = ground;
            if (groundChanged && _grid != null) PaintBody(anchor, stats.Footprint, force: true);
        }

        // ------------------------------------------------------------------ DIRECAO
        //
        // Fix (2026-07-30): o facing agora tem DUAS camadas.
        //
        // _facing é a direção LÓGICA — para onde a unidade encara no MUNDO. Não muda
        // quando o jogador gira a vista. _viewQuadrant guarda a orientação de vista
        // corrente. O facing de TELA (_baseDir + _flip, o que de fato é desenhado) é
        // derivado dos dois: telaDir = (_facing + _viewQuadrant) % 4.
        //
        // Antes só existia a camada de tela, e SetViewOrientation a escrevia com
        // valores absolutos assumindo que toda unidade encarava NE. Duas consequências
        // que o Marcus viu em jogo: (a) girar 360° NÃO devolvia o personagem à
        // direção inicial — ele nascia em SE (campo _baseDir) e terminava em NE;
        // (b) o facing conquistado por um movimento era descartado no Q/E seguinte.

        // Quadrantes em sentido horário na tela, na vista 0.
        private const int DirNE = 0, DirSE = 1, DirSW = 2, DirNW = 3;

        private int _facing = DirSE;    // direção lógica no mundo (default = o antigo _baseDir "SE")
        private int _viewQuadrant;      // orientação de vista atual, em passos de 90°

        /// <summary>Direção LÓGICA no mundo (0=NE, 1=SE, 2=SW, 3=NW). Invariante à vista.</summary>
        public int FacingQuadrant => _facing;

        /// <summary>
        /// Quadrante efetivamente DESENHADO na tela — facing lógico combinado com a
        /// orientação de vista. Exposto para diagnóstico e testes de orientação.
        /// </summary>
        public int ScreenFacingQuadrant => ((_facing + _viewQuadrant) % 4 + 4) % 4;

        /// <summary>
        /// Recalcula o facing de TELA a partir do facing lógico + orientação da vista.
        /// Com apenas 2 sprites base (NE/SE), os outros dois quadrantes saem por flipX.
        /// </summary>
        private void RefreshFacing()
        {
            int telaDir = ((_facing + _viewQuadrant) % 4 + 4) % 4;
            switch (telaDir)
            {
                case DirNE: _baseDir = "NE"; _flip = false; break;
                case DirSE: _baseDir = "SE"; _flip = false; break;
                case DirSW: _baseDir = "SE"; _flip = true;  break;
                default:    _baseDir = "NE"; _flip = true;  break; // DirNW
            }
            ShowFrame(_currentState, _currentFrame);
            if (_weapon != null) _weapon.RefreshDirection(_baseDir, _flip);
            if (_model != null) _model.SetScreenQuadrant(telaDir);
        }

        // Define o facing a partir do vetor de movimento.
        //
        // Fix (2026-07-29): antes da migração XY→XZ o chão era o plano XY e delta.y
        // era o eixo vertical DA TELA. Depois da migração o chão é XZ e delta.y
        // passou a ser a ALTURA do terreno — com a câmera reto de cima
        // (CameraController.Configure, Euler(90,0,0)) o vertical da tela é +Z.
        // O código continuou lendo delta.y, então em terreno plano (delta.y == 0)
        // "up" dava sempre true e TODA unidade encarava NE, qualquer que fosse o
        // rumo do passo; e descer um degrau virava a unidade para SE, fazendo o
        // facing depender da topografia em vez da direção do movimento.
        private void SetDirectionFromDelta(Vector3 delta)
        {
            if (Mathf.Abs(delta.x) < 0.0001f && Mathf.Abs(delta.z) < 0.0001f) return;
            bool right = delta.x >= 0f;
            bool up    = delta.z >= 0f;

            // O delta vem de posições FÍSICAS, então isto é a direção na TELA.
            int telaDir = up ? (right ? DirNE : DirNW)
                             : (right ? DirSE : DirSW);

            // Converte para direção LÓGICA descontando a vista, senão o facing
            // ganho num movimento seria perdido no próximo Q/E.
            _facing = ((telaDir - _viewQuadrant) % 4 + 4) % 4;
            RefreshFacing();
        }

        /// <summary>Vira a unidade para a direção <paramref name="delta"/> (mundo) sem andar.</summary>
        public void FaceToward(Vector3 delta) { if (delta.sqrMagnitude > 0.0001f) SetDirectionFromDelta(delta); }

        /// <summary>
        /// A vista girou (degrees = 0/90/180/270). Só atualiza o quadrante de vista —
        /// a direção lógica da unidade é preservada, então uma volta completa devolve
        /// o personagem exatamente à pose inicial.
        /// </summary>
        public void SetViewOrientation(int degrees)
        {
            _viewQuadrant = ((degrees / 90) % 4 + 4) % 4;
            RefreshFacing();
        }

        // ------------------------------------------------------------------ POSIÇÃO / SORTING

        public void SnapToAnchor()
        {
            if (_grid == null) return;   // unidade solta (testes de regra, sem grade): só a âncora conta
            transform.position = _grid.AnchorToWorldCenter(anchor, stats.Footprint);
            ApplySorting();
        }

        /// <summary>
        /// Dash (2026-12-08): muda a âncora lógica sem mexer no corpo. O modelo anda pelo caminho
        /// na animação (RoundManager), então a regra e a tela não ficam em lugares diferentes.
        /// </summary>
        public void DashTo(Vector2Int cell)
        {
            ++_moveToken;
            _bodyMoving = false;
            anchor = cell;
            plannedAnchor = cell;
            plannedBonusAnchor = cell;
        }

        /// <summary>Teleporte (magia Physical-Tile): move o caster para o tile alvo.</summary>
        public void TeleportTo(Vector2Int cell)
        {
            // 2026-12-01 (bug do playtest): a andada do tick anterior ainda animava (dura mais que o tick)
            // e puxava o corpo de volta ao destino dela depois do Salto — a fera ficava longe na tela e
            // colada na regra. O teleporte assume o corpo: a andada em curso para no próximo quadro.
            ++_moveToken;
            _bodyMoving = false;
            anchor = cell;
            plannedAnchor = cell;
            plannedBonusAnchor = cell;
            SnapToAnchor();
        }

        private void ApplySorting()
        {
            int order = _grid.SortingFor(anchor, stats.Footprint);
            if (_footprint != null) _footprint.sortingOrder = 10000 + order;
            if (_footprintShadow != null) _footprintShadow.sortingOrder = 9999 + order;
            if (_sr != null) _sr.sortingOrder = 10001 + order;
            // Arma: frente/atrás do corpo é decidido por frame nos clips (WeaponSortDriver)
            if (_weapon != null) _weapon.SetSortingOrder(_sr.sortingOrder);
        }

        // ------------------------------------------------------------------ IDLE

        private void StartIdleAnim()
        {
            StopIdleAnim();
            if (IsDead) return;
            _idleCoroutine = StartCoroutine(IdleLoop());
        }

        private void StopIdleAnim()
        {
            if (_idleCoroutine != null) { StopCoroutine(_idleCoroutine); _idleCoroutine = null; }
        }

        private IEnumerator IdleLoop()
        {
            // Parado NÃO cicla a caminhada inteira: os frames de meio-de-passada (5-7)
            // são agachados/comprimidos (23-25px vs 27px) e só parecem naturais em
            // movimento — em câmera parada davam efeito de "esticar". O idle alterna
            // os dois frames de contato (0 e 4, ambos eretos) num balanço sutil.
            int n = FrameCount("walking");
            int alt = n > 4 ? 4 : 0;
            bool primeiro = true;
            while (true)
            {
                ShowFrame("walking", primeiro ? 0 : alt);
                primeiro = !primeiro;
                yield return new WaitForSeconds(Tuning.Get().idleFrameInterval);
            }
        }

        // ------------------------------------------------------------------ DANO

        public void TakeDamage(int amount, bool isCritical = false)
        {
            amount = StatusEffectSystem.ReduceIncomingDamage(statusEffects, amount);
            if (amount <= 0) return;
            // Tutorial: o dano pode zerar a barra visual, mas nunca mata (GDD-027 §8).
            currentHP = Mathf.Max(tutorialSafe ? 1 : 0, currentHP - amount);
            // Conjuração Elemental em andamento: acumula dano; passou do limite → interrompida (GDD-019 §1).
            if (queue.Count > 0 && queue[0].Type == ActionType.Spell)
            {
                var sd = queue[0].Spell.Def;
                if (sd != null && !sd.IsPhysical)
                {
                    queue[0].DamageTaken += amount;
                    int limit = SpellResolver.InterruptThreshold(this);
                    if (queue[0].DamageTaken >= limit) queue[0].Interrupted = true;
                    else if (!IsDead) BattleFeedback.KeptConcentration(this, queue[0].DamageTaken, limit);   // ensina a regra (GDD-019 §9.3)
                }
            }
            AudioManager.I?.PlayNamed(isCritical ? "sfx_critical" : "sfx_hit", AudioManager.I.sfxHit);
            OnDamageTaken?.Invoke(this, amount, isCritical);
            if (_model != null && !IsDead && _model.IsDodging)
            {
                // 2026-12-06 (Marcus): a esquiva toca inteira primeiro; só depois vale o dano (recuo e flash).
                StartCoroutine(HitAfterDodge());
            }
            else
            {
                StartCoroutine(FlashHit());
                if (_model != null) { if (IsDead) _model.PlayDeath(); else _model.PlayHit(); }
            }
            if (IsDead) Fall();
        }

        /// <summary>A vida acabou: some a fila, o plano e o corpo.</summary>
        private void Fall()
        {
            // 2026-12-02 (log #74): a fila lógica continuava mostrando ataques de quem já tinha
            // caído ("Fera Pequena 3 (morto) ... Atq→Tank"), porque a morte desligava o corpo mas
            // não o plano. Morta não tem mais fila nem plano.
            queue.Clear();
            PlanStart = null;
            ResetPlan();
            carriedTicks = 0;
            StopIdleAnim();
            ShowFrame("dead", 0);
            if (_barsRoot != null) _barsRoot.gameObject.SetActive(false);
            if (_activeMarker != null) _activeMarker.SetActive(false);
            if (_targetMarker != null) _targetMarker.SetActive(false);
            StartCoroutine(FadeOut());
        }

        /// <summary>De pé de novo: corpo, cor e placa voltam.</summary>
        private void StandUp()
        {
            StopAllCoroutines();
            gameObject.SetActive(true);
            _flashCount = 0; _targetedNow = false; _flashing = false;
            RefreshTint();
            if (_barsRoot != null) _barsRoot.gameObject.SetActive(true);
            if (_model != null) _model.Revive();
            StartIdleAnim();
        }

        /// <summary>Depois de copiar a vida do anfitrião: o corpo acompanha, sem número de dano na tela.</summary>
        public void SyncLife(bool wasDead)
        {
            if (IsDead == wasDead) return;
            if (IsDead) { if (_model != null) _model.PlayDeath(); Fall(); }
            else StandUp();
        }

        /// <summary>Corta no meio o que o corpo estava fazendo (a execução desta máquina foi cancelada). Só desenho; a regra vem do anfitrião.</summary>
        public void StopAction()
        {
            if (IsDead) return;   // quem caiu termina de cair
            StopAllCoroutines();
            ++_moveToken; _bodyMoving = false; _holdWalkUntil = 0f; lastWalkTick = int.MinValue;
            SetPushedVisual(false); SetSqueezeVisual(false);
            _flashCount = 0; _flashing = false; RefreshTint();
            if (_model != null) _model.StopActions();
            StartIdleAnim();
        }

        /// <summary>Tira tudo o que é só do round em andamento ou do plano desta máquina, antes de receber o estado do anfitrião.</summary>
        public void DropRoundState()
        {
            PlanStart = null; queue.Clear(); carriedTicks = 0; carriedStash.Clear(); enteredReach.Clear();
            ResetPlan();
            pendingMoveThisTick = moveCancelledThisTick = pendingLeapThisTick = false; pendingMoveDest = Vector2Int.zero;
            counterInterrupted = false; perfectDodged = false; autoDodgeExtraTiles = 0; teleguiadoOrigin = null; hostPlanned = false;
            initiativeRoll = -1; initiativeRank = -1; initiativeWaiting = false; initiativeRevealed = false; initiativeRevealTime = 0f;
        }

        /// <summary>
        /// Prepara a unidade para a próxima camada do Coop (GDD-015 §3.2): volta ao ponto de
        /// partida, limpa fila e plano, e recupera só PARTE da vida e da Mana — descer tem peso.
        /// Unidades caídas voltam de pé com <paramref name="reviveFraction"/> da vida.
        /// </summary>
        public void RestoreForNextLayer(float healFraction, float manaFraction, float reviveFraction)
        {
            bool wasDead = IsDead;
            StopAllCoroutines();
            gameObject.SetActive(true);

            int maxHP = stats.MaxHP;
            currentHP = wasDead
                ? Mathf.Max(1, Mathf.RoundToInt(maxHP * reviveFraction))
                : Mathf.Min(maxHP, currentHP + Mathf.RoundToInt(maxHP * healFraction));
            currentMana = Mathf.Min(stats.MaxMana, currentMana + Mathf.RoundToInt(stats.MaxMana * manaFraction));

            queue.Clear();
            enteredReach.Clear();
            statusEffects.Clear();
            ResetPlan();
            ClearSpellEffects();   // antes das reações: a Premonição soma reações
            ResetReactionsForRound();
            _attackMarked = false; _targetedNow = false; _flashing = false;
            RefreshTint();
            if (_barsRoot != null) _barsRoot.gameObject.SetActive(true);
            TeleportTo(spawnAnchor);
            if (_model != null) _model.Revive();
            StartIdleAnim();
        }

        /// <summary>
        /// Camada nova ou descanso (2026-12-27): preparos (Fúria, Teleguiado, Olho certeiro), barreiras, esquivas, Pressa, visão e marcas saem.
        /// Sem isto o que era conjurado na exploração, sem custo de tempo, entrava pronto na luta seguinte.
        /// </summary>
        public void ClearSpellEffects()
        {
            furyReady = 0f; furyCharges = 0; furyBurn = false; curveReady = false; curveCharges = 0; curveRicochet = false; teleguiadoOrigin = null; trueAimCrit = 0f;
            stoneSkinRounds = 0; physBarrier = 0; thornsDamage = 0; stoneSkinMult = 1f;
            magicShieldRounds = 0; magicBarrier = 0; magicShieldMult = 1f; shieldAbsorb = false;
            perfectDodges = 0; perfectRounds = 0; perfectDodged = false; autoDodgeExtraTiles = 0; flowDodgeBonus = 0; flowRounds = 0;
            burningTicks = 0; burningDamage = 0; soakedRounds = 0; hasteRounds = 0; hasteStep = 0;
            foresightRounds = 0; foresightReactions = 0; foresightPlans = 0; freshBuffs = RoundBuff.None;
        }

        private IEnumerator HitAfterDodge()
        {
            float guard = 1.5f;
            while (_model != null && _model.IsDodging && guard > 0f) { guard -= Time.deltaTime; yield return null; }
            if (IsDead) yield break;   // a morte já tocou o próprio visual
            StartCoroutine(FlashHit());
            if (_model != null) _model.PlayHit();
        }

        private IEnumerator FlashHit()
        {
            if (_sr == null) yield break;
            var T = Tuning.Get();
            if (!IsDead) ShowFrame("damage", 0);
            _flashCount++; _flashing = true; RefreshTint();
            yield return new WaitForSeconds(T.hitFlashDuration);
            if (--_flashCount <= 0) { _flashCount = 0; _flashing = false; if (!IsDead) RefreshTint(); }
        }

        private IEnumerator FadeOut()
        {
            AudioManager.I?.PlayNamed("sfx_death", AudioManager.I.sfxDeath);
            if (_sr == null) yield break;
            // Com corpo 3D: primeiro ele tomba e a alma sai (UnitModel3D.PlayDeath); só depois some.
            if (_model != null) yield return new WaitForSeconds(_model.FallSeconds);
            float dur = Tuning.Get().deathFadeDuration;
            float t = 0f;
            Color from   = _sr.color;
            Color fromFp = _footprint != null ? _footprint.color : Color.clear;
            while (t < dur)
            {
                t += Time.deltaTime;
                float a = 1f - t / dur;
                _sr.color = new Color(from.r, from.g, from.b, a);
                if (_footprint != null) _footprint.color = new Color(fromFp.r, fromFp.g, fromFp.b, fromFp.a * a);
                yield return null;
            }
            gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ MOVIMENTO

        /// <summary>
        /// Duração de um passo: a fórmula por AGI, limitada ao tick. Sem o limite, uma fera de AGI 1
        /// levava 0,9 s para um tick de 0,5 s e a partida inteira ficava esperando o corpo.
        /// </summary>
        public float StepDuration(float speedMult = 1f)
        {
            var tuning = RuntimeTuning.Active ?? Resources.Load<GameTuning>("GameTuning");
            float moveBase = tuning != null ? tuning.moveDurationBase : 0.9f;
            float moveMin  = tuning != null ? tuning.moveDurationMin : 0.18f;
            float k = Mathf.Max(1f, speedMult);
            float d = Mathf.Max(moveMin / k, moveBase / Mathf.Max(1f, stats.AGI) / k);
            var T = Tuning.Get();
            if (T != null && T.tickDuration > 0f) d = Mathf.Min(d, T.tickDuration);
            return d;
        }

        /// <summary>
        /// Duração visual de uma andada de <paramref name="tiles"/> casas na fase de ação (2026-12-19: "andar MUITO
        /// rápido" — 12+ casas cabiam em meio segundo). O tick espera o corpo chegar; a regra não muda.
        /// </summary>
        /// <summary>A última andada foi correndo? (a seguinte, se ligada, segue correndo mesmo que seja curta)</summary>
        [System.NonSerialized] public bool lastWalkRan;

        /// <summary>Corrida ligada a outra: sempre a mesma velocidade, sem o tempo mínimo de uma andada solta.</summary>
        public float LinkedRunDuration(int tiles) => Mathf.Max(0.08f, tiles * Tuning.Get().runSecondsPerTile);

        public float WalkDuration(int tiles)
        {
            float d = StepDuration();
            var T = Tuning.Get();
            if (T == null || T.walkSecondsPerTile <= 0f) return d;
            float t = IsRun(tiles)
                ? Mathf.Max(T.runFromTiles * T.walkSecondsPerTile, tiles * T.runSecondsPerTile)   // corre: mais rápido, nunca menos que a caminhada mais longa
                : tiles * T.walkSecondsPerTile;
            return Mathf.Max(d, Mathf.Min(t, Mathf.Max(d, T.walkMaxSeconds)));
        }

        /// <summary>Andada longa vira corrida (2026-12-19, Marcus: "a andada só casa para pequenos movimentos").</summary>
        public static bool IsRun(int tiles)
        {
            var T = Tuning.Get();
            return T != null && T.runSecondsPerTile > 0f && tiles > T.runFromTiles;
        }

        public IEnumerator MoveAlongPath()
        {
            if (!hasPlannedMove) yield break;
            StopIdleAnim();
            float segDuration = StepDuration();
            foreach (var waypoint in plannedPath)
            {
                AudioManager.I?.PlayNamed("sfx_step_grass", AudioManager.I.sfxStepGrass);
                var route = _grid != null ? _grid.GetMoveRoute(anchor, waypoint, stats.Footprint) : null;
                yield return MoveSegment(waypoint, segDuration, null, route);
            }
            StartIdleAnim();
        }

        private int _moveToken;
        // Corpo pintado no chão enquanto anda (2026-11-29): os sub-tiles do círculo, na cor do time.
        private readonly List<GameObject> _moveMarks = new List<GameObject>();
        private Vector2Int _moveMarkCell = new Vector2Int(int.MinValue, int.MinValue);
        // 2026-11-29: os sub-tiles pintados SUBSTITUEM a placa debaixo da unidade e ficam sempre visíveis.
        private Color? _bodyTint;   // mira de ataque (SetTargeted) troca a cor
        private bool _bodyMoving;
        /// <summary>O corpo está andando agora (a andada é dona da posição na tela).</summary>
        public bool BodyMoving => _bodyMoving;
        private float _moveMarkLift;
        private void PaintBody(Vector2Int cell, int fp, bool force = false)
        {
            float lift = _grid != null ? _grid.BodyLift(cell, fp) : 0f;   // em cima de um objeto a marca fica no topo; se ele quebra, desce junto
            if (cell == _moveMarkCell && lift == _moveMarkLift && !force) return;
            _moveMarkCell = cell; _moveMarkLift = lift;
            ActionFx.ClearMarks(_moveMarks);
            if (IsDead || _grid == null || !gameObject.activeInHierarchy) return;
            var T = Tuning.Get();
            var c = _bodyTint ?? armyColor ?? (team == Team.Player ? T.playerTeamColor : T.enemyTeamColor);
            // Todos os sub-tiles na mesma cor (2026-11-29: a borda destacada formava triângulos; o Marcus tirou).
            // Espremido (2026-12-20): no mapa o corpo ocupa só o subcorpo N−1 (4×4 vira 3×3).
            var paint = cell; int paintFp = fp;
            if (_grid.SqueezedBody(cell, fp, out var sub)) { paint = sub; paintFp = fp - 1; }
            _moveMarks.AddRange(ActionFx.HoldMarks(_grid, GridManager.FootprintCellsOf(paint, paintFp), new Color(c.r, c.g, c.b, 0.32f), lift));
        }
        private void ClearBodyPaint() { ActionFx.ClearMarks(_moveMarks); _moveMarkCell = new Vector2Int(int.MinValue, int.MinValue); }

        // ── Andada célula a célula (2026-12-03): o WalkClock decide a célula; o Unit só desenha. ──
        private int _walkFrame; private float _walkFrameT;
        /// <summary>Muda a cada andada nova ou teleporte: uma andada antiga para de desenhar.</summary>
        public int WalkToken => _moveToken;

        /// <summary>
        /// Centro de mundo do corpo andando por <paramref name="cell"/>: num vão (espremido) é o centro e o chão do subcorpo
        /// N−1, não o do bloco N×N (que pega a altura da parede e fazia o corpo "subir" nela).
        /// </summary>
        public Vector3 WalkWorldOf(Vector2Int cell) =>
            _grid != null && _grid.SqueezedBody(cell, stats.Footprint, out var sub)
                ? _grid.AnchorToWorldCenter(sub, stats.Footprint - 1) : WorldOf(cell);

        /// <summary>Centro de mundo do corpo parado em <paramref name="cell"/>.</summary>
        public Vector3 WorldOf(Vector2Int cell) => _grid != null ? _grid.AnchorToWorldCenter(cell, stats.Footprint) : transform.position;

        /// <summary>Desacelera o corpo até a célula do anchor em <paramref name="seconds"/> (só visual). Cancela se outra andada começar.</summary>
        private IEnumerator SettleTo(Vector2Int cell, float seconds)
        {
            int token = _moveToken;
            Vector3 from = transform.position, to = WorldOf(cell);
            float t = 0f;
            while (t < seconds)
            {
                if (token != _moveToken) yield break;
                t += Time.deltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / seconds));
                transform.position = Vector3.Lerp(from, to, k);
                yield return null;
            }
            if (token != _moveToken) yield break;
            SnapToAnchor();
        }

        /// <summary>Começa a andar para <paramref name="dest"/>; devolve o token desta andada.</summary>
        public int BeginWalk(Vector2Int dest, bool anchorOnly, bool chained = false, bool keepFacing = false)
        {
            int token = ++_moveToken;
            if (anchorOnly) return token;   // Salto: o modelo voa por conta própria
            StopIdleAnim();
            _bodyMoving = true;
            _holdWalkUntil = 0f;
            // Empurrado (2026-12-09): não vira para a direção do empurrão; continua olhando para onde estava atacando.
            if (!keepFacing) SetDirectionFromDelta(WorldOf(dest) - WorldOf(anchor));
            ApplySorting();
            // Andada ligada à do tick anterior: a caminhada segue no mesmo passo, sem voltar ao primeiro quadro.
            if (!chained) { _walkFrame = 0; _walkFrameT = 0f; ShowFrame("walking", 0); }
            return token;
        }

        /// <summary>Tick (da rodada) em que a unidade terminou a última andada; o seguinte liga a ela.</summary>
        public int lastWalkTick = int.MinValue;
        private float _holdWalkUntil;
        /// <summary>O corpo acabou a andada em velocidade cheia e espera a seguinte (pose de caminhada segurada).</summary>
        public bool HoldingWalkPose => _holdWalkUntil > 0f && !_bodyMoving;
        /// <summary>A andada seguinte não veio: volta ao idle.</summary>
        public void ReleaseWalkPose()
        {
            bool ahead = HoldingWalkPose && !IsDead && _grid != null && (transform.position - WorldOf(anchor)).sqrMagnitude > 0.0001f;
            _holdWalkUntil = 0f; lastWalkTick = int.MinValue;
            if (ahead) StartCoroutine(SettleTo(anchor, 0.12f));   // tinha seguido um pouco em frente: volta à casa sem pulo
            if (!IsDead && !_bodyMoving) { ShowFrame("walking", 0); StartIdleAnim(); }
        }

        /// <summary>
        /// Entre duas ações de andar passam alguns quadros (regra, efeitos do tick): em vez de congelar no meio do passo, o corpo segue na
        /// mesma velocidade rumo à próxima parada, no máximo 0,2 s. Só desenho; a andada seguinte retoma de onde ele estiver.
        /// </summary>
        public void Glide(Vector2Int nextDest, float speed)
        {
            if (_grid == null || nextDest == anchor || !gameObject.activeInHierarchy) return;
            var dir = WorldOf(nextDest) - WorldOf(anchor); dir.y = 0f;
            StartCoroutine(GlideOn(dir.normalized * speed, _moveToken));
        }

        private System.Collections.IEnumerator GlideOn(Vector3 v, int token)
        {
            float t = 0f;
            yield return null;
            while (t < 0.2f && HoldingWalkPose && !IsDead && _moveToken == token) { t += Time.deltaTime; WalkPose(transform.position + v * Time.deltaTime); yield return null; }
        }

        /// <summary>Espremer: o corpo 3D encolhe na largura enquanto passa por um vão (só visual).</summary>
        public void SetSqueezeVisual(bool on) { if (_model != null) _model.Squeezed = on; }

        /// <summary>Sendo empurrado (só visual): a fera derrapa em vez de andar.</summary>
        public void SetPushedVisual(bool on) { if (_model != null) _model.SetPushed(on); }

        /// <summary>Desenho no meio da andada (só visual).</summary>
        public void WalkPose(Vector3 world)
        {
            transform.position = world;
            _walkFrameT += Time.deltaTime;
            float interval = 1f / Mathf.Max(1f, Tuning.Get().walkAnimFps);
            if (_walkFrameT >= interval)
            {
                _walkFrameT -= interval;
                _walkFrame = (_walkFrame + 1) % Mathf.Max(1, FrameCount("walking"));
                ShowFrame("walking", _walkFrame);
            }
        }

        /// <summary>A regra entra na célula seguinte: anchor, chão pintado e ordem de desenho mudam juntos.</summary>
        public void StepAnchor(Vector2Int cell)
        {
            anchor = cell;
            if (_grid == null) return;
            ApplySorting();
            PaintBody(cell, stats.Footprint);
        }

        /// <summary>
        /// Investida de impacto do Dash (só visual): o corpo entra <paramref name="offsetWorld"/> no espaço do alvo e
        /// volta ao anchor. Vai rápido no começo e segura o avanço enquanto o alvo é empurrado (desacelera ao voltar).
        /// </summary>
        public IEnumerator ImpactLunge(Vector3 offsetWorld, float seconds)
        {
            int token = _moveToken;
            if (_grid == null || seconds <= 0f) yield break;
            Vector3 rest = WorldOf(anchor), peak = rest + offsetWorld;
            float t = 0f;
            while (t < seconds)
            {
                if (token != _moveToken) yield break;
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / seconds);
                // sobe até o pico em 25% do tempo (desacelerando), segura, e volta suave nos últimos 35%
                float w;
                if (k < 0.25f) { float r = 1f - k / 0.25f; w = 1f - r * r; }   // entra com a velocidade do avanço e desacelera ao encostar
                else if (k < 0.65f) w = 1f;
                else w = 1f - Mathf.SmoothStep(0f, 1f, (k - 0.65f) / 0.35f);  // volta suave
                transform.position = Vector3.Lerp(rest, peak, Mathf.Clamp01(w));
                yield return null;
            }
            if (token != _moveToken) yield break;
            SnapToAnchor();
        }

        /// <summary>Fim da andada (chegou ou parou na borda): o corpo assenta no anchor.</summary>
        public void EndWalk(bool anchorOnly, bool holdPose = false)
        {
            plannedAnchor = anchor; plannedBonusAnchor = anchor;
            if (IsDead) { _bodyMoving = false; return; }
            if (!anchorOnly)
            {
                // Parou no meio (reação cortou a andada): desacelera curto até a célula, em vez de parar seco.
                if (!holdPose && _grid != null && (transform.position - WorldOf(anchor)).sqrMagnitude > 0.0001f)
                    StartCoroutine(SettleTo(anchor, 0.15f));
                else SnapToAnchor();
                if (holdPose) _holdWalkUntil = Time.time + 0.7f;   // anda de novo no tick seguinte: segura a pose da caminhada
                else { ShowFrame("walking", 0); StartIdleAnim(); }
            }
            if (_grid != null) PaintBody(anchor, stats.Footprint, force: true);
            _bodyMoving = false;
        }

        /// <summary>
        /// Anda sozinho até <paramref name="dest"/> (2026-12-03): o anchor anda célula a célula junto do corpo
        /// (<see cref="WalkClock"/>). <paramref name="visualFrom"/>: a regra já tinha posto a unidade no destino
        /// (esquiva, empurrão) — o anchor volta para lá e anda junto. Quem chama ESPERA terminar.
        /// </summary>
        private IEnumerator MoveSegment(Vector2Int dest, float duration, Vector2Int? visualFrom = null, List<Vector2Int> route = null)
        {
            var from = visualFrom ?? anchor;
            if (_grid == null || from == dest) { anchor = dest; if (_grid != null) SnapToAnchor(); yield break; }
            yield return WalkClock.Run(new List<Walker> { WalkClock.Make(this, from, dest, route) }, duration);
        }

        public IEnumerator MoveBonusToPlanned(float duration = -1f)
        {
            if (duration <= 0f) duration = Tuning.Get().bonusMoveDuration;
            StopIdleAnim();
            // Mesmo deslize da andada normal.
            if (plannedBonusAnchor != anchor)
            {
                var route = _grid != null ? _grid.GetRoute(anchor, plannedBonusAnchor, stats.Footprint) : null;
                yield return MoveSegment(plannedBonusAnchor, duration, null, route);
            }
            StartIdleAnim();
        }

        /// <summary>
        /// Esquiva/empurrão (2026-11-14): a posição lógica já mudou (o dano foi calculado de lá);
        /// agora o corpo anda de <paramref name="fromCell"/> até ela, <paramref name="speedMult"/>×
        /// mais rápido que uma andada. O anchor volta para <paramref name="fromCell"/> e anda junto do corpo
        /// (2026-12-03); quem chama espera terminar.
        /// </summary>
        public IEnumerator AnimateMoveFrom(Vector2Int fromCell, float speedMult)
        {
            var dest = anchor;
            if (dest == fromCell || IsDead) yield break;
            StopIdleAnim();
            var route = _grid != null ? _grid.GetRoute(fromCell, dest, stats.Footprint) : null;
            yield return MoveSegment(dest, StepDuration(speedMult), fromCell, route);
            StartIdleAnim();
        }

        /// <summary>
        /// Anda até <paramref name="dest"/> com o anchor junto do corpo (ver <see cref="WalkClock"/>). Quem chama
        /// espera a coroutine terminar antes de resolver o resto do tick.
        /// </summary>
        public IEnumerator MoveToDestination(Vector2Int dest)
        {
            StopIdleAnim();
            var route = _grid != null ? _grid.GetMoveRoute(anchor, dest, stats.Footprint) : null;
            yield return MoveSegment(dest, StepDuration(), null, route);
            StartIdleAnim();
        }

        /// <summary>
        /// Pós-batalha em tempo real (2026-12-27): anda pelo caminho <paramref name="route"/> até <paramref name="dest"/> em
        /// <paramref name="seconds"/> segundos, sem o teto de tempo da fase de ação (lá uma andada longa fica acelerada).
        /// </summary>
        public IEnumerator ExploreWalk(Vector2Int dest, List<Vector2Int> route, float seconds)
        {
            StopIdleAnim();
            yield return MoveSegment(dest, Mathf.Max(0.05f, seconds), null, route);
            StartIdleAnim();
        }

        // ------------------------------------------------------------------ ATAQUE

        /// <summary>Som do golpe conforme a arma (espada, machado, arco, cajado) ou a mordida da fera.</summary>
        public string AttackSfxName()
        {
            if (_model == null) return "sfx_attack";
            switch (_model.Style)
            {
                case UnitModel3D.AttackStyle.Chop:   return "sfx_chop";
                case UnitModel3D.AttackStyle.Shoot:  return "sfx_bow";
                case UnitModel3D.AttackStyle.Thrust: return "sfx_thrust";
                case UnitModel3D.AttackStyle.Bite:   return "sfx_bite";
                default:                             return "sfx_slash";
            }
        }

        /// <summary>
        /// Em que segundo do golpe o som da arma começa, para o ponto forte dele cair no acerto (os marcos de Tools/make_action_sfx.py).
        /// O arco toca quando a corda solta.
        /// </summary>
        public float AttackSoundAt(float dur)
        {
            float impact = dur * Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f);
            if (_model == null) return 0f;
            switch (_model.Style)
            {
                case UnitModel3D.AttackStyle.Shoot:  return dur * _model.ShotAt;
                case UnitModel3D.AttackStyle.Chop:   return Mathf.Max(0f, impact - 0.23f);
                case UnitModel3D.AttackStyle.Thrust: return Mathf.Max(0f, impact - 0.02f);
                case UnitModel3D.AttackStyle.Bite:   return Mathf.Max(0f, impact - 0.15f);
                default:                             return Mathf.Max(0f, impact - 0.16f);
            }
        }

        public IEnumerator PlayAttackAnim(Vector3 targetPos, bool power = false, bool counter = false)
        {
            StopIdleAnim();
            SetDirectionFromDelta(targetPos - transform.position);

            // Sequência de golpe: attack x4 → release (5 frames).
            // O charging do kit é para magias — armas não o usam.
            var seq = new List<(string state, int frame)>();
            int nAtk = FrameCount("attack");
            for (int i = 0; i < nAtk; i++) seq.Add(("attack", i));
            if (_frames.ContainsKey($"release{_baseDir}_0")) seq.Add(("release", 0));
            if (seq.Count == 0) seq.Add(("walking", 0));

            float dur = Mathf.Max(0.05f, Tuning.Get().attackAnimDuration);
            if (_weapon != null) _weapon.PlayAttack(_baseDir, _flip, dur);
            if (_model != null) _model.PlayAttack(dur, targetPos, power || furyReady > 0f, counter);

            // O som da arma acompanha o golpe (2026-12-26): antes tocava no começo da animação, mais de meio segundo antes do acerto.
            float soundAt = AttackSoundAt(dur); bool sounded = false;
            float t = 0f;
            while (t < dur)
            {
                if (!sounded && t >= soundAt) { sounded = true; if (AudioManager.I != null) AudioManager.I.PlayNamed(AttackSfxName(), AudioManager.I.sfxAttack); }
                float p = Mathf.Clamp01(t / dur);
                var (st, fr) = seq[Mathf.Min(seq.Count - 1, Mathf.FloorToInt(p * seq.Count))];
                ShowFrame(st, fr);
                t += Time.deltaTime;
                yield return null;
            }

            StartIdleAnim();
        }

        // ------------------------------------------------------------------ PLANO

        public void ResetPlan()
        {
            plannedAnchor      = PlanStartAnchor;
            plannedBonusAnchor = plannedAnchor;
            plannedMoveCount = 0;
            plannedPath.Clear();
            plannedAttacks.Clear();
            plannedSpells.Clear();
            plannedItems.Clear();
            actionSequence.Clear();
            hasPlannedBonus       = false;
            bonusDamageThisAttack = false;
            aimBonusThisAttack    = false;
            plannedConcentrations = 0;
            reservedMana = 0;
            remainingAP  = Tuning.Get().maxQueueTicks - carriedTicks;
            remainingBAP = currentStamina;
            dodgeReactBonus = 0f;
            dodgeReactTiles = 0;
            blockFlat       = 0;
        }

        public void RebuildSequenceFromLists()
        {
            actionSequence.Clear();
            for (int i = 0; i < plannedMoveCount; i++)
                actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = i, IsBonus = false, BonusStep = Vector2Int.zero });
            for (int i = 0; i < plannedAttacks.Count; i++)
                actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = i, IsBonus = false, BonusStep = Vector2Int.zero });
            for (int c = 0; c < plannedConcentrations; c++)
                actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate, Index = 0, IsBonus = false, BonusStep = Vector2Int.zero });
            for (int i = 0; i < plannedSpells.Count; i++)
                actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = i, IsBonus = false, BonusStep = Vector2Int.zero });
        }
    }
}
