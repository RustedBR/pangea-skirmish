using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Corpo 3D low-poly de uma unidade (substitui o sprite TinyTactics na tela).
    ///
    /// A Unit continua dona de toda a lógica e dos sprites: este componente só ESCONDE o
    /// sprite do corpo e espelha o estado dele no modelo — direção (quadrante de tela),
    /// tint (seleção, mira, dano), fade de morte — e anima por código: caminhada quando a
    /// unidade se desloca e golpe quando a Unit toca a animação de ataque.
    /// </summary>
    public partial class UnitModel3D : MonoBehaviour
    {
        private const float CharacterHeight = 0.93f;   // altura do modelo em unidades do OBJ
        private const float TurnSpeed = 720f;          // graus/s

        private Unit _unit;
        private SpriteRenderer _body, _footprint;
        private Transform _root, _model;
        private Transform _armL, _armR, _legL, _legR, _head, _tail;
        private Transform _legFL, _legFR, _legBL, _legBR;
        private bool _monster;
        private BeastAnimator _beast;       // fera com esqueleto próprio: tudo por clipe (AnimateBeast)
        private float _scale, _footprintScale;
        private float _yaw = 135f, _targetYaw = 135f;
        private Vector3 _lastPos;
        private float _walkPhase, _walkBlend;
        private float _attackT = -1f, _attackDur = 0.4f;

        /// <summary>Como a unidade golpeia: decide a coreografia do ataque.</summary>
        public enum AttackStyle { Slash, Chop, Thrust, Shoot, Bite }
        /// <summary>Estilo de golpe da arma equipada (feras sempre mordem).</summary>
        public AttackStyle Style { get; private set; } = AttackStyle.Slash;
        /// <summary>Animação de ação em curso ("" = nenhuma). Para testes e depuração.</summary>
        public string CurrentAction =>
            _deathT >= 0f ? "death" : _attackT >= 0f ? "attack" : _blockT >= 0f ? "block" : _dodgeT >= 0f ? "dodge"
          : _hitT >= 0f ? "hit" : _releaseT >= 0f ? "release" : _leapT >= 0f ? "leap" : _flexT >= 0f ? "flex" : IsChanneling ? "cast" : "";

        private bool _attackPower;
        private bool _shotFired;
        private Vector3 _attackTarget;
        /// <summary>A próxima flecha é desenhada por outro (voo teleguiado): recebe de onde sai e quanto tempo tem até o impacto.</summary>
        public System.Action<Vector3, float> ShotOverride;
        private Transform _weaponT, _torso;
        private Quaternion _weaponRest = Quaternion.identity;
        private float _hitT = -1f, _blockT = -1f, _dodgeT = -1f, _deathT = -1f, _releaseT = -1f, _leapT = -1f, _flexT = -1f;
        private float _blockDur = 0.6f, _leapDur = 0.45f, _dodgeSide = 1f;
        private Vector3 _leapFrom;
        private float _castBlend;
        private GameObject _castOrb;
        private Color _castColor = Color.white;
        private bool _soulReleased;

        /// <summary>Conjurando magia Elemental (a fila está parada numa Spell não-Física)?</summary>
        public bool IsChanneling
        {
            get
            {
                if (_unit == null || _unit.IsDead || _unit.queue.Count == 0) return false;
                var q = _unit.queue[0];
                // Só depois de paga: no Dash seguido de magia ela já está na frente da fila, mas ainda não começou (o orbe nascia, sumia e nascia de novo).
                if (q.Type != ActionType.Spell || !(q.Paid || q.Elapsed > 0)) return false;
                var d = q.Spell.Def;
                return d != null && !d.IsPhysical;
            }
        }
        private Color _lastTint = new Color(-1, -1, -1, -1);
        private readonly Dictionary<string, Color> _colors = new Dictionary<string, Color>();
        private SpriteRenderer[] _hidden = new SpriteRenderer[0];
        private int _frame;

        public static UnitModel3D Attach(Unit unit, SpriteRenderer body, SpriteRenderer footprint,
                                         Color teamColor, string resourcePath, float spriteHeight, WeaponDef weapon)
        {
            var m = unit.gameObject.AddComponent<UnitModel3D>();
            m._unit = unit;
            m._body = body;
            m._footprint = footprint;
            m._footprintScale = footprint != null ? footprint.transform.localScale.x : 1f;
            m._monster = LooksLikeMonster(unit, resourcePath);
            m.Build(teamColor, spriteHeight, weapon);
            return m.enabled ? m : null;
        }

        private static bool LooksLikeMonster(Unit u, string resourcePath)
        {
            string s = ((resourcePath ?? "") + "|" + (u.definitionId ?? "") + "|" + (u.unitName ?? "")).ToLowerInvariant();
            foreach (var k in new[] { "monster", "monstro", "beast", "besta", "fera", "wolf", "lobo", "boar", "javali", "dragon", "urso", "bear" })
                if (s.Contains(k)) return true;
            return false;
        }

        private Color _builtTeamColor; private float _builtSpriteHeight;

        /// <summary>2026-11-30: trocou de arma/escudo pelo inventário → remonta o boneco com as mãos novas.</summary>
        public void RebuildEquipment(WeaponDef weapon, string offhandId)
        {
            if (_monster || _root == null) return;
            Destroy(_root.gameObject);
            _root = null; _hasShield = _hasOffWeapon = _offIsAxe = _offIsWand = false; _offWeaponT = null; _bow = null; _arrowT = null; _arrowSeen = null; _offhandT = null; _weaponSpan = null; _metalOn = false;
            Build(_builtTeamColor, _builtSpriteHeight, weapon);
            EquipOffhand(offhandId);
        }

        private void Build(Color teamColor, float spriteHeight, WeaponDef weapon)
        {
            _builtTeamColor = teamColor; _builtSpriteHeight = spriteHeight;
            _groundOffset = 0f;
            _root = new GameObject("Model3D").transform;
            _root.SetParent(transform, false);

            ModelName = _monster ? MonsterModelFor(_unit) : CharacterModelFor(_unit, weapon);
            _mainWeaponId = weapon != null ? weapon.id : "";
            var go = World3D.Spawn(ModelName, _root);
            if (go == null) { enabled = false; Destroy(_root.gameObject); return; }
            _model = go.transform;

            // Altura na tela parecida com a do sprite antigo; o monstro é mais baixo e comprido.
            _scale = spriteHeight * (_monster ? 0.62f : 0.80f) / CharacterHeight;

            _beast = null;
            var beastSet = _monster ? go.GetComponentInChildren<MonsterClips>() : null;
            if (beastSet != null && beastSet.Get("idle") != null)
            {   // fera com esqueleto e clipes próprios (urso, 2026-12-22)
                Style = AttackStyle.Slash;
                _scale *= beastSet.ScaleMul;
                _beast = new BeastAnimator(go, beastSet);
                _headBone = World3D.FindPart(_model, beastSet.HeadBone);
            }
            else if (_monster)
            {
                Style = AttackStyle.Bite;
                _head  = MakePivot("Head", 0f, 0.5f, -1f);
                _tail  = MakePivot("Tail", 0f, 1f, 1f);
                _legFL = MakePivot("LegFL", 0f, 1f, 0f);
                _legFR = MakePivot("LegFR", 0f, 1f, 0f);
                _legBL = MakePivot("LegBL", 0f, 1f, 0f);
                _legBR = MakePivot("LegBR", 0f, 1f, 0f);
            }
            else if (SetupBoneRig(go))
            {
                EquipWeaponModel(weapon);
                // Com animações o arco vai na mão esquerda (a direita puxa a corda), como um arqueiro de verdade.
                bool bowLeft = _clipAnim != null && Style == AttackStyle.Shoot && _weaponT != null;
                if (bowLeft)
                {
                    var top = _weaponT;
                    while (top.parent != null && top.parent != _armR) top = top.parent;
                    if (top.parent == _armR) top.SetParent(_armL, false);
                }
                GripInHand(_weaponT, "Weapon", bowLeft);
                BindToBone(_weaponT, bowLeft, false);
                BindGripBone(bowLeft);
                if (bowLeft) SetupBow();
            }
            else
            {
                _head = MakePivot("Head", 0f, -1f, 0f);
                _torso = World3D.FindPart(_model, "Torso");
                _armL = MakePivot("ArmL", 0f, 1f, 0f);
                _armR = MakePivot("ArmR", 0f, 1f, 0f);
                _legL = MakePivot("LegL", 0f, 1f, 0f);
                _legR = MakePivot("LegR", 0f, 1f, 0f);
                EquipWeaponModel(weapon);
                // O Tanque não nasce mais com escudo fixo (2026-11-15): mostra o que estiver na mão esquerda (EquipOffhand).
            }

            if (teamColor.a > 0.01f && teamColor != Color.white)
                _colors["team"] = new Color(teamColor.r, teamColor.g, teamColor.b, 1f);
            else if (_footprint != null)
                _colors["team"] = new Color(_footprint.color.r, _footprint.color.g, _footprint.color.b, 1f);

            _lastPos = transform.position;
            LateUpdate();
        }

        /// <summary>
        /// Cria um pivô na borda da parte (fx/fy/fz ∈ [-1,1] sobre os bounds da malha) e
        /// re-parenta a parte nele, para girar o membro pela articulação e não pela origem.
        /// </summary>
        private Transform MakePivot(string partName, float fx, float fy, float fz)
        {
            var part = World3D.FindPart(_model, partName);
            if (part == null) return null;
            var mf = part.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            var b = mf.sharedMesh.bounds;
            var local = b.center + Vector3.Scale(b.extents, new Vector3(fx, fy, fz));

            var pivot = new GameObject(partName + "Pivot").transform;
            pivot.SetParent(part.parent, false);
            pivot.localPosition = part.localPosition + part.localRotation * Vector3.Scale(part.localScale, local);
            // Nó de ajuste (2026-11-14): fica entre a articulação (animada) e a peça; guarda o ajuste do editor de rig.
            var rig = new GameObject(partName + "Rig").transform;
            rig.SetParent(pivot, false);
            part.SetParent(rig, true);
            // Corpo com ajuste só para uma arma (ex.: braços do Arqueiro com arco, 2026-11-15) usa a chave do par.
            var asset = RigOffsets.Get();
            string key = asset != null && asset.Find(RigOffsets.PairKey(ModelName, _mainWeaponId), partName) != null
                ? RigOffsets.PairKey(ModelName, _mainWeaponId) : ModelName;
            _rigKeys[partName] = key;
            RigOffsets.Apply(rig, key, partName);
            _rigs[partName] = rig;
            return pivot;
        }

        /// <summary>Envolve um acessório (arma, escudo) num nó de ajuste e aplica o que foi salvo.</summary>
        /// <summary>
        /// Acessórios guardam o ajuste por par corpo + item (2026-11-15): "Warrior+IronSword" e "Warrior+IronAxe"
        /// são ajustes diferentes, e um Mago com espada não herda a inclinação do cajado.
        /// </summary>
        private Transform WrapRig(Transform item, string partName, string itemModel, string defaultBody = null)
        {
            if (item == null) return null;
            var rig = new GameObject(partName + "Rig").transform;
            rig.SetParent(item.parent, false);
            item.SetParent(rig, false);
            string key = RigOffsets.PairKey(ModelName, itemModel);
            _rigKeys[partName] = key;
            var asset = RigOffsets.Get();
            string from = "";
            if (asset != null)
            {
                from = asset.ResolveAccessory(ModelName, itemModel, partName, partName == "Weapon" ? "ArmR" : "ArmL",
                                              defaultBody, _mainWeaponId, out var p, out var r, out var sc);
                rig.localPosition = p; rig.localRotation = r; rig.localScale = sc;
            }
            _rigSources[partName] = from;
            _rigs[partName] = rig;
            return rig;
        }

        private readonly Dictionary<string, string> _rigSources = new Dictionary<string, string>();
        /// <summary>De onde veio o ajuste do acessório: a própria chave, outro corpo (espelhado) ou "" (pose padrão).</summary>
        public string RigSource(string partName) => _rigSources.TryGetValue(partName, out var k) ? k : RigKey(partName);

        private string _mainWeaponId = "";
        /// <summary>Id da arma principal (decide os ajustes por par corpo+arma).</summary>
        public string MainWeaponId => _mainWeaponId;
        private readonly Dictionary<string, string> _rigKeys = new Dictionary<string, string>();
        /// <summary>Chave em que o ajuste da peça é salvo: o modelo do corpo, ou corpo+item nos acessórios.</summary>
        public string RigKey(string partName) => _rigKeys.TryGetValue(partName, out var k) ? k : ModelName;

        private readonly Dictionary<string, Transform> _rigs = new Dictionary<string, Transform>();
        /// <summary>Nós de ajuste deste modelo (peça → nó). Usado pelo editor de rig.</summary>
        public IReadOnlyDictionary<string, Transform> Rigs => _rigs;

        /// <summary>Nome do modelo do corpo em uso (Warrior, Mage, MonsterAlpha...). Para testes e depuração.</summary>
        public string ModelName { get; private set; }
        /// <summary>Nome do modelo da arma na mão direita, ou null.</summary>
        public string WeaponModelName { get; private set; }

        /// <summary>
        /// Classe → modelo. A definição da unidade decide; sem definição (personagem criado pelo
        /// jogador), a arma decide: cajado/varinha = Mago, arco = Arqueiro, machado/espada = Guerreiro.
        /// </summary>
        public static string CharacterModelFor(Unit u, WeaponDef weapon)
        {
            // Aparência escolhida pelo jogador na criação tem prioridade sobre tudo.
            string chosen = FbxBody(u.modelId);
            if (!string.IsNullOrEmpty(chosen) && World3D.Has(chosen)) return chosen;
            return CharacterModelFor(u.definitionId, u.unitName, weapon);
        }

        /// <summary>
        /// 2026-12-19: todo personagem (jogador, unidades padrão e inimigos) usa o modelo do Tripo com esqueleto.
        /// Os ids dos corpos antigos feitos por script (perfis salvos, montagens rápidas) caem no FBX equivalente.
        /// </summary>
        public static string FbxBody(string body)
        {
            switch (body)
            {
                case "Warrior":   return "GuerreiroFbx";
                case "Mage":      return "MagoFbx";
                case "Archer":    return "ArqueiraFbx";
                case "Tank":      return "TanqueFbx";
                case "Character": return "AventureiroFbx";
                default:          return body;
            }
        }

        /// <summary>
        /// Corpo antigo em que o item foi pensado (Warrior para espadas/machados, Mage para cajados, Archer para arcos).
        /// Fica nos ids antigos de propósito: os ajustes de arma salvos em RigOffsets são desses corpos.
        /// </summary>
        public static string DefaultBodyFor(string itemId) =>
            LegacyBodyFor("", "", WeaponCatalog.Get(itemId) ?? new WeaponDef { id = itemId });

        /// <summary>Mesma regra sem uma Unit (prévia da criação de personagem).</summary>
        public static string CharacterModelFor(string definitionId, string unitName, WeaponDef weapon)
        {
            string legacy = LegacyBodyFor(definitionId, unitName, weapon);
            string fbx = FbxBody(legacy);
            return World3D.Has(fbx) ? fbx : legacy;
        }

        private static string LegacyBodyFor(string definitionId, string unitName, WeaponDef weapon)
        {
            string s = ((definitionId ?? "") + "|" + (unitName ?? "")).ToLowerInvariant();
            string pick = null;
            if (s.Contains("tank") || s.Contains("tanque")) pick = "Tank";
            else if (s.Contains("archer") || s.Contains("arqueir")) pick = "Archer";
            else if (s.Contains("mage") || s.Contains("mago") || s.Contains("maga")) pick = "Mage";
            else if (s.Contains("warrior") || s.Contains("guerreir")) pick = "Warrior";
            else if (weapon != null)
            {
                string id = (weapon.id ?? "").ToLowerInvariant();
                if (id.Contains("staff") || id.Contains("wand") || id.Contains("scepter")) pick = "Mage";
                else if (id.Contains("bow")) pick = "Archer";
                else if (id.Contains("axe") || id.Contains("hatchet") || id.Contains("sword")) pick = "Warrior";
            }
            return World3D.Has(pick) ? pick : "Character";
        }

        /// <summary>Modelo de uma fera.</summary>
        public static string MonsterModelFor(Unit u)
        {
            // 2026-12-24 (Marcus): toda fera é o urso, o único bicho com modelo e animações próprios. O tamanho segue o corpo dela no grid.
            return World3D.Has("Urso") ? "Urso" : "Monster";
        }

        private bool _hasShield, _hasOffWeapon;
        private Transform _offWeaponT, _offhandT;   // segunda arma; escudo
        private bool _offIsAxe, _offIsWand;

        /// <summary>Mão esquerda (GDD-021): escudo ou arma de 1 mão aparecem no modelo; armaduras não.</summary>
        public void EquipOffhand(string offhandId)
        {
            EquipOffhandItem(offhandId);
            PickOwnClips();
        }

        private void EquipOffhandItem(string offhandId)
        {
            if (_armL == null) return;
            var item = ItemCatalog.Get(offhandId);
            if (item != null && item.isShield) { EquipShield(); return; }
            var w = Equipment.OffhandWeapon(offhandId);
            if (w == null) return;
            _hasOffWeapon = true;
            _offIsAxe = StyleFor(w.id) == AttackStyle.Chop;
            _offIsWand = StyleFor(w.id) == AttackStyle.Thrust;
            string model = World3D.Has(w.id) ? w.id : (w.id.ToLowerInvariant().Contains("axe") || w.id == "Hatchet") ? "IronAxe" : "Sword";
            if (!World3D.Has(model)) model = "Sword";
            var go = World3D.Spawn(model, _armL);
            if (go == null) return;
            go.transform.localPosition = new Vector3(0f, -0.29f, 0.07f);
            go.transform.localRotation = Quaternion.Euler(18f, 0f, 0f);
            WrapRig(go.transform, "Offhand", model, DefaultBodyFor(model));
            if (!GripInHand(go.transform, "Offhand", true)) PutInHand(go.transform, _handL);
            BindToBone(go.transform, true, false);
            _offWeaponT = go.transform;
            BindGripBone(true);
        }

        private void EquipShield()
        {
            if (_hasShield) return;
            if (_armL == null || !World3D.Has("Shield")) return;
            _hasShield = true;
            var go = World3D.Spawn("Shield", _armL);
            if (go == null) return;
            _offhandT = go.transform;
            go.transform.localPosition = new Vector3(-0.07f, -0.22f, 0.05f);
            go.transform.localRotation = Quaternion.Euler(0f, -70f, 0f);
            go.transform.localScale = Vector3.one * 0.85f;
            WrapRig(go.transform, "Shield", "Shield", "Tank");   // escudo nasce no Tanque
            BindShield(go.transform);                             // no antebraço do esqueleto, com as animações
        }

        /// <summary>
        /// Escudo das animações: preso por fora do antebraço esquerdo, no meio dele, com o umbo (+Z do modelo) para
        /// fora do braço e a alça (+Y) para o cotovelo. Calculado na pose de descanso, então segue o antebraço em
        /// qualquer clipe; no bloqueio o antebraço cruza o peito e a frente do escudo vira para o inimigo.
        /// </summary>
        private void BindShield(Transform shield)
        {
            if (_clipAnim == null || _skeleton == null || shield == null || _armL == null || _model == null) return;
            var fore = _skeleton.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            if (fore == null) return;
            Transform top = shield;
            while (top.parent != null && top.parent != _armL) top = top.parent;
            if (top.parent != _armL) return;
            Vector3 elbow = _foreRestL.GetColumn(3), wrist = _handRestL.GetColumn(3);
            Vector3 along = (wrist - elbow).normalized;
            Vector3 outward = Vector3.ProjectOnPlane(_armL.InverseTransformDirection(-_model.right), along).normalized;
            if (along.sqrMagnitude < 0.5f || outward.sqrMagnitude < 0.5f) { BindToBone(shield, true, true); return; }
            PickOwnClips();
            if (UsesOwnClips) outward = Quaternion.AngleAxis(_own.ShieldTurn, along) * outward;
            Vector3 center = Vector3.Lerp(elbow, wrist, 0.5f) + outward * ShieldOffset;
            var pose = Matrix4x4.TRS(center, Quaternion.LookRotation(outward, -along), Vector3.one * ShieldScale);
            Matrix4x4 local = _foreRestL.inverse * pose;
            for (var t = shield; t != top; t = t.parent) { t.localPosition = Vector3.zero; t.localRotation = Quaternion.identity; t.localScale = Vector3.one; }
            top.SetParent(fore, false);
            top.localPosition = local.GetColumn(3);
            top.localRotation = local.rotation;
            top.localScale = local.lossyScale;
        }

        private const float ShieldOffset = 0.08f;   // do eixo do antebraço até o meio do escudo (espaço do pivô do ombro)
        private const float ShieldScale = 0.8f;     // escudo do Tripo tem 0,6 de diâmetro

        private void EquipWeaponModel(WeaponDef w)
        {
            if (w == null || _armR == null) return;
            // Modelo próprio da arma (o nome do OBJ é o id do catálogo) antes das famílias genéricas.
            if (World3D.Has(w.id))
            {
                var own = World3D.Spawn(w.id, _armR);
                if (own != null)
                {
                    own.transform.localPosition = new Vector3(0f, -0.29f, 0.07f);
                    WeaponModelName = w.id;
                    SetWeapon(own.transform, StyleFor(w.id));
                    WrapRig(own.transform, "Weapon", w.id, DefaultBodyFor(w.id));
                    return;
                }
            }
            string id = (w.id ?? "").ToLowerInvariant();
            string model = "Sword";
            // O nome decide primeiro (cajados também têm alcance longo); alcance é só desempate.
            // (Afinidade elemental não serve de critério: toda arma do catálogo é conduíte.)
            if (id.Contains("staff") || id.Contains("cajado") || id.Contains("wand")) model = "Staff";
            else if (id.Contains("bow") || id.Contains("arco") || id.Contains("sling")) model = "Bow";
            else if (!id.Contains("sword") && !id.Contains("axe") && !id.Contains("spear")
                     && !id.Contains("dagger") && w.KindRange >= 4) model = "Bow";

            var go = World3D.Spawn(model, _armR);
            if (go == null) return;
            WeaponModelName = model;
            // Mão: ponta de baixo do braço (o pivô fica no ombro, a ~0.32 acima da mão).
            go.transform.localPosition = new Vector3(0f, -0.29f, 0.07f);
            SetWeapon(go.transform, StyleFor(model));
            WrapRig(go.transform, "Weapon", model, DefaultBodyFor(model));
        }

        public static AttackStyle StyleFor(string weaponOrModel)
        {
            string id = (weaponOrModel ?? "").ToLowerInvariant();
            if (id.Contains("bow")) return AttackStyle.Shoot;
            if (id.Contains("axe") || id.Contains("hatchet")) return AttackStyle.Chop;
            if (id.Contains("staff") || id.Contains("wand") || id.Contains("scepter")) return AttackStyle.Thrust;
            return AttackStyle.Slash;
        }

        /// <summary>
        /// Pose de descanso da arma na mão. Lâminas e machados ficam em guarda (ponta para cima,
        /// levemente à frente) — antes ficavam deitados para a frente como uma lança.
        /// </summary>
        private void SetWeapon(Transform weapon, AttackStyle style)
        {
            _weaponT = weapon; Style = style; _weaponSpan = null;
            _weaponRest = (style == AttackStyle.Slash || style == AttackStyle.Chop) ? Quaternion.Euler(18f, 0f, 0f) : Quaternion.identity;
            weapon.localRotation = _weaponRest;
            PickOwnClips();   // os golpes dependem da arma da direita
        }

        /// <summary>Quadrante de tela (0=NE, 1=SE, 2=SW, 3=NW) → para onde o modelo olha.</summary>
        public void SetScreenQuadrant(int quadrant) => _targetYaw = 45f + 90f * quadrant;

        public void PlayAttack(float duration) => PlayAttack(duration, transform.position + _root.forward, false);

        /// <summary>Golpe conforme a arma. <paramref name="power"/> = Golpe poderoso/Fúria: preparo maior e investida mais longa.</summary>
        public void PlayAttack(float duration, Vector3 targetWorld, bool power, bool counter = false)
        {
            // A fera tem um clipe próprio para o golpe poderoso: não estica, senão o impacto sairia depois do dano.
            _attackDur = Mathf.Max(0.05f, duration) * (power && _beast == null && !UsesOwnClips ? 1.25f : 1f);
            if (_beast != null)
            {   // patada e mordida se alternam; o estilo escolhe também o som do próximo golpe
                _beastAttack = power ? "smash" : counter ? "counter" : Style == AttackStyle.Bite ? "bite" : "slash";
                if (!power && !counter) Style = Style == AttackStyle.Bite ? AttackStyle.Slash : AttackStyle.Bite;
            }
            _attackT = 0f; _attackPower = power; _attackCounter = counter; _attackTarget = targetWorld; _shotFired = false; if (counter) ShotOverride = null;
        }

        /// <summary>Recuo ao levar dano.</summary>
        public void PlayHit() { if (_deathT < 0f) _hitT = 0f; }

        /// <summary>Bloquear: braço/escudo à frente, joelhos dobrados, por <paramref name="hold"/> segundos.</summary>
        public void PlayBlock(float hold = 0.7f, bool intercept = false) { if (_deathT < 0f) { _blockT = 0f; _intercepting = intercept; _blockDur = Mathf.Max(0.2f, hold); } }

        /// <summary>Esquiva ainda tocando (o recuo de dano espera ela terminar).</summary>
        public bool IsDodging => _dodgeT >= 0f && _deathT < 0f;

        /// <summary>Esquiva: pulo lateral curto.</summary>
        public void PlayDodge()
        {
            if (_deathT >= 0f) return;
            _dodgeT = 0f; _dodgeSide = (transform.GetSiblingIndex() & 1) == 0 ? 1f : -1f;
        }

        /// <summary>Morte: o corpo tomba; a alma sai da cabeça e desce para dentro do planeta (GDD-013).</summary>
        /// <summary>Levanta quem volta na descida: sem isto o corpo seguia tombado e sem reagir.</summary>
        public void Revive() { _deathT = -1f; _soulReleased = false; _deathClock = 0f; }

        /// <summary>Comemoração de vitória (braços erguidos) até a próxima ação; só no corpo com animações.</summary>
        public void PlayVictory() { if (_deathT < 0f) _victoryT = 0f; }

        /// <summary>Quanto esperar antes de o corpo sumir (ele encolhe ao sumir): com morte própria, até a queda acabar.</summary>
        public float FallSeconds => UsesOwnClips && _ownDeath != null ? Mathf.Max(0.75f, _ownDeath.length) : 0.75f;

        public void PlayDeath() { if (_deathT < 0f) { _deathT = 0f; _prepT = _fireT = -1f; _deathClock = 0f; _victoryT = -1f; _attackT = _hitT = _blockT = _dodgeT = _releaseT = _leapT = _flexT = _dashT = _pushT = -1f; } }

        /// <summary>Para qualquer gesto no meio e volta à guarda (a execução desta máquina foi cancelada: ressincronia).</summary>
        public void StopActions()
        {
            if (_deathT >= 0f) return;
            _attackT = _hitT = _blockT = _dodgeT = _releaseT = _leapT = _flexT = _dashT = _pushT = _prepT = _fireT = _victoryT = -1f;
            _castBlend = 0f; _pushed = false; _runGait = false; Squeezed = false; ShotOverride = null;
        }

        /// <summary>Solta a magia: braços para a frente. A cor é a do elemento.</summary>
        public void PlayCastRelease(Color elementColor) { if (_deathT < 0f) { _releaseT = 0f; _castColor = elementColor; } }

        /// <summary>Magia Física (Fúria, Pele de pedra, Olho certeiro): o corpo se retesa.</summary>
        public void PlayFlex() { if (_deathT < 0f) _flexT = 0f; }

        /// <summary>
        /// Dash "passo relâmpago" (2026-12-25): <paramref name="wind"/> s de preparo no lugar, <paramref name="fly"/> s de voo (quem chama
        /// move a unidade) e a freada ou, com <paramref name="hit"/>, a trombada de ombro. O corpo aponta para <paramref name="dir"/> (mundo).
        /// <paramref name="end"/>: onde ele para (mundo). Sem clipe próprio, o corpo só corre, como antes.
        /// </summary>
        public void PlayDash(Vector3 dir, float wind, float fly, bool hit, Vector3 end)
        {
            dir.y = 0f;
            if (_deathT >= 0f || !HasDash) return;
            // Dois dashes seguidos: o novo entra por cima da pose em que o antigo estava, sem pulo.
            _dashOldTime = -1f;
            if (_dashT >= 0f) { _dashOldTackle = DashClipAt(_dashT, _dashWind, _dashFly, _dashHit, out _dashOldTime); }
            _dashEnd = end; _dashMoves = (end - transform.position).sqrMagnitude > 0.01f; _dashLeaving = false;
            _dashT = 0f; _dashWind = Mathf.Max(0.01f, wind); _dashFly = Mathf.Max(0f, fly); _dashHit = hit; _dashGhosts = 0; _dashStep = 0;
            _dashDir = dir.sqrMagnitude > 1e-6f ? dir.normalized : _root != null ? _root.forward : Vector3.forward;
            _attackT = _hitT = _blockT = _dodgeT = _releaseT = _flexT = _prepT = _fireT = _pushT = _victoryT = -1f; _castBlend = 0f;
        }
        /// <summary>Este corpo tem a animação nova do dash com o que está nas mãos?</summary>
        public bool HasDash => _beast != null ? _beast.Length("dash") > 0f : UsesOwnClips && _ownDash != null;

        /// <summary>Marcos do clipe do dash, em segundos: dispara, chega à pose de voo, pode segurar até aqui, pé no chão.</summary>
        public const float DashLaunch = 0.20f, DashFlyFrom = 0.34f, DashFlyTo = 0.44f, DashBrake = 0.48f;

        /// <summary>Em que segundo do clipe o dash está em <paramref name="t"/>. Devolve true quando já é a trombada (outro clipe, do zero).</summary>
        public static bool DashClipAt(float t, float wind, float fly, bool hit, out float at)
        {
            if (t < wind) { at = DashLaunch * t / wind; return false; }
            float f = t - wind;
            if (f < fly)
            {   // chega logo à pose de voo e segura; os últimos instantes já buscam o chão (na trombada, não: bate voando)
                float rise = Mathf.Min(0.10f, fly * 0.4f), fall = hit ? 0f : Mathf.Min(0.06f, fly * 0.25f);
                at = f < rise ? Mathf.Lerp(DashLaunch, DashFlyFrom, f / rise)
                   : f < fly - fall ? Mathf.Lerp(DashFlyFrom, DashFlyTo, (f - rise) / Mathf.Max(0.001f, fly - fall - rise))
                   : Mathf.Lerp(DashFlyTo, DashBrake, (f - fly + fall) / Mathf.Max(0.001f, fall));
                return false;
            }
            at = f - fly + (hit ? 0f : DashBrake);
            return hit;
        }

        /// <summary>Anda o relógio do dash; devolve o clipe, o instante e o peso (0 = nenhum).</summary>
        private (bool tackle, float time, float weight) DashPose(float dt, float dashLen, float tackleLen)
        {
            if (_dashT < 0f) return default;
            // Já saiu para a ação seguinte: a volta à guarda acelera, para não deslizar.
            _dashLeaving = _dashT > _dashWind + _dashFly + 0.1f && (_moveSpeed > 0.2f || _attackT >= 0f);
            _dashT += _dashLeaving ? dt * 3f : dt;
            bool tackle = DashClipAt(_dashT, _dashWind, _dashFly, _dashHit, out float at);
            if (tackle && tackleLen <= 0f) { tackle = false; at += DashBrake; }
            float len = tackle ? tackleLen : dashLen;
            if (at >= len) { _dashT = -1f; return default; }
            return (tackle, at, Mathf.Clamp01(Mathf.Min(_dashT / 0.05f, (len - at) / 0.12f)));
        }

        /// <summary>Efeitos do dash nos momentos certos; roda depois da pose, para o vulto copiar o corpo deste quadro.</summary>
        private void DashEffects()
        {
            if (_dashT < 0f || _dashT < _dashWind || !(Application.isPlaying || DashFxInEditor)) return;
            var fx = DashFx.Runner; float size = _scale > 0f ? _scale : 1f, f = _dashT - _dashWind;
            if (_dashStep == 0)
            {
                _dashStep = 1;
                if (_dashMoves) { fx.Launch(transform, _dashDir, size, _dashFly); AudioManager.I?.PlayNamed("sfx_dash"); }
            }
            if (_dashStep == 1)
            {
                if (_dashMoves)
                {   // vultos: um na saída e os outros espalhados pelo voo
                    fx.Follow(transform, _dashDir, size);
                    int want = 1 + Mathf.FloorToInt(Mathf.Min(f / _dashFly * 5f, 3f));   // 0, 20, 40 e 60% do voo: o último não fica por cima do corpo parado
                    if (_dashGhosts < want && _dashGhosts < 4) { _dashGhosts++; fx.LeaveGhost(_root, 0.50f + 0.06f * _dashGhosts, 0.34f + 0.05f * _dashGhosts); }
                }
                if (f >= _dashFly)
                {
                    _dashStep = 2; if (_dashHit) AudioManager.I?.PlayNamed("sfx_tackle");
                    fx.Land(transform, _dashEnd, _dashDir, size, _unit.stats.Footprint * 0.5f * Mathf.Sqrt(2f), _dashHit);
                }
            }
        }
        /// <summary>Testes e vídeo fora do Play.</summary>
        public static bool DashFxInEditor;

        /// <summary>Sendo empurrado: a fera derrapa enquanto o corpo desliza e se recompõe quando para.</summary>
        public void SetPushed(bool on)
        {
            _pushed = on && _deathT < 0f;
            if (_pushed && (_beast != null || (UsesOwnClips && _ownPushed != null))) _pushT = 0f;
        }

        /// <summary>Salto: o modelo descreve um arco de onde estava até a posição atual da unidade.</summary>
        public void PlayLeap(Vector3 fromWorld, float duration = 0.45f)
        {
            if (_deathT >= 0f) return;
            _leapFrom = fromWorld; _leapDur = Mathf.Max(0.15f, duration); _leapT = 0f;
        }

        /// <summary>Ponto de onde saem flechas e magias (mão/ponta da arma, ou a boca da fera).</summary>
        /// <summary>Escala usada nos projéteis deste corpo (flecha do Teleguiado sai com o mesmo tamanho).</summary>
        public float ProjectileScale => _scale > 0f ? _scale : 1f;

        public Vector3 MuzzleWorld
        {
            get
            {
                if (_weaponT != null) return _weaponT.TransformPoint(new Vector3(0f, 0.45f, 0f));
                if (_beast != null && _headBone != null) return _headBone.position + _root.forward * 0.2f * _scale;
                if (_head != null) return _head.position + _root.forward * 0.2f * _scale;
                return transform.position + Vector3.up * 0.6f * _scale;
            }
        }

        /// <summary>De onde sai a magia: a mão esquerda (livre ou com a segunda arma), quando o conjunto próprio conjura com ela; senão (escudo, varinha, cetro ou cajado na direita), a ponta da arma.</summary>
        public Vector3 SpellWorld
        {
            get
            {
                bool left = UsesOwnClips && !_hasShield && !OneHandWand && !TwoHandStaff && _ownCast != null;
                if (left && _offWeaponT != null) return _offWeaponT.TransformPoint(new Vector3(0f, 0.45f, 0f));
                // Com o arco na esquerda, quem conjura é a direita.
                var hand = left && _skeleton != null ? _skeleton.GetBoneTransform(Style == AttackStyle.Shoot ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand) : null;
                return hand != null ? hand.position + _root.forward * 0.08f * _scale : MuzzleWorld;
            }
        }

        /// <summary>Em que fração do golpe a corda solta e a flecha sai.</summary>
        public float ShotAt => UsesOwnClips && Style == AttackStyle.Shoot ? Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f) * _own.BowRelease / _own.StrikeTime : 0.55f;

        /// <summary>Escala do modelo em mundo (para dimensionar efeitos).</summary>
        public float ModelScale => _scale;

        /// <summary>Onde o modelo está de verdade em mundo (para a auditoria 3D, VisualAudit).</summary>
        public Vector3 RootWorld => _root != null ? _root.position : transform.position;
        /// <summary>O modelo está no meio de um Salto?</summary>
        public bool IsLeaping => _leapT >= 0f;

        /// <summary>Para onde o modelo olha, em mundo (palco de animação: posiciona alvo e câmeras).</summary>
        public Vector3 Forward => _root != null ? _root.forward : Vector3.forward;

        /// <summary>Cabeça em mundo: onde mora a alma.</summary>
        public Vector3 HeadWorld3D => _headBone != null ? _headBone.position + Vector3.up * 0.15f * _scale : _head != null ? _head.position + Vector3.up * 0.15f * _scale : transform.position + Vector3.up * 0.8f * _scale;

        // ---------------- esqueleto Humanoid (FBX do Tripo) com a animação por código ----------------
        // Os pivôs de sempre (ArmR, LegL, Head...) são criados vazios nas articulações; depois de animados,
        // a rotação deles é copiada para os ossos. Cotovelos e joelhos ficam na pose original.
        private readonly List<(Transform pivot, Transform bone, Quaternion bind)> _bones = new List<(Transform, Transform, Quaternion)>();
        private Vector3? _handR, _handL;   // mão em relação ao ombro, no espaço do modelo

        private bool SetupBoneRig(GameObject go)
        {
            _bones.Clear(); _handR = _handL = null; _skeleton = null; _clipAnim = null; _headBone = null; _own = null;
            var anim = go.GetComponentInChildren<Animator>();
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) return false;
            StandUpright(anim, _model);
            _groundOffset = SoleHeight(_model);
            Transform Pivot(HumanBodyBones id)
            {
                var bone = anim.GetBoneTransform(id);
                if (bone == null) return null;
                var p = new GameObject(id + "Pivot").transform;
                p.SetParent(_model, false);
                p.position = bone.position;
                _bones.Add((p, bone, Quaternion.Inverse(_model.rotation) * bone.rotation));
                return p;
            }
            Vector3? Hand(Transform arm, HumanBodyBones id)
            {
                var hand = anim.GetBoneTransform(id);
                return arm == null || hand == null ? (Vector3?)null : _model.InverseTransformPoint(hand.position) - arm.localPosition;
            }
            _head = Pivot(HumanBodyBones.Head);
            _armR = Pivot(HumanBodyBones.RightUpperArm);
            _armL = Pivot(HumanBodyBones.LeftUpperArm);
            _legL = Pivot(HumanBodyBones.LeftUpperLeg);
            _legR = Pivot(HumanBodyBones.RightUpperLeg);
            _handR = Hand(_armR, HumanBodyBones.RightHand);
            _handL = Hand(_armL, HumanBodyBones.LeftHand);
            _skeleton = anim;
            anim.enabled = false;
            if (ClipAnimator.Available && _armR != null && _armL != null)
            {
                // Animações do Tripo: a pose de descanso (StandUpright) serve de referência para prender armas aos ossos.
                _clipAnim = new ClipAnimator(anim);
                _walkStride = _clipAnim.MeasureStride("walk");
                _runStride = _clipAnim.MeasureStride("run");
                _headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                _own = go.GetComponentInChildren<WeaponClips>();
                PickOwnClips();
                Matrix4x4 Rest(Transform arm, HumanBodyBones id)
                {
                    var t = anim.GetBoneTransform(id);
                    return t != null ? arm.worldToLocalMatrix * t.localToWorldMatrix : Matrix4x4.identity;
                }
                _handRestR = Rest(_armR, HumanBodyBones.RightHand);
                _handRestL = Rest(_armL, HumanBodyBones.LeftHand);
                _foreRestR = Rest(_armR, HumanBodyBones.RightLowerArm);
                _foreRestL = Rest(_armL, HumanBodyBones.LeftLowerArm);
            }
            return _armR != null && _legL != null;
        }

        /// <summary>
        /// Cotovelo dobrado para a frente (cajado, varinha, cetro): o punho fica de polegar para cima e a arma em pé,
        /// como alguém segura um cajado de verdade. O antebraço é filho do braço, então a curva fica na animação.
        /// </summary>
        public static void BendElbow(Animator anim, Transform model, bool left, float degrees)
        {
            var fore = anim.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            if (fore == null || model == null) return;
            fore.rotation = Quaternion.AngleAxis(-degrees, model.TransformDirection(Vector3.right)) * fore.rotation;
        }

        /// <summary>
        /// Pegada de verdade (2026-12-19): o cabo atravessa o punho fechado do mindinho ao indicador, a lâmina
        /// sai pelo lado do polegar e o fio/cabeça do machado aponta para onde vão os nós dos dedos.
        /// Convenção das armas: cabo na origem, +Y = para onde a lâmina sai, +X = fio/cabeça/barriga do arco.
        /// Devolve posição e rotação no espaço de <paramref name="space"/>. Falso sem os ossos da mão.
        /// </summary>
        public static bool GripPose(Animator anim, Transform space, bool left, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity;
            Transform B(HumanBodyBones id) => anim.GetBoneTransform(id);
            var hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (hand == null || space == null) return false;
            Vector3 L(Transform t) => space.InverseTransformPoint(t.position);
            Vector3 h = L(hand);
            var mid = B(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var idx = B(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            var lit = B(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            var fore = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Vector3 knuckles = mid != null ? L(mid) : idx != null ? L(idx) : (fore != null ? h + (h - L(fore)) * 0.25f : h + Vector3.down * 0.08f);
            Vector3 f = knuckles - h;                 // pulso → nós dos dedos
            float len = Mathf.Max(0.02f, f.magnitude);
            f /= len;
            // Mindinho → indicador (lado do polegar). Sem os dedos: para a frente do corpo.
            Vector3 a = idx != null && lit != null ? L(idx) - L(lit) : Vector3.forward;
            a = Vector3.ProjectOnPlane(a, f);
            if (a.sqrMagnitude < 1e-8f) a = Vector3.ProjectOnPlane(Vector3.forward, f);
            a.Normalize();
            Vector3 z = Vector3.Cross(f, a);
            rot = Quaternion.LookRotation(z, a);      // local X = f, local Y = a
            // Lado da palma: o polegar fica nele; o punho fechado aperta o cabo ali, perto dos nós.
            var thumb = B(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            Vector3 palm = thumb != null ? Vector3.ProjectOnPlane(L(thumb) - h, f) : Vector3.zero;
            palm = Vector3.ProjectOnPlane(palm, a);
            palm = palm.sqrMagnitude > 1e-8f ? palm.normalized : Vector3.zero;
            pos = h + f * (len * 0.85f) + palm * (len * 0.35f);
            return true;
        }

        /// <summary>
        /// Põe o esqueleto na pose do boneco low-poly (tronco ereto, braços e pernas para baixo): a animação
        /// antiga soma ângulos a partir dela, e a pose original de alguns FBX vem agachada.
        /// </summary>
        /// <summary>
        /// Altura da sola acima da origem do modelo, no espaço do pai (vértice mais baixo da malha com esqueleto, na pose
        /// atual). Os corpos do Tripo vêm com a sola 6–8% acima da origem: o corpo flutuava e, na câmera isométrica,
        /// isso aparecia como o personagem fora do meio do footprint, mais para trás (2026-12-19).
        /// </summary>
        public static float SoleHeight(Transform model)
        {
            if (model == null || model.parent == null) return 0f;
            float min = float.MaxValue;
            var mesh = new Mesh();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                smr.BakeMesh(mesh, false);
                var vs = mesh.vertices;
                for (int i = 0; i < vs.Length; i++)
                    min = Mathf.Min(min, model.parent.InverseTransformPoint(smr.transform.TransformPoint(vs[i])).y);
            }
            if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh);
            return min == float.MaxValue ? 0f : min - model.localPosition.y;
        }

        public static void StandUpright(Animator anim, Transform model)
        {
            Transform B(HumanBodyBones id) => anim.GetBoneTransform(id);
            void Aim(Transform bone, Transform child, Vector3 dir)
            {
                if (bone != null && child != null)
                    bone.rotation = Quaternion.FromToRotation(child.position - bone.position, model.TransformDirection(dir)) * bone.rotation;
            }
            Transform footL = B(HumanBodyBones.LeftFoot), footR = B(HumanBodyBones.RightFoot), head = B(HumanBodyBones.Head);
            if (footL == null || footR == null || head == null) return;
            // Alturas no eixo do modelo (o pai é billboard, "para cima" do mundo não serve).
            float Y(Transform t) => model.InverseTransformPoint(t.position).y;
            // Altura do tornozelo: a original, mas nunca abaixo do chão.
            float ground = Mathf.Min(Y(footL), Y(footR));
            ground = Mathf.Max(ground, 0.07f * (Y(head) - ground));
            Quaternion rotL = footL.rotation, rotR = footR.rotation, rotHead = head.rotation;
            Aim(B(HumanBodyBones.Spine), B(HumanBodyBones.Neck), Vector3.up);
            head.rotation = rotHead;
            foreach (float side in new[] { -1f, 1f })
            {
                bool left = side < 0f;
                var arm = B(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                var fore = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                var leg = B(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                var shin = B(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                Aim(arm, fore, new Vector3(side * 0.22f, -1f, 0f));
                var hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                Aim(fore, hand, new Vector3(side * 0.10f, -1f, 0.12f));
                // Mão relaxada (2026-12-19): pulso reto e palma para a coxa, polegar à frente. Alguns FBX vêm
                // com o pulso dobrado segurando o que o desenho tinha (o escudo do Tanque) e a arma saía torta.
                var knuckle = B(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                if (hand != null && fore != null && knuckle != null)
                {
                    Vector3 along = (hand.position - fore.position).normalized;
                    hand.rotation = Quaternion.FromToRotation(knuckle.position - hand.position, along) * hand.rotation;
                    var idx = B(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                    var lit = B(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                    if (idx != null && lit != null)
                    {
                        Vector3 across = Vector3.ProjectOnPlane(idx.position - lit.position, along);
                        Vector3 ahead = Vector3.ProjectOnPlane(model.TransformDirection(Vector3.forward), along);
                        if (across.sqrMagnitude > 1e-10f && ahead.sqrMagnitude > 1e-10f)
                            hand.rotation = Quaternion.FromToRotation(across, ahead) * hand.rotation;
                    }
                }
                Aim(leg, shin, new Vector3(side * 0.05f, -1f, 0f));
                Aim(shin, left ? footL : footR, Vector3.down);
            }
            footL.rotation = rotL; footR.rotation = rotR;
            // Pernas esticadas ficam mais compridas: sobe o corpo para os pés voltarem ao chão.
            var hips = B(HumanBodyBones.Hips);   // o osso, não o objeto: no FBX direto o objeto é o próprio model
            hips.position += model.TransformVector(Vector3.up * (ground - Mathf.Min(Y(footL), Y(footR))));
        }

        private Animator _skeleton;
        /// <summary>Quanto o cotovelo dobra para segurar cajado/varinha/cetro em pé.</summary>
        public const float ElbowForStaff = 75f;

        /// <summary>
        /// Arma na pegada da mão do esqueleto (ver <see cref="GripPose"/>). Um ajuste salvo no editor de rig
        /// para este corpo + arma continua valendo; ajuste herdado do boneco antigo não.
        /// </summary>
        private bool GripInHand(Transform item, string partName, bool left)
        {
            if (item == null || _skeleton == null) return false;
            var arm = left ? _armL : _armR;
            if (arm == null) return false;
            if (!left && item == _weaponT && Style == AttackStyle.Thrust && _clipAnim == null) BendElbow(_skeleton, _model, false, ElbowForStaff);
            if (!GripPose(_skeleton, arm, left, out var pos, out var rot)) return false;
            var rig = item.parent;
            if (RigSource(partName) == RigKey(partName)) { PutInHand(item, left ? _handL : _handR); return true; }   // ajuste próprio salvo
            rig.localPosition = pos; rig.localRotation = rot; rig.localScale = Vector3.one;
            item.localPosition = Vector3.zero;
            if (item == _weaponT) _weaponRest = Quaternion.identity;
            item.localRotation = Quaternion.identity;
            return true;
        }

        // ---------------- animações do Tripo (ClipAnimator, 2026-12-19) ----------------
        private ClipAnimator _clipAnim;
        private Transform _headBone;
        private Matrix4x4 _handRestR, _handRestL, _foreRestR, _foreRestL;   // osso no espaço do pivô do ombro, em descanso
        private float _idleClock, _walkClock, _deathClock, _victoryT = -1f;
        private float _walkStride;          // avanço de uma volta do clipe de andar, no espaço do Animator
        private float _walkRate = 0.6f;     // segundos de clipe por segundo de jogo (segue a velocidade real)
        private const float WalkRateMin = 0.3f, WalkRateMax = 0.65f;   // 1 = o clipe "walk" na velocidade original
        private float _moveSpeed;           // velocidade no chão neste quadro (mundo/s)
        // Corrida (2026-12-19, Marcus: "a andada só casa para pequenos movimentos"): andadas longas correm.
        private float _runStride, _runClock, _runRate = 0.8f, _runBlend;
        private bool _runGait, _gaitMoving;
        private float _groundOffset;        // sola acima da origem do corpo (SoleHeight): o corpo desce isso para pisar no chão
        private const float RunRateMin = 0.5f, RunRateMax = 1.4f;   // 1 = o clipe "run" na velocidade original

        /// <summary>O corpo toca as animações do Tripo (e não a coreografia por código)?</summary>
        public bool UsesClips => _clipAnim != null;

        /// <summary>A próxima andada é longa: o corpo corre em vez de caminhar (volta a caminhar quando para).</summary>
        public void SetRunGait(bool run) => _runGait = run;

        /// <summary>Avança o relógio de um clipe de deslocamento na velocidade que casa o passo com o chão, dentro do teto.</summary>
        private void AdvanceGait(ref float clock, ref float rate, float stride, string clip, float min, float max, float dt)
        {
            float cycle = stride * _clipAnim.WorldScale;
            float len = ClipAnimator.Length(clip);
            if (cycle > 0.001f && len > 0f && _moveSpeed > 0.05f)
                rate = Mathf.Lerp(rate, Mathf.Clamp(_moveSpeed / cycle * len, min, max), Mathf.Clamp01(dt * 6f));
            clock += dt * rate;
        }

        /// <summary>
        /// Com animações, a arma/escudo sai do pivô do ombro e vira filha do osso (mão ou antebraço), mantendo
        /// a pegada calculada na pose de descanso: daí em diante ela segue a mão em qualquer clipe.
        /// </summary>
        private void BindToBone(Transform item, bool left, bool forearm)
        {
            if (_clipAnim == null || _skeleton == null || item == null) return;
            var arm = left ? _armL : _armR;
            var bone = _skeleton.GetBoneTransform(forearm
                ? (left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm)
                : (left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand));
            if (arm == null || bone == null) return;
            Transform top = item;
            while (top.parent != null && top.parent != arm) top = top.parent;
            if (top.parent != arm) return;
            Matrix4x4 rest = forearm ? (left ? _foreRestL : _foreRestR) : (left ? _handRestL : _handRestR);
            Matrix4x4 local = rest.inverse * Matrix4x4.TRS(top.localPosition, top.localRotation, top.localScale);
            top.SetParent(bone, false);
            top.localPosition = local.GetColumn(3);
            top.localRotation = local.rotation;
            top.localScale = local.lossyScale;
        }

        // ---------------- animações próprias por arma (WeaponClips, 2026-12-22) ----------------
        private WeaponClips _own;
        private AnimationClip _ownIdle, _ownWalk, _ownSlash, _ownRun, _ownBlock, _ownHit, _ownDodge, _ownCounter, _ownDeath, _ownCast, _ownRelease, _ownPower, _ownIntercept, _ownSqueeze, _ownPushed, _ownDash, _ownTackle;   // de _ownRun em diante podem faltar: a biblioteca cobre
        private float _ownWalkClock;
        private bool _ownWalking, _attackCounter;
        // Do osso da pegada (eixos do Blender: X = fio, Z = lâmina) para a convenção das armas (Y = lâmina).
        private static readonly Quaternion GripBoneToWeapon = Quaternion.LookRotation(Vector3.up, Vector3.forward);

        /// <summary>Está com um par de mãos que tem animação própria (arma de uma mão, com escudo, com a mão livre ou com uma segunda arma; ou cajado, machado de duas mãos e arco) ou nenhuma arma?</summary>
        public bool UsesOwnClips => _own != null && _ownReady && (_weaponT != null || Unarmed) && (Style == AttackStyle.Slash || OneHandAxe || OneHandWand || TwoHandStaff || TwoHandAxe || Style == AttackStyle.Shoot);
        /// <summary>Nada em nenhuma das mãos: luta com socos e chutes.</summary>
        private bool Unarmed => _weaponT == null && !_hasShield && !_hasOffWeapon && Style == AttackStyle.Slash;
        private bool OneHandAxe => Style == AttackStyle.Chop && !Equipment.IsTwoHanded(_mainWeaponId);
        /// <summary>Varinha ou cetro na direita (os cajados são de duas mãos).</summary>
        private bool OneHandWand => Style == AttackStyle.Thrust && !Equipment.IsTwoHanded(_mainWeaponId);
        /// <summary>Cajado, que ocupa as duas mãos.</summary>
        private bool TwoHandStaff => Style == AttackStyle.Thrust && Equipment.IsTwoHanded(_mainWeaponId);
        /// <summary>Machado que ocupa as duas mãos.</summary>
        private bool TwoHandAxe => Style == AttackStyle.Chop && Equipment.IsTwoHanded(_mainWeaponId);
        private bool _ownReady;

        private AnimationClip OwnClip(string n) => _own != null ? _own.Get(n, _hasShield, _hasOffWeapon, OneHandAxe, _offIsAxe, OneHandWand, _offIsWand, TwoHandStaff, TwoHandAxe, Style == AttackStyle.Shoot, Unarmed) : null;

        /// <summary>Escolhe o conjunto de clipes pela mão esquerda (e os golpes pelos machados); sem parado, andar e golpe, vale a biblioteca.</summary>
        private void PickOwnClips()
        {
            AnimationClip Own(string n) => OwnClip(n);
            _ownIdle = Own("idle"); _ownWalk = Own("walk"); _ownSlash = Own("slash");
            _ownRun = Own("run"); _ownBlock = Own("block"); _ownHit = Own("hit");
            _ownDodge = Own("dodge"); _ownCounter = Own("counter"); _ownDeath = Own("death");
            _ownCast = Own("cast"); _ownRelease = Own("release"); _ownPower = Own("power"); _ownIntercept = Own("intercept");
            _ownSqueeze = Own("squeeze"); _ownPushed = Own("pushed");
            _ownDash = Own("dash"); _ownTackle = Own("tackle");
            _ownReady = _ownIdle != null && _ownWalk != null && _ownSlash != null;
        }

        /// <summary>
        /// A arma passa da mão para o osso da pegada, que os clipes próprios inclinam dentro do punho. Na biblioteca de
        /// animações esse osso fica parado na pegada de sempre (<see cref="GripPose"/>).
        /// </summary>
        private void BindGripBone(bool left)
        {
            var hand = _skeleton != null ? _skeleton.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand) : null;
            var grip = _own != null && hand != null ? hand.Find(left ? _own.OffWeaponBone : _own.WeaponBone) : null;
            Transform top = left && Style != AttackStyle.Shoot ? _offWeaponT : _weaponT;   // o arco é a arma principal, na esquerda
            if (grip == null || top == null) return;
            while (top.parent != null && top.parent != hand) top = top.parent;
            if (top.parent != hand) return;
            _clipAnim.SetRest(grip, top.localPosition, top.localRotation * Quaternion.Inverse(GripBoneToWeapon));
            top.SetParent(grip, false);
            top.localPosition = Vector3.zero;
            top.localRotation = GripBoneToWeapon;
        }

        // ---------------- arco: corda e flecha acompanham os dedos (2026-12-23) ----------------
        private BowString _bow;
        private Transform _arrowT, _nockBone;
        private Renderer[] _arrowSeen;
        private const float ArrowTail = 0.25f;   // do meio do modelo da flecha até o encaixe

        /// <summary>Flecha presa ao osso da direita, que nos clipes do arco é o encaixe dela (Z = para onde aponta).</summary>
        private void SetupBow()
        {
            _bow = _weaponT != null ? _weaponT.GetComponentInChildren<BowString>() : null;
            var hand = _skeleton != null ? _skeleton.GetBoneTransform(HumanBodyBones.RightHand) : null;
            _nockBone = _own != null && hand != null ? hand.Find(_own.WeaponBone) : null;
            if (_bow == null || _nockBone == null) return;
            var go = World3D.Spawn("Arrow", _nockBone);
            if (go == null) return;
            _arrowT = go.transform;
            float k = _weaponT.lossyScale.x / Mathf.Max(1e-5f, _nockBone.lossyScale.x);   // mesmo tamanho do arco
            _arrowT.localScale = Vector3.one * k;
            _arrowT.localPosition = Vector3.forward * (ArrowTail * k);
            _arrowT.localRotation = Quaternion.identity;
            _arrowSeen = go.GetComponentsInChildren<Renderer>();
            foreach (var r in _arrowSeen) r.enabled = false;
        }

        /// <summary><paramref name="clipT"/> = segundo do golpe próprio que está tocando (−1 = nenhum).</summary>
        private void UpdateBow(bool own, float clipT)
        {
            if (_bow == null) return;
            bool flying = clipT >= 0f && clipT >= _own.BowRelease && clipT < _own.BowGrab;
            bool dying = own && _deathT >= 0f;   // na morte a mão larga a corda; arco e flecha caem no chão
            bool held = own && _nockBone != null && !flying && !dying && _bow.Holds(_nockBone.position);
            if (held) _bow.Pull(_nockBone.position); else _bow.Release();
            if (_arrowSeen == null) return;
            bool arrow = held || dying || (own && clipT >= _own.BowGrab) || (_prepW > 0f && _prepClip != null) || (_fireW > 0f && _fireClip != null && _fireKind <= FireKind.Jet && !(_fireKind == FireKind.Boil && _fireT > 0.50f));   // nas magias ela fica na mão (no Vapor, é ela que leva o fogo)
            foreach (var r in _arrowSeen) if (r != null) r.enabled = arrow;
        }

        /// <summary>Trecho de um clipe usado num golpe: começo, instante do acerto e fim (segundos).</summary>
        private struct AttackClip { public string Name; public float From, Strike, To; public bool Upper; }

        /// <summary>O golpe depende da arma: corte, machadada, magia com cajado, tiro com arco; sem arma, chute.</summary>
        private AttackClip ClipForAttack()
        {
            if (_weaponT == null) return new AttackClip { Name = "front_kick_01", From = 0f, Strike = 1.2f, To = 2.2f };
            switch (Style)
            {
                case AttackStyle.Chop:   return new AttackClip { Name = "chop", From = 0.8f, Strike = 2.1f, To = 3.4f };
                case AttackStyle.Thrust: return new AttackClip { Name = "cast_a_spell", From = 0.6f, Strike = 2.4f, To = 2.9f, Upper = true };
                default:                 return new AttackClip { Name = "slash", From = 0.8f, Strike = 2.1f, To = 3.4f };
            }
        }

        /// <summary>Peso de uma ação: entra rápido e sai devagar, para emendar com o parado/andar.</summary>
        private static float Env(float t, float fadeIn = 0.08f, float fadeOut = 0.25f) =>
            t < 0f ? 0f : Mathf.Clamp01(Mathf.Min(t / fadeIn, (1f - t) / fadeOut));

        private static float Seg(float from, float to, float t) => Mathf.Lerp(from, to, Mathf.Clamp01(t));

        // ---------------- fera com clipes próprios (urso, 2026-12-22) ----------------
        private string _beastAttack = "slash";
        private bool _intercepting, _pushed;
        private float _dashT = -1f, _dashWind, _dashFly, _dashStretch, _pushT = -1f, _squeezeClock;
        private Vector3 _dashDir;
        private Vector3 _dashEnd;
        private bool _dashHit, _dashMoves, _dashLeaving, _dashOldTackle;
        private float _dashOldTime = -1f;
        private const float DashSwap = 0.06f;   // troca de um dash para o outro
        private int _dashStep, _dashGhosts;

        /// <summary>Segundos de clipe por segundo de jogo para a pata acompanhar o chão, com teto (senão fica frenético).</summary>
        private float GaitRate(string clip, float stride, float min, float max) =>
            Mathf.Clamp(_moveSpeed / Mathf.Max(0.01f, stride * _scale) * _beast.Length(clip), min, max);

        private void AnimateBeast(float dt, float atkT, float hitT, float blkT, float dgT, float relT, float leapT, float flexT)
        {
            var b = _beast; var set = b.Set;
            _idleClock += dt;
            _runBlend = Mathf.MoveTowards(_runBlend, _runGait ? 1f : 0f, dt * 5f);
            if (_walkBlend > 0f)
            {
                _gaitMoving = true;
                _walkClock += dt * GaitRate("walk", set.WalkStride, 0.4f, 2f);
                _runClock += dt * GaitRate("run", set.RunStride, 0.5f, 1.6f);
                _squeezeClock += dt * GaitRate("squeeze", set.SqueezeStride, 0.3f, 1.5f);
            }
            else if (_gaitMoving) { _gaitMoving = false; _runGait = false; }
            var dash = DashPose(dt, b.Length("dash"), b.Length("tackle"));
            if (_pushT >= 0f)
            {   // derrapa: segura o meio do clipe enquanto ainda desliza
                _pushT += dt;
                if (_pushed) _pushT = Mathf.Min(_pushT, 0.3f);
                else if (_pushT >= b.Length("pushed")) _pushT = -1f;
            }
            if (_walkBlend > 0.3f || hitT >= 0f || dgT >= 0f || atkT >= 0f) _victoryT = -1f;
            if (_victoryT >= 0f) { _victoryT += dt; if (_victoryT >= b.Length("roar")) _victoryT = -1f; }

            b.Begin();
            b.Layer("idle", _idleClock + transform.GetSiblingIndex() * 1.7f, 1f, true);
            if (_deathT >= 0f)
            {
                _deathClock += dt;
                b.Layer("death", _deathClock, _deathClock / 0.1f);
                b.Apply();
                return;
            }
            float walk = _pushT >= 0f ? 0f : _walkBlend;
            b.Layer("walk", _walkClock, walk, true);
            b.Layer("run", _runClock, walk * _runBlend, true);
            b.Layer("squeeze", _squeezeClock, _squeezeK, true);
            // Antes de conjurar, rugir e soltar: a ação seguinte cobre a volta do dash, não o contrário.
            if (_dashOldTime >= 0f && _dashT >= 0f && _dashT < DashSwap) b.Layer(_dashOldTackle ? "tackle" : "dash", _dashOldTime, 1f);
            if (dash.weight > 0f) b.Layer(dash.tackle ? "tackle" : "dash", dash.time, dash.weight);
            b.Layer("cast", _idleClock, _castBlend, true);
            if (_victoryT >= 0f) { float len = b.Length("roar"); b.Layer("roar", _victoryT, Env(_victoryT / len, 0.08f, 0.12f)); }
            if (flexT >= 0f) b.Layer("roar", flexT * b.Length("roar"), Env(flexT, 0.1f, 0.15f));
            if (_prepW > 0f && _prepBeast != null) b.Layer(_prepBeast, _prepT, _prepW);   // magia física: o gesto próprio
            if (_fireW > 0f && _fireBeast != null) b.Layer(_fireBeast, _fireT, _fireW);   // magia de fogo
            // Soltar a magia: as patas batem no chão no instante em que o efeito sai.
            if (relT >= 0f) b.Layer("smash", Seg(set.StrikeTime - 0.05f, b.Length("smash"), relT), Env(relT, 0.05f, 0.25f));
            if (leapT >= 0f) b.Layer("dash", leapT * b.Length("dash"), Env(leapT, 0.05f, 0.15f));
            if (_pushT >= 0f) b.Layer("pushed", _pushT, Mathf.Clamp01(Mathf.Min(_pushT / 0.06f, (b.Length("pushed") - _pushT) / 0.12f)));
            if (atkT >= 0f)
            {   // o acerto do clipe cai no instante em que o jogo aplica o dano
                float at = Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f);
                float time = atkT < at ? set.StrikeTime * atkT / at : Mathf.Lerp(set.StrikeTime, b.Length(_beastAttack), (atkT - at) / (1f - at));
                b.Layer(_beastAttack, time, Env(atkT, 0.06f, 0.12f));
            }
            if (blkT >= 0f) { string g = _intercepting ? "intercept" : "block"; b.Layer(g, blkT * b.Length(g), Env(blkT, 0.08f, 0.12f)); }
            if (hitT >= 0f) b.Layer("hit", hitT * b.Length("hit"), Env(hitT, 0.08f, 0.25f));
            if (dgT >= 0f) b.Layer("dodge", dgT * b.Length("dodge"), Env(dgT, 0.08f, 0.15f));
            b.Apply();
        }

        private void AnimateClips(float dt, float atkT, float wind, float strike, float hitT, float dgT,
                                  float relT, float leapT, float flexT, float block, float blkT)
        {
            var c = _clipAnim;
            _idleClock += dt;
            bool canRun = _runStride > 0f;
            _runBlend = Mathf.MoveTowards(_runBlend, _runGait && canRun ? 1f : 0f, dt * 5f);
            if (_walkBlend > 0f) _gaitMoving = true;
            else if (_gaitMoving) { _gaitMoving = false; _runGait = false; }   // parou: a próxima andada escolhe de novo
            if (_walkBlend > 0f)
            {
                // O passo acompanha o deslocamento (devagar = passo devagar), com teto: casar o passo com a velocidade
                // da andada do jogo deixava as pernas frenéticas (2026-12-19: "rápida demais").
                AdvanceGait(ref _walkClock, ref _walkRate, _walkStride, "walk", WalkRateMin, WalkRateMax, dt);
                if (canRun) AdvanceGait(ref _runClock, ref _runRate, _runStride, "run", RunRateMin, RunRateMax, dt);
            }
            if (_walkBlend > 0.3f || hitT >= 0f || dgT >= 0f || leapT >= 0f) _victoryT = -1f;   // anda ou reage: para de comemorar
            if (_victoryT >= 0f) _victoryT += dt;
            c.Begin();
            bool own = UsesOwnClips;
            float idleAt = _idleClock + transform.GetSiblingIndex() * 1.7f;
            float pushed = own && _ownPushed != null ? _ownPushed.length : 0f;
            if (pushed <= 0f) _pushT = -1f;   // trocou de arma no meio: a biblioteca não tem este clipe
            if (_pushT >= 0f)
            {   // derrapa: segura o meio do clipe enquanto ainda desliza
                _pushT += dt;
                if (_pushed) _pushT = Mathf.Min(_pushT, 0.3f);
                else if (_pushT >= pushed) _pushT = -1f;
            }
            if (own) c.LayerOwn(_ownIdle, idleAt, 1f, true);
            else c.Layer("idle", idleAt, 1f);
            if (_walkBlend <= 0.001f) _ownWalking = false;
            else
            {
                if (own)
                {
                    var w = _ownWalk;
                    // O passo segue a distância, não o relógio: o pé não desliza, nem numa andada de uma casa só.
                    // Relógio em voltas (0..1): andar e correr usam a mesma fase, então trocar de um para o outro não troca o pé.
                    float run = _ownRun != null ? _runBlend : 0f;
                    if (!_ownWalking) { _ownWalking = true; _ownWalkClock = _own.WalkStart; if (_runGait && _ownRun != null) run = _runBlend = 1f; }
                    float stride = Mathf.Lerp(_own.WalkStride, _own.RunStride, run);
                    int foot = Mathf.FloorToInt(_ownWalkClock * 2f);
                    _ownWalkClock += _moveSpeed * dt / Mathf.Max(0.01f, stride * c.WorldScale);
                    if (Mathf.FloorToInt(_ownWalkClock * 2f) != foot && !DashFx.Light) AudioManager.I?.PlayNamed("sfx_step_grass", null, run > 0.5f ? 0.9f : 0.6f);   // um passo a cada meia volta
                    if (run < 0.999f) c.LayerOwn(w, _ownWalkClock * w.length, _walkBlend, true);
                    if (run > 0.001f) c.LayerOwn(_ownRun, _ownWalkClock * _ownRun.length, _walkBlend * run, true);
                }
                else if (_runBlend < 0.999f) c.Layer("walk", _walkClock, _walkBlend);
                if ((!own || _ownRun == null) && _runBlend > 0.001f) c.Layer("run", _runClock, _walkBlend * _runBlend);   // a própria já foi somada acima
            }

            if (own && _ownSqueeze != null && _squeezeK > 0f)
            {   // passo lateral pela fresta, também preso à distância
                _squeezeClock += _moveSpeed * dt / Mathf.Max(0.01f, _own.SqueezeStride * c.WorldScale);
                c.LayerOwn(_ownSqueeze, _squeezeClock * _ownSqueeze.length, Ease(_squeezeK), true);
            }

            float staffBusy = 0f, clipT = -1f;   // clipT: em que segundo do golpe próprio está
            if (_deathT >= 0f)
            {
                _deathClock += dt;
                if (own && _ownDeath != null) c.LayerOwn(_ownDeath, Mathf.Min(_deathClock, _ownDeath.length), Mathf.Clamp01(_deathClock / 0.08f), false);
                else c.Layer("fall", Mathf.Min(2.6f, _deathClock * 1.3f), Mathf.Clamp01(_deathClock / 0.1f));
            }
            else
            {
                // Antes de conjurar, retesar e soltar: a ação seguinte cobre a volta do dash, não o contrário.
                if (own && _ownDash != null)
                {
                    var dash = DashPose(dt, _ownDash.length, _ownTackle != null ? _ownTackle.length : 0f);
                    if (_dashOldTime >= 0f && _dashT >= 0f && _dashT < DashSwap) c.LayerOwn(_dashOldTackle && _ownTackle != null ? _ownTackle : _ownDash, _dashOldTime, 1f, false);
                    if (dash.weight > 0f) c.LayerOwn(dash.tackle ? _ownTackle : _ownDash, dash.time, dash.weight, false);
                }
                else _dashT = -1f;   // trocou de arma no meio
                if (_castBlend > 0.001f)
                {
                    if (own && _ownCast != null) c.LayerOwn(_ownCast, _idleClock, _castBlend, true);
                    else c.Layer("cast_a_spell", 1.6f + Mathf.PingPong(Time.time * 0.5f, 0.8f), _castBlend, true);
                    staffBusy = Mathf.Max(staffBusy, _castBlend);
                }
                if (_victoryT >= 0f)
                    c.Layer("victory_celebration", 0.3f + Mathf.Min(_victoryT, 3.4f), Mathf.Clamp01(_victoryT / 0.2f), true);
                if (flexT >= 0f) c.Layer("victory_celebration", Seg(0.4f, 1.3f, flexT), Env(flexT), true);
                if (_prepW > 0f && _prepClip != null) { if (own) c.LayerOwn(_prepClip, _prepT, _prepW, false); else _prepT = -1f; }   // magia física: o gesto próprio
                if (_fireW > 0f && _fireClip != null) { if (own && _own.Find(_fireClip.name, out var bank) != null) { c.LayerOwn(bank, _fireClip, _fireT, _fireW); staffBusy = Mathf.Max(staffBusy, _fireW); } else _fireT = -1f; }   // magia de fogo
                if (relT >= 0f)
                {
                    if (own && _ownRelease != null) c.LayerOwn(_ownRelease, relT * _ownRelease.length, Env(relT, 0.03f, 0.12f), false);
                    else c.Layer("cast_a_spell", Seg(2.0f, 2.9f, relT), Env(relT), true);
                    staffBusy = Mathf.Max(staffBusy, Env(relT));
                }
                if (atkT >= 0f && own)
                {   // o acerto do clipe cai no instante em que o jogo aplica o dano
                    var k = _attackPower && _ownPower != null ? _ownPower : _attackCounter && !_attackPower && _ownCounter != null ? _ownCounter : _ownSlash;
                    float at = Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f);
                    clipT = atkT < at ? _own.StrikeTime * atkT / at : Mathf.Lerp(_own.StrikeTime, k.length, (atkT - at) / (1f - at));
                    c.LayerOwn(k, clipT, Env(atkT, 0.06f, 0.12f), false);
                    _victoryT = -1f;
                }
                else if (atkT >= 0f)
                {
                    var a = Style == AttackStyle.Shoot && _weaponT != null ? default : ClipForAttack();
                    // O acerto da animação cai no meio do golpe do jogo (preparo até 0.45, volta depois).
                    float time = atkT < 0.45f ? Mathf.Lerp(a.From, a.Strike, atkT / 0.45f)
                                              : Mathf.Lerp(a.Strike, a.To, (atkT - 0.45f) / 0.55f);
                    float w = Env(atkT);
                    if (a.Name != null) c.Layer(a.Name, time, w, a.Upper);   // arco: pose montada depois (DrawBow)
                    if (Style == AttackStyle.Thrust) staffBusy = Mathf.Max(staffBusy, w);
                    _victoryT = -1f;
                }
                var guard = _intercepting && _ownIntercept != null ? _ownIntercept : _ownBlock;
                if (own && guard != null && blkT >= 0f) c.LayerOwn(guard, blkT * guard.length, Env(blkT, 0.08f, 0.12f), false);
                if (hitT >= 0f && own && _ownHit != null) c.LayerOwn(_ownHit, hitT * _ownHit.length, Env(hitT, 0.08f, 0.2f), false);
                else if (hitT >= 0f) c.Layer("hit_to_body_01", hitT * ClipAnimator.Length("hit_to_body_01"), Env(hitT, 0.05f, 0.3f));
                if (_pushT >= 0f) c.LayerOwn(_ownPushed, _pushT, Mathf.Clamp01(Mathf.Min(_pushT / 0.05f, (pushed - _pushT) / 0.12f)), false);
                if (dgT >= 0f && own && _ownDodge != null) c.LayerOwn(_ownDodge, dgT * _ownDodge.length, Env(dgT, 0.08f, 0.15f), false);
                else if (dgT >= 0f) c.Layer("jump", Seg(0f, 0.45f, dgT), Env(dgT, 0.05f, 0.2f));
                if (leapT >= 0f) c.Layer("jump", Seg(0f, 0.5f, leapT), Env(leapT, 0.05f, 0.15f));
            }
            c.Apply();
            UpdateBow(own, clipT);

            // Ajustes por cima do clipe: o que os presets não têm.
            Transform B(HumanBodyBones id) => _skeleton.GetBoneTransform(id);
            Vector3 right = _model.TransformDirection(Vector3.right), up = _model.TransformDirection(Vector3.up);
            if (_deathT < 0f)
            {
                // Cajado em pé com o braço solto (senão ele aponta para a frente como lança).
                if (!own && Style == AttackStyle.Thrust && _weaponT != null)
                    BendElbow(_skeleton, _model, false, ElbowForStaff * (1f - staffBusy));
                // Corte: o preset de corte é o mesmo da machadada; o tronco gira para o golpe sair de lado.
                if (!own && Style == AttackStyle.Slash && _weaponT != null && atkT >= 0f)
                {
                    var spine = B(HumanBodyBones.Spine);
                    if (spine != null) spine.rotation = Quaternion.AngleAxis((-wind * 28f + strike * 28f) * Env(atkT), up) * spine.rotation;
                }
                if (!own && Style == AttackStyle.Shoot && _weaponT != null && atkT >= 0f)
                    DrawBow(Mathf.Max(wind, strike) * Env(atkT, 0.05f, 0.2f), wind);
                // Bloquear: cotovelo à frente e antebraço atravessado no peito: o escudo fica de frente para o golpe.
                if (block > 0f && !(own && _ownBlock != null))
                {
                    Vector3 fwd = _model.TransformDirection(Vector3.forward);
                    AimBone(B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), fwd * 0.75f - up * 0.6f - right * 0.15f, block);
                    AimBone(B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand), right * 0.9f + fwd * 0.25f + up * 0.2f, block);
                }
            }
        }

        /// <summary>
        /// Tiro com arco por cima do parado/andar (o preset "shoot" do Tripo é de arma de fogo, ajoelhado):
        /// tronco de lado, braço esquerdo esticado para o alvo com o arco em pé, mão direita puxando a corda
        /// até o queixo. <paramref name="w"/> = quanto da pose; <paramref name="pull"/> = a corda ainda puxada.
        /// </summary>
        private void DrawBow(float w, float pull)
        {
            if (w <= 0.001f) return;
            Transform B(HumanBodyBones id) => _skeleton.GetBoneTransform(id);
            Vector3 fwd = _model.TransformDirection(Vector3.forward);
            Vector3 up = _model.TransformDirection(Vector3.up);
            Vector3 right = _model.TransformDirection(Vector3.right);
            void Aim(Transform bone, Transform child, Vector3 dir)
            {
                if (bone == null || child == null) return;
                Quaternion to = Quaternion.FromToRotation(child.position - bone.position, dir) * bone.rotation;
                bone.rotation = Quaternion.Slerp(bone.rotation, to, w);
            }
            var spine = B(HumanBodyBones.Spine);
            if (spine != null) spine.rotation = Quaternion.AngleAxis(-35f * w, up) * spine.rotation;   // ombro esquerdo para o alvo
            // Braço do arco: reto, na altura do ombro, apontando para a frente.
            Aim(B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), fwd + up * 0.15f);
            Aim(B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand), fwd + up * 0.15f);
            var handL = B(HumanBodyBones.LeftHand);
            var knL = B(HumanBodyBones.LeftMiddleProximal);
            var idx = B(HumanBodyBones.LeftIndexProximal);
            var lit = B(HumanBodyBones.LeftLittleProximal);
            if (handL != null && knL != null)
            {
                Vector3 along = (handL.position - B(HumanBodyBones.LeftLowerArm).position).normalized;
                Quaternion straight = Quaternion.FromToRotation(knL.position - handL.position, along) * handL.rotation;
                handL.rotation = Quaternion.Slerp(handL.rotation, straight, w);
                if (idx != null && lit != null)
                {   // polegar para cima: o arco fica em pé
                    Vector3 across = Vector3.ProjectOnPlane(idx.position - lit.position, along);
                    Vector3 want = Vector3.ProjectOnPlane(up, along);
                    if (across.sqrMagnitude > 1e-10f && want.sqrMagnitude > 1e-10f)
                        handL.rotation = Quaternion.Slerp(handL.rotation, Quaternion.FromToRotation(across, want) * handL.rotation, w);
                }
            }
            // Braço da corda: cotovelo para trás na altura do ombro, mão no queixo (solta depois do disparo).
            float draw = Mathf.Lerp(0.35f, 1f, pull);
            Aim(B(HumanBodyBones.RightUpperArm), B(HumanBodyBones.RightLowerArm), Vector3.Lerp(fwd, -fwd * 0.6f + right * 0.8f, draw));
            Aim(B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand), fwd - right * 0.9f * draw);
        }

        /// <summary>Gira <paramref name="bone"/> para o filho apontar em <paramref name="dir"/> (mundo), com peso <paramref name="w"/>.</summary>
        private static void AimBone(Transform bone, Transform child, Vector3 dir, float w)
        {
            if (bone == null || child == null || w <= 0f) return;
            Quaternion to = Quaternion.FromToRotation(child.position - bone.position, dir) * bone.rotation;
            bone.rotation = Quaternion.Slerp(bone.rotation, to, Mathf.Clamp01(w));
        }

        /// <summary>Leva a arma/escudo do braço low-poly para onde a mão deste esqueleto está.</summary>
        private static void PutInHand(Transform item, Vector3? hand)
        {
            // item → nó de ajuste → pivô do ombro; o ajuste de posição salvo é do boneco low-poly, não vale aqui.
            if (item == null || !hand.HasValue) return;
            item.parent.localPosition = Vector3.zero;
            item.position = item.parent.parent.TransformPoint(hand.Value);
        }

        private void ApplyBones()
        {
            foreach (var b in _bones) b.bone.rotation = _model.rotation * b.pivot.localRotation * b.bind;
        }

        private static float Ease(float t) => t * t * (3f - 2f * t);
        private static float Tick(ref float t, float dt, float dur)
        {
            if (t < 0f) return -1f;
            t += dt / Mathf.Max(0.01f, dur);
            if (t >= 1f) { t = -1f; return -1f; }
            return t;
        }

        /// <summary>Espremer (2026-12-20): corpo N×N passando por um vão de N−1. Só visual; WalkClock liga e desliga.</summary>
        public bool Squeezed;
        private float _squeezeK;

        private void LateUpdate() => Step(Time.deltaTime);

        /// <summary>Um quadro do corpo. Separado do relógio da Unity para testes e para gravar vídeo fora do Play.</summary>
        public void Step(float dt)
        {
            if (_root == null || _unit == null) return;
            _squeezeK = Mathf.MoveTowards(_squeezeK, Squeezed ? 1f : 0f, dt * 5f);
            int sqFp = Mathf.Max(2, _unit.stats.Footprint);
            float sqW = Mathf.Lerp(1f, (sqFp - 1f) / sqFp, _squeezeK);   // 4×4 vira 3×3 de largura

            HideSprites();

            // Footprint: losango deitado no chão (o pai é billboard, então fixa em mundo).
            if (_footprint != null)
            {
                var ft = _footprint.transform;
                ft.rotation = World3D.GroundRotation;
                ft.position = transform.position + new Vector3(0f, 0.02f, 0f);
                ft.localScale = new Vector3(_footprintScale * sqW, _footprintScale * sqW * World3D.GroundStretch, 1f);
            }

            // Tint e fade espelhados do sprite do corpo.
            Color tint = _body != null ? _body.color : Color.white;
            float alpha = Mathf.Clamp01(tint.a);
            if (tint != _lastTint)
            {
                _lastTint = tint;
                World3D.Paint(_root, _colors, new Color(tint.r, tint.g, tint.b, 1f));
            }

            // Direção: o pai gira com a câmera (BillboardFace), então fixa o yaw em mundo.
            // No dash o corpo aponta para onde vai de verdade (a guarda só conhece as quatro diagonais).
            bool dashing = _dashT >= 0f && (_dashT < _dashWind + _dashFly || (_dashHit && !_dashLeaving));   // já saiu para a ação seguinte: olha para ela
            _yaw = Mathf.MoveTowardsAngle(_yaw, dashing ? Mathf.Atan2(_dashDir.x, _dashDir.z) * Mathf.Rad2Deg : GreetYaw() ?? _targetYaw, TurnSpeed * (dashing ? 1.5f : 1f) * dt);
            _dashStretch = Mathf.MoveTowards(_dashStretch, _dashT >= _dashWind && _dashT < _dashWind + _dashFly ? 1f : 0f, dt * 12f);
            _root.rotation = Quaternion.Euler(0f, _yaw + (_beast != null || (UsesOwnClips && _ownSqueeze != null) ? 0f : 90f * _squeezeK), 0f);   // espremendo: de lado, ombro para a frente (o quadrúpede passa de frente; o clipe próprio já vira o corpo)
            _root.position = transform.position;
            float baseScale = _scale * Mathf.Lerp(0.2f, 1f, alpha);
            _root.localScale = new Vector3(baseScale * sqW * (1f - 0.05f * _dashStretch), baseScale * (1f - 0.05f * _dashStretch), baseScale * sqW * (1f + 0.16f * _dashStretch));   // encolhe na largura, sem esticar; no voo do dash estica para a frente

            // Caminhada: liga quando a unidade se desloca no chão.
            GreetClock(dt);   // o passo do aperto de mão também conta como andar
            Vector3 d = transform.position + _greetOffset - _lastPos;
            _lastPos = transform.position + _greetOffset;
            float speed = dt > 0f ? new Vector2(d.x, d.z).magnitude / dt : 0f;
            _moveSpeed = speed;
            _walkBlend = Mathf.MoveTowards(_walkBlend, speed > 0.2f ? 1f : 0f, dt * 8f);
            if (_walkBlend > 0f) _walkPhase += dt * 11f;
            float swing = Mathf.Sin(_walkPhase) * 38f * _walkBlend;
            float idle  = Mathf.Sin(Time.time * 2.2f + transform.GetSiblingIndex() * 0.7f);

            // ---------------- timelines das ações (0→1; −1 = parada) ----------------
            // O corpo já saiu andando e o golpe acabou de acertar (2026-12-25): a volta da arma acelera e a caminhada entra logo, sem deslizar.
            bool walkOff = _attackT >= 0f && speed > 0.2f && _attackT > Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f) + 0.1f;
            float atkT  = Tick(ref _attackT, walkOff ? dt * 3f : dt, _attackDur);
            float hitT  = Tick(ref _hitT, dt, UsesOwnClips && _ownHit != null ? _ownHit.length : _beast != null ? 0.4f : 0.28f);
            float blkT  = Tick(ref _blockT, dt, _blockDur);
            float dgT   = Tick(ref _dodgeT, dt, UsesOwnClips && _ownDodge != null ? _ownDodge.length : 0.38f);
            float relT  = Tick(ref _releaseT, dt, UsesOwnClips && _ownRelease != null ? _ownRelease.length : _beast != null ? 0.7f : 0.40f);
            float leapT = Tick(ref _leapT, dt, _leapDur);
            float flexT = Tick(ref _flexT, dt, _beast != null ? 1.4f : 0.55f);
            if (_deathT >= 0f) _deathT = Mathf.Min(1f, _deathT + dt / (_beast != null ? 1.6f : UsesOwnClips && _ownDeath != null ? _ownDeath.length * 1.3f : 0.55f));   // a alma sai em 0,6 disto: quando o corpo chega ao chão
            // A magia seguinte já está na frente da fila durante o Dash: a pose de conjurar só entra depois da chegada.
            _prepW = PrepPose(dt); _fireW = FirePose(dt);
            bool channel = IsChanneling && _deathT < 0f && (_dashT < 0f || _dashT > _dashWind + _dashFly + (_dashHit ? 0.35f : 0.1f));
            _castBlend = Mathf.MoveTowards(_castBlend, channel ? 1f : 0f, dt * 5f);
            UpdateCastOrb(channel);

            // Golpe em três tempos: preparo (0–0.35), golpe (0.35–0.55), volta (0.55–1).
            float wind = 0f, strike = 0f;
            if (atkT >= 0f)
            {
                wind   = atkT < 0.35f ? Ease(atkT / 0.35f) : atkT < 0.55f ? 1f - Ease((atkT - 0.35f) / 0.20f) : 0f;
                strike = atkT < 0.35f ? 0f : atkT < 0.55f ? Ease((atkT - 0.35f) / 0.20f) : 1f - Ease((atkT - 0.55f) / 0.45f);
                // Arco: a flecha sai quando a corda solta.
                // Com clipe próprio ela sai um pouco antes e chega no instante em que o jogo aplica o dano.
                bool ownShot = UsesOwnClips && Style == AttackStyle.Shoot;
                float hitAt = Mathf.Clamp(Tuning.Get().attackImpactAt, 0.05f, 0.95f);
                float shotAt = ShotAt;
                if (Style == AttackStyle.Shoot && !_shotFired && atkT >= shotAt)
                {
                    _shotFired = true;
                    var fly = ShotOverride; ShotOverride = null;
                    if (fly != null) fly(ownShot && _arrowT != null ? _arrowT.position : MuzzleWorld, ownShot ? Mathf.Max(0.05f, (hitAt - atkT) * _attackDur) : 0.16f);
                    else
                    {
                        var arrow = ActionFx.Projectile("Arrow", ownShot && _arrowT != null ? _arrowT.position : MuzzleWorld, _attackTarget + Vector3.up * 0.5f * _scale,
                                        ownShot ? Mathf.Max(0.05f, (hitAt - atkT) * _attackDur) : 0.16f, null, ownShot ? 0.05f : 0.15f, _scale);
                        if (_unit.curveReady) DashFx.Runner.Escort(arrow, _scale, 0.95f);   // Teleguiado sem nada no caminho: o vento vai com a flecha
                    }
                }
            }
            float pw = _attackPower ? 1.35f : 1f;

            float hit   = hitT  >= 0f ? Mathf.Sin(hitT * Mathf.PI) : 0f;
            float block = blkT  >= 0f ? Mathf.Clamp01(Mathf.Min(blkT / 0.15f, (1f - blkT) / 0.2f)) : 0f;
            float dodge = dgT   >= 0f ? Mathf.Sin(dgT * Mathf.PI) : 0f;
            float rel   = relT  >= 0f ? Mathf.Sin(relT * Mathf.PI) : 0f;
            float flex  = flexT >= 0f ? Mathf.Sin(flexT * Mathf.PI) : 0f;
            float cast  = _castBlend;
            float castSway = Mathf.Sin(Time.time * 5f);
            float death = _deathT >= 0f ? Ease(_deathT) : 0f;

            // ---------------- corpo inteiro: posição e inclinação ----------------
            float bob = Mathf.Abs(Mathf.Sin(_walkPhase)) * 0.03f * _walkBlend;
            float lunge = strike * (_monster ? 0.34f : Style == AttackStyle.Shoot ? -0.04f : 0.16f) * pw - wind * 0.05f
                        - hit * 0.10f + rel * 0.05f;
            float lift = bob + cast * (0.05f + castSway * 0.012f) - block * 0.05f + dodge * 0.10f + flex * 0.03f;
            float side = dodge * 0.30f * _dodgeSide;
            float pitch = 0f, roll = 0f, twist = 0f;     // graus
            pitch += -hit * 16f + block * 8f + flex * -6f;
            roll  += dodge * 14f * _dodgeSide;
            if (_monster)
            {
                pitch += wind * -8f + strike * 10f;
                roll += death * 88f;                         // tomba de lado
            }
            else
            {
                if (Style == AttackStyle.Slash) twist += wind * -32f * pw + strike * 30f * pw;
                if (Style == AttackStyle.Chop)  pitch += wind * -14f * pw + strike * 20f * pw;
                if (Style == AttackStyle.Thrust) pitch += strike * 10f;
                if (Style == AttackStyle.Shoot) twist += (wind + strike) * 35f;      // de lado para o alvo
                pitch += cast * -5f + rel * 12f;
                pitch += death * -86f;                       // cai de costas
            }
            lift -= death * (_monster ? 0.10f : 0.04f);

            // Salto: o modelo viaja de onde estava até a unidade, em arco.
            Vector3 leapOffset = Vector3.zero;
            if (leapT >= 0f)
            {
                leapOffset = Vector3.Lerp(_leapFrom - transform.position, Vector3.zero, Ease(leapT));
                leapOffset.y += Mathf.Sin(leapT * Mathf.PI) * 0.9f * _scale;
                pitch += Mathf.Cos(leapT * Mathf.PI) * -18f;
            }
            _root.position = transform.position + leapOffset + _greetOffset;
            SkyPose(); FloatPose();   // depois do lugar e do relógio deste quadro: antes a linha de cima desfazia a subida
            if (_beast != null)
            {   // o clipe já faz tudo com o corpo
                _model.localPosition = new Vector3(0f, -_groundOffset, 0f);
                _model.localRotation = Quaternion.identity;
            }
            else if (_clipAnim != null && !_monster)
            {
                // A animação já inclina, avança e derruba o corpo; o código só desloca a esquiva para o lado.
                bool hop = UsesOwnClips && _ownDodge != null;   // o clipe próprio já traz o salto
                _model.localPosition = new Vector3(hop ? 0f : side, -_groundOffset, 0f);
                _model.localRotation = Quaternion.Euler(0f, 0f, hop ? 0f : roll * 0.5f);
            }
            else
            {
                _model.localPosition = new Vector3(side, lift - _groundOffset, lunge);
                _model.localRotation = Quaternion.Euler(pitch, twist, roll);
            }
            // ---------------- membros ----------------
            if (_beast != null)
            {
                AnimateBeast(dt, atkT, hitT, blkT, dgT, relT, leapT, flexT);
            }
            else if (_monster)
            {
                float still = 1f - death;
                Rot(_legFL, swing * still + death * 25f); Rot(_legBR, swing * still - death * 20f);
                Rot(_legFR, -swing * still - death * 15f); Rot(_legBL, -swing * still + death * 30f);
                // Mordida: ergue a cabeça no preparo e crava para baixo no golpe.
                Rot(_head, (wind * 22f - strike * 38f * pw + idle * 2.5f - hit * 14f) * still + death * 20f);
                if (_tail != null) _tail.localRotation = Quaternion.Euler(wind * -25f - death * 30f, idle * 14f * still, 0f);
            }
            else if (_clipAnim != null)
            {
                AnimateClips(dt, atkT, wind, strike, hitT, dgT, relT, leapT, flexT, block, blkT);
            }
            else
            {
                float armR = swing * 0.8f, armL = -swing * 0.8f;        // caminhada
                float armRy = 0f, armLy = 0f, armRz = 0f, armLz = 0f;
                Quaternion weaponRot = _weaponRest;
                switch (Style)
                {
                    case AttackStyle.Slash:     // braço atrás → corte cruzado
                        armR += wind * 55f * pw - strike * 118f;
                        armRz += wind * -20f + strike * 25f;
                        armL += strike * 25f;
                        weaponRot = _weaponRest * Quaternion.Euler(strike * 55f - wind * 20f, 0f, 0f);
                        break;
                    case AttackStyle.Chop:      // acima da cabeça → desce reto
                        armR += -wind * 172f * Mathf.Min(1f, pw) - strike * 70f;
                        armL += -wind * 60f - strike * 30f;
                        weaponRot = _weaponRest * Quaternion.Euler(strike * 70f - wind * 25f, 0f, 0f);
                        break;
                    case AttackStyle.Thrust:    // estocada com a ponta do cajado
                        armR += wind * 30f - strike * 95f;
                        armL += -strike * 55f;
                        weaponRot = _weaponRest * Quaternion.Euler(strike * 80f, 0f, 0f);
                        break;
                    case AttackStyle.Shoot:     // ergue o arco, puxa a corda, solta
                        float hold = Mathf.Max(wind, strike);
                        armR += -hold * 88f;
                        armL += -hold * 80f + wind * 22f;      // mão da corda recua no preparo
                        armLy += wind * -35f;
                        break;
                }
                // Conjurar: braços erguidos e oscilando; soltar: os dois para a frente.
                armR = Mathf.Lerp(armR, -150f + castSway * 8f, cast);
                armL = Mathf.Lerp(armL, -120f - castSway * 8f, cast);
                armR = Mathf.Lerp(armR, -95f, rel); armL = Mathf.Lerp(armL, -95f, rel);
                // Bloquear: braço do escudo cruzado à frente, o outro recolhido.
                armL = Mathf.Lerp(armL, -85f, block); armLy = Mathf.Lerp(armLy, 55f, block);
                armR = Mathf.Lerp(armR, -35f, block);
                // Magia Física: punhos cerrados, braços abertos.
                armRz += flex * 35f; armLz -= flex * 35f; armR -= flex * 25f; armL -= flex * 25f;
                // Dano: braços jogados para trás. Morte: abertos.
                armR += hit * 35f; armL += hit * 35f;
                armRz += death * 60f; armLz -= death * 60f;

                float legs = 1f - death;
                Rot(_legL, swing * legs - block * 12f + dodge * 20f * _dodgeSide + death * 12f);
                Rot(_legR, -swing * legs + block * 14f - dodge * 20f * _dodgeSide - death * 8f);
                if (_armL != null) _armL.localRotation = Quaternion.Euler(armL, armLy, armLz);
                if (_armR != null) _armR.localRotation = Quaternion.Euler(armR, armRy, armRz);
                if (_weaponT != null) _weaponT.localRotation = weaponRot;
                Rot(_head, idle * 2f + strike * 8f - hit * 18f + cast * -12f + block * 10f + death * -15f);
                ApplyBones();
            }

            GreetPose();
            // A alma deixa a cabeça quando o corpo termina de cair.
            if (_deathT >= 0.6f && !_soulReleased)
            {
                _soulReleased = true;
                ActionFx.SoulDescent(HeadWorld3D, _scale);
            }
            DashEffects();
            PrepEffects(dt);
            FireEffects(dt); WaterEffects(dt); EarthEffects(dt); AirEffects(dt); SightEffects(dt);
        }
        private float _prepW;

        /// <summary>Orbe do elemento crescendo acima da mão/arma enquanto a magia é conjurada.</summary>
        private void UpdateCastOrb(bool channel)
        {
            if (!channel)
            {
                if (_castOrb != null) { Destroy(_castOrb); _castOrb = null; }
                return;
            }
            var q = _unit.queue[0];
            var def = q.Spell.Def;
            if (_castOrb == null)
            {
                _castOrb = World3D.Spawn("SpellOrb", null);
                if (_castOrb == null) return;
                AudioManager.I?.PlayNamed("sfx_cast_start", null, 0.7f);
                _castColor = def != null ? ElementInfo.Color(def.PrimaryElement) : Color.white;
                ActionFx.Tint(_castOrb.transform, _castColor);
            }
            float progress = q.Duration > 0 ? Mathf.Clamp01((q.Elapsed + 0.5f) / q.Duration) : 1f;
            _castOrb.transform.position = SpellWorld + Vector3.up * 0.12f * _scale;
            _castOrb.transform.rotation = Quaternion.Euler(0f, Time.time * 220f, Mathf.Sin(Time.time * 3f) * 12f);
            _castOrb.transform.localScale = Vector3.one * _scale * Mathf.Lerp(0.35f, 1.1f, progress) * (1f + Mathf.Sin(Time.time * 9f) * 0.06f);
        }

        private void OnDisable()
        {
            if (_castOrb != null) { Destroy(_castOrb); _castOrb = null; }
        }

        private static void Rot(Transform t, float xDeg)
        {
            if (t != null) t.localRotation = Quaternion.Euler(xDeg, 0f, 0f);
        }

        /// <summary>O sprite do corpo (e a arma em overlay) seguem existindo para a lógica, mas não são desenhados.</summary>
        private void HideSprites()
        {
            if (_body == null) return;
            if (_frame++ % 30 == 0) _hidden = _body.GetComponentsInChildren<SpriteRenderer>(true);
            foreach (var sr in _hidden)
                if (sr != null && sr.enabled) sr.enabled = false;
        }
    }
}
