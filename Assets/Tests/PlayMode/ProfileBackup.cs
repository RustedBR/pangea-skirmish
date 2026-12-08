using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Guarda o perfil salvo de verdade enquanto um teste usa um perfil de mentira. A cópia fica no disco:
/// se a execução for interrompida, ela é devolvida ao sair do Play ou na próxima execução, e nunca é
/// trocada pelo perfil de teste.
/// </summary>
public static class ProfileBackup
{
    private const string Key = "pangea.profile.v1", Copy = "pangea.profile.v1.testbackup", None = "-";

    public static void Take()
    {
        Restore();   // sobra de uma execução interrompida
        PlayerPrefs.SetString(Copy, PlayerPrefs.GetString(Key, None));
        PlayerPrefs.Save();
        Application.quitting -= Restore;
        Application.quitting += Restore;
    }

    public static void Restore()
    {
        if (!PlayerPrefs.HasKey(Copy)) return;
        string saved = PlayerPrefs.GetString(Copy);
        if (saved == None) PlayerPrefs.DeleteKey(Key); else PlayerPrefs.SetString(Key, saved);
        PlayerPrefs.DeleteKey(Copy);
        PlayerPrefs.Save();
        PlayerProfile.ResetForTests(false);
    }
}
