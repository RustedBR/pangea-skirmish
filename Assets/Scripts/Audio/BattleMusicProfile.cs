using System;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Momentos do combate que a música acompanha (RoundManager.OnMusicState).</summary>
    public enum MusicState { Intro, Iniciativa, Planejamento, Acoes, ReacaoInicio, ReacaoFim, Ataque, FimDeBatalha }

    /// <summary>Trecho da gravação, em segundos. Editável no Inspector.</summary>
    [Serializable]
    public struct MusicSegment
    {
        public float start;
        public float end;
        public MusicSegment(float start, float end) { this.start = start; this.end = end; }
    }

    /// <summary>Trechos da música dinâmica da batalha (teste com o Dobrado 220).</summary>
    [CreateAssetMenu(menuName = "Pangea/Battle Music Profile", fileName = "BattleMusicProfile")]
    public class BattleMusicProfile : ScriptableObject
    {
        [Tooltip("Gravação inteira. Import: Load Type = Decompress On Load (os trechos são recortados em runtime).")]
        public AudioClip clip;

        [Header("Trechos (segundos)")]
        [Tooltip("Só no começo da partida. A referência (3:12–3:47) passa do fim da gravação do IMS (3:04): usa os últimos 35 s.")]
        public MusicSegment intro = new MusicSegment(149f, 184f);
        public MusicSegment iniciativa = new MusicSegment(0f, 12f);
        [Tooltip("Em loop.")]
        public MusicSegment planejamento = new MusicSegment(93f, 160f);
        [Tooltip("Em loop; continua de onde parou no round anterior.")]
        public MusicSegment acoes = new MusicSegment(23f, 79f);
        [Tooltip("Toque por cima a cada golpe.")]
        public MusicSegment ataque = new MusicSegment(80f, 81f);

        [Header("Mistura")]
        [Range(0f, 2f)] public float crossfadeSeconds = 0.3f;
        [Range(0f, 1f)] public float stingerVolume = 1f;
        [Range(0f, 1f)] public float reactionFilterSeconds = 0.15f;
    }
}
