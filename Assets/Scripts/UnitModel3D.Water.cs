using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Magias de água no corpo (2026-12-26): de onde a água sai, em volta do que ela gira e o corpo Encharcado (pele molhada, pingos com pocinha nos pés e
    /// fitas de água nas pernas). Só leitura da unidade; nada aqui é lido pela regra.
    /// </summary>
    public partial class UnitModel3D
    {
        private float _wet; private bool _wetOn; private Vector3[] _wetLegs; private int _burnLeft;
        /// <summary>Quanto o corpo está encharcado: 0 seco, 1 molhado (testes).</summary>
        public float WetLevel => _wet;

        /// <summary>De onde a água sai: a mão livre, a ponta da arma, o arco ou, na Lama desarmada, o punho que bate no chão.</summary>
        private Vector3 WaterHand(FireKind k)
        {
            if (_beast != null) return k == FireKind.Mire || k == FireKind.Shard || k == FireKind.Wall ? HandPoint(true) : MuzzleWorld; bool bow = Style == AttackStyle.Shoot;
            if (bow) return k == FireKind.Jet ? HandPoint(false) + _root.forward * 0.12f * _scale : Finger(true);
            if (_weaponT == null) return k == FireKind.Cure ? Vector3.Lerp(Finger(true), Finger(false), 0.5f) : Finger(true);
            bool free = !_hasShield && !_hasOffWeapon && !TwoHandStaff && !TwoHandAxe; if (free && k != FireKind.Mire && k != FireKind.Wall) return Finger(false);
            return WeaponLine(out _, out var tip) ? tip : MuzzleWorld;
        }

        /// <summary>A reta em volta da qual a água gira no preparo: o antebraço da mão livre ou a arma inteira.</summary>
        private (Vector3, Vector3) WaterRod(FireKind k)
        {
            Vector3 hand = WaterHand(k); if (_beast != null || _skeleton == null) return (hand - _root.forward * 0.35f * _scale, hand);
            bool bow = Style == AttackStyle.Shoot, free = _weaponT != null && !_hasShield && !_hasOffWeapon && !TwoHandStaff && !TwoHandAxe && !bow;
            if (bow && k == FireKind.Jet) { var e = _skeleton.GetBoneTransform(HumanBodyBones.LeftLowerArm); return (e != null ? e.position : HandPoint(false), hand); }
            if (!bow && _weaponT != null && !(free && k != FireKind.Mire) && WeaponLine(out var a, out var b)) return (a, b);
            var elbow = _skeleton.GetBoneTransform(free && k != FireKind.Mire ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); return (elbow != null ? elbow.position : HandPoint(true), hand);
        }

        private void WaterEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return;
            float size = _scale > 0f ? _scale : 1f; var u = _unit; bool wet = !u.IsDead && _deathT < 0f && u.soakedRounds > 0; _wet = Mathf.MoveTowards(_wet, wet ? 1f : 0f, dt * (wet ? 4.5f : 1.2f));
            int left = u.IsDead ? 0 : u.burningTicks; if (_burnLeft > 1 && left == 0 && !u.IsDead) DashFx.Runner.Douse(_root.position + Vector3.up * size * 0.55f, size); _burnLeft = left;   // apagado antes da hora: foi a água ou o Bálsamo
            if (_wet > 0.01f) DashFx.Runner.KeepWet(this, BurnBones(), WetLegs(), _root.position, size, OnBody(_wet));
            if (_wet <= 0f && !_wetOn) return; _wetClock += dt; PaintWet(_wet > 0f);
        }

        /// <summary>Tornozelo e joelho de cada perna; sem esqueleto humano, uma reta curta em cada lado do corpo.</summary>
        private Vector3[] WetLegs()
        {
            if (_skeleton != null)
            {
                _wetLegs ??= new Vector3[4]; var a = _skeleton.GetBoneTransform(HumanBodyBones.LeftFoot); var b = _skeleton.GetBoneTransform(HumanBodyBones.LeftLowerLeg); var c = _skeleton.GetBoneTransform(HumanBodyBones.RightFoot); var d = _skeleton.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                if (a != null && b != null && c != null && d != null) { _wetLegs[0] = a.position; _wetLegs[1] = b.position; _wetLegs[2] = c.position; _wetLegs[3] = d.position; return _wetLegs; }
            }
            float s = _scale > 0f ? _scale : 1f; Vector3 p = _root.position, r = _root.right * s * 0.16f, f = _root.forward * s * 0.22f, up = Vector3.up * s * 0.22f; return _wetLegs = new[] { p + r + f, p + r + f + up, p - r + f, p - r + f + up, p + r - f, p + r - f + up, p - r - f, p - r - f + up };
        }

        private static readonly int WetId = Shader.PropertyToID("_WetBody"), WetClockId = Shader.PropertyToID("_WetClock"); private float _wetClock;
        private void PaintWet(bool on)
        {
            _wetOn = on; if (_root == null) return; _burnBlock ??= new MaterialPropertyBlock();
            _root.GetComponentsInChildren(_parts); foreach (var x in _parts)
            {
                if (!(x is MeshRenderer) && !(x is SkinnedMeshRenderer)) continue;
                x.GetSharedMaterials(_mats); for (int i = 0, n = _mats.Count; i < n; i++) { x.GetPropertyBlock(_burnBlock, i); _burnBlock.SetFloat(WetId, on ? _wet : 0f); _burnBlock.SetFloat(WetClockId, _wetClock); x.SetPropertyBlock(_burnBlock, i); }
            }
        }
    }
}
