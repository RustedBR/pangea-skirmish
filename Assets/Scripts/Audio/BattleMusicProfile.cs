using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Momentos do combate que a música acompanha (RoundManager.OnMusicState).</summary>
    public enum MusicState { Intro, Iniciativa, Planejamento, Acoes, ReacaoInicio, ReacaoFim, Ataque, FimDeBatalha }

    /// <summary>
    /// Ajustes da música dinâmica da batalha. Os clipes (um por estado) ficam só na máquina, em
    /// Resources/Audio/Local: intro, iniciativa, planejamento, acoes e ataque (Tools/make_battle_clips.py).
    /// </summary>
    [CreateAssetMenu(menuName = "Pangea/Battle Music Profile", fileName = "BattleMusicProfile")]
    public class BattleMusicProfile : ScriptableObject
    {
        [Tooltip("Andamento dos loops: as trocas esperam a próxima batida, contada do início do clipe.")]
        [Min(1f)] public float bpm = 116.4f;
        [Range(0f, 2f)] public float crossfadeSeconds = 0.3f;
        [Range(0f, 5f)] public float endFadeSeconds = 2f;
        [Range(0f, 1f)] public float stingerVolume = 1f;
        [Range(0f, 1f)] public float reactionFilterSeconds = 0.15f;
    }
}
