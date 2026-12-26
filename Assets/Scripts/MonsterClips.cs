using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Animações de uma fera com esqueleto próprio (o urso quadrúpede, animado no Blender, 2026-12-22). Fica no prefab;
    /// a <see cref="UnitModel3D"/> amostra os clipes pelo nome e o jogo manda no tempo (<see cref="BeastAnimator"/>).
    /// </summary>
    public class MonsterClips : MonoBehaviour
    {
        [Tooltip("Clipes da fera, achados pelo nome: idle, walk, run, slash, bite, smash, counter, hit, block, intercept, dodge, dash, pushed, squeeze, cast, roar, death; e as magias físicas fury, stone, flow e aim.")]
        public AnimationClip[] Clips = new AnimationClip[0];
        [Tooltip("Ajuste de tamanho em relação às feras antigas.")]
        public float ScaleMul = 1f;
        [Tooltip("Quanto o corpo avança numa volta da andada, em unidades do modelo (casa a pata com o chão).")]
        public float WalkStride = 0.3f;
        [Tooltip("Quanto o corpo avança numa volta da corrida, em unidades do modelo.")]
        public float RunStride = 0.7f;
        [Tooltip("Quanto o corpo avança numa volta do espremer, em unidades do modelo.")]
        public float SqueezeStride = 0.15f;
        [Tooltip("Instante do acerto nos clipes de ataque, em segundos.")]
        public float StrikeTime = 0.6f;
        [Tooltip("Nome do osso da cabeça (de onde sai a magia e a alma).")]
        public string HeadBone = "Head";

        public AnimationClip Get(string clip)
        {
            foreach (var c in Clips) if (c != null && c.name == clip) return c;
            return null;
        }
    }
}
