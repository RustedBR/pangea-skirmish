using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Visão arcana no corpo (2026-12-27): ele flutua enquanto o olho se abre, os olhos acendem, e um olho pequeno fica sobre a cabeça de quem está vendo o plano dos outros. Só leitura da unidade; nada aqui é lido pela regra.</summary>
    public partial class UnitModel3D
    {
        private float _sight; private Vector3 _sightLook;
        /// <summary>Para onde o olho sobre a cabeça olha (quem está agindo ou apontado); zero = passeia sozinho.</summary>
        public void SightLook(Vector3 at) => _sightLook = at;
        /// <summary>Quanto o olho da Visão está aberto: 0 sem Visão (testes).</summary>
        public float SightLevel => _sight;

        private Transform HeadBone() => _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.Head) : null;
        /// <summary>A testa, para o terceiro olho.</summary>
        private Vector3 Brow() { var h = HeadBone(); float s = _scale; return h != null ? h.position + Vector3.up * 0.065f * s + _root.forward * 0.075f * s : MuzzleWorld + Vector3.up * 0.10f * s; }

        /// <summary>O corpo sai do chão enquanto conjura a Visão.</summary>
        private void FloatPose()
        {
            if (_fireT < 0f || _fireKind != FireKind.Sight || _deathT >= 0f) return; float up = DashFx.SightFloat(_fireT); if (up > 0f) _root.position += Vector3.up * up * (_scale > 0f ? _scale : 1f);
        }

        private void SightEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return; bool on = !_unit.IsDead && _deathT < 0f && (_unit.foresightRounds > 0 || _unit.foresightPlans > 0) && !InSky && !(_fireT >= 0f && _fireKind == FireKind.Sight); _sight = Mathf.MoveTowards(_sight, on ? 1f : 0f, dt * 3f);
            if (_sight <= 0.01f) return; float s = _scale > 0f ? _scale : 1f; var h = HeadBone(); Vector3 top = h != null ? h.position + Vector3.up * 0.30f * s : _root.position + Vector3.up * 1.15f * s; DashFx.Runner.KeepEye(this, top, s, _sight, _sightLook);
        }

        // ---------------------------------------------------------------- corpo fantasma

        /// <summary>Cópia do corpo, com as armas dele, que toca os mesmos gestos sem ser uma unidade: não tem colisão, vida nem lugar no jogo.</summary>
        public sealed class GhostRig
        {
            public GameObject Go; public Transform Root => Go.transform; public readonly List<Renderer> Parts = new List<Renderer>(); public float Size;
            internal Transform Anim; internal WeaponClips Own; internal MonsterClips Beast; internal System.Func<string, AnimationClip> Clip; internal System.Func<string, PoseBank.Clip> Gesture;
            private readonly Dictionary<PoseBank, Transform[]> _bones = new Dictionary<PoseBank, Transform[]>();
            // Cada nome é procurado uma vez só: a busca lê o nome de todos os clipes, e cada leitura cria um texto novo.
            private readonly Dictionary<string, (AnimationClip clip, PoseBank.Clip pose, PoseBank bank)> _known = new Dictionary<string, (AnimationClip, PoseBank.Clip, PoseBank)>();
            private (AnimationClip clip, PoseBank.Clip pose, PoseBank bank) Look(string name)
            {
                if (_known.TryGetValue(name, out var k)) return k; k.clip = Clip(name); if (k.clip == null) { k.pose = Gesture(name); if (k.pose != null && Own.Find(k.pose.name, out k.bank) == null) k.pose = null; } return _known[name] = k;
            }
            public float Length(string name) { var k = Look(name); return k.clip != null ? k.clip.length : k.pose != null ? k.pose.length : 0f; }
            /// <summary>Põe o corpo no instante dado do clipe. false = este corpo não tem o gesto.</summary>
            public bool Pose(string name, float time)
            {
                var k = Look(name); if (k.clip != null) { k.clip.SampleAnimation(Beast != null ? Beast.gameObject : Anim.gameObject, Mathf.Clamp(time, 0f, k.clip.length)); return true; }
                if (k.pose == null) return false; if (!_bones.TryGetValue(k.bank, out var t)) _bones[k.bank] = t = k.bank.Bind(Anim); k.bank.Sample(k.pose, time, t); return true;
            }
            public void Kill() { if (Go != null) { if (Application.isPlaying) Object.Destroy(Go); else Object.DestroyImmediate(Go); } Go = null; }
        }

        /// <summary>Nova cópia fantasma deste corpo, parada na guarda. null = o corpo não tem clipes próprios (monstro sem modelo novo).</summary>
        public GhostRig MakeGhost(System.Func<Texture, Material> paint)
        {
            if (_root == null || (_beast == null && !UsesOwnClips)) return null; var go = Instantiate(_root.gameObject); go.name = "FantasmaDoPlano"; var r = new GhostRig { Go = go, Size = _scale > 0f ? _scale : 1f };
            go.transform.SetParent(null, false); go.transform.rotation = Quaternion.Euler(0f, _yaw, 0f) /* o giro local desfaz o da câmera: sem isto ele nasce tombado */; go.transform.localScale = Vector3.one * r.Size; foreach (var x in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(x); foreach (var x in go.GetComponentsInChildren<SpriteRenderer>(true)) DestroyImmediate(x); foreach (var x in go.GetComponentsInChildren<ParticleSystem>(true)) DestroyImmediate(x.gameObject);
            r.Beast = go.GetComponentInChildren<MonsterClips>(true); r.Own = go.GetComponentInChildren<WeaponClips>(true); var an = go.GetComponentInChildren<Animator>(true); if (an != null) { r.Anim = an.transform; an.enabled = false; } else r.Anim = go.transform;
            if (r.Beast != null) { var b = r.Beast; r.Clip = n => b.Get(n == "slash" ? "slash" : n == "idle" ? "idle" : n); r.Gesture = n => null; }
            else { r.Clip = OwnClip; bool sh = _hasShield, off = _hasOffWeapon, st = TwoHandStaff, ax = TwoHandAxe, bow = Style == AttackStyle.Shoot, un = Unarmed; r.Gesture = n => _own != null ? _own.GetFire(n, sh, off, st, ax, bow, un) : null; }
            foreach (var x in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!(x is SkinnedMeshRenderer) && !(x is MeshRenderer)) { x.enabled = false; continue; } var src = x.sharedMaterials; var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++) dst[i] = paint(src[i] != null && src[i].HasProperty("_BaseMap") ? src[i].GetTexture("_BaseMap") : null); x.sharedMaterials = dst; x.SetPropertyBlock(null); for (int i = 0; i < src.Length; i++) x.SetPropertyBlock(null, i); x.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; x.receiveShadows = false; x.sortingOrder = World3D.MeshSortingOrder + 12; if (x is SkinnedMeshRenderer k) k.forceMatrixRecalculationPerRender = true; r.Parts.Add(x);
            }
            r.Pose("idle", 0f); return r;
        }

        /// <summary>O gesto que uma magia toca neste corpo, e o instante em que ela acontece.</summary>
        public static string GestureOf(SpellDef s, out float hit)
        {
            hit = 0.5f; if (s == null) return "cast"; if (s.effect == SpellEffect.Leap) { hit = 0.2f; return "dash"; }
            if (TryPrep(s.effect, out var prep)) { hit = PrepContact(prep); return prep == PrepKind.Fury ? "fury" : prep == PrepKind.Flow ? "flow" : prep == PrepKind.Aim ? "aim" : "stone"; }
            if (TryFire(s, out var kind)) { hit = DashFx.FireContact(kind); return FireClips[(int)kind]; } return "cast";
        }
    }
}
