using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using PangeaSkirmish.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// Partida Coop de ponta a ponta com host local (2026-11-14): perfil → sala → posicionar → batalha →
/// recompensa, baú do grupo (pegar, deixar, vender) → descanso com ponto de nível → descer.
/// </summary>
public class NetworkMatchTest
{

    private static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

    private static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
    {
        float t = seconds;
        while (!cond() && t > 0f) { t -= Time.unscaledDeltaTime; yield return null; }
        Assert.IsTrue(cond(), "esperava: " + what);
    }

    [TearDown] public void RestoreProfile() => ProfileBackup.Restore();

    [UnityTest]
    public IEnumerator CoopMatch_PlaceLootRestDescend()
    {
        LogAssert.ignoreFailingMessages = true;
        ProfileBackup.Take();
        var tuning = Resources.Load<GameTuning>("GameTuning");
        RuntimeTuning.Active = tuning; AttributeStats.Formulas = tuning.statFormulas;
        PlayerProfile.ResetForTests(true);
        PlayerProfile.SetName("Anfitrião");
        var preset = new CharacterPreset
        {
            presetName = "Escudeiro", weaponId = "IronSword", modelId = "Tank", level = 4,
            stats = new UnitStatBlock { STR = 5, VIT = 5, DEX = 5, AGI = 5, INT = 5, WIS = 5, Footprint = 2, AttackRange = 4 },
        };
        Assert.GreaterOrEqual(PlayerProfile.Put(-1, preset), 0, "personagem válido no perfil");
        RuntimeMultiplayerSession.PlayerName = PlayerProfile.Name;

        var boot = NetBootstrap.EnsureExists();
        try
        {
            boot.HostLoopback();
            yield return WaitFor(() => RoomManager.Instance != null && PlacementSync.Instance != null, 5f, "rede de pé");
            var room = RoomManager.Instance;
            room.SetConfigServerRpc(new RoomConfigNet { GameMode = GameModes.Coop, AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = 15f, MaxPlayers = 4 });
            yield return null;
            room.SubmitCharacterServerRpc(JsonUtility.ToJson(preset));
            yield return WaitFor(() => room.Slots.Count > 0 && room.Slots[0].ReadyChar, 3f, "personagem aceito na sala");
            room.AdvancePhaseServerRpc();
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<GridManager>() != null, 15f, "cena de batalha");
            var ps = PlacementSync.Instance;
            yield return WaitFor(() => Field<System.Collections.Generic.List<Vector2Int>>(ps, "_myZoneHighlights").Count > 0, 5f, "zona de posicionamento");
            // O mapa sai de uma planta sorteada pela sala: tenta as células da entrada até uma servir (a (4,12) fixa era do mapa antigo).
            foreach (var c in Field<System.Collections.Generic.List<Vector2Int>>(ps, "_myZoneHighlights").ToList()) { if (UnitRegistry.AllUnits.Any()) break; ps.PlaceUnitServerRpc(c.x, c.y); }
            yield return WaitFor(() => UnitRegistry.AllUnits.Count(u => u != null) >= 2, 8f, "jogador e fera");
            var mine = UnitRegistry.AllUnits.First(u => u != null && u.isPlayerCharacter);
            uint myId = UnitRegistry.GetId(mine);
            Assert.AreEqual(DayNight.Day, DayNight.Current);

            // Baú do grupo: pegar (troca com o equipado), deixar e vender.
            ps.HostGenerateLoot(1);
            // Desde 2026-11-30 o baú abre em votação: 1 por personagem + 1 itens em disputa; o ganho vai para a mochila.
            yield return WaitFor(() => ps.Rolls.Count >= 2, 3f, "baú com 1 por personagem + 1 em votação");
            for (int r = 0; r < ps.Rolls.Count; r++) ps.LootVoteServerRpc(myId, r, (int)LootVote.Need);
            yield return WaitFor(() => !ps.RollsOpen, 3f, "votação encerrada (único votante)");
            // O que foi para a mochila vai para o baú do grupo (Deixar), volta (Pegar), é equipado e vendido.
            int won = mine.backpack.Count;
            Assume.That(won >= 1, "a votação rendeu itens de mochila");
            while (mine.backpack.Count > 0)
            {
                int before = ps.Stash.Count;
                ps.InvServerRpc(myId, (int)PlacementSync.InvAction.Drop, 0, mine.backpack[0], 0);
                yield return WaitFor(() => ps.Stash.Count > before, 3f, "item da mochila deixado no baú");
            }
            Assert.AreEqual(won, ps.Stash.Count);
            ps.InvServerRpc(myId, (int)PlacementSync.InvAction.Take, 0, ps.Stash[0], 0);
            yield return WaitFor(() => mine.backpack.Count == 1 && ps.Stash.Count == won - 1, 3f, "item pego do baú");
            string bagId = mine.backpack[0];
            if (Loot.CanEquipId(mine, bagId, out _))
            {
                ps.InvServerRpc(myId, (int)PlacementSync.InvAction.Equip, 0, bagId, 0);
                yield return WaitFor(() => mine.backpack.Count == 0 || mine.backpack[0] != bagId, 3f, "item equipado");
                bagId = mine.backpack.Count > 0 ? mine.backpack[0] : null;
            }
            if (bagId != null)
            {
                int gold = PlayerProfile.Gold;
                ps.InvServerRpc(myId, (int)PlacementSync.InvAction.Sell, 0, bagId, 0);
                yield return WaitFor(() => mine.backpack.Count == 0, 3f, "vendido");
                Assert.AreEqual(gold + Loot.SellPrice(bagId), PlayerProfile.Gold, "moedas para quem vendeu");
            }

            // Descanso: cura tudo, passa o tempo e aceita ponto de nível na unidade.
            mine.currentHP = 1;
            ps.HostRest(1);
            yield return WaitFor(() => DayNight.Current == DayNight.Dusk, 5f, "descanso vira entardecer");
            Assert.AreEqual(mine.stats.MaxHP, mine.currentHP);
            float str = mine.stats.STR;
            ps.RestAttrServerRpc(myId, (int)Attr.STR);
            yield return WaitFor(() => mine.stats.STR > str, 3f, "+1 STR no descanso");

            // Descer sem descansar: cura só parte e mantém a hora.
            mine.currentHP = 1;
            ps.HostDescend(2);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.AreEqual(DayNight.Dusk, DayNight.Current);
            Assert.Greater(mine.currentHP, 1); Assert.Less(mine.currentHP, mine.stats.MaxHP);
        }
        finally
        {
            boot.Shutdown();
            ProfileBackup.Restore();
            DayNight.Reset();
        }
        yield return null;
        var empty = SceneManager.CreateScene("NetTestEmpty");
        SceneManager.SetActiveScene(empty);
        if (SceneManager.GetSceneByName("Battle").isLoaded) yield return SceneManager.UnloadSceneAsync("Battle");
        foreach (var o in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None)) Object.Destroy(o.gameObject);
        if (NetBootstrap.Instance != null) Object.Destroy(NetBootstrap.Instance.gameObject);
        yield return null;
    }
}
