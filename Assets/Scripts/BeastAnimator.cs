using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Mistura os clipes de uma fera com esqueleto próprio (não Humanoid). Mesma ideia do <see cref="ClipAnimator"/>:
    /// a cada quadro pede-se "este clipe, neste instante, com este peso" e a pose é misturada osso a osso.
    /// </summary>
    public sealed class BeastAnimator
    {
        private readonly GameObject _go;
        private readonly MonsterClips _set;
        private readonly Dictionary<string, AnimationClip> _clips = new Dictionary<string, AnimationClip>();
        private readonly Transform[] _bones;
        private readonly Quaternion[] _rot;
        private readonly Vector3[] _pos;
        private bool _any;

        public BeastAnimator(GameObject go, MonsterClips set)
        {
            _go = go; _set = set;
            foreach (var c in set.Clips) if (c != null) _clips[c.name] = c;
            var bones = new List<Transform>();
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                foreach (var b in smr.bones)
                    if (b != null && !bones.Contains(b)) bones.Add(b);
            _bones = bones.ToArray();
            _rot = new Quaternion[_bones.Length];
            _pos = new Vector3[_bones.Length];
        }

        public MonsterClips Set => _set;
        public float Length(string clip) => _clips.TryGetValue(clip, out var c) ? c.length : 0f;

        public void Begin() => _any = false;

        /// <summary>Soma um clipe por cima do que já foi pedido neste quadro. A primeira camada vale inteira.</summary>
        public void Layer(string clip, float time, float weight, bool loop = false)
        {
            if (weight <= 0.001f || !_clips.TryGetValue(clip, out var c)) return;
            c.SampleAnimation(_go, loop ? Mathf.Repeat(time, c.length) : Mathf.Clamp(time, 0f, c.length));
            float w = _any ? Mathf.Clamp01(weight) : 1f;
            for (int i = 0; i < _bones.Length; i++)
            {
                _rot[i] = _any ? Quaternion.Slerp(_rot[i], _bones[i].localRotation, w) : _bones[i].localRotation;
                _pos[i] = _any ? Vector3.Lerp(_pos[i], _bones[i].localPosition, w) : _bones[i].localPosition;
            }
            _any = true;
        }

        public void Apply()
        {
            if (!_any) return;
            for (int i = 0; i < _bones.Length; i++) { _bones[i].localRotation = _rot[i]; _bones[i].localPosition = _pos[i]; }
        }
    }
}
