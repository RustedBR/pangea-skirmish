using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Momentos do combate que a música acompanha (RoundManager.OnMusicState).</summary>
    public enum MusicState { Intro, Iniciativa, Planejamento, Acoes, ReacaoInicio, ReacaoFim, FimDeBatalha }

    /// <summary>Volume de cada camada num momento da batalha e em quantos segundos a mistura chega lá.</summary>
    [System.Serializable]
    public struct MusicMix
    {
        [Range(0f, 1f)] public float fundo, sopros, percussao;
        [Range(0f, 6f)] public float seconds;

        public MusicMix(float fundo, float sopros, float percussao, float seconds)
        { this.fundo = fundo; this.sopros = sopros; this.percussao = percussao; this.seconds = seconds; }

        public float this[int layer] => layer == 0 ? fundo : layer == 1 ? sopros : percussao;
    }

    /// <summary>
    /// Ajustes da música da batalha (2026-12-26): uma música só, em três camadas que tocam juntas e nunca param.
    /// Cada momento da batalha muda apenas o volume das camadas. Os arquivos ficam só na máquina, em
    /// Resources/Audio/Local: camada_fundo, camada_sopros e camada_percussao (Tools/make_battle_layers.py).
    /// </summary>
    [CreateAssetMenu(menuName = "Pangea/Battle Music Profile", fileName = "BattleMusicProfile")]
    public class BattleMusicProfile : ScriptableObject
    {
        [Tooltip("No começo da batalha a banda toca inteira por este tempo antes de baixar para o planejamento.")]
        [Range(0f, 30f)] public float introSeconds = 13.7f;
        public MusicMix planejamento = new MusicMix(1f, 0.16f, 0.05f, 3.1f);
        public MusicMix iniciativa = new MusicMix(1f, 0.55f, 0.75f, 1.0f);
        public MusicMix acoes = new MusicMix(1f, 1f, 1f, 0.5f);
        [Range(0f, 5f)] public float endFadeSeconds = 2f;
        [Range(0f, 1f)] public float reactionFilterSeconds = 0.15f;
    }
}
