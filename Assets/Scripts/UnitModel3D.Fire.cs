using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Magias de fogo no corpo (2026-12-26): o gesto de cada uma, o braço que vira magma e o corpo Queimando (borda em brasa, chaminhas,
    /// fumacinha e faíscas, com clarão quando o fogo tira vida). Só leitura da unidade; nada aqui é lido pela regra.
    /// </summary>
    public partial class UnitModel3D
    {
        private static readonly string[] FireClips = { "snap", "burst", "boil", "magma", "lance", "jet", "cure", "mire", "tide", "shard", "sand", "wall", "gust", "step", "sight" };
        private FireKind _fireKind; private float _fireT = -1f, _fireW, _fireBeat, _fireRate = 1f; private PoseBank.Clip _fireClip; private string _fireBeast; private DashFx.Cast _fireCast;
        private static readonly List<Renderer> _parts = new List<Renderer>(); private static readonly List<Material> _mats = new List<Material>();   // reaproveitadas: pintar o corpo não gera lixo a cada quadro
        private float _burn, _burnFlash, _arm, _blade; private int _burnHp; private bool _burnOn; private Transform[] _burnBones; private Transform _burnModel;

        /// <summary>Que magia de fogo é esta (pela combinação de elementos), se for uma.</summary>
        public static bool TryFire(SpellDef s, out FireKind kind)
        {
            kind = FireKind.Snap; if (s != null && s.effect == SpellEffect.Foresight) { kind = FireKind.Sight; return true; } if (s == null || s.IsPhysical || (s.PrimaryElement != SpellElement.Fire && s.PrimaryElement != SpellElement.Water && s.PrimaryElement != SpellElement.Earth && s.PrimaryElement != SpellElement.Air)) return false;
            var with = s.IsPair ? s.elements[1] : SpellElement.None;
            if (s.PrimaryElement == SpellElement.Air) { kind = with == SpellElement.Magic ? FireKind.Step : FireKind.Gust; return true; }
            if (s.PrimaryElement == SpellElement.Earth) { kind = with == SpellElement.Air ? FireKind.Sand : with == SpellElement.Magic ? FireKind.Wall : FireKind.Shard; return true; }
            if (s.PrimaryElement == SpellElement.Water) { kind = with == SpellElement.Earth ? FireKind.Cure : with == SpellElement.Air ? FireKind.Mire : with == SpellElement.Magic ? FireKind.Tide : FireKind.Jet; return true; }
            kind = with == SpellElement.Air ? FireKind.Burst : with == SpellElement.Water ? FireKind.Boil : with == SpellElement.Earth ? FireKind.Magma : with == SpellElement.Magic ? FireKind.Lance : FireKind.Snap; return true;
        }

        /// <summary>
        /// Toca o gesto e a magia juntos. <paramref name="feet"/> = chão no ponto do alvo (lido a cada quadro), <paramref name="reach"/> = meia largura
        /// da área em mundo (0 = alvo único), <paramref name="mass"/> = altura do alvo, <paramref name="grow"/> = tamanho da magia. Sem clipe próprio, o corpo solta a magia como antes e os efeitos saem igual.
        /// </summary>
        public DashFx.Cast PlayFire(FireKind kind, System.Func<Vector3> feet, float mass, float reach, float grow = 1f, int extra = 0, List<(System.Func<Vector3>, float)> folk = null)
        {
            if (_deathT >= 0f) return null;
            _attackT = _hitT = _blockT = _dodgeT = _releaseT = _flexT = _pushT = _victoryT = _prepT = -1f;
            _fireKind = kind; _fireT = 0f; _fireRate = DashFx.FireRate(grow); _fireBeat = DashFx.FireContact(kind) + 0.12f; string name = kind == FireKind.Gust && (extra & DashFx.GustPull) != 0 ? "pull" : FireClips[(int)kind];
            _fireBeast = _beast != null && _beast.Length(name) > 0f ? name : null; _fireClip = _beast == null && UsesOwnClips ? _own.GetFire(name, _hasShield, _hasOffWeapon, TwoHandStaff, TwoHandAxe, Style == AttackStyle.Shoot, Unarmed) : null;
            if (_fireClip == null && _fireBeast == null) { _releaseT = 0f; _castColor = kind <= FireKind.Lance ? DashFx.Flames.Outer : kind == FireKind.Tide ? DashFx.Mana.Outer : kind == FireKind.Mire ? DashFx.Mire.Outer : kind == FireKind.Sight ? DashFx.Arcane.Outer : kind >= FireKind.Gust ? DashFx.Gusty.Outer : kind >= FireKind.Shard ? DashFx.Grit.Outer : DashFx.Sea.Outer; }
            float size = _scale > 0f ? _scale : 1f; return _fireCast = Application.isPlaying || DashFxInEditor ? DashFx.Runner.CastFire(kind, this, () => FireHand(kind), feet, size, mass > 0f ? mass : size, reach, grow, extra, () => WaterRod(kind), folk) : null;
        }
        /// <summary>Há um gesto de magia de fogo tocando? (testes)</summary>
        public bool CastingFire => _fireT >= 0f;
        /// <summary>Força da brasa no corpo: 0 apagado, 1 queimando (testes).</summary>
        public float BurnLevel => _burn;

        /// <summary>De onde a magia sai: a mão livre, a ponta da arma ou, com o arco, a mão da flecha e depois o arco.</summary>
        private Vector3 FireHand(FireKind k)
        {
            if (k == FireKind.Sight) return Brow();
            if (k > FireKind.Lance) return WaterHand(k);
            if (_beast != null) return k == FireKind.Snap || k == FireKind.Magma ? HandPoint(true) : MuzzleWorld;   // o urso risca e soca com a pata, o resto sai da boca
            bool bow = Style == AttackStyle.Shoot, free = _weaponT != null && !_hasShield && !_hasOffWeapon && !TwoHandStaff && !TwoHandAxe && !bow;
            if (bow) return (k == FireKind.Boil && _fireT > 0.3f) || k == FireKind.Lance ? HandPoint(false) + _root.forward * 0.12f * _scale : Finger(true);
            if (_weaponT == null) return Finger(!(k == FireKind.Boil && _fireT > 0.3f));   // desarmado: a direita joga a água, a esquerda aponta o fogo
            if (free && k != FireKind.Magma && k != FireKind.Lance && !(k == FireKind.Boil && _fireT > 0.3f)) return Finger(false);
            return WeaponLine(out _, out var tip) ? tip : MuzzleWorld;
        }
        private Vector3 Finger(bool right)
        {
            var b = _skeleton != null ? _skeleton.GetBoneTransform(right ? HumanBodyBones.RightMiddleIntermediate : HumanBodyBones.LeftMiddleIntermediate) : null; if (b != null) return b.position;
            Vector3 h = HandPoint(right); return h + _root.forward * 0.05f * _scale;
        }

        private float FirePose(float dt)
        {
            if (_fireT < 0f) return 0f;
            bool leaving = _fireT > _fireBeat && (_moveSpeed > 0.2f || _attackT >= 0f || _releaseT >= 0f || _prepT >= 0f || IsChanneling); _fireT += leaving ? dt * 3f : dt * _fireRate;
            if (_fireKind == FireKind.Step && _fireCast != null && _fireCast.Clock < DashFx.SkyDown) _fireT = _fireCast.Clock;   // no salto o corpo e o vento andam no mesmo relógio
            if (_fireCast != null && _fireCast.Hold) _fireT = Mathf.Min(_fireT, _fireCast.Waits);   // o braço espera junto com a magia
            float len = _fireClip != null ? _fireClip.length : _fireBeast != null ? _beast.Length(_fireBeast) : 1f; if (_fireT >= len) { _fireT = -1f; return 0f; }
            return Mathf.Clamp01(Mathf.Min(_fireT / 0.05f, (len - _fireT) / 0.12f));
        }

        private void FireEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return;
            float size = _scale > 0f ? _scale : 1f; var u = _unit; bool burning = !u.IsDead && _deathT < 0f && u.burningTicks > 0, hurt = false;
            // Queimando: entra aceso, fica fraco e acende de novo a cada vida que o fogo tira.
            if (burning && _burn <= 0f) { _burnFlash = 1f; hurt = true; _burnHp = u.currentHP; } else if (burning && u.currentHP < _burnHp) { _burnFlash = 1f; hurt = true; }
            _burnHp = u.currentHP; _burn = Mathf.MoveTowards(_burn, burning ? 1f : 0f, dt * (burning ? 9f : 2.2f)); _burnFlash = Mathf.MoveTowards(_burnFlash, 0f, dt / 0.42f);
            // Magma: a lava sobe da mão pelo braço, segura no soco e esfria soltando fumaça.
            float want = _fireT >= 0f && _fireKind == FireKind.Magma && _fireT < 0.56f ? Mathf.Clamp01((_fireT - 0.04f) / 0.20f) : 0f; _arm = Mathf.MoveTowards(_arm, want, dt * (want > _arm ? 12f : 2.2f));
            if (_burn > 0.01f && burning) DashFx.Runner.KeepBurn(this, BurnBones(), size, OnBody(_burn), hurt);
            // Lâmina em brasa: a Fúria que queima. A arma fica incandescente, com chamas; no golpe, um arco de fogo.
            bool lit = Holds(PrepKind.Fury) && u.furyBurn && !(_prepT >= 0f && _prepKind == PrepKind.Fury && _prepT < FuryCoat); _blade = Mathf.MoveTowards(_blade, lit ? 1f : 0f, dt * (lit ? 5f : 2.6f));
            if (_blade > 0.01f) { bool swing = _attackT >= 0f; if (Style == AttackStyle.Shoot ? ShaftLine(out var a, out var b) : WeaponLine(out a, out b)) DashFx.Runner.KeepBlade((this, 0), a, b, size, OnBody(_blade), swing && Style != AttackStyle.Shoot); if (_offWeaponT != null && OffLine(out a, out b)) DashFx.Runner.KeepBlade((this, 1), a, b, size, OnBody(_blade), swing); }
            if (_burn <= 0f && _arm <= 0f && _blade <= 0f) { if (_burnOn) PaintBurn(size, false); return; }
            PaintBurn(size, true);
        }

        /// <summary>Onde as chaminhas nascem: ombros, braços, peito, cabeça e quadril.</summary>
        private Transform[] BurnBones()
        {
            if (_burnModel == _model && _burnBones != null) return _burnBones; _burnModel = _model; var list = new List<Transform>();
            if (_skeleton != null) foreach (var b in new[] { HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.Head, HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg }) { var t = _skeleton.GetBoneTransform(b); if (t != null) list.Add(t); }
            if (list.Count == 0 && _model != null) foreach (var r in _model.GetComponentsInChildren<SkinnedMeshRenderer>()) foreach (var t in r.bones) if (t != null && list.Count < 12 && !list.Contains(t)) list.Add(t);
            if (list.Count == 0 && _root != null) list.Add(_root); return _burnBones = list.ToArray();
        }

        private static readonly int BurnBodyId = Shader.PropertyToID("_BurnBody"), BurnArmId = Shader.PropertyToID("_BurnArm"), BurnFlashId = Shader.PropertyToID("_BurnFlash"), BurnClockId = Shader.PropertyToID("_BurnClock"), BurnHeatId = Shader.PropertyToID("_BurnHeat"), BurnHandId = Shader.PropertyToID("_BurnHand");
        private static MaterialPropertyBlock _burnBlock;
        private void PaintBurn(float size, bool on)
        {
            _burnOn = on; if (_root == null) return; _burnBlock ??= new MaterialPropertyBlock(); Vector3 h = _beast != null ? HandPoint(true) : Vector3.Lerp(HandPoint(true), Elbow(), 0.40f); bool fists = _blade > 0f && _weaponT == null; float arm = fists ? Mathf.Max(_arm, _blade) : _arm, r = Mathf.Max(size * 0.21f * Mathf.Sqrt(_arm), fists ? size * 0.12f * Mathf.Sqrt(_blade) : 0f); if (fists && _arm <= 0f) h = HandPoint(true);
            _root.GetComponentsInChildren(_parts); foreach (var x in _parts)
            {
                bool item = x is MeshRenderer; if (!item && !(x is SkinnedMeshRenderer)) continue; bool held = item && ((_weaponT != null && x.transform.IsChildOf(_weaponT)) || (_offWeaponT != null && x.transform.IsChildOf(_offWeaponT)));
                x.GetSharedMaterials(_mats); for (int i = 0, n = _mats.Count; i < n; i++)
                {
                    x.GetPropertyBlock(_burnBlock, i); _burnBlock.SetFloat(BurnBodyId, on ? _burn * (item ? 0.35f : 1f) : 0f); _burnBlock.SetFloat(BurnArmId, on && (!item || held) ? arm : 0f); _burnBlock.SetFloat(BurnHeatId, on && held ? _blade * (1f + 0.35f * _auras[(int)PrepKind.Fury].Flash) : 0f); _burnBlock.SetFloat(BurnFlashId, on ? _burnFlash : 0f); _burnBlock.SetFloat(BurnClockId, _idleClock);
                    _burnBlock.SetVector(BurnHandId, new Vector4(h.x, h.y, h.z, held ? size : r)); x.SetPropertyBlock(_burnBlock, i);
                }
            }
        }
        /// <summary>Do cabo à ponta da arma da mão esquerda, com as medidas da direita (as duas são do mesmo porte).</summary>
        private bool OffLine(out Vector3 a, out Vector3 b)
        {
            a = b = Vector3.zero; if (_offWeaponT == null || !WeaponLine(out _, out _) || _weaponSpan == null) return false;
            a = _offWeaponT.TransformPoint(_weaponSpan[0]); b = _offWeaponT.TransformPoint(_weaponSpan[1]); return true;
        }
        private Vector3 Elbow() { var b = _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.RightLowerArm) : null; return b != null ? b.position : HandPoint(true); }
    }
}
