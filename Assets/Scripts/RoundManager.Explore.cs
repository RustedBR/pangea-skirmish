using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    /// <summary>
    /// Pós-batalha em tempo real (2026-12-27, Marcus): vencida a camada, planejamento e ação acontecem ao mesmo tempo.
    /// Cada jogador anda livre pelo mapa com até duas ações (a que está acontecendo + a próxima), todos juntos, sem timer,
    /// sem iniciativa e sem "Confirmar". O baú do grupo aparece no mapa; o inventário e a votação de descer ficam numa barra.
    ///
    /// Esta parte executa e desenha. Quem decide a ordem e o destino de cada ação é o host (PlacementSync.Explore);
    /// todas as máquinas andam a mesma unidade até o mesmo destino, na ordem em que os começos chegam.
    /// </summary>
    public partial class RoundManager
    {
        private bool _exploring;
        /// <summary>O grupo está no pós-batalha andando livre (Coop, camada vencida).</summary>
        public bool Exploring => _exploring;

        private class ExploreRun { public int Seq; public ExploreKind Kind; public Vector2Int Dest; public bool Final; }
        private readonly Dictionary<uint, Queue<ExploreRun>> _exploreRuns = new Dictionary<uint, Queue<ExploreRun>>();
        private readonly Dictionary<uint, Coroutine> _exploreWalkers = new Dictionary<uint, Coroutine>();
        /// <summary>Destino do último começo que chegou para cada unidade: é onde ela está em toda máquina quando o pós-batalha
        /// acaba (o host para de mandar começos antes de descer, e os RPCs chegam em ordem).</summary>
        private readonly Dictionary<uint, Vector2Int> _exploreLastDest = new Dictionary<uint, Vector2Int>();
        /// <summary>Começos que chegaram antes de esta máquina ver a camada vencida (ela terminou a luta um pouco depois).</summary>
        private readonly List<(uint id, int seq, ExploreKind kind, Vector2Int dest, bool final, ExploreKind wk, Vector2Int wt)> _exploreEarly
            = new List<(uint, int, ExploreKind, Vector2Int, bool, ExploreKind, Vector2Int)>();

        // Fila da MINHA unidade, para a barra: a ação em curso (execução local) e a próxima (estado do host).
        private ExploreRun _myCurrent;
        private ExploreKind _myWaitKind;
        private Vector2Int _myWaitTarget;
        private string _exploreNote;
        private float _exploreNoteUntil;

        private GameObject _chestGo;
        private readonly List<GameObject> _exploreMarks = new List<GameObject>();

        // ── Entrar e sair ──

        /// <summary>Toda máquina, na camada vencida: abre o pós-batalha.</summary>
        private void EnterExplore()
        {
            _exploring = true;
            _myCurrent = null; _myWaitKind = ExploreKind.None; _exploreNote = null;
            SpawnChest();
            if (_exploreEarly.Count > 0)
            {
                var early = new List<(uint, int, ExploreKind, Vector2Int, bool, ExploreKind, Vector2Int)>(_exploreEarly);
                _exploreEarly.Clear();
                foreach (var e in early) OnExploreStart(e.Item1, e.Item2, e.Item3, e.Item4, e.Item5, e.Item6, e.Item7);
            }
            RefreshExplore();
        }

        /// <summary>Toda máquina: o pós-batalha acabou (desceu, recuou, fim de jogo ou ressincronia). Para as andadas no lugar.</summary>
        private void EndExplore()
        {
            bool was = _exploring;
            _exploring = false;
            foreach (var c in _exploreWalkers.Values) if (c != null) StopCoroutine(c);
            _exploreWalkers.Clear();
            _exploreRuns.Clear();
            foreach (var e in _exploreEarly) _exploreLastDest[e.id] = e.dest;
            _exploreEarly.Clear();
            // Mapa contínuo (PR 139): o grupo desce de onde está, então todo mundo tem de ficar no MESMO lugar em toda máquina.
            // Uma máquina pode estar no meio de uma andada que a outra já terminou: cada unidade vai direto ao destino do último
            // começo que recebeu (igual em todas). Sem começo nenhum, ela nunca saiu do lugar.
            foreach (var kv in _exploreLastDest)
            {
                var u = UnitRegistry.Get(kv.Key);
                if (u != null && !u.IsDead && (u.anchor != kv.Value || u.BodyMoving)) u.TeleportTo(kv.Value);
            }
            _exploreLastDest.Clear();
            if (was) foreach (var u in _units) if (u != null && u.BodyMoving) u.TeleportTo(u.anchor);   // corta qualquer andada que sobrou
            _myCurrent = null; _myWaitKind = ExploreKind.None;
            ActionFx.ClearMarks(_exploreMarks);
            if (_chestGo != null) { Destroy(_chestGo); _chestGo = null; }
            _hud?.HideExplore();
            if (RuntimeMultiplayerSession.IsHost) PlacementSync.Instance?.ExploreReset();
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
        public void OnExploreStart(uint unitId, int seq, ExploreKind kind, Vector2Int dest, bool final, ExploreKind waitKind, Vector2Int waitTarget)
        {
            if (!_exploring) { _exploreEarly.Add((unitId, seq, kind, dest, final, waitKind, waitTarget)); return; }
            var u = UnitRegistry.Get(unitId);
            if (u == null) return;
            _exploreLastDest[unitId] = dest;
            if (!_exploreRuns.TryGetValue(unitId, out var q)) { q = new Queue<ExploreRun>(); _exploreRuns[unitId] = q; }
            q.Enqueue(new ExploreRun { Seq = seq, Kind = kind, Dest = dest, Final = final });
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

        /// <summary>O host recusou uma ordem minha (sem caminho, lugar tomado...).</summary>
        public void OnExploreRefused(uint unitId, string why)
        {
            var u = UnitRegistry.Get(unitId);
            if (u == null || !IsLocalUnit(u)) return;
            _exploreNote = why; _exploreNoteUntil = Time.unscaledTime + 3f;
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            RefreshExplore();
        }

        /// <summary>Anda as ações de uma unidade, uma depois da outra.</summary>
        private IEnumerator RunExplore(uint unitId)
        {
            while (_exploring && _exploreRuns.TryGetValue(unitId, out var q) && q.Count > 0)
            {
                var r = q.Dequeue();
                var u = UnitRegistry.Get(unitId);
                if (u == null) break;
                bool mine = IsLocalUnit(u);
                if (mine) { _myCurrent = r; RefreshExplore(); }
                if (!u.IsDead && u.anchor != r.Dest)
                {
                    var route = _grid != null ? _grid.GetMoveRoute(u.anchor, r.Dest, u.stats.Footprint) : null;
                    if (route != null && route.Count > 0)
                    {
                        var T = Tuning.Get();
                        float secs = ExploreRules.WalkSeconds(route.Count, T.walkSecondsPerTile, T.runSecondsPerTile, T.runFromTiles);
                        AudioManager.I?.PlayNamed("sfx_step_grass", AudioManager.I.sfxStepGrass);
                        yield return u.ExploreWalk(r.Dest, route, secs);
                    }
                    if (!_exploring) break;
                    if (u.anchor != r.Dest) u.TeleportTo(r.Dest);   // garante o mesmo lugar em toda máquina
                }
                if (!_exploring) break;
                if (mine && r.Kind == ExploreKind.OpenChest && r.Final && !u.IsDead) OpenChestFromMap();
                if (RuntimeMultiplayerSession.IsHost) PlacementSync.Instance?.HostExploreDone(unitId, r.Seq);
            }
            _exploreWalkers.Remove(unitId);
            var me = UnitRegistry.Get(unitId);
            if (me != null && IsLocalUnit(me)) { _myCurrent = null; RefreshExplore(); }
        }

        // ── Entrada do jogador ──

        /// <summary>Chamado no Update enquanto o grupo explora: clique no chão = andar, clique no baú = abrir.</summary>
        private void ExploreUpdate()
        {
            var ps = PlacementSync.Instance;
            var mine = LocalPlayerUnit();
            if (_exploreNote != null && Time.unscaledTime >= _exploreNoteUntil) { _exploreNote = null; RefreshExplore(); }
            if (ps == null || mine == null) return;

            var kb = Keyboard.current;
            if (kb != null && kb.iKey.wasPressedThisFrame && !_rollsVisible) { ToggleInventory(); return; }
            if (mine.IsDead || _rollsVisible || _invVisible || SandboxLauncher.MenuOpen) return;   // painel aberto: o clique é dele
            if (_cam == null || _grid == null || !PointerInput.Available) return;

            if (PointerInput.RightClickThisFrame && !PointerOverUI())
            {
                if (_myWaitKind != ExploreKind.None) SendExploreOrder(mine, ExploreKind.None, Vector2Int.zero);
                return;
            }
            if (!PointerInput.ClickThisFrame || PointerOverUI()) return;
            if (UnitUnderMouse() != null) return;   // clique numa unidade = ver a ficha (HandleInspectClick)

            var screen = PointerInput.Position;
            if (ps.ExploreHasChest && _chestGo != null && Physics.Raycast(_cam.ScreenPointToRay(screen), out var hit, 1000f)
                && hit.collider != null && hit.collider.gameObject == _chestGo)
            { SendExploreOrder(mine, ExploreKind.OpenChest, ps.ExploreChest); return; }

            if (!_grid.ScreenToGround(_cam, screen, out var world)) return;
            var at = _grid.WorldToCellContinuous(world);
            var cell = new Vector2Int(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y));
            if (ps.ExploreHasChest && ps.ExploreLayer == Layer && ExploreRules.IsChestClick(cell, ps.ExploreChest))
                SendExploreOrder(mine, ExploreKind.OpenChest, ps.ExploreChest);
            else
                SendExploreOrder(mine, ExploreKind.Walk, ExploreRules.CenteredAnchor(cell, mine.stats.Footprint));
        }

        private void SendExploreOrder(Unit mine, ExploreKind kind, Vector2Int target)
        {
            var ps = PlacementSync.Instance;
            if (ps == null || mine == null) return;
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            ps.ExploreOrderServerRpc(UnitRegistry.GetId(mine), Layer, (int)kind, target.x, target.y);
        }

        private void ToggleInventory()
        {
            if (_invVisible) { CloseInventoryToMap(); return; }
            _invTab = 0; _invSel = -1; _invEqSel = -1;
            ShowInventory();
        }

        /// <summary>Fecha o inventário e volta a andar pelo mapa.</summary>
        private void CloseInventoryToMap()
        {
            _invVisible = false; _lootView = LootView.Closed;
            _hud.HideInventory();
            RefreshExplore();
        }

        /// <summary>Cheguei do lado do baú: abre o inventário na aba do baú do grupo.</summary>
        private void OpenChestFromMap()
        {
            if (_rollsVisible) return;   // a votação do baú está aberta: ela vem antes
            _invTab = 1; _invSel = -1; _invEqSel = -1;
            ShowInventory();
        }

        // ── Desenho ──

        /// <summary>Redesenha a barra do pós-batalha e as marcas de destino da minha unidade.</summary>
        private void RefreshExplore()
        {
            if (!_exploring || _hud == null) return;
            var ps = PlacementSync.Instance;
            var mine = LocalPlayerUnit();
            RefreshExploreMarks(mine);
            if (ps == null || mine == null) { _hud.HideExplore(); return; }   // quem só assiste fica com o aviso de espera

            int t = DayNight.Current;
            var v = new BattleHUD.ExploreView
            {
                Title = $"Camada {Layer} vencida · {DayNight.Icon(t)} {DayNight.Name(t)} · explorem juntos",
            };
            if (mine.IsDead) v.Queue = "<color=#e89a7a>Você caiu.</color> Volta de pé na próxima camada; enquanto isso, vote com o grupo.";
            else
            {
                string first = _myCurrent == null ? "parado"
                    : (_myCurrent.Kind == ExploreKind.OpenChest ? "▶ indo ao baú" : "▶ andando")
                      + (!_myCurrent.Final && _myWaitKind == ExploreKind.None ? " (continua até o destino)" : "");
                string second = _myWaitKind == ExploreKind.None ? "livre" : ExploreRules.Label(_myWaitKind);
                v.Queue = $"<b>1.</b> {first}   <b>2.</b> {second}";
                if (!string.IsNullOrEmpty(_exploreNote)) v.Queue += $"   <color=#e89a7a>{_exploreNote}</color>";
                v.Hint = PointerInput.IsMobile
                    ? "Toque no chão para andar e no baú para abrir. Até duas ações: a que está acontecendo e a próxima."
                    : "Clique no chão para andar e no baú para abrir. Até duas ações: a que está acontecendo e a próxima; um clique novo troca a próxima, o botão direito a limpa.";
                v.Buttons.Add(new BattleHUD.InvButton
                {
                    Label = "Limpar a próxima", Enabled = _myWaitKind != ExploreKind.None,
                    Act = () => SendExploreOrder(mine, ExploreKind.None, Vector2Int.zero),
                });
            }
            v.Buttons.Add(new BattleHUD.InvButton { Label = _invVisible ? "Fechar inventário (I)" : "Inventário (I)", On = _invVisible, Act = ToggleInventory });
            v.Status = FillDescentVote(ps, UnitRegistry.GetId(mine), v.Descent);
            _hud.ShowExplore(v);
        }

        /// <summary>Marcas no chão: onde a minha unidade vai parar agora e onde fica a próxima ação.</summary>
        private void RefreshExploreMarks(Unit mine)
        {
            ActionFx.ClearMarks(_exploreMarks);
            if (mine == null || mine.IsDead || _grid == null) return;
            int fp = mine.stats.Footprint;
            if (_myCurrent != null && _myCurrent.Dest != mine.anchor)
                _exploreMarks.AddRange(ActionFx.HoldMarks(_grid, GridManager.FootprintCellsOf(_myCurrent.Dest, fp), new Color(0.95f, 0.71f, 0.27f, 0.38f)));
            if (_myWaitKind == ExploreKind.Walk)
                _exploreMarks.AddRange(ActionFx.HoldMarks(_grid, GridManager.FootprintCellsOf(_myWaitTarget, fp), new Color(0.95f, 0.71f, 0.27f, 0.18f)));
        }

        /// <summary>Votação de descer/descansar/recuar: os botões e a linha de quem escolheu o quê (inventário e barra).</summary>
        private string FillDescentVote(PlacementSync ps, uint id, List<BattleHUD.InvButton> descent)
        {
            ps.DescentVotes.TryGetValue(id, out var myChoice);
            var pending = ps.DescentPending();
            int t = DayNight.Current, next = (t + 1) % 3;
            string status;
            if (myChoice == PlacementSync.DescentChoice.None)
                status = $"Camada {Layer} vencida · {DayNight.Icon(t)} {DayNight.Name(t)}. Escolha o próximo passo do grupo.";
            else
            {
                var parts = new List<string>();
                foreach (var kv in ps.DescentVotes) { var vu = UnitRegistry.Get(kv.Key); parts.Add($"{(vu != null ? vu.unitName : "?")}: {DescentName(kv.Value)}"); }
                var names = new List<string>(); foreach (var pu in pending) names.Add(pu.unitName);
                status = $"<b>Votação</b> · {string.Join(" · ", parts)}" + (names.Count > 0 ? $"\nAguardando: {string.Join(", ", names)}" : "");
            }
            void Vote(PlacementSync.DescentChoice c) => ps.DescentVoteServerRpc(id, Layer, (int)c);
            descent.Add(new BattleHUD.InvButton { Label = "Recuar", Cls = "bh-inv-btn--back", On = myChoice == PlacementSync.DescentChoice.Retreat, Act = () => Vote(PlacementSync.DescentChoice.Retreat) });
            if (!_restedThisLayer)
                descent.Add(new BattleHUD.InvButton { Label = $"Descansar ({DayNight.Name(next).ToLower()})", On = myChoice == PlacementSync.DescentChoice.Rest, Act = () => Vote(PlacementSync.DescentChoice.Rest) });
            descent.Add(new BattleHUD.InvButton { Label = $"Descer para a camada {Layer + 1}", Cls = "bh-inv-btn--go", On = myChoice == PlacementSync.DescentChoice.Descend, Act = () => Vote(PlacementSync.DescentChoice.Descend) });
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
            var ey = _grid.AnchorToWorldCenter(a + Vector2Int.up, 1) - c0;
            ex.y = 0f; ey.y = 0f;
            float cell = Mathf.Max(0.05f, ex.magnitude);
            float w = cell * cf * 0.8f;
            var wood = new Color32(0x6b, 0x42, 0x1e, 255);
            var dark = new Color32(0x4a, 0x2c, 0x12, 255);
            var gold = new Color32(0xc9, 0xa4, 0x5c, 255);

            var root = new GameObject("BauDoGrupo");
            ChestPart(root, new Vector3(0f, w * 0.30f, 0f), new Vector3(w, w * 0.60f, w * 0.70f), wood);            // corpo
            ChestPart(root, new Vector3(0f, w * 0.69f, 0f), new Vector3(w * 1.04f, w * 0.18f, w * 0.74f), dark);    // tampa
            ChestPart(root, new Vector3(0f, w * 0.46f, 0f), new Vector3(w * 1.06f, w * 0.07f, w * 0.76f), gold);    // faixa
            ChestPart(root, new Vector3(0f, w * 0.50f, -w * 0.39f), new Vector3(w * 0.14f, w * 0.18f, w * 0.04f), gold);   // fecho
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, w * 0.4f, 0f);
            col.size = new Vector3(w * 1.1f, w * 0.85f, w * 0.8f);
            if (ey.sqrMagnitude > 1e-6f) root.transform.rotation = Quaternion.LookRotation(-ey.normalized, Vector3.up);   // frente virada para a câmera
            GridAnchored.Attach(root, a, cf);
            _chestGo = root;
        }

        private static void ChestPart(GameObject parent, Vector3 pos, Vector3 size, Color color)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var c = g.GetComponent<Collider>(); if (c != null) Destroy(c);   // o clique acerta o colisor do baú inteiro
            g.transform.SetParent(parent.transform, false);
            g.transform.localPosition = pos;
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = MaterialFactory.LitColored(color);
        }
    }
}
