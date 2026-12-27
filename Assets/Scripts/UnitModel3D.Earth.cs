using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Terra no corpo (2026-12-26): pés presos pelas lascas quando o passo é cortado, com um tropeço no fim, e as pontas de metal dos Espinhos, que saltam
    /// quando alguém bate. Só leitura da unidade; nada aqui é lido pela regra.
    /// </summary>
    public partial class UnitModel3D
    {
        private float _trip = -1f, _thornLevel; private Transform[] _thornBones; private Transform _thornModel;

        /// <summary>O passo foi cortado: as lascas fincam em volta dos pés, seguram um instante e o corpo tropeça quando elas quebram.</summary>
        public void PinFeet()
        {
            if (!(Application.isPlaying || DashFxInEditor) || _deathT >= 0f) return; float size = _scale > 0f ? _scale : 1f; DashFx.Runner.PinFeet(_root.parent != null ? _root.parent : _root, size); _trip = 0.72f;
        }
        /// <summary>Alguém bateu em quem tem Espinhos.</summary>
        public void JabThorns(Vector3 toward) { if (Application.isPlaying || DashFxInEditor) DashFx.Runner.JabThorns(this, toward); }
        /// <summary>Tamanho das pontas agora: 0 sem Espinhos (testes).</summary>
        public float ThornLevel => _thornLevel;

        private void EarthEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return; float size = _scale > 0f ? _scale : 1f; var u = _unit;
            if (_trip >= 0f && (_trip -= dt) < 0f && _deathT < 0f && !u.IsDead && _attackT < 0f && _fireT < 0f && _moveSpeed < 0.2f) PlayHit();
            bool on = !u.IsDead && _deathT < 0f && u.thornsDamage > 0 && u.stoneSkinRounds > 0; _thornLevel = Mathf.MoveTowards(_thornLevel, on ? 0.85f + 0.15f * Mathf.Min(2, u.thornsDamage) : 0f, dt * 4f);
            if (_thornLevel > 0.01f) DashFx.Runner.KeepThorns(this, ThornBones(), size, OnBody(_thornLevel));
        }

        /// <summary>Ombros, braços e costas: onde as pontas nascem.</summary>
        private Transform[] ThornBones()
        {
            if (_thornModel == _model && _thornBones != null) return _thornBones; _thornModel = _model; var list = new System.Collections.Generic.List<Transform>();
            if (_skeleton != null) foreach (var b in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, HumanBodyBones.UpperChest }) { var t = _skeleton.GetBoneTransform(b); if (t != null) list.Add(t); }
            if (list.Count == 0) foreach (var t in BurnBones()) if (t != null && list.Count < 7) list.Add(t); return _thornBones = list.ToArray();
        }
    }
}
