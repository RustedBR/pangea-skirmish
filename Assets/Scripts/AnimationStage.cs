using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Palco de animação (GDD-025, frente 2): um ator sozinho numa grade pequena, com câmera própria
    /// numa RenderTexture. Toca qualquer animação do UnitModel3D por nome. Serve a duas ferramentas:
    /// a folha de quadros (teste AnimationSheetTest, para o Claude ler) e o visualizador no jogo
    /// (AnimViewerScreen, para o Marcus assistir em câmera lenta e anotar).
    /// </summary>
    public class AnimationStage : MonoBehaviour
    {
        public enum View { Game, Side, Front, Free }

        /// <summary>
        /// Animações disponíveis: id, nome na tela, quanto tempo observar (s) e o clipe próprio que cada corpo usa nela
        /// (Aventureiro / Urso). Vazio = esse corpo não tem clipe novo para a ação, e ela não aparece (2026-12-23: só o que é novo).
        /// </summary>
        public static readonly (string id, string label, float seconds, string human, string beast)[] Clips =
        {
            ("idle", "Parado", 2.0f, "idle", "idle"), ("walk", "Andar", 1.0f, "walk", "walk"), ("run", "Correr", 1.2f, "run", "run"),
            ("attack", "Atacar", 1.4f, "slash", "slash"), ("bite", "Morder", 1.4f, "", "bite"),
            ("attack-power", "Golpe poderoso", 1.4f, "power", "smash"), ("counter", "Contra-ataque", 1.4f, "counter", "counter"),
            ("block", "Bloquear", 0.9f, "block", "block"), ("intercept", "Interpor", 0.9f, "intercept", "intercept"),
            ("dodge", "Esquivar", 0.9f, "dodge", "dodge"), ("hit", "Levar dano", 0.7f, "hit", "hit"),
            ("pushed", "Empurrado", 1.2f, "pushed", "pushed"), ("squeeze", "Espremer", 2.4f, "squeeze", "squeeze"),
            ("cast", "Conjurar", 1.2f, "cast", "cast"), ("release", "Soltar magia", 0.9f, "release", "smash"),
            ("flex", "Rugir", 1.5f, "", "roar"), ("dash", "Dash", 1.5f, "dash", "dash"), ("tackle", "Dash com trombada", 1.5f, "tackle", "tackle"), ("leap", "Salto", 0.6f, "", "dash"),
            ("fury", "Fúria", 2.2f, "fury", "fury"), ("stone", "Pele de pedra", 2.2f, "stone", "stone"), ("magic", "Escudo mágico", 2.2f, "stone", "stone"),
            ("flow", "Esquiva perfeita", 2.2f, "flow", "flow"), ("aim", "Teleguiado", 2.2f, "aim", "aim"),
            ("snap", "Brasa", 2.6f, "snap", "snap"), ("burst", "Explosão", 2.6f, "burst", "burst"), ("boil", "Vapor", 3.0f, "boil", "boil"), ("magma", "Magma", 3.0f, "magma", "magma"), ("lance", "Chama arcana", 2.0f, "lance", "lance"),
            ("jet", "Jato d'água", 2.4f, "jet", "jet"), ("surge", "Jato d'água com Onda", 2.4f, "jet", "jet"), ("cure", "Bálsamo", 2.6f, "cure", "cure"), ("mire", "Lama", 3.2f, "mire", "mire"), ("tide", "Maré mental", 2.2f, "tide", "tide"),
            ("shard", "Lasca de pedra", 2.4f, "shard", "shard"), ("shrapnel", "Lasca com Estilhaços", 2.4f, "shard", "shard"), ("sand", "Tempestade de areia", 4.2f, "sand", "sand"), ("wall", "Muralha", 3.4f, "wall", "wall"),
            ("gust", "Rajada", 2.4f, "gust", "gust"), ("gale", "Rajada com Furacão", 2.4f, "gust", "gust"), ("pull", "Rajada com Puxar", 2.4f, "pull", "pull"), ("step", "Passo do vento", 2.8f, "step", "step"), ("stepwave", "Passo do vento com Onda", 2.8f, "step", "step"), ("haste", "Pressa", 2.6f, "run", "run"),
            ("sight", "Visão arcana", 3.6f, "sight", "sight"),
            ("blade", "Fúria: lâmina em brasa", 2.6f, "fury", "fury"), ("burn", "Queimando", 2.6f, "idle", "idle"), ("wet", "Encharcado", 2.6f, "walk", "walk"), ("thorns", "Pele de pedra: Espinhos", 2.6f, "block", "block"),
            ("death", "Morrer", 2.2f, "death", "death"),
        };

        /// <summary>As animações que este ator tem de próprio, na ordem da tela.</summary>
        public static List<(string id, string label)> ClipsFor(string actorId)
        {
            var list = new List<(string, string)>();
            foreach (var c in Clips) if ((actorId == BearActor ? c.beast : c.human) != "") list.Add((c.id, c.label));
            return list;
        }

        /// <summary>
        /// Atores: só os corpos com animação própria. O Aventureiro aparece com cada par de mãos que tem conjunto novo
        /// (espada ou machado de uma mão na direita; nada, escudo ou qualquer arma de uma mão na esquerda), com as armas de duas mãos e os arcos; o Mago, o Guerreiro, o Tanque e a Arqueira, com as mesmas armas; e o Urso.
        /// Id dos humanos: "corpo/direita/esquerda" (Aventureiro, Mago, Guerreiro, Tanque ou Arqueira).
        /// </summary>
        public static (string id, string label)[] Actors
        {
            get
            {
                if (_actors != null) return _actors;
                var one = new List<WeaponDef>();
                foreach (var w in WeaponCatalog.All()) if (!Equipment.IsTwoHanded(w)) one.Add(w);
                var list = new List<(string, string)>();
                foreach (var right in one)
                {
                    void Add(string left, string name) => list.Add(($"Aventureiro/{right.id}/{left}", $"Aventureiro: {right.displayName}{name}"));
                    Add("", "");
                    Add("WoodenShield", " + Escudo");   // os escudos do catálogo usam o mesmo modelo
                    foreach (var left in one) Add(left.id, " + " + left.displayName);
                }
                list.Add(("Aventureiro//", "Aventureiro: Desarmado"));
                foreach (var w in WeaponCatalog.All())
                    if (Equipment.IsTwoHanded(w)) list.Add(($"Aventureiro/{w.id}/", $"Aventureiro: {w.displayName}"));
                foreach (var w in WeaponCatalog.All())
                {
                    list.Add(($"Mago/{w.id}/", $"Mago: {w.displayName}"));
                    if (Equipment.IsTwoHanded(w)) continue;
                    list.Add(($"Mago/{w.id}/WoodenShield", $"Mago: {w.displayName} + Escudo"));
                    foreach (var left in one) list.Add(($"Mago/{w.id}/{left.id}", $"Mago: {w.displayName} + {left.displayName}"));
                }
                list.Add(("Mago//", "Mago: Desarmado"));
                foreach (var right in one)
                {
                    list.Add(($"Guerreiro/{right.id}/", $"Guerreiro: {right.displayName}"));
                    list.Add(($"Guerreiro/{right.id}/WoodenShield", $"Guerreiro: {right.displayName} + Escudo"));
                    foreach (var left in one) list.Add(($"Guerreiro/{right.id}/{left.id}", $"Guerreiro: {right.displayName} + {left.displayName}"));
                }
                foreach (var w in WeaponCatalog.All())
                    if (Equipment.IsTwoHanded(w)) list.Add(($"Guerreiro/{w.id}/", $"Guerreiro: {w.displayName}"));
                list.Add(("Guerreiro//", "Guerreiro: Desarmado"));
                foreach (var right in one)
                {
                    list.Add(($"Tanque/{right.id}/", $"Tanque: {right.displayName}"));
                    list.Add(($"Tanque/{right.id}/WoodenShield", $"Tanque: {right.displayName} + Escudo"));
                    foreach (var left in one) list.Add(($"Tanque/{right.id}/{left.id}", $"Tanque: {right.displayName} + {left.displayName}"));
                }
                foreach (var w in WeaponCatalog.All())
                    if (Equipment.IsTwoHanded(w)) list.Add(($"Tanque/{w.id}/", $"Tanque: {w.displayName}"));
                list.Add(("Tanque//", "Tanque: Desarmado"));
                foreach (var right in one)
                {
                    list.Add(($"Arqueira/{right.id}/", $"Arqueira: {right.displayName}"));
                    list.Add(($"Arqueira/{right.id}/WoodenShield", $"Arqueira: {right.displayName} + Escudo"));
                    foreach (var left in one) list.Add(($"Arqueira/{right.id}/{left.id}", $"Arqueira: {right.displayName} + {left.displayName}"));
                }
                foreach (var w in WeaponCatalog.All())
                    if (Equipment.IsTwoHanded(w)) list.Add(($"Arqueira/{w.id}/", $"Arqueira: {w.displayName}"));
                list.Add(("Arqueira//", "Arqueira: Desarmado"));
                list.Add((BearActor, "Urso"));
                return _actors = list.ToArray();
            }
        }
        private static (string id, string label)[] _actors;
        public const string BearActor = "Urso";

        public RenderTexture Texture { get; private set; }
        public Unit Actor { get; private set; }
        public string ActorId { get; private set; } = BearActor;
        public string ClipId { get; private set; } = "idle";
        public View CurrentView { get; private set; } = View.Game;
        /// <summary>Câmera livre do editor de rig (2026-11-15): giro em graus e zoom (1 = enquadra o ator).</summary>
        public float Yaw = -20f, Pitch = 20f, Zoom = 1f;   // -20: frente em 3/4 (o ator olha para StageForward)

        private GridManager _grid;
        private Camera _cam;
        private float _walkLeft;
        private Vector3 _center; private float _height = 2f;

        public static AnimationStage Create(int size = 512)
        {
            var go = new GameObject("AnimationStage");
            var s = go.AddComponent<AnimationStage>();
            s.Build(size);
            return s;
        }

        private void Build(int size)
        {
            if (RuntimeTuning.Active == null)
            {
                var tuning = Resources.Load<GameTuning>("GameTuning");
                RuntimeTuning.Active = tuning;
                if (tuning != null) AttributeStats.Formulas = tuning.statFormulas;
            }
            _grid = new GameObject("AnimationStageGrid").AddComponent<GridManager>();
            _grid.transform.SetParent(transform, false);
            _grid.width = 9; _grid.height = 9; _grid.Build();

            Texture = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32) { name = "AnimationStageRT" };
            Texture.Create();
            var camGo = new GameObject("AnimationStageCamera");
            camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.orthographic = true;
            _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 200f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.13f, 0.15f, 0.22f, 1f);
            _cam.targetTexture = Texture;
            _cam.depth = -60;
            SetActor(Actors[0].id);
        }

        public static float ClipSeconds(string clip)
        {
            foreach (var c in Clips) if (c.id == clip) return c.seconds;
            return 1f;
        }

        public void SetActor(string actorId)
        {
            ActorId = actorId;
            Respawn();
        }

        public void SetView(View v) { CurrentView = v; PlaceCamera(); }

        private void Respawn()
        {
            if (Actor != null) DestroyImmediate(Actor.gameObject);
            bool monster = ActorId == BearActor;
            var u = new GameObject(monster ? "Fera do palco" : "Ator do palco").AddComponent<Unit>();
            u.transform.SetParent(transform, false);
            u.unitName = monster ? ActorId : "Ator";
            u.team = Team.Player;
            if (monster) u.weaponId = "Claws";
            else
            {
                var hands = ActorId.Split('/');
                u.modelId = hands[0] + "Fbx"; u.weaponId = hands[1]; u.offhandId = hands[2];
            }
            u.stats = new UnitStatBlock { STR = 5, VIT = 5, DEX = 5, AGI = 5, INT = 5, WIS = 5, Footprint = monster ? 3 : 4 }.ToAttributeStats();
            var tint = RuntimeTuning.Active != null ? RuntimeTuning.Active.playerTeamColor : Color.white;
            u.Init(_grid, new Vector2Int(3, 3), tint, "Sprites/TinyTactics/Warrior");
            u.currentHP = u.stats.MaxHP;
            Actor = u;
            _walkLeft = 0f; _dashClock = -1f; _dashLook = null; _zoneLeft = 0f; _zoneWait = -1f; if (_wallLeft > 0f && _wallWait <= 0f) DashFx.Runner.WallHide(); _wallLeft = 0f; _wallWait = -1f;
            // Placa de nome/vida fora do palco: cobre a arma erguida e não é animação.
            foreach (var t in u.GetComponentsInChildren<Transform>(true))
                if (t.name == "WorldBars") t.gameObject.SetActive(false);
            MeasureActor();
            PlaceCamera();
        }

        private void MeasureActor()
        {
            var b = new Bounds(Actor.transform.position, Vector3.zero); bool any = false;
            foreach (var r in Actor.GetComponentsInChildren<Renderer>())
                if (r is MeshRenderer || r is SkinnedMeshRenderer)
            {
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            _height = any ? Mathf.Max(0.5f, b.size.y) : 2f;
            _center = Actor.transform.position + Vector3.up * _height * 0.5f - Actor.transform.position;   // relativo ao ator
        }

        /// <summary>Frente do palco: fixa (a de repouso do modelo). Se seguisse o corpo, a câmera
        /// lateral giraria junto quando ele torce no golpe.</summary>
        private static readonly Vector3 StageForward = new Vector3(0.7071f, 0f, -0.7071f);
        private Vector3 Forward => StageForward;

        private void PlaceCamera()
        {
            if (_cam == null || Actor == null) return;
            Vector3 f = Forward; f.y = 0f; f.Normalize();
            Quaternion rot;
            switch (CurrentView)
            {
                case View.Side:  rot = Quaternion.LookRotation(-Vector3.Cross(Vector3.up, f) + Vector3.down * 0.12f); break;
                case View.Front: rot = Quaternion.LookRotation(-f + Vector3.down * 0.12f); break;
                case View.Free:  rot = Quaternion.Euler(Mathf.Clamp(Pitch, -80f, 85f), Yaw, 0f); break;
                default:         rot = World3D.CamRotation; break;
            }
            Vector3 look = (_dashLook ?? Actor.transform.position) + _center;
            _cam.transform.SetPositionAndRotation(look - rot * Vector3.forward * 60f, rot);
            _cam.orthographicSize = _height * (_dashLook.HasValue ? _wide : 1.05f) / Mathf.Max(0.1f, Zoom);     // folga para arma erguida, investida e salto
        }

        /// <summary>Recria o ator parado. Espere alguns quadros antes de Play: ao nascer, o modelo ainda
        /// se assenta (a pose de "andar" aparece por um instante) e isso sujaria o começo da animação.</summary>
        public void ResetActor() => Respawn();

        /// <summary>Quadros de assentamento recomendados depois de ResetActor/SetActor.</summary>
        public const int SettleFrames = 6;

        /// <summary>Toca a animação no ator atual (recrie antes com ResetActor). Devolve por quanto tempo observar.</summary>
        public float Play(string clip)
        {
            ClipId = clip;
            if (Actor == null) Respawn();
            var m = Actor.Model3D;
            if (m == null) return ClipSeconds(clip);
            Vector3 pos = Actor.transform.position;
            Vector3 target = pos + Forward * 2.4f;
            switch (clip)
            {
                case "walk": _walkLeft = ClipSeconds(clip); break;
                case "bite": m.PlayAttack(StrikeDur, target, false); m.PlayAttack(StrikeDur, target, false); break;   // patada e mordida se alternam: a segunda é a mordida
                case "attack": m.PlayAttack(StrikeDur, target, false); break;
                case "attack-power": m.PlayAttack(StrikeDur, target, true); break;
                case "hit": m.PlayHit(); break;
                case "block": m.PlayBlock(0.7f); break;
                case "dodge": m.PlayDodge(); break;
                case "cast":
                    Actor.queue.Clear();
                    Actor.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "Ember", TargetTile = Actor.anchor }, Duration = 99, Paid = true });
                    break;
                case "release": m.PlayCastRelease(new Color(1f, 0.45f, 0.1f)); break;
                case "flex": m.PlayFlex(); break;
                case "leap": m.PlayLeap(pos - Forward * 3f, 0.45f); break;
                case "counter": m.PlayAttack(StrikeDur, target, false, true); break;
                case "intercept": m.PlayBlock(0.7f, true); break;
                case "dash": case "tackle":
                    _wide = 1.35f; _dashLook = pos; _dashFrom = pos - Forward * Mathf.Sqrt(2f) * DashCells * 0.5f; Actor.transform.position = _dashFrom;   // atravessa o palco: metade antes e metade depois do meio
                    m.PlayDash(Forward, RoundManager.DashWind, RoundManager.DashFly(DashCells), clip == "tackle", _dashFrom + Forward * Mathf.Sqrt(2f) * DashCells);
                    _dashClock = 0f; DashFx.View = _cam; DashFx.Light = false; break;
                case "fury": m.PlayPrep(PrepKind.Fury); Actor.furyReady = 1f; DashFx.View = _cam; DashFx.Light = false; break;
                case "stone": m.PlayPrep(PrepKind.Stone); Actor.stoneSkinRounds = 2; Actor.physBarrier = 10; DashFx.View = _cam; DashFx.Light = false; break;
                case "magic": m.PlayPrep(PrepKind.Magic); Actor.magicShieldRounds = 2; Actor.magicBarrier = 10; DashFx.View = _cam; DashFx.Light = false; break;
                case "flow": m.PlayPrep(PrepKind.Flow); Actor.perfectDodges = 2; Actor.perfectRounds = 2; DashFx.View = _cam; DashFx.Light = false; break;
                case "aim": m.PlayPrep(PrepKind.Aim); Actor.curveReady = true; DashFx.View = _cam; DashFx.Light = false; break;
                case "snap": case "burst": case "boil": case "magma": case "lance":
                {   // o alvo é um ponto do palco à frente; a câmera enquadra os dois
                    var kind = clip == "snap" ? FireKind.Snap : clip == "burst" ? FireKind.Burst : clip == "boil" ? FireKind.Boil : clip == "magma" ? FireKind.Magma : FireKind.Lance;
                    Vector3 spot = pos + Forward * _height * 1.7f; float half = clip == "snap" || clip == "lance" ? 0f : 1.5f * Mathf.Sqrt(2f); _wide = 1.75f; _dashLook = Vector3.Lerp(pos, spot, 0.5f); DashFx.View = _cam; DashFx.Light = false;
                    m.PlayFire(kind, () => spot, _height, half); _zoneAt = spot; _zoneLava = clip == "magma"; _zoneMud = _zoneStorm = false; _zoneWait = clip == "boil" || clip == "magma" ? DashFx.FireContact(kind) : -1f; _zoneLeft = _zoneWait > 0f ? 1.4f : 0f; break;
                }
                case "jet": case "surge": case "cure": case "mire": case "tide":
                {   // água: a cura envolve o próprio ator; as outras vão até um ponto do palco à frente
                    var kind = clip == "cure" ? FireKind.Cure : clip == "mire" ? FireKind.Mire : clip == "tide" ? FireKind.Tide : FireKind.Jet; bool cure = clip == "cure"; Vector3 spot = cure ? pos : pos + Forward * _height * 1.7f; float half = cure || clip == "mire" ? 1.5f * Mathf.Sqrt(2f) : 0f;
                    _wide = cure ? 1.35f : 1.75f; _dashLook = cure ? (Vector3?)null : Vector3.Lerp(pos, spot, 0.5f); DashFx.View = _cam; DashFx.Light = false; m.PlayFire(kind, () => spot, _height, half, 1f, clip == "surge" || clip == "tide" ? 1 : 0, cure ? new List<(System.Func<Vector3>, float)> { (() => Actor.transform.position, _height) } : null);
                    _zoneAt = spot; _zoneLava = false; _zoneMud = clip == "mire"; _zoneStorm = false; _zoneWait = _zoneMud ? DashFx.FireContact(kind) : -1f; _zoneLeft = _zoneMud ? 1.8f : 0f; break;
                }
                case "wall":
                {   // Muralha: três blocos em linha na frente do ator, como a regra ergue; depois voltam para o chão
                    Vector3 o = _grid.AnchorToWorldCenter(Vector2Int.zero, 1), ex = _grid.AnchorToWorldCenter(Vector2Int.right, 1) - o, ez = _grid.AnchorToWorldCenter(Vector2Int.up, 1) - o; ex.y = ez.y = 0f; bool alongX = Mathf.Abs(Vector3.Dot(ex.normalized, Forward)) < Mathf.Abs(Vector3.Dot(ez.normalized, Forward));
                    var spot = pos + Forward * _height * 1.9f; _wallAt = new[] { spot - (alongX ? ex : ez) * SpellResolver.WallSize, spot, spot + (alongX ? ex : ez) * SpellResolver.WallSize }; _wallX = ex; _wallZ = ez; _wallWait = DashFx.FireContact(FireKind.Wall); _wallLeft = 2.2f; _wide = 2.3f; _dashLook = Vector3.Lerp(pos, spot, 0.6f); DashFx.View = _cam; DashFx.Light = false;
                    var marks = new List<(System.Func<Vector3>, float)>(); foreach (var w in _wallAt) { var at = w; marks.Add((() => at, 0f)); } m.PlayFire(FireKind.Wall, () => spot, _height, ex.magnitude * SpellResolver.WallSize, 1f, 0, marks); break;
                }
                case "shard": case "shrapnel": case "sand":
                {   // terra: lascas e areia vão até um ponto do palco; os Estilhaços saltam para dois pontos ao lado
                    var kind = clip == "sand" ? FireKind.Sand : FireKind.Shard; Vector3 spot = pos + Forward * _height * (clip == "sand" ? 2.2f : 1.7f), side = Vector3.Cross(Vector3.up, Forward) * _height * 0.75f; float half = clip == "sand" ? 4.5f * Mathf.Sqrt(2f) * 0.55f : 0f; _wide = clip == "sand" ? 2.3f : 1.75f; _dashLook = Vector3.Lerp(pos, spot, 0.5f); DashFx.View = _cam; DashFx.Light = false;
                    m.PlayFire(kind, () => spot, _height, half, 1f, clip == "shrapnel" ? 1 : 0, clip == "shrapnel" ? new List<(System.Func<Vector3>, float)> { (() => spot + side, _height), (() => spot - side, _height) } : null);
                    _zoneAt = spot; _zoneLava = _zoneMud = false; _zoneStorm = clip == "sand"; _zoneWait = _zoneStorm ? DashFx.FireContact(kind) : -1f; _zoneLeft = _zoneStorm ? 2.6f : 0f; break;
                }
                case "gust": case "gale": case "pull":
                {   // ar: o sopro vai até um ponto do palco; com Furacão atravessa e segue, com Puxar volta para a mão
                    Vector3 spot = pos + Forward * _height * (clip == "gale" ? 1.3f : 1.7f); _wide = 1.85f; _dashLook = pos + Forward * _height * 0.95f; DashFx.View = _cam; DashFx.Light = false;
                    m.PlayFire(FireKind.Gust, () => spot, _height, clip == "gale" ? _height * 1.6f : 0f, 1f, clip == "gale" ? DashFx.GustThrough : clip == "pull" ? DashFx.GustPull : 0); break;
                }
                case "step": case "stepwave":
                {   // sai de um lado do palco, some no alto e cai do outro
                    Actor.transform.position = pos - Forward * _height * 0.95f; _skyTo = pos + Forward * _height * 0.95f; _wide = 2.0f; _dashLook = pos + Vector3.up * _height * 0.35f; DashFx.View = _cam; DashFx.Light = false;
                    _sky = m.PlayFire(FireKind.Step, () => _skyTo, _height, clip == "stepwave" ? 2f * Mathf.Sqrt(2f) : 0f); break;
                }
                case "sight":   // o olho grande some e o pequeno fica sobre a cabeça até a volta
                    _wide = 1.75f; _dashLook = pos + Vector3.up * _height * 0.80f; DashFx.View = _cam; DashFx.Light = false; m.PlayFire(FireKind.Sight, () => Actor.transform.position, _height, 0f); Actor.foresightPlans = 1; break;
                case "haste": Actor.hasteRounds = 1; Actor.hasteStep = 3; m.SetRunGait(true); _walkLeft = ClipSeconds(clip); DashFx.View = _cam; DashFx.Light = false; break;
                case "thorns": Actor.stoneSkinRounds = 2; Actor.physBarrier = 10; Actor.thornsDamage = 2; m.PlayBlock(0.7f); _jab = 0.45f; DashFx.View = _cam; DashFx.Light = false; break;
                case "wet": Actor.soakedRounds = 2; m.SetRunGait(false); _walkLeft = ClipSeconds(clip); DashFx.View = _cam; DashFx.Light = false; break;
                case "blade": m.PlayPrep(PrepKind.Fury); Actor.furyReady = 1f; Actor.furyBurn = true; DashFx.View = _cam; DashFx.Light = false; break;
                case "burn": Actor.burningTicks = 9; Actor.burningDamage = 1; DashFx.View = _cam; DashFx.Light = false; break;
                case "pushed": m.SetPushed(true); _pushLeft = 0.3f; break;
                case "squeeze": m.Squeezed = true; _walkLeft = ClipSeconds(clip); break;
                case "run": m.SetRunGait(true); _walkLeft = ClipSeconds(clip); break;
                case "death": Actor.currentHP = 0; m.PlayDeath(); break;
            }
            return ClipSeconds(clip);
        }

        /// <summary>O golpe toca na duração do jogo.</summary>
        private float StrikeDur => Tuning.Get().attackAnimDuration;
        private float _pushLeft;
        /// <summary>Quantas casas o dash atravessa no palco.</summary>
        private const int DashCells = 6;
        private Vector3[] _wallAt; private Vector3 _wallX, _wallZ; private float _wallWait = -1f, _wallLeft;   // Muralha do palco: onde sobe, quando e por quanto tempo fica
        private float _wide = 1.35f, _zoneWait = -1f, _zoneLeft; private Vector3 _zoneAt; private float _jab = -1f; private bool _zoneLava, _zoneMud, _zoneStorm;   // enquadramento largo e a poça ou nuvem que fica no palco
        private DashFx.Cast _sky; private Vector3 _skyTo;   // Passo do vento do palco: onde o corpo cai
        private float _dashClock = -1f; private Vector3 _dashFrom; private Vector3? _dashLook;   // no dash a câmera fica parada no meio do palco
        /// <summary>Velocidade no palco: a do jogo, senão a corrida aparece em câmera lenta.</summary>
        private float GaitSpeed
        {
            get
            {
                float tile = Mathf.Sqrt(2f);   // lado de uma célula no mundo (_halfW = 1)
                return ClipId == "run" || ClipId == "haste" ? tile / Tuning.Get().runSecondsPerTile : ClipId == "squeeze" ? tile / (Tuning.Get().walkSecondsPerTile * WalkClock.SqueezeSlow) : tile / Tuning.Get().walkSecondsPerTile;
            }
        }

        private void Update()
        {
            if (Actor == null) return;
            if (_sky != null && _sky.Landed) { _sky = null; Actor.transform.position = _skyTo; }
            if (_wallWait > 0f && (_wallWait -= Time.deltaTime) <= 0f) for (int i = 0; i < _wallAt.Length; i++) DashFx.Runner.WallShow(_wallAt[i], _wallX, _wallZ, 9f * _grid.HeightStep, i * 0.07f, i == _wallAt.Length - 1);
            else if (_wallWait <= 0f && _wallLeft > 0f && (_wallLeft -= Time.deltaTime) <= 0f) DashFx.Runner.WallHide();
            if (_zoneWait > 0f) _zoneWait -= Time.deltaTime;
            else if (_zoneLeft > 0f) { _zoneLeft -= Time.deltaTime; float h = _zoneStorm ? 2.5f : 1.5f; DashFx.Runner.KeepZone(this, _zoneAt, new Vector3(h, 0f, h), new Vector3(h, 0f, -h), _height, _zoneLava, _zoneMud, null, _zoneStorm); }
            if (_jab >= 0f && (_jab -= Time.deltaTime) < 0f && Actor.Model3D != null) Actor.Model3D.JabThorns(Actor.transform.position + Forward * _height);
            if (_pushLeft > 0f && (_pushLeft -= Time.deltaTime) <= 0f && Actor.Model3D != null) Actor.Model3D.SetPushed(false);
            if (_dashClock >= 0f)
            {   // a unidade atravessa as casas depois do preparo, como na batalha
                _dashClock += Time.deltaTime;
                float k = Mathf.Clamp01((_dashClock - RoundManager.DashWind) / RoundManager.DashFly(DashCells));
                Actor.transform.position = _dashFrom + Forward * Mathf.Sqrt(2f) * DashCells * WalkClock.Ease(k, true, ClipId != "tackle", DashCells);
                if (k >= 1f) _dashClock = -1f;
            }
            if (_walkLeft > 0f)
            {
                _walkLeft -= Time.deltaTime;
                Actor.transform.position += Forward * GaitSpeed * Time.deltaTime;   // o modelo anda quando a posição muda
            }
        }

        private void LateUpdate()
        {
            PlaceCamera();   // a câmera segue o ator (andar no lugar, salto)
            // A placa de nome/vida nasce depois do Init e cobre a arma erguida: fora do palco.
            if (Actor != null)
            {
                var bars = Actor.transform.Find("WorldBars");
                if (bars != null) foreach (var r in bars.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            }
        }

        /// <summary>Renderiza a vista pedida agora e devolve os pixels (folha de quadros).</summary>
        public Texture2D Capture(View v)
        {
            var keep = CurrentView;
            CurrentView = v; PlaceCamera();
            _cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = Texture;
            var tex = new Texture2D(Texture.width, Texture.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Texture.width, Texture.height), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            CurrentView = keep; PlaceCamera();
            return tex;
        }

        private void OnDestroy()
        {
            if (Texture != null) { Texture.Release(); Destroy(Texture); }
            // O chão e o ator ficam no GridRig, na raiz da cena: sem isto, o último ator sobrava por baixo do próximo palco.
            var rig = _grid?.GridRig;
            if (rig != null) Destroy(rig.gameObject);
        }
    }
}
