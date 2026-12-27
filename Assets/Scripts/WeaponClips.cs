using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Animações próprias de um personagem por par de mãos (espada + escudo, espada sozinha, duas armas, machado de uma mão, varinha e cetro, cajado, machado de duas mãos, arco e desarmado; 2026-12, feitas no Blender).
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
        [Tooltip("Golpes do machado de uma mão na direita: slash, power e counter, com _shield (escudo) ou _dual (segunda arma) no nome; e slash_offaxe / slash_dualaxe, o ataque com machado na esquerda (espada / machado na direita). O resto vem do conjunto da espada.")]
        public AnimationClip[] Axe = new AnimationClip[0];
        [Tooltip("Varinha e cetro na direita: slash (tiro), power, counter, cast e release (a magia sai da ponta), com _shield ou _dual no nome; slash_offaxe, com machado na esquerda; e slash / power com varinha na esquerda: _dualwand (duas varinhas), _offwand (espada na direita) e _axewand (machado na direita). O resto vem do conjunto da espada.")]
        public AnimationClip[] Wand = new AnimationClip[0];
        [Tooltip("Cajado nas duas mãos: os mesmos nomes do conjunto da espada, completos; ataca atirando pela ponta.")]
        public AnimationClip[] Staff = new AnimationClip[0];
        [Tooltip("Machado de duas mãos: os mesmos nomes do conjunto da espada, completos; a direita desliza pelo cabo no golpe.")]
        public AnimationClip[] GreatAxe = new AnimationClip[0];
        [Tooltip("Arco: os mesmos nomes do conjunto da espada, completos; arco no osso da esquerda e flecha no da direita, com a corda nos dedos.")]
        public AnimationClip[] Bow = new AnimationClip[0];
        [Tooltip("Desarmado, sem nada nas duas mãos: os mesmos nomes do conjunto da espada, completos; soco, chute e gancho.")]
        public AnimationClip[] Unarmed = new AnimationClip[0];
        [Tooltip("Dash de cada postura: dash_ (preparo, voo e freada) e tackle_ (trombada de ombro), com shield, sword, dual, staff, greataxe, bow ou unarmed no fim do nome.")]
        public AnimationClip[] Dash = new AnimationClip[0];
        [Tooltip("Magias físicas de cada postura: fury_ (Fúria), stone_ (Pele de pedra e Escudo mágico), flow_ (Esquiva perfeita) e aim_ (Teleguiado), com os mesmos finais do dash.")]
        public AnimationClip[] Physical = new AnimationClip[0];
        [Tooltip("Magias de fogo de cada postura: snap_ (Brasa), burst_ (Explosão), boil_ (Vapor), magma_ (Magma) e lance_ (Chama arcana), com os mesmos finais do dash. Em formato compacto, gerado do FBX (menu Pangea/Animações).")]
        public PoseBank Fire;
        [Tooltip("Gestos das magias de água (2026-12-26).")] public PoseBank Water;
        [Tooltip("Gestos das magias de terra (2026-12-26).")] public PoseBank Earth;
        [Tooltip("Gestos das magias de ar (2026-12-26).")] public PoseBank Air;
        [Tooltip("Gesto da Visão arcana (2026-12-27).")] public PoseBank Arcane;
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
        [Tooltip("Instante em que a corda solta nos clipes de tiro do arco, em segundos: a flecha voa daqui até o acerto.")]
        public float BowRelease = 0.4667f;
        [Tooltip("Instante em que a mão pega outra flecha nas costas, nos clipes de tiro do arco.")]
        public float BowGrab = 0.86f;
        [Tooltip("Osso que segura a arma da mão direita: o clipe inclina a pegada por ele.")]
        public string WeaponBone = "Arma_R";
        [Tooltip("O mesmo para a arma da mão esquerda.")]
        public string OffWeaponBone = "Arma_L";
        [Tooltip("Giro do escudo em volta do antebraço, em graus, com estes clipes: o antebraço de um corpo feito em T fica torcido em relação à pose de descanso do jogo (Mago: 53).")]
        public float ShieldTurn = 0f;

        /// <summary>Final do nome do clipe conforme o que está nas mãos.</summary>
        private static string Posture(bool shield, bool offWeapon, bool staff, bool greatAxe, bool bow, bool unarmed) =>
            staff ? "_staff" : greatAxe ? "_greataxe" : bow ? "_bow" : unarmed ? "_unarmed" : shield ? "_shield" : offWeapon ? "_dual" : "_sword";

        /// <summary>Gesto de uma magia com clipe próprio (fogo: snap, burst, boil, magma, lance; água: jet, cure, mire, tide) na postura dada.</summary>
        public PoseBank.Clip GetFire(string gesture, bool shield, bool offWeapon, bool staff, bool greatAxe, bool bow, bool unarmed) =>
            Find(gesture + Posture(shield, offWeapon, staff, greatAxe, bow, unarmed), out _);

        /// <summary>Procura um gesto de magia nos arquivos de poses de todos os elementos e diz em qual deles está.</summary>
        public PoseBank.Clip Find(string clip, out PoseBank bank)
        {
            foreach (var b in new[] { Fire, Water, Earth, Air, Arcane }) { var c = b != null ? b.Get(clip) : null; if (c != null) { bank = b; return c; } }
            bank = null; return null;
        }

        public AnimationClip Get(string clip, bool shield = true, bool offWeapon = false, bool axe = false, bool offAxe = false, bool wand = false, bool offWand = false, bool staff = false, bool greatAxe = false, bool bow = false, bool unarmed = false)
        {
            bool magic = clip == "fury" || clip == "stone" || clip == "flow" || clip == "aim";
            if (magic || clip == "dash" || clip == "tackle")
            {   // um gesto só para todas as armas: muda o que as mãos fazem (2026-12-25)
                string pose = clip + Posture(shield, offWeapon, staff, greatAxe, bow, unarmed);
                foreach (var c in magic ? Physical : Dash) if (c != null && c.name == pose) return c;
                return null;
            }
            if (staff || greatAxe || bow || unarmed)
            {   // ocupa as duas mãos (ou nenhuma): não mistura com nenhum outro conjunto
                foreach (var c in staff ? Staff : greatAxe ? GreatAxe : bow ? Bow : Unarmed) if (c != null && c.name == clip) return c;
                return null;
            }
            // Corpo que ainda não tem os golpes desta arma: fica na biblioteca, em vez de cortar com a varinha ou o machado como se fosse espada.
            if ((axe && (Axe == null || Axe.Length == 0)) || (wand && (Wand == null || Wand.Length == 0))) return null;
            if (offWand && offWeapon && !shield)
            {   // varinha ou cetro na esquerda também atira, em vez de cortar
                string shot = clip + (wand ? "_dualwand" : axe ? "_axewand" : "_offwand");
                foreach (var c in Wand) if (c != null && c.name == shot) return c;
            }
            if (offAxe && offWeapon && !shield)
            {   // a esquerda também desce de cima para baixo; só o ataque tem versão própria
                string left = clip + (axe ? "_dualaxe" : "_offaxe");
                foreach (var c in wand ? Wand : Axe) if (c != null && c.name == left) return c;
            }
            if (axe || wand)
            {
                string strike = clip + (shield ? "_shield" : offWeapon ? "_dual" : "");
                foreach (var c in wand ? Wand : Axe) if (c != null && c.name == strike) return c;
            }
            foreach (var c in shield ? SwordShield : offWeapon ? DualWield : Sword) if (c != null && c.name == clip) return c;
            return null;
        }
    }
}
