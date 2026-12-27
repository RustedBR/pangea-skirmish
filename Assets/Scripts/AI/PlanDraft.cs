// AI/PlanDraft.cs
// Contrato de rascunho de plano (2026-12-06): o que a Visão arcana mostra ao vivo na barra de ticks.
// Compartilhado pela IA (pensamento das feras), pela rede (DraftWire) e pela HUD (BattleHUD.Drafts).
// SÓ EXIBIÇÃO: um PlanDraft nunca é aplicado a uma Unit e nunca entra na simulação.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>De onde veio o rascunho (vai no fio como byte: valores fixos).</summary>
    public enum DraftSource : byte
    {
        /// <summary>Fera pensando (melhor plano parcial da busca do host).</summary>
        AiThinking = 0,
        /// <summary>Jogador montando o plano (ainda não confirmou).</summary>
        HumanDraft = 1,
        /// <summary>Jogador já confirmou (Locked deriva de _submittedOnClient na máquina que recebe).</summary>
        HumanConfirmed = 2,
    }

    /// <summary>
    /// Um bloco da linha de rascunho. Id é estável entre revisões (mesmo bloco = mesma chave na HUD, para
    /// deslizar em vez de piscar). Os campos são só o necessário para desenhar e descrever o bloco.
    /// </summary>
    public struct DraftBlock
    {
        /// <summary>Id estável na linha (FNV-1a de tipo + chave + ordinal; deduplicado por linha em PlanDraft.AssignIds).</summary>
        public int Id;
        public ActionType Type;
        /// <summary>Ticks que o bloco ocupa (com a postura planejada aplicada; carregada desconta o que já andou).</summary>
        public int Ticks;
        /// <summary>Magia (Type == Spell); null nas outras.</summary>
        public string SpellId;
        /// <summary>Incrementos empacotados (SpellBoosts.Level/WithLevel); 0 = nenhum.</summary>
        public int Boosts;
        /// <summary>Muralha: formato ou uso, parede, lado e blocos (PlannedSpell).</summary>
        public int WallAct, WallId, WallDir; public System.Collections.Generic.List<Vector2Int> Pieces;
        /// <summary>UnitRegistry id do alvo (ataque/magia em unidade); 0 = sem alvo de unidade.</summary>
        public uint TargetUnitId;
        /// <summary>Tile mirado (ataque livre / magia em tile / centro de área). Válido se HasTargetTile.</summary>
        public Vector2Int TargetTile;
        public bool HasTargetTile;
        /// <summary>Ataque girado (tecla R).</summary>
        public bool Vertical;
        /// <summary>Andada: destino (também Salto/Passo do vento: destino da magia).</summary>
        public Vector2Int Dest;
        /// <summary>Andada: tiles andados (Chebyshev desde a parada anterior), como o BlockText da HUD.</summary>
        public int Tiles;
        /// <summary>Concentrar: Mana devolvida; Respirar: Stamina devolvida; 0 nas outras.</summary>
        public int Amount;
        /// <summary>ScheduledAction.IsBonus: golpe poderoso (ataque) ou passo rápido (andada).</summary>
        public bool Bonus;
        /// <summary>ScheduledAction.IsAimed: mirar (+DEX no ataque).</summary>
        public bool Aimed;
        /// <summary>Força: golpe poderoso no ataque OU incremento Poder na magia (badge na HUD).</summary>
        public bool Power;
        /// <summary>Veio do round anterior (↷).</summary>
        public bool Carried;

        /// <summary>FNV-1a 32 bits de (tipo, chave, ordinal). Determinístico em qualquer máquina/plataforma.</summary>
        public static int StableId(ActionType t, string key, int ordinal)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)(int)t) * 16777619u;
                if (key != null)
                    for (int i = 0; i < key.Length; i++) h = (h ^ key[i]) * 16777619u;
                h = (h ^ 0xFFu) * 16777619u;   // separador
                h = (h ^ (uint)ordinal) * 16777619u;
                h = (h ^ (uint)(ordinal >> 8)) * 16777619u;
                return (int)h;
            }
        }

        /// <summary>Chave semântica do bloco (sem ordinal): andada pelo destino, ataque/magia pelo alvo, resto pelo tipo.</summary>
        public string SemanticKey()
        {
            switch (Type)
            {
                case ActionType.Move:   return "m" + Dest.x + "," + Dest.y;
                case ActionType.Attack: return TargetUnitId != 0 ? "u" + TargetUnitId : HasTargetTile ? "t" + TargetTile.x + "," + TargetTile.y : "a";
                case ActionType.Spell:  return (SpellId ?? "?") + (WallAct != 0 ? "#" + WallAct + "." + WallId + "." + WallDir : "") + "|" + (TargetUnitId != 0 ? "u" + TargetUnitId : HasTargetTile ? "t" + TargetTile.x + "," + TargetTile.y : "-");
                default:                return "";
            }
        }
    }

    /// <summary>
    /// Plano "em pensamento" de uma unidade, para a linha de Visão arcana da barra de ticks.
    /// Revisões crescem (Rev); a HUD ignora Rev ≤ atual e ignora não-travado depois de travado na mesma rodada.
    /// </summary>
    public sealed class PlanDraft
    {
        public uint UnitId;
        /// <summary>Número do round que este rascunho planeja (o "próximo" round do host: _currentRound+1).</summary>
        public int RoundNum;
        /// <summary>Revisão monotônica por unidade/rodada.</summary>
        public int Rev;
        /// <summary>Travado: IA decidida (ForceFinish/Done) ou humano confirmado.</summary>
        public bool Locked;
        public DraftSource Source;
        /// <summary>Confiança 0..100 (diferença para o 2º melhor). Opacidade da linha; 100 para humanos.</summary>
        public int ConfidencePct = 100;
        /// <summary>Postura planejada.</summary>
        public Posture Posture = Posture.Neutral;
        /// <summary>Reação padrão planejada (só informativo na HUD).</summary>
        public ReactionKind DefaultReaction = ReactionKind.None;
        /// <summary>Ticks do round já tomados antes do plano (carriedTicks da unidade): o primeiro bloco começa aqui.</summary>
        public int StartTick;
        /// <summary>Texto livre opcional (ex.: "recuando"); pode ser null.</summary>
        public string Note;
        public List<DraftBlock> Blocks = new List<DraftBlock>();

        /// <summary>Soma dos ticks dos blocos.</summary>
        public int TotalTicks()
        {
            int t = 0;
            for (int i = 0; i < Blocks.Count; i++) t += Mathf.Max(1, Blocks[i].Ticks);
            return t;
        }

        /// <summary>Cópia funda (blocos são struct: a lista nova basta).</summary>
        public PlanDraft Clone()
        {
            var d = (PlanDraft)MemberwiseClone();
            d.Blocks = new List<DraftBlock>(Blocks);
            return d;
        }

        /// <summary>
        /// Atribui Id estável a cada bloco: ordinal = k-ésima ocorrência da mesma (tipo, chave semântica) na linha;
        /// colisão de hash dentro da linha é resolvida acrescentando "#n" à chave (dedupe por linha).
        /// Chamar depois de montar Blocks (FromUnit, ToDraft da rede e da IA já chamam).
        /// </summary>
        public void AssignIds()
        {
            var seenKey = new Dictionary<string, int>();
            var used = new HashSet<int>();
            for (int i = 0; i < Blocks.Count; i++)
            {
                var b = Blocks[i];
                string key = ((int)b.Type) + ":" + b.SemanticKey();
                seenKey.TryGetValue(key, out int ord);
                seenKey[key] = ord + 1;
                int id = DraftBlock.StableId(b.Type, key, ord);
                int n = 1;
                while (id == 0 || used.Contains(id)) { id = DraftBlock.StableId(b.Type, key + "#" + n, ord); n++; }
                used.Add(id);
                b.Id = id;
                Blocks[i] = b;
            }
        }

        /// <summary>
        /// Hash do CONTEÚDO (sem Rev/Locked/RoundNum): o DraftStream só reenvia quando muda.
        /// FNV-1a sobre postura, reação e blocos.
        /// </summary>
        public int ContentHash()
        {
            unchecked
            {
                uint h = 2166136261u;
                void Mix(int v) { h = (h ^ (uint)v) * 16777619u; }
                Mix((int)UnitId); Mix((int)Posture); Mix((int)DefaultReaction); Mix(StartTick); Mix((int)Source); Mix(ConfidencePct);
                for (int i = 0; i < Blocks.Count; i++)
                {
                    var b = Blocks[i];
                    Mix(b.Id); Mix((int)b.Type); Mix(b.Ticks); Mix(b.Boosts); Mix((int)b.TargetUnitId);
                    Mix(b.TargetTile.x); Mix(b.TargetTile.y); Mix(b.Dest.x); Mix(b.Dest.y); Mix(b.Tiles); Mix(b.Amount);
                    Mix((b.Bonus ? 1 : 0) | (b.Aimed ? 2 : 0) | (b.Power ? 4 : 0) | (b.Carried ? 8 : 0) | (b.HasTargetTile ? 16 : 0) | (b.Vertical ? 32 : 0));
                    if (b.SpellId != null) for (int k = 0; k < b.SpellId.Length; k++) Mix(b.SpellId[k]);
                    if (b.WallAct != 0 || b.Pieces != null) { Mix(b.WallAct); Mix(b.WallId); Mix(b.WallDir); if (b.Pieces != null) foreach (var c in b.Pieces) { Mix(c.x); Mix(c.y); } }
                }
                return (int)h;
            }
        }

        /// <summary>
        /// Fera ocupada: o que ela ainda termina do round anterior vai na frente do plano novo, como blocos que vieram de lá (↷). As marcas de custo (espera de reação,
        /// tempo perdido) viram o começo ocupado, como no rascunho de um jogador. false = não há fila.
        /// </summary>
        public bool AddCarried(Unit u)
        {
            if (u == null || u.queue.Count == 0) return false; StartTick = 0; var at = u.anchor;
            foreach (var q in u.queue)
            {
                if (q == null || q.Remaining <= 0) continue; if ((q.IsReaction || q.IsLost) && Blocks.Count == 0) { StartTick += q.Remaining; continue; }
                var b = new DraftBlock { Type = q.IsReaction || q.IsLost ? ActionType.Wait : q.Type, Ticks = q.Remaining, Bonus = q.IsBonus, Aimed = q.IsAimed, Carried = true };
                if (q.Type == ActionType.Move) { b.Dest = q.Dest; b.Tiles = ReachSearch.Chebyshev(at, q.Dest); at = q.Dest; }
                else if (q.Type == ActionType.Attack) { b.Power = q.IsBonus; b.Vertical = q.Attack.Vertical; if (q.Attack.Mode == AttackMode.Unit && q.Attack.TargetUnit != null) b.TargetUnitId = UnitRegistry.GetId(q.Attack.TargetUnit); else { b.TargetTile = q.Attack.TargetTile; b.HasTargetTile = true; } }
                else if (q.Type == ActionType.Spell)
                {
                    var sp = q.Spell; b.SpellId = sp.SpellId; b.Boosts = sp.Boosts; b.Power = SpellBoosts.Level(sp.Boosts, SpellBoost.Power) > 0; b.WallAct = sp.WallAct; b.WallId = sp.WallId; b.WallDir = sp.WallDir; b.Pieces = sp.Pieces;
                    if (sp.TargetUnit != null) b.TargetUnitId = UnitRegistry.GetId(sp.TargetUnit); else { b.TargetTile = sp.TargetTile; b.HasTargetTile = true; }
                    if (Unit.SpellMoveDest(sp) is Vector2Int to) { b.Dest = to; b.Tiles = ReachSearch.Chebyshev(at, to); at = to; }
                }
                Blocks.Add(b);
            }
            return true;
        }

        // ───────────────────────────────────────────── a partir do plano local

        /// <summary>
        /// Rascunho do plano ATUAL de uma unidade (só para o jogador local mandar o PRÓPRIO plano; também usado
        /// pela HUD da própria unidade). Lê actionSequence/plannedPath/plannedAttacks/plannedSpells.
        /// Ticks com a postura planejada aplicada a uma cópia dos atributos (igual ao BuildQueueFromPlan, que troca
        /// a postura antes da fila). Não altera a unidade. Source = HumanDraft, Rev/RoundNum ficam 0 (quem envia preenche).
        /// </summary>
        public static PlanDraft FromUnit(Unit u)
        {
            var d = new PlanDraft { Source = DraftSource.HumanDraft, ConfidencePct = 100 };
            if (u == null) return d;
            d.UnitId = UnitRegistry.GetId(u);
            d.Posture = u.plannedPosture;
            d.DefaultReaction = u.defaultReaction;
            d.StartTick = Mathf.Max(0, u.carriedTicks);
            float dex = PlannedDex(u, u.plannedPosture);
            Vector2Int prev = u.PlanStartAnchor;
            var T = Tuning.Get();
            foreach (var a in u.actionSequence)
            {
                var b = new DraftBlock
                {
                    Type = a.Type, Bonus = a.IsBonus, Aimed = a.IsAimed, Carried = a.Carried,
                    Ticks = DurationWithPosture(u, a, dex),
                };
                switch (a.Type)
                {
                    case ActionType.Move:
                        if (a.Index >= 0 && a.Index < u.plannedPath.Count)
                        {
                            var dest = u.plannedPath[a.Index];
                            b.Dest = dest;
                            b.Tiles = Mathf.Max(Mathf.Abs(dest.x - prev.x), Mathf.Abs(dest.y - prev.y));
                            prev = dest;
                        }
                        break;
                    case ActionType.Attack:
                        b.Power = a.IsBonus;
                        if (a.Index >= 0 && a.Index < u.plannedAttacks.Count)
                        {
                            var pa = u.plannedAttacks[a.Index]; b.Vertical = pa.Vertical;
                            if (pa.Mode == AttackMode.Unit && pa.TargetUnit != null) b.TargetUnitId = UnitRegistry.GetId(pa.TargetUnit);
                            if (pa.Mode == AttackMode.Tile) { b.TargetTile = pa.TargetTile; b.HasTargetTile = true; }
                        }
                        break;
                    case ActionType.Spell:
                        if (a.Index >= 0 && a.Index < u.plannedSpells.Count)
                        {
                            var ps = u.plannedSpells[a.Index];
                            b.SpellId = ps.SpellId;
                            b.Boosts = ps.Boosts; b.WallAct = ps.WallAct; b.WallId = ps.WallId; b.WallDir = ps.WallDir; b.Pieces = ps.Pieces;
                            b.Power = SpellBoosts.Level(ps.Boosts, SpellBoost.Power) > 0;
                            if (ps.TargetUnit != null) b.TargetUnitId = UnitRegistry.GetId(ps.TargetUnit);
                            else { b.TargetTile = ps.TargetTile; b.HasTargetTile = true; }
                            var mv = Unit.SpellMoveDest(ps);
                            if (mv.HasValue) { b.Dest = mv.Value; b.Tiles = Mathf.Max(Mathf.Abs(mv.Value.x - prev.x), Mathf.Abs(mv.Value.y - prev.y)); prev = mv.Value; }
                        }
                        break;
                    case ActionType.Concentrate:
                        b.Amount = u.stats != null ? u.stats.ConcentrateMana : 0;
                        break;
                    case ActionType.Breathe:
                        b.Amount = Mathf.Max(0, T.breatheStamina);
                        break;
                }
                d.Blocks.Add(b);
            }
            d.AssignIds();
            return d;
        }

        /// <summary>DEX da unidade com <paramref name="p"/> no lugar da postura atual (cópia; não mexe na unidade).</summary>
        public static float PlannedDex(Unit u, Posture p)
        {
            if (u == null || u.stats == null) return 1f;
            if (p == u.posture) return u.stats.DEX;
            var s = new AttributeStats { STR = u.stats.STR, VIT = u.stats.VIT, DEX = u.stats.DEX, AGI = u.stats.AGI, INT = u.stats.INT, WIS = u.stats.WIS };
            PostureRules.Apply(s, u.posture, -1);
            PostureRules.Apply(s, p, +1);
            return s.DEX;
        }

        /// <summary>
        /// Espelho de TickRules.Duration(u, a) com a DEX já ajustada pela postura planejada (só magias, Concentrar e
        /// Respirar escalam com DEX; ataque, andar e esperar não). Carregada desconta o que já andou.
        /// </summary>
        public static int DurationWithPosture(Unit u, ScheduledAction a, float dex)
        {
            int full;
            if (a.Carried && a.Type == ActionType.Wait && a.CarriedDuration > 0) full = a.CarriedDuration;
            else if (a.Type == ActionType.Spell || a.Type == ActionType.Concentrate || a.Type == ActionType.Breathe)
            {
                int b = TickRules.BaseTicks(a.Type, a.IsBonus);
                if (a.Type == ActionType.Spell)
                {
                    var s = TickRules.SpellOf(u, a);
                    if (s != null) b = Mathf.Max(1, s.ticksBase);
                }
                full = TickRules.DexShortened(b, dex);
            }
            else full = TickRules.FullDuration(u, a);
            return Mathf.Max(1, full - (a.Carried ? a.CarriedElapsed : 0));
        }
    }
}
