using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Toca as animações do Tripo (presets aplicados no Aventureiro, 2026-12-19) em qualquer corpo Humanoid.
    ///
    /// O jogo manda no tempo de cada gesto (golpe com preparo e acerto, câmera lenta da reação), então
    /// nada roda sozinho: a cada quadro a <see cref="UnitModel3D"/> pede "este clipe neste instante, com
    /// este peso" e esta classe amostra (AnimationClip.SampleAnimation, que já converte entre esqueletos
    /// Humanoid), guarda a pose e mistura osso a osso. Camadas só da parte de cima deixam as pernas
    /// da camada de baixo (atirar sem ajoelhar). O quadril fica preso no lugar em X/Z: quem anda é a unidade.
    /// </summary>
    public sealed class ClipAnimator
    {
        // Biblioteca principal + a corrida (2026-12-19, exportada à parte para não reexportar tudo).
        private static readonly string[] LibraryPaths = { "Animations/AventureiroAnims", "Animations/AventureiroRun" };
        private static Dictionary<string, AnimationClip> _clips;

        /// <summary>A biblioteca de animações existe em Resources?</summary>
        public static bool Available
        {
            get
            {
                if (_clips == null)
                {
                    _clips = new Dictionary<string, AnimationClip>();
                    foreach (var path in LibraryPaths)
                        foreach (var c in Resources.LoadAll<AnimationClip>(path))
                            if (c != null && !c.name.StartsWith("__")) _clips[c.name] = c;
                }
                return _clips.Count > 0;
            }
        }

        public static AnimationClip Clip(string name) =>
            Available && _clips.TryGetValue(name, out var c) ? c : null;

        public static float Length(string name) { var c = Clip(name); return c != null ? c.length : 0f; }

        private readonly Animator _anim;
        private readonly Transform _animT, _hips;
        private readonly Transform[] _bones;
        private readonly bool[] _upper;
        private readonly Quaternion[] _acc, _tmp;
        private readonly Vector3 _hipsRest;          // quadril no espaço do Animator, na pose de descanso
        private Vector3 _hipsAcc, _hipsTmp;
        private bool _any;
        // Ossos que o Humanoid não conhece (capa, mochila, pegada da arma): só os clipes próprios do corpo mexem neles.
        private readonly Transform[] _extra;
        private readonly Quaternion[] _exRest, _exAcc;
        private readonly Vector3[] _exRestP, _exAccP;
        private readonly bool[] _cape;               // raiz da capa: acompanha a curva das costas
        private readonly Vector3[] _capeBack;        // ombro → quadril em descanso, no espaço do pai da capa

        public ClipAnimator(Animator anim)
        {
            _anim = anim;
            _animT = anim.transform;
            var bones = new List<Transform>();
            var upper = new List<bool>();
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
            {
                var t = anim.GetBoneTransform(b);
                if (t == null) continue;
                bones.Add(t);
                upper.Add(!IsLower(b));
            }
            _bones = bones.ToArray();
            _upper = upper.ToArray();
            _acc = new Quaternion[_bones.Length];
            _tmp = new Quaternion[_bones.Length];
            _hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            _hipsRest = _animT.InverseTransformPoint(_hips.position);

            var extra = new List<Transform>();
            foreach (var t in _hips.GetComponentsInChildren<Transform>(true))
                if (!bones.Contains(t)) extra.Add(t);
            _extra = extra.ToArray();
            _exRest = new Quaternion[_extra.Length]; _exAcc = new Quaternion[_extra.Length];
            _exRestP = new Vector3[_extra.Length]; _exAccP = new Vector3[_extra.Length];
            _cape = new bool[_extra.Length]; _capeBack = new Vector3[_extra.Length];
            for (int i = 0; i < _extra.Length; i++)
            {
                _exRest[i] = _extra[i].localRotation; _exRestP[i] = _extra[i].localPosition;
                _cape[i] = _extra[i].name.StartsWith("Capa_") && !_extra[i].parent.name.StartsWith("Capa_");
                if (_cape[i]) _capeBack[i] = Back(_extra[i]);
            }
        }

        private Vector3 Back(Transform cape) => cape.parent.InverseTransformDirection(_hips.position - cape.position);

        /// <summary>Muda a pose de descanso de um osso extra (a pegada da arma na biblioteca de animações).</summary>
        public void SetRest(Transform bone, Vector3 localPos, Quaternion localRot)
        {
            int i = System.Array.IndexOf(_extra, bone);
            if (i < 0) return;
            _exRestP[i] = localPos; _exRest[i] = localRot;
            bone.localPosition = localPos; bone.localRotation = localRot;
        }

        private static bool IsLower(HumanBodyBones b) =>
            b == HumanBodyBones.Hips
            || b == HumanBodyBones.LeftUpperLeg || b == HumanBodyBones.RightUpperLeg
            || b == HumanBodyBones.LeftLowerLeg || b == HumanBodyBones.RightLowerLeg
            || b == HumanBodyBones.LeftFoot || b == HumanBodyBones.RightFoot
            || b == HumanBodyBones.LeftToes || b == HumanBodyBones.RightToes;

        /// <summary>Começa um quadro novo: a primeira camada pedida vira a base.</summary>
        public void Begin() => _any = false;

        /// <summary>
        /// Mistura <paramref name="clip"/> no instante <paramref name="time"/> (segundos; clipe em loop dá a volta)
        /// por cima do que já foi pedido neste quadro. <paramref name="upperOnly"/> preserva pernas e quadril.
        /// </summary>
        public void Layer(string clip, float time, float weight, bool upperOnly = false)
        {
            var c = Clip(clip);
            if (c == null || weight <= 0.001f) return;
            if (c.isLooping && c.length > 0f) time = Mathf.Repeat(time, c.length);
            else time = Mathf.Clamp(time, 0f, c.length);

            Mix(c, time, weight, upperOnly, false);
        }

        /// <summary>
        /// Clipe próprio deste corpo (<see cref="WeaponClips"/>): mexe também na capa e na pegada, e o quadril
        /// avança e recua com o golpe (os pés foram plantados contando com isso).
        /// </summary>
        public void LayerOwn(AnimationClip c, float time, float weight, bool loop)
        {
            if (c == null || weight <= 0.001f) return;
            Mix(c, loop ? Mathf.Repeat(time, c.length) : Mathf.Clamp(time, 0f, c.length), weight, false, true);
        }

        /// <summary>O mesmo, com um gesto do formato compacto (<see cref="PoseBank"/>).</summary>
        public void LayerOwn(PoseBank bank, PoseBank.Clip c, float time, float weight)
        {
            if (bank == null || c == null || weight <= 0.001f) return;
            if (_bank != bank) { _bank = bank; _bankBones = bank.Bind(_animT); }
            bank.Sample(c, Mathf.Clamp(time, 0f, c.length), _bankBones); Blend(weight, false, true);
        }
        private PoseBank _bank; private Transform[] _bankBones;

        private void Mix(AnimationClip c, float time, float weight, bool upperOnly, bool own)
        {
            Vector3 pos = _animT.localPosition;
            Quaternion rot = _animT.localRotation;
            c.SampleAnimation(_anim.gameObject, time);
            _animT.localPosition = pos; _animT.localRotation = rot;   // o clipe não desloca o corpo inteiro
            Blend(weight, upperOnly, own);
        }

        /// <summary>Lê a pose que está nos ossos agora e mistura no quadro.</summary>
        private void Blend(float weight, bool upperOnly, bool own)
        {
            for (int i = 0; i < _bones.Length; i++) _tmp[i] = _bones[i].localRotation;
            _hipsTmp = _animT.InverseTransformPoint(_hips.position);
            if (!own) { _hipsTmp.x = _hipsRest.x; _hipsTmp.z = _hipsRest.z; }

            float w = _any ? Mathf.Clamp01(weight) : 1f;
            for (int i = 0; i < _extra.Length; i++)
            {
                Quaternion q = own ? _extra[i].localRotation : _exRest[i];
                // A biblioteca não conhece a capa: ela deita ao longo das costas quando o corpo se dobra.
                if (!own && _cape[i]) q = Quaternion.FromToRotation(_capeBack[i], Back(_extra[i])) * q;
                Vector3 p = own ? _extra[i].localPosition : _exRestP[i];
                _exAcc[i] = _any ? Quaternion.Slerp(_exAcc[i], q, w) : q;
                _exAccP[i] = _any ? Vector3.Lerp(_exAccP[i], p, w) : p;
            }
            if (!_any)
            {
                System.Array.Copy(_tmp, _acc, _tmp.Length);
                _hipsAcc = _hipsTmp;
                _any = true;
                return;
            }
            for (int i = 0; i < _bones.Length; i++)
                if (!upperOnly || _upper[i]) _acc[i] = Quaternion.Slerp(_acc[i], _tmp[i], w);
            if (!upperOnly) _hipsAcc = Vector3.Lerp(_hipsAcc, _hipsTmp, w);
        }

        /// <summary>Escreve a pose misturada nos ossos (na biblioteca do Tripo o quadril fica preso no lugar em X/Z).</summary>
        public void Apply()
        {
            if (!_any) return;
            for (int i = 0; i < _bones.Length; i++) _bones[i].localRotation = _acc[i];
            for (int i = 0; i < _extra.Length; i++) { _extra[i].localRotation = _exAcc[i]; _extra[i].localPosition = _exAccP[i]; }
            _hips.position = _animT.TransformPoint(_hipsAcc);
        }

        /// <summary>
        /// Quanto o corpo avança numa volta inteira de um clipe de andar, no espaço do Animator: a maior distância
        /// que o pé percorre em relação ao quadril é um passo, e cada vez que ele cruza o meio é um passo novo
        /// (o "walk" do Tripo tem dois ciclos, quatro passos). Restaura a pose atual.
        /// </summary>
        public float MeasureStride(string clip)
        {
            var c = Clip(clip);
            var foot = _anim.GetBoneTransform(HumanBodyBones.LeftFoot);
            float scale = Mathf.Abs(_animT.lossyScale.x);
            if (c == null || foot == null || scale < 1e-5f) return 0f;
            var save = new Quaternion[_bones.Length];
            for (int i = 0; i < _bones.Length; i++) save[i] = _bones[i].localRotation;
            Vector3 hipsSave = _hips.localPosition;
            Vector3 pos = _animT.localPosition;
            Quaternion rot = _animT.localRotation;

            const int samples = 24;
            var pts = new Vector3[samples];
            for (int k = 0; k < samples; k++)
            {
                c.SampleAnimation(_anim.gameObject, c.length * k / samples);
                _animT.localPosition = pos; _animT.localRotation = rot;
                Vector3 d = foot.position - _hips.position;
                d.y = 0f;
                pts[k] = d;
            }
            float step = 0f;
            Vector3 a = pts[0], b = pts[0];
            for (int i = 0; i < samples; i++)
                for (int j = i + 1; j < samples; j++)
                {
                    float m = (pts[i] - pts[j]).magnitude;
                    if (m > step) { step = m; a = pts[i]; b = pts[j]; }
                }
            // Passos: quantas vezes o pé cruza o meio do vaivém ao longo da volta.
            Vector3 axis = (b - a).normalized, mid = (a + b) * 0.5f;
            int steps = 0;
            for (int k = 0; k < samples; k++)
            {
                float s0 = Vector3.Dot(pts[k] - mid, axis), s1 = Vector3.Dot(pts[(k + 1) % samples] - mid, axis);
                if ((s0 < 0f) != (s1 < 0f)) steps++;
            }

            for (int i = 0; i < _bones.Length; i++) _bones[i].localRotation = save[i];
            _hips.localPosition = hipsSave;
            return Mathf.Max(2, steps) * step / scale;
        }

        /// <summary>Escala do Animator em mundo (para converter <see cref="MeasureStride"/> em distância no chão).</summary>
        public float WorldScale => Mathf.Abs(_animT.lossyScale.x);

        /// <summary>Pose parada de um clipe (fantasma, prévia): amostra um instante só, sem mistura.</summary>
        public static void Pose(Animator anim, string clip, float time)
        {
            var c = Clip(clip);
            if (anim == null || c == null) return;
            var t = anim.transform;
            var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Vector3 pos = t.localPosition; Quaternion rot = t.localRotation;
            Vector3 rest = hips != null ? t.InverseTransformPoint(hips.position) : Vector3.zero;
            c.SampleAnimation(anim.gameObject, Mathf.Clamp(time, 0f, c.length));
            t.localPosition = pos; t.localRotation = rot;
            if (hips != null)
            {
                Vector3 p = t.InverseTransformPoint(hips.position);
                hips.position = t.TransformPoint(new Vector3(rest.x, p.y, rest.z));
            }
        }
    }
}
