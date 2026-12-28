using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    /// <summary>
    /// Modo exploração (2026-12-27, Marcus): vencida a camada, planejamento e ação acontecem ao mesmo tempo.
    /// Cada jogador anda livre pelo mapa com até duas ações (a que está acontecendo + a próxima), todos juntos, sem timer,
    /// sem iniciativa e sem "Confirmar". Dá para atacar e conjurar como na batalha (ação de mais de 3 ações prende o personagem
    /// até acabar) e há ações só da exploração: abrir o baú, mexer no inventário, falar, interagir com o ambiente e descansar.
    ///
    /// Esta parte executa e desenha. Quem decide a ordem, o destino e se a ação pode acontecer é o host (PlacementSync.Explore);
    /// todas as máquinas executam a mesma ação, com o mesmo destino e alvo, na ordem em que os começos chegam.
    /// </summary>
    public partial class RoundManager
    {
        private bool _exploring;
        /// <summary>O grupo está explorando (Coop, camada vencida).</summary>
        public bool Exploring => _exploring;

        /// <summary>Uma ação que o host mandou começar (igual em toda máquina).</summary>
        public class ExploreRun
        {
            public int Seq;
            public ExploreKind Kind;
            /// <summary>Onde o corpo fica no fim (andar, baú, interagir) ou onde já está (ações paradas).</summary>
            public Vector2Int Dest;
            /// <summary>A andada chega ao destino pedido? (false = parou no meio, o host manda o resto depois)</summary>
            public bool Final;
            /// <summary>Célula mirada (ataque, magia, objeto).</summary>
            public Vector2Int Target;
            /// <summary>Custo em ações (1 ação = <see cref="ExploreRules.ActionSeconds"/>).</summary>
            public int Cost;
            /// <summary>Falar: índice da frase. Magia: incrementos (SpellBoosts).</summary>
            public int Param;
            public string SpellId;
            /// <summary>Cura mirada em outro jogador: a unidade dele (0 = ninguém).</summary>
            public uint Who;
        }

        private readonly Dictionary<uint, Queue<ExploreRun>> _exploreRuns = new Dictionary<uint, Queue<ExploreRun>>();
        private readonly Dictionary<uint, Coroutine> _exploreWalkers = new Dictionary<uint, Coroutine>();
        /// <summary>Destino do último começo que chegou para cada unidade: é onde ela está em toda máquina quando a exploração
        /// acaba (o host para de mandar começos antes de descer, e os RPCs chegam em ordem).</summary>
        private readonly Dictionary<uint, Vector2Int> _exploreLastDest = new Dictionary<uint, Vector2Int>();
        /// <summary>Começos que chegaram antes de esta máquina ver a camada vencida (ela terminou a luta um pouco depois).</summary>
        private readonly List<(uint id, ExploreRun run, ExploreKind wk, Vector2Int wt)> _exploreEarly
            = new List<(uint, ExploreRun, ExploreKind, Vector2Int)>();
        /// <summary>Quem já descansou nesta camada (espelho do host, para a barra).</summary>
        private readonly HashSet<uint> _exploreRested = new HashSet<uint>();

        // Fila da MINHA unidade, para a barra: a ação em curso (execução local) e a próxima (estado do host).
        /// <summary>Magias e golpes da exploração que já começaram e ainda não fizeram efeito.</summary>
        private int _exploreResolving;
        public bool ExploreResolving => _exploreResolving > 0;
        /// <summary>Quem já recebeu a cura do Descansar nesta camada (a rotina daqui ou o aviso do anfitrião, o que vier primeiro).</summary>
        private readonly HashSet<uint> _exploreHealed = new HashSet<uint>();

        /// <summary>Quem está com a mão estendida e para quem.</summary>
        private readonly Dictionary<uint, uint> _exploreHands = new Dictionary<uint, uint>();

        private int _exploreCasting;   // 0 nada, 1 gaveta de magia, 2 mira
        private ExploreRun _myCurrent;
        private float _myCurrentEnds;
        private ExploreKind _myWaitKind;
        private Vector2Int _myWaitTarget;
        private string _exploreNote;
        private float _exploreNoteUntil;

        /// <summary>O que o próximo clique no mapa faz.</summary>
        private enum ExploreAim { Move, Attack, Interact }
        private ExploreAim _exploreAim = ExploreAim.Move;

        private GameObject _chestGo;
        private readonly List<GameObject> _exploreMarks = new List<GameObject>();

        // ── Entrar e sair ──

        /// <summary>Toda máquina, na camada vencida: abre a exploração.</summary>
        private void EnterExplore()
        {
            _exploring = true;
            _myCurrent = null; _myWaitKind = ExploreKind.None; _exploreNote = null;
            _exploreAim = ExploreAim.Move;
            _exploreRested.Clear();
            SpawnChest();
            if (_exploreEarly.Count > 0)
            {
                var early = new List<(uint, ExploreRun, ExploreKind, Vector2Int)>(_exploreEarly);
                _exploreEarly.Clear();
                foreach (var e in early) OnExploreStart(e.Item1, e.Item2, e.Item3, e.Item4);
            }
            RefreshExplore();
        }

        /// <summary>Toda máquina: a exploração acabou (desceu, recuou, fim de jogo ou ressincronia). Para as ações no lugar.</summary>
        private void EndExplore()
        {
            bool was = _exploring;
            _exploring = false;
            foreach (var c in _exploreWalkers.Values) if (c != null) StopCoroutine(c);
            _exploreWalkers.Clear();
            _exploreRuns.Clear(); DropAllHands();
            _exploreResolving = 0; _exploreHealed.Clear();
            foreach (var e in _exploreEarly) _exploreLastDest[e.id] = e.run.Dest;
            _exploreEarly.Clear();
            // Mapa contínuo: o grupo desce de onde está, então todo mundo tem de ficar no MESMO lugar em toda máquina.
            // Uma máquina pode estar no meio de uma ação que a outra já terminou: cada unidade vai direto ao destino do último
            // começo que recebeu (igual em todas). Sem começo nenhum, ela nunca saiu do lugar.
            TeleportToLastDest();
            _exploreLastDest.Clear();
            if (was) foreach (var u in _units) if (u != null && u.BodyMoving) u.TeleportTo(u.anchor);   // corta qualquer andada que sobrou
            _myCurrent = null; _myWaitKind = ExploreKind.None;
            _exploreAim = ExploreAim.Move;
            ActionFx.ClearMarks(_exploreMarks);
            if (_chestGo != null) { Destroy(_chestGo); _chestGo = null; }
            _planner?.EndExploreSpell(); _exploreCasting = 0;
            _hud?.HideExplore();
            if (RuntimeMultiplayerSession.IsHost) PlacementSync.Instance?.ExploreReset();
        }

        /// <summary>Cada unidade vai direto ao destino do último começo que recebeu (igual em toda máquina).</summary>
        private void TeleportToLastDest()
        {
            foreach (var kv in _exploreLastDest)
            {
                var u = UnitRegistry.Get(kv.Key);
                if (u != null && !u.IsDead && (u.anchor != kv.Value || u.BodyMoving)) u.TeleportTo(kv.Value);
            }
        }

        /// <summary>Onde o anfitrião vai deixar cada corpo e quem já descansou: quem voltou de uma queda não viu nenhuma ação começar.</summary>
        private void AdoptExplore(StateSnapshot s)
        {
            for (int i = 0; i < s.exploreUnits.Count && 2 * i + 1 < s.exploreXY.Count; i++)
                _exploreLastDest[s.exploreUnits[i]] = new Vector2Int(s.exploreXY[2 * i], s.exploreXY[2 * i + 1]);
            foreach (var id in s.exploreRested) _exploreRested.Add(id);
        }

        /// <summary>Depois de receber o estado do anfitrião: as ações que estavam no meio foram cortadas; a exploração segue daqui.</summary>
        private void SettleExplore()
        {
            if (!_exploring) return;
            TeleportToLastDest();
            RefreshExplore();
        }

        // ── Chegam do host (PlacementSync.Explore) ──

        /// <summary>O baú da camada chegou.</summary>
        public void OnExploreChest()
        {
            if (!_exploring) return;   // EnterExplore põe o baú quando esta máquina chegar lá
            SpawnChest();
            RefreshExplore();
        }

        /// <summary>Uma ação começa (toda máquina executa, na ordem de chegada).</summary>
        public void OnExploreStart(uint unitId, ExploreRun run, ExploreKind waitKind, Vector2Int waitTarget)
        {
            if (run == null) return;
            if (!_exploring) { _exploreEarly.Add((unitId, run, waitKind, waitTarget)); return; }
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            _exploreLastDest[unitId] = run.Dest;
            if (run.Kind == ExploreKind.Rest) _exploreRested.Add(unitId);
            HandsMove(unitId, run);
            if (!_exploreRuns.TryGetValue(unitId, out var q)) { q = new Queue<ExploreRun>(); _exploreRuns[unitId] = q; }
            q.Enqueue(run);
            if (IsLocalUnit(u)) { _myWaitKind = waitKind; _myWaitTarget = waitTarget; }
            if (!_exploreWalkers.ContainsKey(unitId)) _exploreWalkers[unitId] = StartCoroutine(RunExplore(unitId));
            RefreshExplore();
        }

        /// <summary>A fila oficial mudou (o host guardou ou limpou a próxima ação).</summary>
        public void OnExploreQueue(uint unitId, ExploreKind runKind, ExploreKind waitKind, Vector2Int waitTarget)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || !IsLocalUnit(u)) return;
            _myWaitKind = waitKind; _myWaitTarget = waitTarget;
            RefreshExplore();
        }

        /// <summary>O host recusou uma ordem minha (sem caminho, fora de alcance, preso numa ação longa...).</summary>
        public void OnExploreRefused(uint unitId, string why)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || !IsLocalUnit(u)) return;
            _exploreNote = why; _exploreNoteUntil = Time.unscaledTime + 3f;
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            RefreshExplore();
        }

        // ── Aperto de mão ──

        /// <summary>Esta unidade vai agir: recolhe a mão dela e a de quem a esperava (menos a de quem ela vem cumprimentar).</summary>
        private void HandsMove(uint unitId, ExploreRun run)
        {
            foreach (var u in _units)
            {
                if (u == null || u.Model3D == null || !u.Model3D.Greeting) continue;
                uint id = UnitRegistry.GetId(u);
                bool waits = _exploreHands.TryGetValue(id, out uint to) && to == unitId && !(run.Kind == ExploreKind.Shake && (uint)run.Param == id);
                if (id == unitId || waits) { u.Model3D.DropHand(); _exploreHands.Remove(id); }
            }
        }

        private void DropAllHands() { foreach (var u in _units) if (u != null) u.Model3D?.DropHand(); _exploreHands.Clear(); }

        /// <summary>O anfitrião: <paramref name="unitId"/> estendeu a mão, ou (<paramref name="both"/>) os dois se cumprimentam agora.</summary>
        public void OnExploreHand(uint unitId, uint otherId, bool both)
        {
            var a = UnitRegistry.Get(unitId); var b = UnitRegistry.Get(otherId);
            if (!_exploring || a == null || b == null) return;
            var gold = new Color(0.96f, 0.84f, 0.43f);
            if (!both)
            {
                _exploreHands[unitId] = otherId;
                a.Model3D?.OfferHand(b.Model3D);
                BattleFeedback.Status(a, "Estende a mão", gold);
                _hud.LogAction($"<color=#8f5a0c>◇</color> {a.unitName} estende a mão para {b.unitName}", a);
                if (IsLocalUnit(b)) { _exploreNote = $"{a.unitName} quer apertar a sua mão: use Interagir nele."; _exploreNoteUntil = Time.unscaledTime + UnitModel3D.GreetHold; RefreshExplore(); }
                return;
            }
            _exploreHands.Remove(unitId); _exploreHands.Remove(otherId);
            a.Model3D?.ClaspHands(b.Model3D); b.Model3D?.ClaspHands(a.Model3D);
            _hud.LogAction($"<color=#227446>◆</color> {a.unitName} e {b.unitName} apertam as mãos", a);
            if (IsLocalUnit(a) || IsLocalUnit(b)) { _exploreNote = null; RefreshExplore(); }
            StartCoroutine(ClaspBeat(a, b, gold));
        }

        /// <summary>No toque das mãos: o som e o aviso sobre os dois.</summary>
        private IEnumerator ClaspBeat(Unit a, Unit b, Color gold)
        {
            yield return new WaitForSeconds(UnitModel3D.ClaspAt);
            if (a == null || b == null || a.Model3D == null || !a.Model3D.Clasping) yield break;
            AudioManager.I?.PlayNamed("sfx_block", null, 0.35f);
            BattleFeedback.Status(a, "Aperto de mão!", gold);
        }

        /// <summary>O outro jogador cujo corpo cobre a célula; null se não há.</summary>
        private Unit MateAt(Unit mine, Vector2Int cell)
        {
            foreach (var u in _units)
                if (u != null && u != mine && !u.IsDead && !BeastAI.Controls(u) && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, cell, 1)) return u;
            return null;
        }

        private void AskShake(Unit mine, Unit mate) { SendExploreOrder(mine, ExploreKind.Shake, mate.anchor, (int)UnitRegistry.GetId(mate)); SetAim(ExploreAim.Move); }

        // ── Execução (toda máquina) ──

        /// <summary>Executa as ações de uma unidade, uma depois da outra.</summary>
        private IEnumerator RunExplore(uint unitId)
        {
            while (_exploring && _exploreRuns.TryGetValue(unitId, out var q) && q.Count > 0)
            {
                var r = q.Dequeue();
                var u = UnitRegistry.Get(unitId);
                if (u == null) break;
                bool mine = IsLocalUnit(u);
                if (mine) { _myCurrent = r; _myCurrentEnds = ExploreRules.InPlace(r.Kind) ? Time.time + ExploreRules.ActSeconds(r.Cost) : 0f; RefreshExplore(); }
                if (!u.IsDead)
                {
                    if (!ExploreRules.InPlace(r.Kind) && u.anchor != r.Dest)
                    {
                        yield return WalkExplore(u, r.Dest);
                        if (!_exploring) break;
                    }
                    switch (r.Kind)
                    {
                        case ExploreKind.OpenChest:
                            if (r.Final) { if (mine) OpenChestFromMap(); yield return new WaitForSeconds(ExploreRules.ActionSeconds); }
                            break;
                        case ExploreKind.Interact:
                            if (r.Final) { Examine(u, r.Target); yield return new WaitForSeconds(ExploreRules.ActionSeconds); }
                            break;
                        case ExploreKind.Shake: if (r.Final) yield return new WaitForSeconds(0.15f); break;   // a mão estendida ou o aperto vêm do anfitrião (OnExploreHand)
                        case ExploreKind.Attack: yield return ExploreAttack(u, r); break;
                        case ExploreKind.Spell: yield return ExploreSpell(u, r); break;
                        case ExploreKind.Talk:
                        {
                            string phrase = ExploreRules.Phrase(r.Param);
                            BattleFeedback.Status(u, $"“{phrase}”", new Color(0.96f, 0.91f, 0.76f));
                            _hud.LogAction($"<color=#8f5a0c>»</color> {u.unitName}: {phrase}", u);
                            yield return new WaitForSeconds(ExploreRules.ActionSeconds);
                            break;
                        }
                        case ExploreKind.Inventory:
                            if (mine) { _invTab = 0; _invSel = -1; _invEqSel = -1; ShowInventory(); }
                            yield return new WaitForSeconds(ExploreRules.ActSeconds(r.Cost));
                            break;
                        case ExploreKind.Rest: yield return ExploreRest(u, r, mine); break;
                    }
                }
                if (!_exploring) break;
                if (RuntimeMultiplayerSession.IsHost) PlacementSync.Instance?.HostExploreDone(unitId, r.Seq);
            }
            _exploreWalkers.Remove(unitId);
            var me = UnitRegistry.Get(unitId);
            if (me != null && IsLocalUnit(me)) { _myCurrent = null; RefreshExplore(); }
        }

        private IEnumerator WalkExplore(Unit u, Vector2Int dest)
        {
            var route = _grid != null ? _grid.GetMoveRoute(u.anchor, dest, u.stats.Footprint) : null;
            if (route != null && route.Count > 0)
            {
                var T = Tuning.Get();
                float secs = ExploreRules.WalkSeconds(route.Count, T.walkSecondsPerTile, T.runSecondsPerTile, T.runFromTiles);
                AudioManager.I?.PlayNamed("sfx_step_grass", AudioManager.I.sfxStepGrass);
                yield return u.ExploreWalk(dest, route, secs);
            }
            if (_exploring && u.anchor != dest) u.TeleportTo(dest);   // garante o mesmo lugar em toda máquina
        }

        /// <summary>Ataque com a arma, como na batalha, numa célula. Acerta objetos do mapa; os outros jogadores ficam de fora.</summary>
        private IEnumerator ExploreAttack(Unit u, ExploreRun r)
        {
            var T = Tuning.Get();
            float total = ExploreRules.ActSeconds(r.Cost);
            float impact = Mathf.Min(total, Mathf.Max(0.05f, T.attackAnimDuration) * Mathf.Clamp(T.attackImpactAt, 0.05f, 0.95f));
            StartCoroutine(u.PlayAttackAnim(_grid.AnchorToWorldCenter(r.Target, 1)));
            _exploreResolving++;
            yield return new WaitForSeconds(impact);
            _exploreResolving--;
            var only = new List<Unit> { u };
            var saveLock = AttackResolver.AimLock; var saveGuard = AttackResolver.GuardedFrom;
            AttackResolver.AimLock = null; AttackResolver.GuardedFrom = null;
            string line = null;
            try { line = AttackResolver.ResolveAttack(u, new PlannedAttack { Mode = AttackMode.Tile, TargetTile = r.Target }, only); }
            catch (System.Exception ex) { Debug.LogError($"[Exploração] falha no ataque de {u.unitName}: {ex}"); }
            finally { AttackResolver.AimLock = saveLock; AttackResolver.GuardedFrom = saveGuard; }
            if (!string.IsNullOrEmpty(line)) _hud.LogAction(line, u);
            yield return new WaitForSeconds(Mathf.Max(0f, total - impact));
        }

        /// <summary>Magia, como na batalha: paga Mana/Stamina, mostra o efeito e resolve. Só o mapa e quem conjura entram na conta.</summary>
        private IEnumerator ExploreSpell(Unit u, ExploreRun r)
        {
            float total = ExploreRules.ActSeconds(r.Cost);
            var d = SpellBoosts.Apply(SpellCatalog.Get(r.SpellId), r.Param);
            if (d == null) { yield return new WaitForSeconds(total); yield break; }
            u.currentMana = Mathf.Max(0, u.currentMana - d.ManaPart);
            u.currentStamina = Mathf.Max(0, u.currentStamina - d.StaminaPart);
            bool aimed = PlacementSync.ExploreSpellAimed(d);
            var mate = r.Who != 0 ? UnitRegistry.Get(r.Who) : null; if (mate != null && mate.IsDead) mate = null;
            var sp = new PlannedSpell { SpellId = r.SpellId, Boosts = r.Param, TargetTile = aimed ? r.Target : u.anchor, TargetUnit = mate != null ? mate : aimed ? null : u };
            // Preparo com Compartilhar alcança quem está colado. As outras só o mapa e quem conjura: o corpo de quem anda em outra máquina não está no mesmo lugar.
            var only = new List<Unit> { u }; if (SpellResolver.IsPrep(d.effect)) foreach (var o in _units) if (o != null && o != u && !BeastAI.Controls(o)) only.Add(o);
            try { ActionFx.MarkSpell(_grid, u, sp, only); ActionFx.PlaySpell(u, sp, _grid, only); }
            catch (System.Exception ex) { Debug.LogError($"[Exploração] falha no VISUAL de {r.SpellId}: {ex}"); }
            float windup = Mathf.Min(0.5f, total * 0.5f);
            _exploreResolving++;
            yield return new WaitForSeconds(windup);
            _exploreResolving--;
            List<string> lines;
            bool defer = SpellResolver.DeferPushes;
            SpellResolver.DeferPushes = false;
            try { lines = mate != null ? HealMate(u, mate, sp) : SpellResolver.Resolve(u, sp, only, _grid, _spellField); }
            catch (System.Exception ex)
            {
                Debug.LogError($"[Exploração] falha ao RESOLVER {r.SpellId} de {u.unitName}: {ex}");
                lines = new List<string> { $"<color=#a82c2c>✕</color> {u.unitName}: {d.displayName} falhou (ver LOG)" };
            }
            finally { SpellResolver.DeferPushes = defer; }
            // O destino foi reservado no começo da ação. Se um objeto da reta caiu nesse meio-tempo, o corpo iria além dele: fica no reservado.
            if (PlacementSync.ExploreSpellMoves(d) && u.anchor != r.Dest) u.TeleportTo(r.Dest);
            foreach (var line in lines) _hud.LogAction(line, u);
            if (!u.BodyMoving) u.SnapToAnchor();   // Dash e Passo do vento mudam o lugar do corpo
            _hud.RefreshUnitInfo();
            yield return new WaitForSeconds(Mathf.Max(0f, total - windup));
        }

        /// <summary>Cura em outro jogador: vale inteira, porque o anfitrião já conferiu o alcance no começo da ação. Pela posição, cada máquina daria um valor.</summary>
        private List<string> HealMate(Unit u, Unit mate, PlannedSpell sp)
        {
            int before = mate.currentHP; mate.currentHP = Mathf.Min(mate.stats.MaxHP, before + SpellResolver.AmountFor(u, sp));
            mate.burningTicks = 0; mate.soakedRounds = 0;
            BattleFeedback.Status(mate, $"+{mate.currentHP - before}", new Color(0.50f, 0.79f, 0.48f));
            return new List<string> { $"<color=#227446>✚</color> {u.unitName}: {sp.Def.displayName} cura {mate.currentHP - before} de {mate.unitName}" };
        }

        /// <summary>Descansar ("8 horas"): o personagem fica parado, recupera vida, Mana e Stamina e soma os pontos de nível.</summary>
        private IEnumerator ExploreRest(Unit u, ExploreRun r, bool mine)
        {
            BattleFeedback.Status(u, "Descansando…", new Color(0.62f, 0.78f, 0.95f));
            _hud.LogAction($"<color=#227446>☾</color> {u.unitName} descansa ({ExploreRules.RestHours} horas)", u);
            yield return new WaitForSeconds(ExploreRules.ActSeconds(r.Cost));
            if (_exploring) FinishRest(u, mine);
        }

        /// <summary>O anfitrião terminou o descanso desta unidade: vale também para quem teve a rotina cortada por uma ressincronia.</summary>
        public void OnExploreRested(uint unitId)
        {
            var u = _exploring ? UnitRegistry.Get(unitId) : null;
            if (u != null) FinishRest(u, IsLocalUnit(u));
        }

        private void FinishRest(Unit u, bool mine)
        {
            if (u.IsDead || !_exploreHealed.Add(UnitRegistry.GetId(u))) return;
            u.currentHP = u.stats.MaxHP;
            u.currentMana = u.stats.MaxMana;
            u.currentStamina = u.stats.MaxStamina;
            BattleFeedback.Status(u, "Descansado", new Color(0.50f, 0.79f, 0.48f));
            _hud.RefreshUnitInfo();
            if (mine)
            {
                if (LevelPointsFree() > 0) ShowRestMenu();
                else _hud.Log("<color=#227446>☾</color> Vida, Mana e Stamina cheias. Sem pontos novos para somar.");
            }
            RefreshExplore();
        }

        /// <summary>Interagir com o ambiente: por enquanto, examina o objeto (o nome dele aparece para todos).</summary>
        private void Examine(Unit u, Vector2Int cell)
        {
            string id = _grid != null ? _grid.ObjectIdAt(cell.x, cell.y) ?? "" : "";
            var def = PropCatalog.Get(id);
            string label = def != null && !string.IsNullOrEmpty(def.label) ? def.label : "Objeto";
            string the = def != null && !string.IsNullOrEmpty(def.theLabel) ? def.theLabel : "o objeto";
            BattleFeedback.Status(u, $"Examina: {label}", new Color(0.85f, 0.80f, 0.66f));
            _hud.LogAction($"<color=#8f5a0c>◇</color> {u.unitName} examina {the}", u);
        }

        /// <summary>Pontos de nível ainda por somar no personagem do perfil desta máquina.</summary>
        private static int LevelPointsFree()
        {
            var p = PlayerProfile.Selected;
            return p == null ? 0 : Mathf.Max(0, PlayerProfile.BudgetFor(p) - PlayerProfile.Points(p));
        }

        // ── Entrada do jogador ──

        /// <summary>Chamado no Update enquanto o grupo explora: o clique no mapa faz o que a mira escolhida pede.</summary>
        private void ExploreUpdate()
        {
            var ps = PlacementSync.Instance;
            var mine = LocalPlayerUnit();
            if (_exploreNote != null && Time.unscaledTime >= _exploreNoteUntil) { _exploreNote = null; RefreshExplore(); }
            if (_myCurrent != null && _myCurrentEnds > 0f && Time.frameCount % 15 == 0) RefreshExplore();   // contagem da ação parada
            if (ps == null || mine == null) return;

            var kb = Keyboard.current;
            if (kb != null && kb.iKey.wasPressedThisFrame) { ToggleInventory(); return; }
            if (kb != null && !SandboxLauncher.MenuOpen)
                for (int n = 0; n < 6; n++)
                    if (kb[Key.Digit1 + n].wasPressedThisFrame || kb[Key.Numpad1 + n].wasPressedThisFrame) { _hud.PressExplore(n); return; }
            // Gaveta ou mira abriu ou fechou: a barra acende o botão e troca a dica. A mira cuida do próprio clique (PlanningController.Explore).
            int casting = _planner == null ? 0 : _planner.ExploreAiming ? 2 : _planner.ExploreCasting ? 1 : 0;
            if (casting != _exploreCasting) { _exploreCasting = casting; RefreshExplore(); }
            if (_planner != null && _planner.ExploreTookClick) return;
            if (casting == 1 && PointerInput.BackThisFrame) { _planner.EndExploreSpell(); return; }
            if (PointerInput.BackThisFrame && _exploreAim != ExploreAim.Move) { SetAim(ExploreAim.Move); return; }
            if (mine.IsDead || SandboxLauncher.MenuOpen) return;
            if (_cam == null || _grid == null || !PointerInput.Available) return;

            if (PointerInput.RightClickThisFrame && !PointerOverUI())
            {
                if (_exploreAim != ExploreAim.Move) SetAim(ExploreAim.Move);
                else if (_myWaitKind != ExploreKind.None) SendExploreOrder(mine, ExploreKind.None, Vector2Int.zero);
                return;
            }
            if (!PointerInput.ClickThisFrame || PointerOverUI()) return;   // o inventário de lado e a barra pegam os próprios cliques
            if (_exploreAim == ExploreAim.Move && UnitUnderMouse() != null) return;   // clique numa unidade = ver a ficha

            if (_exploreAim == ExploreAim.Interact)
            {   // o corpo em pé cobre células atrás dele: vale quem foi clicado, não o chão por baixo do cursor
                var over = UnitUnderMouse();
                if (over != null && over != mine && !over.IsDead && !BeastAI.Controls(over)) { AskShake(mine, over); return; }
            }

            var screen = PointerInput.Position;
            bool chestHit = ps.ExploreHasChest && _chestGo != null && Physics.Raycast(_cam.ScreenPointToRay(screen), out var hit, 1000f)
                            && hit.collider != null && hit.collider.gameObject == _chestGo;
            if (!_grid.ScreenToGround(_cam, screen, out var world) && !chestHit) return;
            var at = _grid.WorldToCellContinuous(world);
            var cell = new Vector2Int(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y));
            ExploreClick(mine, cell, chestHit);
        }

        /// <summary>Um clique na célula <paramref name="cell"/> do mapa: faz o que a mira escolhida pede.</summary>
        private void ExploreClick(Unit mine, Vector2Int cell, bool chestHit)
        {
            var ps = PlacementSync.Instance;
            switch (_exploreAim)
            {
                case ExploreAim.Attack:
                    SendExploreOrder(mine, ExploreKind.Attack, cell);
                    SetAim(ExploreAim.Move);
                    return;
                case ExploreAim.Interact:
                    var mate = MateAt(mine, cell);
                    if (mate != null) { AskShake(mine, mate); return; }
                    if (chestHit || (ps.ExploreHasChest && ps.ExploreLayer == Layer && ExploreRules.IsChestClick(cell, ps.ExploreChest))) SendExploreOrder(mine, ExploreKind.OpenChest, ps.ExploreChest);
                    else SendExploreOrder(mine, ExploreKind.Interact, ObjectNear(cell));
                    SetAim(ExploreAim.Move);
                    return;
            }
            if (chestHit || (ps.ExploreHasChest && ps.ExploreLayer == Layer && ExploreRules.IsChestClick(cell, ps.ExploreChest)))
                SendExploreOrder(mine, ExploreKind.OpenChest, ps.ExploreChest);
            else
                SendExploreOrder(mine, ExploreKind.Walk, ExploreRules.CenteredAnchor(cell, mine.stats.Footprint));
        }

        /// <summary>A célula com objeto mais perto do clique (o modelo fica em pé sobre as células: o chão apontado pode ser atrás dele).</summary>
        private Vector2Int ObjectNear(Vector2Int cell)
        {
            var hit = ExploreRules.Nearest(cell, 3, c => _grid.ObjectIdAt(c.x, c.y) != null);
            return hit ?? cell;
        }

        private void SendExploreOrder(Unit mine, ExploreKind kind, Vector2Int target, int param = 0, string spellId = null, uint who = 0)
        {
            var ps = PlacementSync.Instance;
            if (ps == null || mine == null) return;
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            ps.ExploreOrderServerRpc(UnitRegistry.GetId(mine), Layer, (int)kind, target.x, target.y, param, spellId ?? "", who);
        }

        private void SetAim(ExploreAim aim)
        {
            _exploreAim = aim;
            if (aim != ExploreAim.Move) _planner?.EndExploreSpell();
            RefreshExplore();
        }

        /// <summary>Inventário: abrir é uma ação da fila (o personagem para 1 ação para mexer na mochila); fechar é na hora.</summary>
        private void ToggleInventory()
        {
            if (_invVisible) { CloseInventoryToMap(); return; }
            var mine = LocalPlayerUnit();
            if (mine == null || mine.IsDead) { _invTab = 0; _invSel = -1; _invEqSel = -1; ShowInventory(); return; }   // caído: só olha
            SendExploreOrder(mine, ExploreKind.Inventory, mine.anchor);
        }

        /// <summary>Fecha o inventário e volta ao mapa.</summary>
        private void CloseInventoryToMap()
        {
            _invVisible = false; _lootView = LootView.Closed;
            _hud.HideInventory();
            RefreshExplore();
        }

        /// <summary>Cheguei do lado do baú: abre o inventário na aba do baú do grupo.</summary>
        private void OpenChestFromMap()
        {
            _invTab = 1; _invSel = -1; _invEqSel = -1;
            ShowInventory();
        }

        /// <summary>Magia: a gaveta e a mira do combate; o que sair delas vira uma ordem da exploração.</summary>
        private void ToggleExploreMagic(Unit mine)
        {
            if (_planner == null) return;
            if (_exploreAim != ExploreAim.Move) SetAim(ExploreAim.Move);
            _hud.HideReactionMenu(); _hud.OnExploreNote = NoteExplore;
            _planner.ToggleExploreSpell(mine, ps =>
            {
                uint who = ps.Def != null && ps.Def.effect == SpellEffect.Heal && ps.TargetUnit != null && ps.TargetUnit != mine ? UnitRegistry.GetId(ps.TargetUnit) : 0;
                SendExploreOrder(mine, ExploreKind.Spell, ps.TargetTile, ps.Boosts, ps.SpellId, who);
            }, d => PlacementSync.ExploreSpellAllowed(d) ? null : "não vale na exploração");
            RefreshExplore();
        }

        private void NoteExplore(string text) { _exploreNote = text; _exploreNoteUntil = Time.unscaledTime + 3f; RefreshExplore(); }

        private void ShowExplorePhrases(Unit mine)
        {
            var opts = new List<(string, System.Action)>();
            for (int i = 0; i < ExploreRules.Phrases.Length; i++)
            {
                int idx = i;
                opts.Add(($"“{ExploreRules.Phrases[i]}”", () => { _hud.HideReactionMenu(); SendExploreOrder(mine, ExploreKind.Talk, mine.anchor, idx); }));
            }
            opts.Add(("Cancelar", () => _hud.HideReactionMenu()));
            _hud.ShowChoiceTitled("FALAR", "A frase aparece sobre o seu personagem para todo o grupo.", opts.ToArray());
        }

        // ── Desenho ──

        private string ExploreRunLabel(ExploreRun r)
        {
            switch (r.Kind)
            {
                case ExploreKind.Walk: return "Andar";
                case ExploreKind.OpenChest: return "Abrir o baú";
                case ExploreKind.Interact: return "Interagir";
                case ExploreKind.Spell: { var d = SpellCatalog.Get(r.SpellId); return d != null ? d.displayName : "Magia"; }
                default: return ExploreRules.Label(r.Kind);
            }
        }

        /// <summary>Redesenha a barra da exploração e as marcas de destino da minha unidade.</summary>
        private void RefreshExplore()
        {
            if (!_exploring || _hud == null) return;
            var ps = PlacementSync.Instance;
            var mine = LocalPlayerUnit();
            RefreshExploreMarks(mine);
            if (ps == null || mine == null) { _hud.HideExplore(); return; }   // quem só assiste fica com o aviso de espera

            _shownClock = DayNight.Label(DayNight.ShownHour);
            var v = new BattleHUD.ExploreView { Clock = _shownClock };
            uint myId = UnitRegistry.GetId(mine);
            int free = LevelPointsFree();
            bool rested = _exploreRested.Contains(myId), alive = !mine.IsDead;
            bool locked = _myCurrent != null && _myCurrentEnds > 0f && ExploreRules.Locks(_myCurrent.Cost);
            if (_myCurrent != null)
            {
                v.Now = ExploreRunLabel(_myCurrent); v.NowIcon = ExploreIcon(_myCurrent.Kind);
                if (_myCurrentEnds > 0f) v.NowLeft = $"faltam {Mathf.Max(0f, _myCurrentEnds - Time.time):0} s";
                else if (!_myCurrent.Final && _myWaitKind == ExploreKind.None) v.NowLeft = "até o destino";
            }
            if (locked) v.NextNote = "presa até acabar";
            else if (_myWaitKind != ExploreKind.None)
            {
                v.Next = ExploreRules.Label(_myWaitKind); v.NextIcon = ExploreIcon(_myWaitKind);
                v.ClearNext = () => SendExploreOrder(mine, ExploreKind.None, Vector2Int.zero);
            }

            // Uma linha só: o aviso do momento, a mira armada ou como jogar.
            if (!alive) { v.Hint = "Você caiu. Volta de pé no próximo node; enquanto isso, vote com o grupo."; v.Warn = true; }
            else if (!string.IsNullOrEmpty(_exploreNote)) { v.Hint = _exploreNote; v.Warn = true; }
            else if (_planner != null && _planner.ExploreAiming) { v.Hint = $"{_planner.ExploreSpellName}: escolha o alvo na área marcada"; v.Cancel = () => { _planner.EndExploreSpell(); RefreshExplore(); }; }
            else if (_exploreAim != ExploreAim.Move)
            {
                v.Hint = _exploreAim == ExploreAim.Attack ? "Atacar: clique no alvo"
                       : "Interagir: baú, outro jogador, árvore ou pedra";
                v.Cancel = () => SetAim(ExploreAim.Move);
            }
            else if (_myWaitKind != ExploreKind.None && !locked) v.Hint = PointerInput.IsMobile ? "Um toque novo troca a próxima ação." : "Um clique novo troca a próxima ação. O botão direito limpa.";
            else v.Hint = PointerInput.IsMobile ? "Toque no chão para andar ou no baú para abrir." : "Clique no chão para andar ou no baú para abrir.";

            if (alive && free > 0) v.Points = $"★ {free} ponto{(free == 1 ? "" : "s")}{(rested ? " para somar" : ": descanse para somar")}";
            // À noite as próximas feras são mais fortes (orçamento × DayNight.BeastMult): o grupo decide sabendo disso.
            if (NightExtra() is int extra) v.Danger = $"Próximas feras {extra}% mais fortes";

            void Slot(string name, string icon, bool on, bool enabled, System.Action act, string badge = null) => v.Buttons.Add(new BattleHUD.InvButton
                { Label = name, Icon = icon, Key = (v.Buttons.Count + 1).ToString(), Badge = badge, On = on, Enabled = enabled, Act = act });
            Slot("Atacar", "act_attack", _exploreAim == ExploreAim.Attack, alive, () => SetAim(_exploreAim == ExploreAim.Attack ? ExploreAim.Move : ExploreAim.Attack));
            Slot("Magia", "act_spell", _planner != null && _planner.ExploreCasting, alive, () => ToggleExploreMagic(mine));
            Slot("Interagir", "act_hand", _exploreAim == ExploreAim.Interact, alive, () => SetAim(_exploreAim == ExploreAim.Interact ? ExploreAim.Move : ExploreAim.Interact));
            Slot("Falar", "act_talk", false, alive, () => ShowExplorePhrases(mine));
            Slot("Descansar", "moon", false, alive && !rested, () => SendExploreOrder(mine, ExploreKind.Rest, mine.anchor), rested ? "feito" : $"{ExploreRules.RestHours:0} h");
            Slot("Inventário", "act_bag", _invVisible, true, ToggleInventory, PointerInput.IsMobile ? null : "I");

            FillDescentVote(ps, myId, v.Descent);
            var voters = ps.DescentVoters();
            if (voters.Count > 1)
                foreach (var id in voters)
                {
                    var u = UnitRegistry.Get(id); ps.DescentVotes.TryGetValue(id, out var c); string name = u != null ? u.unitName : "?";
                    if (c == PlacementSync.DescentChoice.None) v.Missing.Add(name);
                    if (id != myId) v.Votes.Add((name, c == PlacementSync.DescentChoice.None ? null : DescentName(c)));
                }
            _hud.ShowExplore(v);
        }

        private static string ExploreIcon(ExploreKind k)
        {
            switch (k)
            {
                case ExploreKind.Attack: return "act_attack";
                case ExploreKind.Spell: return "act_spell";
                case ExploreKind.Interact: case ExploreKind.OpenChest: case ExploreKind.Shake: return "act_hand";
                case ExploreKind.Talk: return "act_talk";
                case ExploreKind.Rest: return "moon";
                case ExploreKind.Inventory: return "act_bag";
                default: return "act_move";
            }
        }

        /// <summary>Quanto as feras do próximo node vêm mais fortes por causa da hora, em %; null de dia.</summary>
        private static int? NightExtra()
        {
            int phase = DayNight.Current; if (phase == DayNight.Day) return null;
            return Mathf.RoundToInt((DayNight.BeastMult(phase) - 1f) * 100f);
        }

        /// <summary>Marcas no chão: onde a minha unidade vai parar agora e onde fica a próxima andada.</summary>
        private void RefreshExploreMarks(Unit mine)
        {
            ActionFx.ClearMarks(_exploreMarks);
            if (mine == null || mine.IsDead || _grid == null) return;
            int fp = mine.stats.Footprint;
            if (_myCurrent != null && !ExploreRules.InPlace(_myCurrent.Kind) && _myCurrent.Dest != mine.anchor)
                _exploreMarks.AddRange(ActionFx.HoldMarks(_grid, GridManager.FootprintCellsOf(_myCurrent.Dest, fp), new Color(0.95f, 0.71f, 0.27f, 0.38f)));
            if (_myWaitKind == ExploreKind.Walk)
                _exploreMarks.AddRange(ActionFx.HoldMarks(_grid, GridManager.FootprintCellsOf(_myWaitTarget, fp), new Color(0.95f, 0.71f, 0.27f, 0.18f)));
        }

        /// <summary>Votação de descer/acampar/recuar: os botões e a linha de quem escolheu o quê (inventário e barra).</summary>
        private string FillDescentVote(PlacementSync ps, uint id, List<BattleHUD.InvButton> descent)
        {
            ps.DescentVotes.TryGetValue(id, out var myChoice);
            var pending = ps.DescentPending();
            float restH = ExploreRules.RestHours, after = DayNight.Wrap(DayNight.Hour + restH);
            string status;
            if (myChoice == PlacementSync.DescentChoice.None)
                status = $"Node {Layer} vencido · {DayNight.Label(DayNight.Hour)}. Escolha o próximo passo do grupo.";
            else
            {
                var parts = new List<string>();
                foreach (var kv in ps.DescentVotes) { var vu = UnitRegistry.Get(kv.Key); parts.Add($"{(vu != null ? vu.unitName : "?")}: {DescentName(kv.Value)}"); }
                var names = new List<string>(); foreach (var pu in pending) names.Add(pu.unitName);
                status = $"<b>Votação</b> · {string.Join(" · ", parts)}" + (names.Count > 0 ? $"\nAguardando: {string.Join(", ", names)}" : "");
            }
            void Vote(PlacementSync.DescentChoice c) => ps.DescentVoteServerRpc(id, Layer, (int)c);
            descent.Add(new BattleHUD.InvButton { Label = "Recuar", Cls = "bh-inv-btn--back", On = myChoice == PlacementSync.DescentChoice.Retreat, Act = () => Vote(PlacementSync.DescentChoice.Retreat) });
            // O descanso do GRUPO (cura todos, levanta os caídos e o tempo passa) virou "Acampar": o "Descansar" da barra é de cada um.
            if (!_restedThisLayer)
                descent.Add(new BattleHUD.InvButton { Label = "Acampar", Small = $"{restH:0} h, até {DayNight.Clock(after)}", On = myChoice == PlacementSync.DescentChoice.Rest, Act = () => Vote(PlacementSync.DescentChoice.Rest) });
            if (NightExtra() is int extra)
                status += $"\n<color=#9fb4ff>{DayNight.Icon(DayNight.Current)} {DayNight.NameAt(DayNight.Hour)}: as feras do próximo node vêm {extra}% mais fortes.</color>";
            descent.Add(new BattleHUD.InvButton { Label = "Avançar", Small = "para o próximo node", Cls = "bh-inv-btn--go", On = myChoice == PlacementSync.DescentChoice.Descend, Act = () => Vote(PlacementSync.DescentChoice.Descend) });
            return status;
        }

        /// <summary>Baú de madeira simples (primitivas), preso à célula lógica para acompanhar o giro da vista.</summary>
        private void SpawnChest()
        {
            var ps = PlacementSync.Instance;
            if (_chestGo != null || ps == null || !ps.ExploreHasChest || ps.ExploreLayer != Layer || _grid == null) return;
            var a = ps.ExploreChest;
            int cf = ExploreRules.ChestFootprint;
            var c0 = _grid.AnchorToWorldCenter(a, 1);
            var ex = _grid.AnchorToWorldCenter(a + Vector2Int.right, 1) - c0;
            ex.y = 0f;
            float cell = Mathf.Max(0.05f, ex.magnitude);
            float w = cell * cf * 0.85f;   // o modelo tem 1 de largura, 0,87 de altura e 0,78 de fundo, apoiado na base

            var root = new GameObject("BauDoGrupo");
            var model = World3D.Spawn("TreasureChest", root.transform);   // Pangea/Textured: escurece com o dia e a noite
            if (model != null) model.transform.localScale = Vector3.one * w;
            var col = root.AddComponent<BoxCollider>();   // o clique acerta o baú inteiro
            col.center = new Vector3(0f, w * 0.44f, 0f);
            col.size = new Vector3(w * 1.05f, w * 0.9f, w * 0.85f);
            // Trinco para o lado de baixo da tela. O Q/E gira o mapa, não a câmera, então a direção é fixa no mundo.
            root.transform.rotation = Quaternion.LookRotation(new Vector3(-_grid.HalfW, 0f, -_grid.HalfH), Vector3.up);
            GridAnchored.Attach(root, a, cf);
            _chestGo = root;
        }
    }
}
