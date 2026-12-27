using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>As cinco magias físicas de preparo.</summary>
    public enum PrepKind { Fury, Stone, Magic, Flow, Aim }

    /// <summary>
    /// Magias físicas no corpo (2026-12-26, escolhas do Marcus): o gesto de cada uma e o que fica nele enquanto o bônus dura. Fúria = haki
    /// que estoura e escurece a arma; Pele de pedra e Escudo mágico = metal leve no corpo e forte na arma (aço / índigo); Esquiva perfeita =
    /// onda no chão; Teleguiado = fitas de vento na flecha. Fraco à espera, aceso na hora do uso.
    /// Só leitura da unidade: o desenho percebe sozinho quando o bônus entra, é gasto ou quebra, e nada aqui é lido pela regra.
    /// </summary>
    public partial class UnitModel3D
    {
        /// <summary>Em que segundo do clipe a magia "acontece": o estouro, a batida, o primeiro deslize e o começo do sopro.</summary>
        public static float PrepContact(PrepKind k) => k == PrepKind.Fury ? 0.27f : k == PrepKind.Flow ? 0.12f : k == PrepKind.Aim ? 0.30f : 0.26f;
        /// <summary>Quanto a batalha espera antes de seguir; o resto do gesto é coberto pela ação seguinte.</summary>
        public static float PrepBeat(PrepKind k) => k == PrepKind.Fury ? 0.62f : k == PrepKind.Flow ? 0.66f : k == PrepKind.Aim ? 0.60f : 0.50f;
        private const float FuryCoat = 0.58f;   // a arma escurece depois do grito, já erguida

        public static bool TryPrep(SpellEffect fx, out PrepKind kind)
        {
            kind = fx == SpellEffect.PrepFury ? PrepKind.Fury : fx == SpellEffect.PrepStoneSkin ? PrepKind.Stone : fx == SpellEffect.PrepMagicShield ? PrepKind.Magic
                 : fx == SpellEffect.PrepFlow ? PrepKind.Flow : PrepKind.Aim;
            return SpellResolver.IsPrep(fx);
        }

        private sealed class Aura { public bool On; public float Level, Flash, Front = Whole; public int Charges; }
        private const float Whole = 1000f;   // frente do metal: cobre tudo
        private readonly Aura[] _auras = { new Aura(), new Aura(), new Aura(), new Aura(), new Aura() };
        private PrepKind _prepKind; private float _prepT = -1f; private int _prepStep, _prepGhosts; private AnimationClip _prepClip; private string _prepBeast;
        private Vector3 _frontAt; private bool _frontOnWeapon;
        private float _crackle, _pushWait = -1f, _breath;
        private bool _metalOn;

        /// <summary>Toca o gesto da magia. Sem clipe próprio (fera, só o escudo na mão), o corpo se retesa como antes e os efeitos saem igual.</summary>
        public void PlayPrep(PrepKind kind)
        {
            if (_deathT >= 0f) return;
            _attackT = _hitT = _blockT = _dodgeT = _releaseT = _flexT = _pushT = _victoryT = -1f;
            _prepKind = kind; _prepT = 0f; _prepStep = 0; _prepGhosts = 0;
            string name = kind == PrepKind.Fury ? "fury" : kind == PrepKind.Flow ? "flow" : kind == PrepKind.Aim ? "aim" : "stone";
            _prepBeast = _beast != null && _beast.Length(name) > 0f ? name : null;
            _prepClip = _beast == null && UsesOwnClips ? OwnClip(name) : null;
            if (_prepClip == null && _prepBeast == null) _flexT = 0f;
        }
        /// <summary>Há um gesto de magia física tocando? (testes)</summary>
        public bool Preparing => _prepT >= 0f;
        /// <summary>Força do efeito que está no corpo: 0 apagado, 1 aceso (testes).</summary>
        public float AuraLevel(PrepKind k) => _auras[(int)k].Level;

        private bool Holds(PrepKind k)
        {
            var u = _unit; if (u.IsDead || _deathT >= 0f) return false;
            switch (k)
            {
                case PrepKind.Fury: return u.furyReady > 0f;
                case PrepKind.Stone: return u.stoneSkinRounds > 0 && u.physBarrier > 0;
                case PrepKind.Magic: return u.magicShieldRounds > 0 && u.magicBarrier > 0;
                case PrepKind.Flow: return u.perfectDodges > 0;
                default: return u.curveReady;
            }
        }
        /// <summary>O que é gasto a cada uso: quando diminui, o efeito acende.</summary>
        private int Charges(PrepKind k)
        {
            var u = _unit;
            return k == PrepKind.Fury ? (u.furyReady > 0f ? u.furyCharges + 1 : 0) : k == PrepKind.Stone ? u.physBarrier : k == PrepKind.Magic ? u.magicBarrier : k == PrepKind.Flow ? u.perfectDodges : (u.curveReady ? u.curveCharges + 1 : 0);
        }

        /// <summary>Peso e instante do gesto neste quadro.</summary>
        private float PrepPose(float dt)
        {
            if (_prepT < 0f) return 0f;
            // Já saiu para a ação seguinte: a volta à guarda acelera, para não deslizar.
            bool leaving = _prepT > PrepBeat(_prepKind) && (_moveSpeed > 0.2f || _attackT >= 0f || _releaseT >= 0f || IsChanneling);
            _prepT += leaving ? dt * 3f : dt;
            float len = _prepClip != null ? _prepClip.length : _prepBeast != null ? _beast.Length(_prepBeast) : 0.95f;
            if (_prepT >= len) { _prepT = -1f; return 0f; }
            return Mathf.Clamp01(Mathf.Min(_prepT / 0.05f, (len - _prepT) / 0.12f));
        }

        // ---------------------------------------------------------------- efeitos e metal, depois da pose

        private void PrepEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return;
            float size = _scale > 0f ? _scale : 1f; Vector3 feet = transform.position; bool any = _prepT >= 0f;
            if (!any) foreach (PrepKind k in Kinds) if (_auras[(int)k].Level > 0f || Holds(k)) { any = true; break; }
            if (!any) { if (_metalOn) ClearMetal(); return; }
            var fx = DashFx.Runner;
            if (_prepT >= 0f) PrepMoments(fx, size, feet);

            foreach (PrepKind k in Kinds)
            {
                var a = _auras[(int)k]; bool on = Holds(k) && !(_prepT >= 0f && _prepKind == k && _prepT < (k == PrepKind.Fury ? (_beast != null ? 0.66f : FuryCoat) : PrepContact(k)));   // a fera escurece quando as patas voltam ao chão
                int left = Charges(k);
                if (on && !a.On)
                {   // entrou: o metal cresce a partir da batida (ou do peito, em quem recebeu de um aliado)
                    bool metal = k == PrepKind.Fury || !(_auras[(int)PrepKind.Stone].On || _auras[(int)PrepKind.Magic].On);
                    a.Flash = 1f; a.Front = metal ? 0f : Whole;
                    if (metal && k <= PrepKind.Magic) { _frontOnWeapon = k == PrepKind.Fury; if (_prepT < 0f || k == PrepKind.Fury) _frontAt = k == PrepKind.Fury ? HandPoint(true) : feet + Vector3.up * size * 0.55f; }
                }
                else if (a.On && left < a.Charges) Used(fx, k, a, left, size, feet);
                a.On = on; a.Charges = left;
                a.Flash = Mathf.MoveTowards(a.Flash, 0f, dt / (k == PrepKind.Fury ? 0.7f : 0.55f));
                a.Level = Mathf.MoveTowards(a.Level, on ? 1f : 0f, dt * (on ? 7f : 5f));
                if (a.Front < Whole) { a.Front += dt * size * (k == PrepKind.Fury ? 3.4f : 5.2f); if (a.Front > size * 2f) a.Front = Whole; }
            }

            PaintMetal(size);
            var fury = _auras[(int)PrepKind.Fury];
            if (fury.Level > 0.5f && !InSky && (_crackle -= dt) <= 0f && WeaponLine(out var wa, out var wb))
            {
                _crackle = Mathf.Lerp(0.34f, 0.05f, fury.Flash) * (0.7f + 0.6f * Mathf.Abs(Mathf.Sin(_idleClock * 7.3f)));
                fx.Crackle(wa, wb, size, fury.Flash);
            }
            float tide = _auras[(int)PrepKind.Flow].Level * Mathf.Lerp(0.22f, 0.75f, _auras[(int)PrepKind.Flow].Flash);
            if (_prepT >= 0f && _prepKind == PrepKind.Flow) tide = Mathf.Max(tide, Mathf.Clamp01(Mathf.Min((_prepT - 0.06f) / 0.14f, (0.92f - _prepT) / 0.26f)));
            if (tide > 0.01f) fx.KeepTide(transform, size, OnBody(tide));
            var aim = _auras[(int)PrepKind.Aim]; bool blowing = _prepT >= 0f && _prepKind == PrepKind.Aim;
            if ((aim.Level > 0f || blowing) && ShaftLine(out var sa, out var sb))
            {   // no sopro a espiral nasce na ponta e corre até a mão; depois fica fraca, enrolada
                float grow = blowing ? Mathf.Clamp01((_prepT - 0.30f) / 0.24f) : 1f, force = Mathf.Max(aim.Level * 0.30f, blowing && _prepT > 0.30f ? Mathf.Clamp01((1.0f - _prepT) / 0.35f) : 0f, aim.Flash * aim.Level);
                if (_attackT >= 0f && _arrowSeen != null && _arrowSeen.Length > 0 && !_arrowSeen[0].enabled) force = 0f;   // a flecha já saiu: o vento foi com ela
                fx.KeepWrap(this, sb, sa, size, OnBody(force), grow);
            }
            if (_pushWait >= 0f && ((_pushWait -= dt) < 0f || _moveSpeed > 1f)) { _pushWait = -1f; fx.Push(transform, _dodgeDir, size); }
        }
        private static readonly PrepKind[] Kinds = { PrepKind.Fury, PrepKind.Stone, PrepKind.Magic, PrepKind.Flow, PrepKind.Aim };
        private Vector3 _dodgeDir;

        /// <summary>Os marcos do gesto: o que sai do corpo em cada instante.</summary>
        private void PrepMoments(DashFx fx, float size, Vector3 feet)
        {
            var k = _prepKind; bool steel = k == PrepKind.Stone || k == PrepKind.Magic; Color tone = k == PrepKind.Magic ? DashFx.Indigo : DashFx.Steel;
            if (_prepStep == 0)
            {
                _prepStep = 1;
                if (steel) fx.Gather(transform, size, tone, PrepContact(k));
            }
            if (_prepStep == 1 && _prepT >= PrepContact(k))
            {
                _prepStep = 2; AudioManager.I?.PlayNamed(k == PrepKind.Fury ? "sfx_fury" : k == PrepKind.Stone ? "sfx_stone" : k == PrepKind.Magic ? "sfx_shield_magic" : k == PrepKind.Flow ? "sfx_flow" : "sfx_aim");
                if (k == PrepKind.Fury) fx.Haki(feet, size);
                if (steel) { _frontAt = StrikePoint(feet, size); fx.Clang(_frontAt, feet, size, tone); }
            }
            if (k == PrepKind.Flow && _prepT > 0.17f + 0.15f * _prepGhosts && _prepGhosts < 3) { _prepGhosts++; fx.LeaveGhost(_root, 0.40f, 0.30f); }
            if (k == PrepKind.Aim && _prepT > 0.30f && _prepT < 0.60f && _prepT > _breath + 0.02f && ShaftLine(out var a, out var b)) { _breath = _prepT; fx.Breath(b, (a - b).normalized, size); }
            if (_prepT < 0.1f) _breath = 0f;
        }

        /// <summary>O bônus foi usado: acende. Se acabou no uso, dá o último clarão antes de apagar.</summary>
        private void Used(DashFx fx, PrepKind k, Aura a, int left, float size, Vector3 feet)
        {
            a.Flash = 1f; Vector3 front = feet + Vector3.up * size * 0.52f + (_root != null ? _root.forward : Vector3.forward) * size * 0.22f;
            switch (k)
            {
                case PrepKind.Fury:
                    if (_attackT < 0f) break;
                    AudioManager.I?.PlayNamed("sfx_fury", null, 0.55f);
                    fx.HakiHit(_attackTarget + Vector3.up * size * 0.45f, size); if (_blade > 0.3f) fx.BladeHit(_attackTarget + Vector3.up * size * 0.45f, size);
                    break;
                case PrepKind.Stone: case PrepKind.Magic:
                    // Zerou com rounds sobrando = quebrou; zerou porque o tempo acabou = só apaga.
                    bool timeLeft = k == PrepKind.Stone ? _unit.stoneSkinRounds > 0 : _unit.magicShieldRounds > 0; Color tone = k == PrepKind.Magic ? DashFx.Indigo : DashFx.Steel;
                    if (left > 0) { fx.Guarded(front, size, tone); AudioManager.I?.PlayNamed("sfx_guard"); }
                    else if (timeLeft) { fx.Shatter(feet, size, tone); AudioManager.I?.PlayNamed("sfx_shatter"); }
                    else a.Flash = 0f;
                    break;
                case PrepKind.Flow:
                    if (_unit.perfectRounds > 0) { AudioManager.I?.PlayNamed("sfx_flow_push"); _pushWait = 0.12f; _dodgeDir = _root != null ? -_root.forward : Vector3.back; } else a.Flash = 0f;
                    break;
            }
        }

        /// <summary>Onde a batida acontece: no escudo, no pé do cajado ou do machado de duas mãos, ou no meio da arma; sem nada nas mãos, entre os punhos.</summary>
        private Vector3 StrikePoint(Vector3 feet, float size)
        {
            if (_hasShield && _offhandT != null) { var r = _offhandT.GetComponentInChildren<Renderer>(); if (r != null) return r.bounds.center; }
            if ((TwoHandStaff || TwoHandAxe) && WeaponLine(out var a, out _)) return new Vector3(a.x, feet.y + 0.1f, a.z);
            if (WeaponLine(out var p, out var q)) return Vector3.Lerp(p, q, 0.45f);
            return (HandPoint(true) + HandPoint(false)) * 0.5f;
        }

        private readonly Transform[] _handBones = new Transform[2]; private Transform _handModel;
        private Vector3 HandPoint(bool right)
        {
            if (_handModel != _model)
            {   // guarda os ossos: isto roda a cada quadro enquanto o bônus dura
                _handModel = _model;
                for (int i = 0; i < 2; i++) _handBones[i] = _skeleton != null ? _skeleton.GetBoneTransform(i == 0 ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand) : _beast != null && _model != null ? World3D.FindPart(_model, i == 0 ? "R_Hand" : "L_Hand") : null;
            }
            var h = _handBones[right ? 0 : 1];
            return h != null ? h.position : transform.position + Vector3.up * _scale * 0.5f;
        }

        /// <summary>Do cabo à ponta da arma da direita, em mundo; sem arma, um trecho em pé que passa pela mão.</summary>
        private bool WeaponLine(out Vector3 a, out Vector3 b)
        {
            a = b = Vector3.zero;
            if (_weaponT == null) { a = HandPoint(true) - Vector3.up * _scale * 0.08f; b = a + Vector3.up * _scale * 0.34f; return _skeleton != null || _beast != null; }
            if (_weaponSpan == null) MeasureWeapon();
            a = _weaponT.TransformPoint(_weaponSpan[0]); b = _weaponT.TransformPoint(_weaponSpan[1]);
            return true;
        }
        /// <summary>A haste que recebe o vento: a flecha quando ela está na mão, senão a arma.</summary>
        private bool ShaftLine(out Vector3 a, out Vector3 b)
        {
            if (_arrowT != null && _nockBone != null)
            {
                float len = 2f * ArrowTail * _arrowT.lossyScale.x; a = _nockBone.position; b = a + _nockBone.forward * len;
                return true;
            }
            return WeaponLine(out a, out b);
        }
        private Vector3[] _weaponSpan;
        private void MeasureWeapon()
        {
            float lo = 0f, hi = 0.45f; bool first = true;
            foreach (var f in _weaponT.GetComponentsInChildren<MeshFilter>())
            {
                if (f.sharedMesh == null) continue; var m = _weaponT.worldToLocalMatrix * f.transform.localToWorldMatrix; var c = f.sharedMesh.bounds;
                for (int i = 0; i < 8; i++) { float y = m.MultiplyPoint3x4(c.center + Vector3.Scale(c.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))).y; if (first) { lo = hi = y; first = false; } lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); }
            }
            _weaponSpan = new[] { new Vector3(0f, lo, 0f), new Vector3(0f, hi, 0f) };
        }

        // ---------------------------------------------------------------- metal nos materiais

        private static readonly int MetalBodyId = Shader.PropertyToID("_MetalBody"), MetalArmId = Shader.PropertyToID("_MetalArm"), MetalGlowId = Shader.PropertyToID("_MetalGlow"), MetalPhaseId = Shader.PropertyToID("_MetalPhase"), MetalColorId = Shader.PropertyToID("_MetalColor"),
            MetalRimId = Shader.PropertyToID("_MetalRim"), MetalFrontId = Shader.PropertyToID("_MetalFront"), HandAId = Shader.PropertyToID("_HandA"), HandBId = Shader.PropertyToID("_HandB");
        private static readonly Color SteelBase = new Color(0.10f, 0.10f, 0.12f), IndigoBase = new Color(0.07f, 0.06f, 0.32f), HakiBase = new Color(0.030f, 0.016f, 0.028f), HakiRim = new Color(0.80f, 0.10f, 0.16f);
        private static MaterialPropertyBlock _metalBlock;

        private void PaintMetal(float size)
        {
            Aura fury = _auras[0], stone = _auras[1], magic = _auras[2]; float skin = Mathf.Max(stone.Level, magic.Level), sum = stone.Level + magic.Level;
            if (skin <= 0f && fury.Level <= 0f) { if (_metalOn) ClearMetal(); return; }
            float lit = Mathf.Max(stone.Flash * stone.Level, magic.Flash * magic.Level), mix = sum > 0f ? magic.Level / sum : 0f;
            Color skinBase = Color.Lerp(SteelBase, IndigoBase, mix), skinRim = Color.Lerp(DashFx.Steel, DashFx.Indigo, mix);
            float body = skin * Mathf.Lerp(0.17f, 0.85f, lit), arm = Mathf.Max(skin * Mathf.Lerp(0.50f, 1f, lit), fury.Level * 0.95f), weapon = Mathf.Max(skin * Mathf.Lerp(0.72f, 1f, lit), fury.Level);
            float skinFront = Mathf.Min(stone.On || stone.Level > 0f ? stone.Front : Whole, magic.On || magic.Level > 0f ? magic.Front : Whole);
            bool rage = fury.Level > 0.01f; float reach = size * (_beast != null ? 0.26f : rage && skin <= 0f ? 0.15f : 0.20f);
            Vector3 r = HandPoint(true), l = HandPoint(false); bool left = _weaponT == null || _hasOffWeapon || TwoHandStaff || TwoHandAxe || _beast != null || !rage;
            if (Style == AttackStyle.Shoot) left = true;
            _metalBlock ??= new MaterialPropertyBlock(); _metalOn = true;
            _root.GetComponentsInChildren(_parts); foreach (var x in _parts)
            {
                bool item = x is MeshRenderer; if (!item && !(x is SkinnedMeshRenderer)) continue;
                bool black = rage && (item ? !IsShield(x.transform) : skin <= 0f);   // com a pele de metal, o corpo fica na cor dela e só a arma escurece
                x.GetSharedMaterials(_mats); int n = _mats.Count;
                for (int i = 0; i < n; i++)
                {
                    x.GetPropertyBlock(_metalBlock, i);
                    _metalBlock.SetFloat(MetalBodyId, item ? (black ? weapon : skin * Mathf.Lerp(0.72f, 1f, lit)) : body); _metalBlock.SetFloat(MetalArmId, item ? 0f : arm);
                    _metalBlock.SetFloat(MetalGlowId, black ? fury.Flash * 0.8f : lit * 0.7f); _metalBlock.SetFloat(MetalPhaseId, _idleClock * 0.55f); _metalBlock.SetColor(MetalColorId, black ? HakiBase : skinBase); _metalBlock.SetColor(MetalRimId, black ? HakiRim * Mathf.Lerp(0.30f, 1f, fury.Flash) : skinRim);
                    float front = black ? fury.Front : skinFront; Vector3 at = black && _frontOnWeapon ? r : _frontAt; _metalBlock.SetVector(MetalFrontId, new Vector4(at.x, at.y, at.z, front));
                    _metalBlock.SetVector(HandAId, new Vector4(r.x, r.y, r.z, reach)); _metalBlock.SetVector(HandBId, new Vector4(l.x, l.y, l.z, left ? reach : 0f));
                    x.SetPropertyBlock(_metalBlock, i);
                }
            }
        }

        private bool IsShield(Transform t) => _hasShield && _offhandT != null && t.IsChildOf(_offhandT);

        private void ClearMetal()
        {
            _metalOn = false; if (_root == null) return; _metalBlock ??= new MaterialPropertyBlock();
            _root.GetComponentsInChildren(_parts); foreach (var x in _parts)
                for (int i = 0, n = Slots(x); i < n; i++) { x.GetPropertyBlock(_metalBlock, i); _metalBlock.SetFloat(MetalBodyId, 0f); _metalBlock.SetFloat(MetalArmId, 0f); x.SetPropertyBlock(_metalBlock, i); }
        }
        private static int Slots(Renderer x) { x.GetSharedMaterials(_mats); return _mats.Count; }
    }
}
