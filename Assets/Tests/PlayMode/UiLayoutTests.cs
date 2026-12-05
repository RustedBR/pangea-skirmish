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
    private static readonly Vector2Int Pc = new Vector2Int(1920, 1080), Phone = new Vector2Int(1120, 630);
    private PanelSettings _panel; private Vector2Int _keepRes;

    [SetUp] public void SetUp() { _panel = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource); _keepRes = _panel.referenceResolution; }
    [TearDown] public void TearDown() { _panel.referenceResolution = _keepRes; Battlefield.Clean(); RuntimeMultiplayerSession.IsMultiplayer = false; }

    private static IEnumerator Settle() { for (int i = 0; i < 4; i++) yield return null; }

    private static void Report(List<string> bad)
    {
        foreach (var b in bad) Debug.Log("[UiAudit] " + b);
        Assert.IsEmpty(bad, $"{bad.Count} problema(s) de UI:\n" + string.Join("\n", bad.GetRange(0, Mathf.Min(25, bad.Count))));
    }

    private IEnumerator Menus(Vector2Int res, List<string> bad)
    {
        _panel.referenceResolution = res;
        string tag = res == Pc ? "PC" : "celular";
        foreach (var make in new System.Func<PangeaScreen>[]
                 {
                     () => PangeaScreen.Spawn<MainMenuScreen>("MainMenuScreen"),
                     () => PangeaScreen.Spawn<ProfileScreen>("ProfileScreen"),
                     () => PangeaScreen.Spawn<CharCreationHUD>("CharCreationHUD"),
                 })
        {
            var s = make();
            yield return Settle();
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
        _panel.referenceResolution = res;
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
            ("Bloquear\nsegura 6 de dano; se absorver tudo, desequilibra · 1 Stamina", () => { }),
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
            _panel.referenceResolution = res;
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
        _panel.referenceResolution = Pc;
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
        _panel.referenceResolution = Pc;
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
        yield return new WaitForSecondsRealtime(0.45f);
        var track = card.parent;
        Assert.Less(card.worldBound.yMax, track.worldBound.yMin + 2f, $"surge por cima da fileira: {card.worldBound} sobre {track.worldBound}");
        ScreenCapture.CaptureScreenshot("Temp/react_hover.png");

        // Refazer a barra no meio não recomeça a animação.
        b.Hud.UpdateTimeline(tl, b.Units, u => u == hero);
        yield return new WaitForSecondsRealtime(0.4f);
        ScreenCapture.CaptureScreenshot("Temp/react_slide.png");
        yield return new WaitForSecondsRealtime(0.15f);
        yield return new WaitForSecondsRealtime(0.6f);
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

    [UnityTest]
    public IEnumerator BattleHud_FitsAndReads_IncludingLeftMenus()
    {
        LogAssert.ignoreFailingMessages = true;
        var bad = new List<string>();
        yield return Battle(Pc, bad);
        yield return Battle(Phone, bad);
        Report(bad);
    }

    [UnityTest]
    public IEnumerator SpellMenu_GroupsSearchAndFixedDescription()
    {
        LogAssert.ignoreFailingMessages = true;
        var b = new Battlefield(); yield return b.Build();
        var hero = b.Add("Maga", Team.Player, new Vector2Int(6, 6), "ArcaneStaff", 0);
        b.Hud.SetSpellMenuUnit(hero);
        b.Hud.ToggleSpellMenu();
        yield return Settle();
        var menu = b.Hud.GetComponent<UIDocument>().rootVisualElement.Q<VisualElement>("spell-menu");
        Assert.IsNotNull(menu);
        Assert.AreEqual(SpellCatalog.All().Length, menu.Query<Button>(className: "bh-spellblock").ToList().Count, "toda magia tem um bloco");
        var search = menu.Q<TextField>("spell-search");
        search.value = "agua"; yield return Settle();
        Assert.AreEqual(DisplayStyle.None, menu.Q<Button>("spell-Ember").resolvedStyle.display, "busca sem acento filtra");
        search.value = ""; yield return Settle();
        float top = menu.worldBound.yMin;
        foreach (var id in new[] { "Explosion", "Ember" })
        {
            var bl = menu.Q<Button>("spell-" + id);
            using (var e = PointerEnterEvent.GetPooled()) { e.target = bl; bl.SendEvent(e); }
            yield return Settle();
            Assert.AreEqual(top, menu.worldBound.yMin, 0.5f, "a descrição não move o painel");
        }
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
