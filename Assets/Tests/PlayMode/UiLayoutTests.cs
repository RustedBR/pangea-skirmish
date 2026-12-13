using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using PangeaSkirmish.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

/// <summary>
/// Escala, encaixe, espaçamento e contraste das telas (2026-11-14), na escala do PC e na do celular.
/// Atenção especial aos menus da esquerda (escolhas, reação, grade de ações) e à tela de magias.
/// </summary>
public class UiLayoutTests
{
    private static readonly Vector2Int Pc = new Vector2Int(1920, 1080), Phone = MobileHUD.MobileReference;
    private PanelSettings _panel; private Vector2Int _keepRes;

    [SetUp] public void SetUp() { _panel = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource); _keepRes = _panel.referenceResolution; }
    [TearDown] public void TearDown() { PangeaScreen.ForceMobileClass = false; _panel.referenceResolution = _keepRes; Battlefield.Clean(); RuntimeMultiplayerSession.IsMultiplayer = false; }

    /// <summary>Troca a resolução de referência e marca a classe "pg-mobile" na variante celular, como no aparelho.</summary>
    private void SetRes(Vector2Int res) { _panel.referenceResolution = res; PangeaScreen.ForceMobileClass = res == Phone; }

    private static IEnumerator Settle() { for (int i = 0; i < 4; i++) yield return null; }

    private static void Report(List<string> bad)
    {
        foreach (var b in bad) Debug.Log("[UiAudit] " + b);
        Assert.IsEmpty(bad, $"{bad.Count} problema(s) de UI:\n" + string.Join("\n", bad.GetRange(0, Mathf.Min(25, bad.Count))));
    }

    private IEnumerator Menus(Vector2Int res, List<string> bad)
    {
        SetRes(res);
        string tag = res == Pc ? "PC" : "celular";
        foreach (var make in new System.Func<PangeaScreen>[]
                 {
                     () => PangeaScreen.Spawn<MainMenuScreen>("MainMenuScreen"),
                     () => PangeaScreen.Spawn<ProfileScreen>("ProfileScreen"),
                     () => PangeaScreen.Spawn<CharCreationHUD>("CharCreationHUD"),
                     () => PangeaScreen.Spawn<QuickPickScreen>("QuickPickScreen"),
                 })
        {
            var s = make();
            yield return Settle();
            if (s is QuickPickScreen pick) { pick.Show(); yield return Settle(); }
            bad.AddRange(UiAudit.Run(s.GetComponent<UIDocument>().rootVisualElement, $"{s.GetType().Name}/{tag}"));
            Object.Destroy(s.gameObject);
            yield return null;
        }
    }

    [UnityTest]
    public IEnumerator Menus_FitAndRead()
    {
        LogAssert.ignoreFailingMessages = true;
        Battlefield.Clean(); yield return null;
        var bad = new List<string>();
        yield return Menus(Pc, bad);
        yield return Menus(Phone, bad);
        Report(bad);
    }

    private IEnumerator Battle(Vector2Int res, List<string> bad)
    {
        SetRes(res);
        string tag = res == Pc ? "PC" : "celular";
        var b = new Battlefield(); yield return b.Build();
        var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        b.Add("Fera", Team.Enemy, new Vector2Int(12, 8), "Claws", 1);
        var planner = new GameObject("Planner").AddComponent<PlanningController>();
        planner.Setup(b.Grid, b.Cam, b.Units); planner.SetHUD(b.Hud); planner.Begin(hero);
        b.Hud.ShowUnitInfo(hero);
        b.Hud.SetActionBarVisible(true, hero);
        b.Hud.SetSpellMenuUnit(hero);
        yield return Settle();
        var root = b.Hud.GetComponent<UIDocument>().rootVisualElement;
        bad.AddRange(UiAudit.Run(root, $"Batalha/{tag}"));

        // Menu de escolha à esquerda (reação, incremento, itens do grupo usam o mesmo).
        b.Hud.ShowChoiceTitled("REAGIR", "Escudeiro pode reagir (Stamina 5).\nSe o tempo acabar: Bloquear",
            ("Esquivar\nanda até 2 tiles para fora do golpe · 2 Stamina", () => { }),
            ("Bloquear\nsegura 6 de dano; se absorver tudo, empurra o atacante 3 células · 1 Stamina", () => { }),
            ("Não reagir", () => { }));
        yield return Settle();
        bad.AddRange(UiAudit.Run(root, $"Batalha+escolha/{tag}"));
        b.Hud.HideReactionMenu();

        // Tela de magias.
        b.Hud.ToggleSpellMenu();
        yield return Settle();
        bad.AddRange(UiAudit.Run(root, $"Batalha+magias/{tag}"));
        b.Hud.ToggleSpellMenu();
        planner.End();
        Object.Destroy(planner.gameObject);
        Battlefield.Clean();
        yield return null;
    }

    /// <summary>2026-12-04 (feedback: "não consigo mais enxergar as barras de tick"): a barra de ticks tem altura de
    /// verdade, fica dentro da tela e mostra a fileira do jogador, no PC e no celular.</summary>
    [UnityTest]
    public IEnumerator TickBar_IsVisibleAndInsideTheScreen()
    {
        LogAssert.ignoreFailingMessages = true;
        var problems = new List<string>();
        foreach (var res in new[] { Pc, Phone })
        {
            SetRes(res);
            var b = new Battlefield(); yield return b.Build();
            var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
            b.Add("Fera", Team.Enemy, new Vector2Int(12, 8), "Claws", 1);
            var planner = new GameObject("Planner").AddComponent<PlanningController>();
            planner.Setup(b.Grid, b.Cam, b.Units); planner.SetHUD(b.Hud); planner.Begin(hero);
            b.Hud.SetActionBarVisible(true, hero);
            // A barra só se monta quando a fila chega (é o que a rodada faz a cada tick).
            b.Hud.UpdateTimeline(0, b.Units, u => u.team == Team.Player);
            // A reconstrução é agendada no painel: espera o layout assentar (a barra cresce de baixo para cima).
            for (int i = 0; i < 12; i++) yield return null;
            var root = b.Hud.GetComponent<UIDocument>().rootVisualElement;
            string tag = res == Pc ? "PC" : "celular";
            var bar = root.Q<VisualElement>("ticks-bar");
            if (bar == null) { problems.Add($"[{tag}] barra de ticks não existe"); }
            else
            {
                if (bar.resolvedStyle.display == DisplayStyle.None) problems.Add($"[{tag}] barra de ticks escondida");
                if (bar.resolvedStyle.height < 20f) problems.Add($"[{tag}] barra de ticks sem altura ({bar.resolvedStyle.height:0})");
                var wb = bar.worldBound; var pb = root.worldBound;
                if (wb.yMin < pb.yMin - 1f || wb.yMax > pb.yMax + 1f || wb.xMin < pb.xMin - 1f || wb.xMax > pb.xMax + 1f)
                    problems.Add($"[{tag}] barra de ticks fora da tela: {wb} em {pb}; pai {bar.parent?.name} {bar.parent?.worldBound} bottom={bar.resolvedStyle.bottom} top={bar.resolvedStyle.top} pos={bar.resolvedStyle.position}");
            }
            planner.End();
            Object.Destroy(planner.gameObject);
            Battlefield.Clean();
            yield return null;
        }
        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    /// <summary>
    /// Placa de vida no container (2026-12-05): compacta sem o mouse (sem números, status só com ícone e ticks);
    /// aberta com a unidade selecionada (mais larga, números de vida/barreiras, Mana e nomes dos status).
    /// </summary>
    [UnityTest]
    public IEnumerator UnitPlate_CompactAndOpen_ShowBarriersAndStatus()
    {
        LogAssert.ignoreFailingMessages = true;
        SetRes(Pc);
        var b = new Battlefield(); yield return b.Build();
        var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(10, 10), "IronSword", 0);
        b.Add("Fera", Team.Enemy, new Vector2Int(14, 12), "Claws", 1);
        hero.currentHP = Mathf.Max(1, hero.stats.MaxHP - 2);
        hero.physBarrier = 4; hero.magicBarrier = 3;
        hero.burningTicks = 3; hero.perfectDodges = 2; hero.perfectTicks = 8; hero.curveReady = true;
        hero.queue.Add(new QueuedAction { Type = ActionType.Attack, Duration = 2, Elapsed = 0 });
        // a câmera do campo de teste não enquadra ninguém: aponta para o Escudeiro
        b.Cam.transform.position = hero.HeadWorld + new Vector3(0f, 4f, -9f);
        b.Cam.transform.LookAt(hero.HeadWorld);
        for (int i = 0; i < 6; i++) yield return null;

        var root = b.Hud.GetComponent<UIDocument>().rootVisualElement;
        VisualElement Plate()
        {
            foreach (var p in root.Query<VisualElement>(className: "up-plate").ToList())
                if (p.Q<Label>(className: "up-name")?.text == "Escudeiro") return p;
            return null;
        }
        var plate = Plate();
        Assert.IsNotNull(plate, "placa do Escudeiro");
        Assert.AreEqual(2, plate.Query<VisualElement>(className: "up-seg").Where(s => s.resolvedStyle.display == DisplayStyle.Flex).ToList().Count, "barreira física e mágica na barra");
        var chips = plate.Query<VisualElement>(className: "up-chip").Where(c => c.resolvedStyle.display == DisplayStyle.Flex).ToList();
        Assert.AreEqual(3, chips.Count, "Queimando, Esquiva perfeita e Teleguiado");
        Assert.AreEqual(DisplayStyle.None, plate.Q(className: "up-hptext").resolvedStyle.display, "compacta: sem números na vida");
        Assert.AreEqual(DisplayStyle.None, chips[0].Q<Label>(className: "up-chipname").resolvedStyle.display, "compacta: status sem nome");
        Assert.AreEqual("3", chips[0].Q<Label>(className: "up-chipval").text, "compacta: só os ticks que faltam");
        Assert.AreEqual("1/2", plate.Q<Label>(className: "up-acttext").text, "compacta: ação com o tick");
        float compactW = plate.worldBound.width;
        ScreenCapture.CaptureScreenshot("Temp/plate_compact.png");
        yield return null; yield return null;

        hero.SetSelected(true);
        for (int i = 0; i < 6; i++) yield return null;
        Assert.IsTrue(plate.ClassListContains("up-plate--open"), "selecionada: placa aberta");
        Assert.Greater(plate.worldBound.width, compactW + 20f, "aberta é mais larga");
        Assert.AreEqual(DisplayStyle.Flex, plate.Q(className: "up-hptext").resolvedStyle.display, "aberta: números na vida");
        Assert.AreEqual("Atacar · ação 1/2", plate.Q<Label>(className: "up-acttext").text, "aberta: nome da ação e tick");
        Assert.AreEqual("Esquiva perfeita", chips[1].Q<Label>(className: "up-chipname").text);
        Assert.AreEqual("×2 · 8t", chips[1].Q<Label>(className: "up-chipval").text);
        var wb = plate.worldBound; var pb = root.worldBound;
        Assert.IsTrue(wb.xMin >= pb.xMin && wb.xMax <= pb.xMax && wb.yMin >= pb.yMin && wb.yMax <= pb.yMax, $"placa dentro da tela: {wb} em {pb}");
        ScreenCapture.CaptureScreenshot("Temp/plate_open.png");
        yield return null; yield return null;
        hero.queue.Clear();
    }

    /// <summary>
    /// Reação na barra de ticks (2026-12-05): o bloco surge por cima da fileira, desce e empurra o resto 1 tick;
    /// o contorno de onde as ações estavam aparece e some.
    /// </summary>
    [UnityTest]
    public IEnumerator TickBar_Reaction_RisesThenPushesTheQueue()
    {
        LogAssert.ignoreFailingMessages = true;
        SetRes(Pc);
        var b = new Battlefield(); yield return b.Build();
        var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        b.Add("Fera", Team.Enemy, new Vector2Int(12, 8), "Claws", 1);
        hero.queue.Add(new QueuedAction { Type = ActionType.Attack, Duration = 2 });
        hero.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1 });
        b.Hud.TimelinePlanning = false;
        b.Hud.UpdateTimeline(0, b.Units, u => u == hero);
        for (int i = 0; i < 6; i++) yield return null;
        var root = b.Hud.GetComponent<UIDocument>().rootVisualElement;
        var bar = root.Q<VisualElement>("ticks-bar");
        Assert.IsNull(bar.Q<VisualElement>("react-card"), "sem reação, sem animação");

        hero.ReactionPushQueue();
        Assert.IsTrue(hero.queue[0].IsReaction, "a reação entrou na frente da fila");
        int pushedAt = hero.queue[0].PushedAtTick;
        Assert.GreaterOrEqual(pushedAt, 0, "a reação marca o tick do empurrão");
        int R = Mathf.Max(1, Tuning.Get().ticksPerRound);
        int tl = pushedAt - (pushedAt % R) + 1;   // resolvendo o 2º tick do round em que a reação aconteceu
        if (tl < pushedAt) tl = pushedAt;
        b.Hud.UpdateTimeline(tl, b.Units, u => u == hero);
        for (int i = 0; i < 4; i++) yield return null;
        var card = bar.Q<VisualElement>("react-card");
        Assert.IsNotNull(card, "o bloco da reação aparece");
        yield return new WaitForSecondsRealtime(0.25f);
        var track = card.parent;
        Assert.Less(card.worldBound.yMax, track.worldBound.yMin + 2f, $"surge por cima da fileira: {card.worldBound} sobre {track.worldBound}");
        ScreenCapture.CaptureScreenshot("Temp/react_hover.png");

        // Refazer a barra no meio não recomeça a animação.
        b.Hud.UpdateTimeline(tl, b.Units, u => u == hero);
        yield return new WaitForSecondsRealtime(0.4f);
        ScreenCapture.CaptureScreenshot("Temp/react_slide.png");
        yield return new WaitForSecondsRealtime(0.15f);
        yield return new WaitForSecondsRealtime(1.8f);
        card = bar.Q<VisualElement>("react-card");
        Assert.AreEqual(DisplayStyle.None, card.resolvedStyle.display, "pousou: a cópia some e fica o bloco da fileira");
        Assert.AreEqual(0f, bar.Q<VisualElement>("react-spacer").resolvedStyle.flexGrow, 0.01f, "o espaço do fim fechou");
        ScreenCapture.CaptureScreenshot("Temp/react_done.png");
        yield return null;
    }

    /// <summary>
    /// gh-pages (2026-12-05): o "−" dos botões da sala não aparecia — a fonte do WebGL não tem o glifo e a sala,
    /// criada depois da cena, ficava sem o TextIcons (que troca o símbolo pelo ícone).
    /// </summary>
    [UnityTest]
    public IEnumerator RoomScreen_MinusButtons_UseTheIcon()
    {
        LogAssert.ignoreFailingMessages = true;
        var room = PangeaScreen.Spawn<RoomHUD>("RoomHUD");
        for (int i = 0; i < 8; i++) yield return null;
        var root = room.GetComponent<UIDocument>().rootVisualElement;
        foreach (var n in new[] { "btn-max-minus", "btn-plan-minus" })
        {
            var b = root.Q<Button>(n);
            Assert.IsNotNull(b, n);
            StringAssert.Contains("<sprite", b.text, $"{n}: o \"−\" vira o ícone (a fonte do WebGL não tem o glifo)");
        }
        Object.Destroy(room.gameObject);
        yield return null;
    }

    /// <summary>2026-12-05: "Voltar à partida" só aparece com sessão guardada de cliente e dentro de 5 minutos.</summary>
    [UnityTest]
    public IEnumerator MainMenu_ResumeButton_ShowsOnlyWithRecentClientSession()
    {
        LogAssert.ignoreFailingMessages = true;
        RuntimeMultiplayerSession.ClearPendingSession();
        var menu = PangeaScreen.Spawn<MainMenuScreen>("MainMenu");
        for (int i = 0; i < 6; i++) yield return null;
        var root = menu.GetComponent<UIDocument>().rootVisualElement;
        var box = root.Q<VisualElement>("resume-box");
        Assert.IsNotNull(box, "o botão existe no menu");
        Assert.IsFalse(box.ClassListContains("main-menu__resume-box--on"), "sem sessão guardada ele fica escondido");
        RuntimeMultiplayerSession.SavePendingSession("ABC123", "lobby-id", wasHost: false);
        yield return new WaitForSeconds(0.8f);
        Assert.IsTrue(box.ClassListContains("main-menu__resume-box--on"), "com sessão recente de cliente ele aparece");
        RuntimeMultiplayerSession.SavePendingSession("ABC123", "lobby-id", wasHost: true);
        yield return new WaitForSeconds(0.8f);
        Assert.IsFalse(box.ClassListContains("main-menu__resume-box--on"), "host não retoma");
        RuntimeMultiplayerSession.ClearPendingSession();
        Object.Destroy(menu.gameObject);
        yield return null;
    }

    // ── Visão arcana ao vivo (2026-12-06): fileiras de rascunho na barra de ticks ──

    private static PlanDraft FakeDraft(Unit u, int rev, params (ActionType t, int ticks, string spell, int destX)[] blocks)
    {
        var d = new PlanDraft
        {
            UnitId = UnitRegistry.GetId(u), RoundNum = 1, Rev = rev,
            Source = BeastAI.Controls(u) ? DraftSource.AiThinking : DraftSource.HumanDraft,
            ConfidencePct = 70, Posture = Posture.Aggressive,
        };
        foreach (var b in blocks)
            d.Blocks.Add(new DraftBlock
            {
                Type = b.t, Ticks = b.ticks, SpellId = b.spell, Dest = new Vector2Int(b.destX, 0), Tiles = 1,
                Boosts = b.t == ActionType.Spell ? SpellBoosts.WithLevel(0, SpellBoost.Power, 1) : 0,
            });
        d.AssignIds();
        return d;
    }

    private static Unit SmartBeast(Battlefield b, string name, int x)
    {
        var u = b.Add(name, Team.Enemy, new Vector2Int(x, 12), "Claws", BeastAI.TeamId);
        u.ownerId = BeastAI.OwnerId; u.aiTier = 2;
        return u;
    }

    private static float Left(VisualElement e) => e.worldBound.xMin;

    /// <summary>Soma dos flex-grow e das larguras dos blocos que ocupam a faixa (sem os absolutos: fantasmas, cabeça...).</summary>
    private static (float grow, float width) Sums(VisualElement track)
    {
        float g = 0f, w = 0f;
        foreach (var ch in track.Children())
        {
            if (ch.resolvedStyle.position == Position.Absolute || ch.resolvedStyle.display == DisplayStyle.None) continue;
            g += ch.resolvedStyle.flexGrow; w += ch.layout.width;
        }
        return (g, w);
    }

    /// <summary>
    /// 3 feras com rascunhos falsos (PC e celular): a barra fica na tela, a borda esquerda das faixas bate com a da
    /// régua (coluna de nome em %), a SUA fileira fica embaixo, a troca mantém a soma dos blocos = colunas no meio da
    /// animação e os fantasmas somem depois de visionDraftSwapSeconds.
    /// </summary>
    [UnityTest]
    public IEnumerator TickBar_DraftRows_StayOnScreen_AlignAndSwapCleanly()
    {
        LogAssert.ignoreFailingMessages = true;
        var problems = new List<string>();
        var T = Tuning.Get();
        foreach (var res in new[] { Pc, Phone })
        {
            SetRes(res);
            string tag = res == Pc ? "PC" : "celular";
            var b = new Battlefield(); yield return b.Build();
            var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
            var beasts = new[] { SmartBeast(b, "Fera A", 12), SmartBeast(b, "Fera B", 15), SmartBeast(b, "Fera C", 18) };
            hero.foresightPlans = 1;   // Visão arcana no planejamento
            var planner = new GameObject("Planner").AddComponent<PlanningController>();
            planner.Setup(b.Grid, b.Cam, b.Units); planner.SetHUD(b.Hud); planner.Begin(hero);
            b.Hud.SetActionBarVisible(true, hero);
            b.Hud.ClearDraftPlans();
            b.Hud.TimelinePlanning = true;
            b.Hud.UpdateTimeline(0, b.Units, u => u == hero);
            for (int i = 0; i < 8; i++) yield return null;
            var root = b.Hud.GetComponent<UIDocument>().rootVisualElement;
            var bar = root.Q<VisualElement>("ticks-bar");
            var rows = root.Q<VisualElement>("ticks-rows");
            int placeholders = rows.Query<VisualElement>(className: "bh-draft-row").ToList().Count;
            if (placeholders != 3) problems.Add($"[{tag}] placeholders no começo do planejamento: {placeholders} (esperado 3)");

            foreach (var be in beasts)
                b.Hud.SetDraftPlan(be, FakeDraft(be, 1, (ActionType.Spell, 2, "Ember", 0), (ActionType.Attack, 1, null, 0), (ActionType.Move, 1, null, 3)));
            for (int i = 0; i < 8; i++) yield return null;

            var wb = bar.worldBound; var pb = root.worldBound;
            if (wb.yMin < pb.yMin - 1f || wb.yMax > pb.yMax + 1f || wb.xMin < pb.xMin - 1f || wb.xMax > pb.xMax + 1f)
                problems.Add($"[{tag}] barra com rascunhos fora da tela: {wb} em {pb}");
            var ruler = bar.Q<VisualElement>("ticks-ruler-track");
            var tracks = rows.Query<VisualElement>("tick-track").ToList();
            if (tracks.Count != 4) problems.Add($"[{tag}] fileiras: {tracks.Count} (esperado 3 feras + a sua)");
            foreach (var tr in tracks)
                if (Mathf.Abs(Left(tr) - Left(ruler)) > 1f) problems.Add($"[{tag}] faixa começa em {Left(tr):0.0}, régua em {Left(ruler):0.0}");
            var lastRow = rows.Query<VisualElement>("tick-row").ToList();
            var lastName = lastRow.Count > 0 ? lastRow[lastRow.Count - 1].Q<Label>("tick-unit-name") : null;
            if (lastName == null || !lastName.text.Contains("Escudeiro")) problems.Add($"[{tag}] a fileira do plano não ficou embaixo ({lastName?.text})");
            if (bar.Query<VisualElement>("draft-block").ToList().Count < 9) problems.Add($"[{tag}] blocos de rascunho faltando");

            // Troca: magia trocada no mesmo lugar (crossfade), ataque removido, andada mantida, Concentrar novo.
            var a = beasts[0];
            yield return new WaitForSecondsRealtime(0.2f);
            b.Hud.SetDraftPlan(a, FakeDraft(a, 2, (ActionType.Spell, 2, "Explosion", 0), (ActionType.Move, 1, null, 3), (ActionType.Concentrate, 2, null, 0)));
            yield return null;
            if (bar.Query<VisualElement>("draft-ghost").ToList().Count == 0) problems.Add($"[{tag}] troca sem fantasma");
            yield return null; yield return null;
            yield return new WaitForSecondsRealtime(Mathf.Max(0.03f, T.tickBarPushAnimSeconds * 0.4f));
            VisualElement aTrack = null;
            foreach (var r in rows.Query<VisualElement>("tick-row").ToList())
                if (r.Q<Label>("tick-unit-name")?.text.Contains("Fera A") == true) aTrack = r.Q<VisualElement>("tick-track");
            if (aTrack == null) problems.Add($"[{tag}] fileira da Fera A sumiu");
            else
            {
                int cols = Mathf.Max(1, T.ticksPerRound) + Mathf.Clamp(T.tickBarNextRoundTicks, 0, Mathf.Max(1, T.ticksPerRound));
                var (g, w) = Sums(aTrack);
                if (Mathf.Abs(g - cols) > 0.3f) problems.Add($"[{tag}] no meio da troca a soma dos blocos é {g:0.00} (colunas {cols})");
                if (Mathf.Abs(w - aTrack.contentRect.width) > 2f) problems.Add($"[{tag}] no meio da troca as larguras somam {w:0.0} de {aTrack.contentRect.width:0.0}");
            }
            yield return new WaitForSecondsRealtime(Mathf.Max(T.visionDraftSwapSeconds, T.tickBarPushAnimSeconds) + 0.35f);
            int left = bar.Query<VisualElement>("draft-ghost").ToList().Count;
            if (left > 0) problems.Add($"[{tag}] {left} fantasma(s) ainda na barra depois da troca");
            if (aTrack != null)
            {
                var (g2, _) = Sums(aTrack);
                int cols = Mathf.Max(1, T.ticksPerRound) + Mathf.Clamp(T.tickBarNextRoundTicks, 0, Mathf.Max(1, T.ticksPerRound));
                if (Mathf.Abs(g2 - cols) > 0.05f) problems.Add($"[{tag}] depois da troca a soma dos blocos é {g2:0.00} (colunas {cols})");
            }
            ScreenCapture.CaptureScreenshot($"Temp/drafts_{tag}.png");
            yield return null;
            planner.End();
            Object.Destroy(planner.gameObject);
            Battlefield.Clean();
            yield return null;
        }
        Assert.IsEmpty(problems, string.Join("\n", problems));
    }

    /// <summary>Coop com aliados visíveis: quem tem Visão arcana vê a fileira de rascunho do colega; quem não tem, não.</summary>
    [UnityTest]
    public IEnumerator TickBar_DraftRow_AllyOnlyWithVision()
    {
        LogAssert.ignoreFailingMessages = true;
        SetRes(Pc);
        Assert.IsTrue(Tuning.Get().tickBarShowAllies, "o teste supõe aliados visíveis (padrão)");
        foreach (bool vision in new[] { true, false })
        {
            var b = new Battlefield(); yield return b.Build();
            var hero = b.Add("Escudeiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
            var mate = b.Add("Colega", Team.Player, new Vector2Int(8, 6), "IronSword", 0);
            hero.foresightPlans = vision ? 1 : 0;
            b.Hud.SetActionBarVisible(true, hero);
            b.Hud.ClearDraftPlans();
            b.Hud.TimelinePlanning = true;
            b.Hud.UpdateTimeline(0, b.Units, u => u == hero);
            b.Hud.SetDraftPlan(mate, FakeDraft(mate, 1, (ActionType.Move, 1, null, 9), (ActionType.Attack, 1, null, 0)));
            for (int i = 0; i < 8; i++) yield return null;
            var rows = b.Hud.GetComponent<UIDocument>().rootVisualElement.Q<VisualElement>("ticks-rows");
            bool seen = false;
            foreach (var r in rows.Query<VisualElement>(className: "bh-draft-row").ToList())
                if (r.Q<Label>("tick-unit-name")?.text.Contains("Colega") == true) seen = true;
            Assert.AreEqual(vision, seen, vision ? "com Visão arcana a fileira do colega aparece" : "sem Visão arcana não aparece");
            Battlefield.Clean();
            yield return null;
        }
    }

    [UnityTest]
    public IEnumerator BattleHud_FitsAndReads_IncludingLeftMenus()
    {
        LogAssert.ignoreFailingMessages = true;
        var bad = new List<string>();
        yield return Battle(Pc, bad);
        yield return Battle(Phone, bad);
        Report(bad);
    }

    /// <summary>
    /// Menu de magias radial (2026-11-29): cada montagem de elementos do catálogo é alcançável no círculo (1 ou 2
    /// elementos) e mostra uma magia; e a caixa de informações tem tamanho fixo (trocar de magia não move o painel).
    /// </summary>
    [UnityTest]
    public IEnumerator SpellMenu_RadialReachesEverySpell_AndFixedInfoBox()
    {
        LogAssert.ignoreFailingMessages = true;
        var b = new Battlefield(); yield return b.Build();
        var hero = b.Add("Maga", Team.Player, new Vector2Int(6, 6), "ArcaneStaff", 0);
        b.Hud.SetSpellMenuUnit(hero);
        b.Hud.ToggleSpellMenu();
        yield return Settle();
        var menu = b.Hud.GetComponent<UIDocument>().rootVisualElement.Q<VisualElement>("spell-menu");
        Assert.IsNotNull(menu);
        Assert.AreEqual(6, menu.Query<Button>(className: "bh-sr-el").ToList().Count, "os 6 elementos estão no círculo");
        var title = menu.Q<Label>(className: "bh-sr-title");
        float top = menu.worldBound.yMin, height = menu.worldBound.height;
        var seen = new HashSet<string>();
        foreach (var sp in SpellCatalog.All())
        {
            var key = string.Join("+", System.Array.ConvertAll(sp.elements, e => e.ToString()));
            if (!seen.Add(key)) continue;   // montagens repetidas (técnicas físicas) caem na mesma escolha do círculo
            // limpa a seleção e escolhe os elementos da montagem
            foreach (var btn in menu.Query<Button>(className: "bh-sr-el--on").ToList()) Click(btn);
            foreach (var e in sp.elements) Click(menu.Q<Button>("spell-el-" + e));
            yield return Settle();
            Assert.IsFalse(string.IsNullOrEmpty(title.text) || title.text.StartsWith("Escolha"), $"montagem {key} não mostra magia");
            Assert.AreNotEqual("Combinação sem magia", menu.Q<Label>(className: "bh-sr-disk-text").text, $"montagem {key} sem magia");
            Assert.AreEqual(top, menu.worldBound.yMin, 0.5f, "trocar de magia não move o painel");
            Assert.AreEqual(height, menu.worldBound.height, 0.5f, "trocar de magia não muda o tamanho do painel");
        }
    }

    private static void Click(Button btn)
    {
        using (var e = NavigationSubmitEvent.GetPooled()) { e.target = btn; btn.SendEvent(e); }
    }

    [UnityTest]
    public IEnumerator ScreenPoint_MapsToPanel_WithYFlip()
    {
        LogAssert.ignoreFailingMessages = true;
        Battlefield.Clean(); yield return null;
        var s = PangeaScreen.Spawn<MainMenuScreen>("MainMenuScreen");
        yield return Settle();
        var root = s.GetComponent<UIDocument>().rootVisualElement;
        var btn = root.Q<Button>("btn-options");
        var c = btn.worldBound.center;
        float k = Screen.width / root.panel.visualTree.layout.width;
        var px = new Vector2(c.x * k, Screen.height - c.y * k);
        Assert.Less(Vector2.Distance(c, UIHelper.ScreenToPanel(root.panel, px)), 2f);
        Assert.IsTrue(UIHelper.IsPositionOverClickableUI(px));
        Object.Destroy(s.gameObject);
    }
}
