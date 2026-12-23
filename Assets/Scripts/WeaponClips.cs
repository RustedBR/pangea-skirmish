using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Animações próprias de um personagem por par de mãos (espada + escudo, espada sozinha e duas armas; 2026-12, feitas no Blender).
    /// Fica no prefab do corpo. Os clipes são Legacy: tocam direto nos ossos deste esqueleto, com capa e pegada da arma.
    /// O que não tiver clipe aqui continua com a biblioteca do <see cref="ClipAnimator"/>.
    /// </summary>
    public class WeaponClips : MonoBehaviour
    {
        [Tooltip("Clipes achados pelo nome: idle, walk e slash (obrigatórios); run, block, hit, dodge, counter, death, cast, release, power, intercept, squeeze e pushed (sem eles, vale a biblioteca).")]
        public AnimationClip[] SwordShield = new AnimationClip[0];
        [Tooltip("Espada com a mão esquerda livre: os mesmos nomes, com as mesmas obrigações.")]
        public AnimationClip[] Sword = new AnimationClip[0];
        [Tooltip("Arma nas duas mãos: os mesmos nomes, com as mesmas obrigações.")]
        public AnimationClip[] DualWield = new AnimationClip[0];
        [Tooltip("Quanto o corpo avança numa volta da andada, em unidades do modelo (casa o pé com o chão).")]
        public float WalkStride = 1f;
        [Tooltip("Quanto o corpo avança numa volta da corrida, em unidades do modelo.")]
        public float RunStride = 1.6f;
        [Tooltip("Quanto o corpo avança numa volta do passo lateral de espremer.")]
        public float SqueezeStride = 0.333f;
        [Tooltip("Em que ponto da volta a andada começa (0..1): o pé de trás saindo do chão, a partir da guarda.")]
        public float WalkStart = 0.92f;
        [Tooltip("Instante do acerto no clipe de ataque, em segundos.")]
        public float StrikeTime = 0.65f;
        [Tooltip("Osso que segura a arma da mão direita: o clipe inclina a pegada por ele.")]
        public string WeaponBone = "Arma_R";
        [Tooltip("O mesmo para a arma da mão esquerda.")]
        public string OffWeaponBone = "Arma_L";

        public AnimationClip Get(string clip, bool shield = true, bool offWeapon = false)
        {
            foreach (var c in shield ? SwordShield : offWeapon ? DualWield : Sword) if (c != null && c.name == clip) return c;
            return null;
        }
    }
}
