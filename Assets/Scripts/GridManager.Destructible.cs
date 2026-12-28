using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>O que é um bloco destrutível (2026-12-20, Marcus: props e paredes de crista caem com dano).</summary>
    public enum BlockKind : byte { Prop = 1, Ridge = 2, Wall = 3 }

    /// <summary>
    /// Identidade de um bloco em coordenada GLOBAL (célula local + GenOrigin): não muda quando o mapa cresce para a esquerda/baixo.
    /// Prop = canto mínimo do footprint. Ordem total (Kind, Gx, Gy): é a ordem de qualquer iteração que entra na regra ou no hash.
    /// </summary>
    public readonly struct BlockId : IComparable<BlockId>, IEquatable<BlockId>
    {
        public readonly BlockKind Kind; public readonly int Gx, Gy;
        public BlockId(BlockKind k, int gx, int gy) { Kind = k; Gx = gx; Gy = gy; }
        public int CompareTo(BlockId o) { int c = ((int)Kind).CompareTo((int)o.Kind); if (c != 0) return c; c = Gx.CompareTo(o.Gx); return c != 0 ? c : Gy.CompareTo(o.Gy); }
        public bool Equals(BlockId o) => Kind == o.Kind && Gx == o.Gx && Gy == o.Gy;
        public override bool Equals(object o) => o is BlockId b && Equals(b);
        public override int GetHashCode() { unchecked { return ((int)Kind * 397 ^ Gx) * 397 ^ Gy; } }
        public override string ToString() => $"{Kind}@{Gx},{Gy}";
    }

    /// <summary>Resultado de um dano a bloco. <see cref="Hit"/> false = nada a ferir naquela célula.</summary>
    public struct DestructResult
    {
        public bool Hit, Destroyed; public int HpLeft, HpMax;
        /// <summary>O elemento curou em vez de ferir (e quanto); ficou em chamas.</summary>
        public bool Cured, Burning; public int Healed; public string Name; public BlockId Id; public Vector2Int Pos;
    }

    /// <summary>O que uma magia faria num bloco (prévia da mira, 2026-12-26): a mesma conta de <see cref="GridManager.Hit"/>, sem ferir.</summary>
    public struct BlockGuess
    {
        public string Label, TheLabel, FellVerb; public int Hp, Max;
        /// <summary>Positivo tira vida; negativo cura.</summary>
        public int Damage;
        public bool Burns;
        public bool Falls => Damage >= Hp;
    }

    /// <summary>
    /// Vida dos blocos destrutíveis. Estado ÚNICO: <c>_hp</c>, esparso (só feridos e mortos; 0 = destruído; ausente = intacto, vindo da
    /// semente). Por instância de grid (nunca estático como a Muralha). A regra só roda dentro dos resolvers, em ordem fixa e com inteiros.
    /// </summary>
    public partial class GridManager
    {
        private readonly Dictionary<BlockId, int> _hp = new Dictionary<BlockId, int>();
        private readonly Dictionary<PropPlacement, GameObject> _propVisuals = new Dictionary<PropPlacement, GameObject>();

        /// <summary>Sobe a cada mudança do terreno (prop caiu, crista abaixou): só invalida cache de desenho; fora do hash.</summary>
        public int TerrainVersion { get; private set; }
        /// <summary>Disparado depois de um bloco cair (para o planejamento aberto refazer zona e bloqueios).</summary>
        public static event Action<GridManager> OnTerrainChanged;

        /// <summary>
        /// Troca o mapa inteiro no meio da partida (descida do cooperativo, 2026-12-24). Diferente do rebuild da expansão, nada do antigo
        /// segue: vida e fogo dos objetos, muralhas e o deslocamento do mundo recomeçam.
        /// </summary>
        public void LoadNewMap(MapData map)
        {
            SpellField.Current?.Clear();
            SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0;
            _hp.Clear(); _burn.Clear(); _heat.Clear(); Growths.Clear();
            positionOffset = Vector3.zero;
            sourceMap = map;
            RebuildFromMap(map);
            TerrainVersion++;
            OnTerrainChanged?.Invoke(this);
        }

        /// <summary>Volta ao mapa do começo da luta (ressincronia: daqui o crescimento e os blocos caídos são refeitos). Falso se ele não veio de um mapa pronto.</summary>
        public bool ReloadMap()
        {
            if (sourceMap == null) return false;
            LoadNewMap(sourceMap); return true;
        }

        /// <summary>Algum bloco caiu aqui e está de pé no anfitrião? Bloco caído não levanta sozinho: só refazendo o mapa.</summary>
        public bool FellOnlyHere(List<KeyValuePair<BlockId, int>> host)
        {
            foreach (var kv in _hp) if (kv.Value <= 0 && !host.Exists(h => h.Key.Equals(kv.Key) && h.Value <= 0)) return true;
            return false;
        }

        /// <summary>Esquece a vida e o fogo dos blocos deste retângulo global: outro terreno vai entrar ali.</summary>
        public void ForgetBlocks(RectInt area)
        {
            foreach (var kv in DamagedBlocks()) if (area.Contains(new Vector2Int(kv.Key.Gx, kv.Key.Gy))) { _hp.Remove(kv.Key); _burn.Remove(kv.Key); }
        }

        /// <summary>Quente e molhado são do round: quem foi cancelado no meio dele começa o próximo sem marca nenhuma.</summary>
        public void ClearHeat() => _heat.Clear();

        public BlockId PropBlockId(PropPlacement p) => new BlockId(BlockKind.Prop, p.x + GenOrigin.x, p.y + GenOrigin.y);

        private bool IsDestroyed(BlockKind k, int localX, int localY) =>
            _hp.TryGetValue(new BlockId(k, localX + GenOrigin.x, localY + GenOrigin.y), out int h) && h <= 0;

        /// <summary>Vida restante do bloco (vida cheia se intacto), ou −1 se não é destrutível/ não existe.</summary>
        public int BlockHp(BlockId id, int fullHp) => _hp.TryGetValue(id, out int h) ? h : fullHp;

        /// <summary>Blocos feridos ou mortos em ordem total: é o que entra no hash e no snapshot.</summary>
        public List<KeyValuePair<BlockId, int>> DamagedBlocks()
        {
            var l = new List<KeyValuePair<BlockId, int>>(_hp);
            l.Sort((a, b) => a.Key.CompareTo(b.Key));
            return l;
        }

        /// <summary>O prop da célula pode ser destruído?</summary>
        public bool IsDestructible(Vector2Int cell)
        {
            if (WallAt(cell) != null) return true;
            if (PropAt(cell.x, cell.y) == null) return IsRidgeCell(cell.x, cell.y) && !IsDeadRidge(cell) && !RidgeBlockTouchesBorder(RidgeBlockOf(cell));
            var p = PropAt(cell.x, cell.y); var d = p != null ? PropCatalog.Get(p.id) : null;
            return d != null && d.hp > 0;
        }

        /// <summary>
        /// ÚNICA porta de dano a bloco. <paramref name="dmg"/> inteiro (≥1); a sobra se perde. <paramref name="elements"/> é o da magia
        /// (arma = nenhum): fraqueza triplica, resistência cura (<see cref="BlockElements"/>). Nada de RNG: o BattleRng não avança.
        /// </summary>
        public DestructResult Hit(Vector2Int cell, int dmg, SpellElement[] elements = null)
        {
            if (WallAt(cell) is SpellResolver.WallBlockData wall) return HitWall(wall, cell, dmg, elements);
            var p = PropAt(cell.x, cell.y); var d = p != null ? PropCatalog.Get(p.id) : null;
            if (d == null && IsRidgeCell(cell.x, cell.y)) return HitRidge(cell, StoneSigned(RidgeBlockOf(cell), dmg, elements, true));
            if (d == null || d.hp <= 0) return new DestructResult();
            var id = PropBlockId(p);
            if (BlockElements.Has(elements, SpellElement.Water)) SetBurn(id, p, 0);
            var r = WoundProp(p, d, id, BlockElements.Signed(dmg, elements, d.weak, d.heals), cell);
            if (d.burns && !r.Destroyed && BlockElements.Has(elements, SpellElement.Fire)) { SetBurn(id, p, BlockElements.BurnRounds); r.Burning = true; }
            return r;
        }

        /// <summary>Aplica dano (positivo) ou cura (negativo, até a vida cheia) já com o elemento contado.</summary>
        private DestructResult WoundProp(PropPlacement p, PropDef d, BlockId id, int signed, Vector2Int cell)
        {
            int cur = BlockHp(id, d.hp), left = Mathf.Min(d.hp, cur - signed);
            var r = new DestructResult { Hit = true, Id = id, Name = d.id, HpMax = d.hp, Pos = cell, Cured = signed < 0, Healed = signed < 0 ? left - cur : 0 };
            if (left <= 0)
            {
                var under = d.standFp > 0 ? BlockCells(id) : null;   // antes de sair do mapa
                _hp[id] = 0; r.Destroyed = true; r.HpLeft = 0;
                _burn.Remove(id);
                RemoveProp(p);
                if (under != null) RelocateUnitsOn(under, true);   // quem estava em cima desce com o objeto, sem dano
            }
            else { _hp[id] = left; r.HpLeft = left; }
            BattleFeedback.Terrain(CellTopCorner(cell, cell.x + 0.5f, cell.y + 0.5f) + Vector3.up * 1.2f, d.Label, r.HpLeft, r.HpMax, r.Destroyed, d.fell, signed < 0);
            return r;
        }

        // ---------------------------------------------------------------- fogo em madeira (2026-12-24)

        /// <summary>Rounds de fogo que faltam em cada objeto de madeira. Entra no hash e no snapshot junto com a vida.</summary>
        private readonly Dictionary<BlockId, int> _burn = new Dictionary<BlockId, int>();

        public int BurnRoundsLeft(BlockId id) => _burn.TryGetValue(id, out int n) ? n : 0;

        private void SetBurn(BlockId id, PropPlacement p, int rounds)
        {
            if (rounds > 0) _burn[id] = rounds; else _burn.Remove(id);
            if (p != null && _propVisuals.TryGetValue(p, out var go) && go != null) PropFire.Set(go, rounds > 0);
        }

        /// <summary>Fim de round: cada objeto em chamas perde <see cref="BlockElements.BurnDamage"/>, em ordem total de BlockId.</summary>
        public List<DestructResult> BurnTick()
        {
            var res = new List<DestructResult>(); _heat.Clear();
            if (_burn.Count == 0) return res;
            var ids = new List<BlockId>(_burn.Keys); ids.Sort();
            foreach (var id in ids)
            {
                var p = PropById(id); var d = p != null ? PropCatalog.Get(p.id) : null;
                if (d == null) { _burn.Remove(id); continue; }
                int rounds = _burn[id] - 1;
                var r = WoundProp(p, d, id, BlockElements.BurnDamage, p.Anchor);
                if (!r.Destroyed) SetBurn(id, p, rounds);
                r.Burning = !r.Destroyed && rounds > 0;
                res.Add(r);
            }
            return res;
        }

        private PropPlacement PropById(BlockId id)
        {
            if (id.Kind == BlockKind.Prop) foreach (var q in _props) if (PropBlockId(q).Equals(id)) return q;
            return null;
        }

        /// <summary>Fogo em área leva embora a samambaia (só enfeite: não bloqueia, não tem vida e não entra no hash).</summary>
        private void BurnFerns(ICollection<Vector2Int> cells)
        {
            var gone = new List<PropPlacement>();
            foreach (var c in cells) { var p = PropAt(c.x, c.y); if (p != null && p.id == "Fern" && !gone.Contains(p)) gone.Add(p); }
            foreach (var p in gone) RemoveProp(p);
        }

        /// <summary>
        /// Tira o prop do mapa: índice, colisão (só as células do footprint, com a fórmula do CollisionGrid.SyncFrom) e visual.
        /// Nunca SyncFrom nem ClearProps aqui: SyncFrom zera zLevel e o Configure limpa os ocupantes.
        /// </summary>
        private void RemoveProp(PropPlacement p)
        {
            int i = _props.IndexOf(p);
            if (i < 0) return;
            var s = p.Size;
            _props.RemoveAt(i);
            IndexProps();
            if (_collision != null)
                for (int dx = 0; dx < s.x; dx++)
                    for (int dy = 0; dy < s.y; dy++)
                    {
                        int cx = p.x + dx, cy = p.y + dy;
                        if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
                        _collision.SetWalkable(cx, cy, !IsVoid(cx, cy) && !IsPropBlocked(cx, cy));
                    }
            if (_propVisuals.TryGetValue(p, out var go)) { _propVisuals.Remove(p); if (go != null) DestroyGO(go); }
            TerrainVersion++;
            OnTerrainChanged?.Invoke(this);
        }
    
        /// <summary>Bloco destrutível que cobre a célula (prop vivo com HP ou crista de pé fora da borda).</summary>
        public bool TryBlockAt(Vector2Int c, out BlockId id)
        {
            if (WallAt(c) is SpellResolver.WallBlockData wall) { id = WallBlockId(wall); return true; }
            var p = PropAt(c.x, c.y);
            if (p != null) { var d = PropCatalog.Get(p.id); id = PropBlockId(p); return d != null && d.hp > 0; }
            if (IsRidgeCell(c.x, c.y) && !IsDeadRidge(c) && !RidgeBlockTouchesBorder(RidgeBlockOf(c))) { id = RidgeBlockOf(c); return true; }
            id = default; return false;
        }

        /// <summary>
        /// Nome e vida do bloco destrutível da célula, para a mira do planejamento (2026-12-24: golpe em obstáculo).
        /// Falso se a célula não tem bloco que caia (prop sem vida, crista na borda, já derrubado).
        /// </summary>
        public bool BlockInfo(Vector2Int c, out string label, out int hp, out int hpMax)
        {
            label = null; hp = hpMax = 0;
            if (!TryBlockAt(c, out var id)) return false;
            if (id.Kind == BlockKind.Wall) { var w = WallById(id); label = "a Muralha"; hp = w.hp; hpMax = w.hpMax; return true; }
            if (id.Kind == BlockKind.Ridge) { label = "a crista"; hpMax = RidgeHp; }
            else
            {
                var p = PropAt(c.x, c.y); var d = p != null ? PropCatalog.Get(p.id) : null;
                if (d == null) return false;
                label = d.TheLabel; hpMax = d.hp;
            }
            hp = BlockHp(id, hpMax);
            return hp > 0;
        }

        /// <summary>
        /// Dano em lote nas células (golpe em tile, magia em área): cada bloco apanha UMA vez, em ordem total de BlockId.
        /// <paramref name="perCell"/> × (nº de células da forma sobre o bloco) se <paramref name="perBlockFlat"/> é false;
        /// o valor fixo por bloco se true. Inteiro, mínimo 1 (regra B do Marcus, 2026-12-20).
        /// </summary>
        public List<DestructResult> HitCells(ICollection<Vector2Int> cells, int perCell, bool perBlockFlat = false, SpellElement[] elements = null)
        {
            var res = new List<DestructResult>();
            if (cells == null || perCell <= 0) return res;
            if (BlockElements.Has(elements, SpellElement.Fire)) BurnFerns(cells);
            var count = new Dictionary<BlockId, int>(); var first = new Dictionary<BlockId, Vector2Int>();
            foreach (var c in cells)
                if (TryBlockAt(c, out var id))
                {
                    count[id] = count.TryGetValue(id, out int n) ? n + 1 : 1;
                    if (!first.ContainsKey(id) || c.x < first[id].x || (c.x == first[id].x && c.y < first[id].y)) first[id] = c;
                }
            var ids = new List<BlockId>(count.Keys); ids.Sort();
            // Quem estava em cima só é realocado depois de TODOS os blocos do golpe (2026-12-27): no primeiro bloco o corpo ficava meio no alto e era jogado longe.
            var fall = _fall = new Dictionary<Vector2Int, bool>(); _afterFall.Clear();
            try
            {
                foreach (var id in ids)
                {
                    var r = Hit(first[id], perBlockFlat ? perCell : perCell * count[id], elements);
                    if (r.Hit) res.Add(r);
                }
            }
            finally { _fall = null; RelocateUnits(fall); }
            foreach (var act in _afterFall) act();
            _afterFall.Clear();
            return res;
        }

        // Golpe em vários blocos: as células que já caíram (true = o corpo não pode ir para o alto de uma parede) e o que espera a realocação. Null = cada queda realoca na hora.
        private Dictionary<Vector2Int, bool> _fall;
        private readonly List<Action> _afterFall = new List<Action>();
        /// <summary>Roda depois que quem estava em cima já desceu: na hora, ou no fim do golpe em vários blocos.</summary>
        internal void AfterFall(Action act) { if (_fall != null) _afterFall.Add(act); else act(); }

        /// <summary>Todas as células do bloco, em ordem x, y.</summary>
        public List<Vector2Int> BlockCells(BlockId id)
        {
            if (id.Kind == BlockKind.Ridge) return RidgeBlockCells(id);
            if (id.Kind == BlockKind.Wall) return new List<Vector2Int>(SpellResolver.BlockCells(id.Gx - GenOrigin.x, id.Gy - GenOrigin.y));
            var l = new List<Vector2Int>(); var p = PropById(id); if (p == null) return l;
            var s = p.Size;
            for (int dx = 0; dx < s.x; dx++) for (int dy = 0; dy < s.y; dy++) l.Add(new Vector2Int(p.x + dx, p.y + dy));
            return l;
        }

        /// <summary>Quanto <paramref name="dmg"/> por bloco faria nos blocos destas células, em ordem de BlockId. Não muda nada: só a mira usa.</summary>
        public List<BlockGuess> GuessHits(ICollection<Vector2Int> cells, int dmg, SpellElement[] elements)
        {
            var at = new Dictionary<BlockId, Vector2Int>(); var res = new List<BlockGuess>();
            foreach (var c in cells) if (TryBlockAt(c, out var id) && !at.ContainsKey(id)) at[id] = c;
            var ids = new List<BlockId>(at.Keys); ids.Sort();
            foreach (var id in ids)
            {
                if (!BlockInfo(at[id], out string the, out int hp, out int max)) continue;
                var d = id.Kind == BlockKind.Prop ? PropCatalog.Get(PropById(id).id) : null;
                var g = new BlockGuess { Label = d != null ? d.Label : id.Kind == BlockKind.Wall ? "Muralha" : "Crista", TheLabel = the, FellVerb = d != null ? d.fellVerb : "derruba", Hp = hp, Max = max };
                int hot = id.Kind == BlockKind.Wall ? WallById(id).heat : 0;   // a marca de quente ou molhada anda com o bloco
                g.Damage = d != null ? BlockElements.Signed(dmg, elements, d.weak, d.heals) : id.Kind == BlockKind.Wall ? BlockElements.Stone(dmg, elements, ref hot) : StoneSigned(id, dmg, elements, false);
                g.Burns = d != null && d.burns && !g.Falls && BlockElements.Has(elements, SpellElement.Fire);
                res.Add(g);
            }
            return res;
        }

        /// <summary>
        /// Cliente que recebe o estado do host: alinha vida e queda nos dois sentidos. Bloco que o host tem morto cai aqui pelo mesmo
        /// caminho do dano; ferido só copia a vida. Bloco vivo aqui e ausente no host (intacto lá) volta à vida cheia. Devolve quantos mudaram.
        /// </summary>
        public int ApplyBlockStates(List<KeyValuePair<BlockId, int>> host)
        {
            int changed = 0;
            var hostMap = new Dictionary<BlockId, int>();
            foreach (var kv in host) hostMap[kv.Key] = kv.Value;
            foreach (var mine in DamagedBlocks())
                if (!hostMap.ContainsKey(mine.Key) && mine.Value > 0) { _hp.Remove(mine.Key); changed++; }   // ferido aqui, intacto lá
            host.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var kv in host)
            {
                int cur = _hp.TryGetValue(kv.Key, out int h) ? h : -1;
                if (cur == kv.Value) continue;
                if (kv.Value <= 0)
                {
                    if (cur == 0) continue;
                    Vector2Int cell;
                    if (kv.Key.Kind == BlockKind.Prop) { PropPlacement p = null; foreach (var q in _props) if (PropBlockId(q).Equals(kv.Key)) { p = q; break; } if (p == null) { _hp[kv.Key] = 0; changed++; continue; } cell = p.Anchor; }
                    else { var cs = RidgeBlockCells(kv.Key); if (cs.Count == 0) { _hp[kv.Key] = 0; changed++; continue; } cell = cs[0]; }
                    Hit(cell, 100000); changed++;
                }
                else { _hp[kv.Key] = kv.Value; changed++; }
            }
            return changed;
        }

        /// <summary>Copia o fogo do host (depois da vida): só os objetos de pé da lista queimam.</summary>
        public void ApplyBurnStates(List<KeyValuePair<BlockId, int>> host)
        {
            foreach (var id in new List<BlockId>(_burn.Keys)) SetBurn(id, PropById(id), 0);
            foreach (var kv in host) if (kv.Value > 0 && PropById(kv.Key) is PropPlacement p) SetBurn(kv.Key, p, kv.Value);
        }

        /// <summary>Mistura (FNV-1a) a vida dos blocos feridos/mortos, em ordem total, no hash de estado do lockstep.</summary>
        public ulong MixTerrainHash(ulong hash, ulong prime)
        {
            var blocks = DamagedBlocks();
            hash = (hash ^ (ulong)blocks.Count) * prime;
            foreach (var kv in blocks)
            {
                hash = (hash ^ (ulong)(uint)(int)kv.Key.Kind) * prime;
                hash = (hash ^ (ulong)(uint)kv.Key.Gx) * prime;
                hash = (hash ^ (ulong)(uint)kv.Key.Gy) * prime;
                hash = (hash ^ (ulong)(uint)kv.Value) * prime;
                hash = (hash ^ (ulong)(uint)BurnRoundsLeft(kv.Key)) * prime;   // quem queima já foi ferido: está na lista
            }
            var hot = new List<BlockId>(_heat.Keys); hot.Sort(); foreach (var id in hot) hash = ((hash ^ (ulong)(uint)id.Gx) * prime ^ (ulong)(uint)(id.Gy * 4 + _heat[id])) * prime;
            return MixWallHash(hash, prime);
        }

        /// <summary>Texto de log de um dano a bloco.</summary>
        public static string Describe(DestructResult r, string by)
        {
            var d = r.Name == "crista" || r.Name == "muralha" ? null : PropCatalog.Get(r.Name);
            string what = r.Name == "crista" ? "a crista" : r.Name == "muralha" ? "a Muralha" : d != null ? d.TheLabel : "o " + r.Name;
            if (r.Cured) return r.Healed > 0 ? $"{by} fortalece {what} (+{r.Healed}, {r.HpLeft}/{r.HpMax})" : $"{by} não fere {what}: o elemento fortalece";
            return r.Destroyed ? $"{by} {(d != null ? d.fellVerb : "derruba")} {what}" : $"{by} racha {what} ({r.HpLeft}/{r.HpMax}){(r.Burning ? " · em chamas" : "")}";
        }

        // ================================================================ cristas (paredes do gerador)

        /// <summary>Vida de um bloco de crista (fixa: não muda quando a expansão completa um bloco na costura).</summary>
        public const int RidgeHp = 20;
        /// <summary>Cristas quentes (1) ou molhadas (2) neste round, para o choque térmico. Entra no hash; zera no fim do round.</summary>
        private readonly Dictionary<BlockId, int> _heat = new Dictionary<BlockId, int>();
        private int StoneSigned(BlockId id, int dmg, SpellElement[] elements, bool keep)
        {
            _heat.TryGetValue(id, out int h); int s = BlockElements.Stone(dmg, elements, ref h); if (keep) { if (h == 0) _heat.Remove(id); else _heat[id] = h; } return s;
        }
        public const int RidgeBlockSize = 3;

        private bool[,] _ridgeCells;   // identidade: a célula nasceu como crista (IMUTÁVEL; a altura real fica em _heights)

        public bool IsRidgeCell(int x, int y) =>
            _ridgeCells != null && x >= 0 && y >= 0 && x < _ridgeCells.GetLength(0) && y < _ridgeCells.GetLength(1) && _ridgeCells[x, y];

        /// <summary>Bloco 3×3 alinhado na coordenada global que contém a célula.</summary>
        public BlockId RidgeBlockOf(Vector2Int c)
        {
            int gx = c.x + GenOrigin.x, gy = c.y + GenOrigin.y;
            return new BlockId(BlockKind.Ridge, ForestGenerator.FloorDiv(gx, RidgeBlockSize) * RidgeBlockSize, ForestGenerator.FloorDiv(gy, RidgeBlockSize) * RidgeBlockSize);
        }

        /// <summary>Células de crista do bloco dentro do mapa (1 a 9), em ordem x, y.</summary>
        public List<Vector2Int> RidgeBlockCells(BlockId id)
        {
            var l = new List<Vector2Int>(9);
            for (int dx = 0; dx < RidgeBlockSize; dx++)
                for (int dy = 0; dy < RidgeBlockSize; dy++)
                {
                    int x = id.Gx + dx - GenOrigin.x, y = id.Gy + dy - GenOrigin.y;
                    if (IsRidgeCell(x, y)) l.Add(new Vector2Int(x, y));
                }
            return l;
        }

        private bool IsDeadRidge(Vector2Int c) => _hp.TryGetValue(RidgeBlockOf(c), out int h) && h <= 0;

        /// <summary>Bloco que encosta na borda do mapa não cai: derrubar abriria o limite do mundo.</summary>
        private bool RidgeBlockTouchesBorder(BlockId id)
        {
            foreach (var c in RidgeBlockCells(id))
                if (c.x == 0 || c.y == 0 || c.x == width - 1 || c.y == height - 1) return true;
            return false;
        }

        private DestructResult HitRidge(Vector2Int cell, int signed)
        {
            var r = new DestructResult();
            var id = RidgeBlockOf(cell);
            if (RidgeBlockTouchesBorder(id)) return r;
            int cur = BlockHp(id, RidgeHp);
            if (cur <= 0) return r;
            int left = Mathf.Min(RidgeHp, cur - signed);
            r.Hit = true; r.Id = id; r.Name = "crista"; r.HpMax = RidgeHp; r.Cured = signed < 0; r.Healed = signed < 0 ? left - cur : 0;
            if (left <= 0) { _hp[id] = 0; r.Destroyed = true; r.HpLeft = 0; LowerRidgeBlock(id); }
            else { _hp[id] = left; r.HpLeft = left; }
            r.Pos = cell;
            BattleFeedback.Terrain(CellTopCorner(cell, cell.x + 0.5f, cell.y + 0.5f) + Vector3.up * 1.2f, "Crista", r.HpLeft, r.HpMax, r.Destroyed, cured: r.Cured);
            return r;
        }

        /// <summary>
        /// O bloco cai para o patamar próprio (altura − WallRise: o gerador soma WallRise nas cristas, então é função pura da célula).
        /// Altura, colisão (zLevel), terreno, rampas do anel de 1 e malhas: tudo em lote, UM rebuild por chunk. Quem estava em cima
        /// desce sem dano e, se o corpo ficar inválido, vai para a âncora livre mais perto.
        /// </summary>
        private void LowerRidgeBlock(BlockId id)
        {
            var cells = RidgeBlockCells(id);
            if (cells.Count == 0) return;
            foreach (var c in cells)
            {
                _heights[c.x, c.y] -= ForestGenerator.WallRise;
                _terrainNames[c.x, c.y] = "forest_mossdirt";
                if (_collision != null) _collision.SetZLevel(c.x, c.y, _heights[c.x, c.y]);
            }
            // rampas: bloco + anel de 1
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var c in cells) { x0 = Mathf.Min(x0, c.x); y0 = Mathf.Min(y0, c.y); x1 = Mathf.Max(x1, c.x); y1 = Mathf.Max(y1, c.y); }
            x0 = Mathf.Max(0, x0 - 1); y0 = Mathf.Max(0, y0 - 1); x1 = Mathf.Min(width - 1, x1 + 1); y1 = Mathf.Min(height - 1, y1 + 1);
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    bool ramp = false;
                    for (int k = 0; k < 4 && !ramp; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        int dh = Mathf.Abs(_heights[nx, ny] - _heights[x, y]);
                        ramp = dh > 0 && dh <= 2;
                    }
                    _rampCells[x, y] = ramp;
                }
            // malhas: um rebuild por chunk afetado (bloco + anel)
            if (_chunkFilters != null && _chunkFilters.GetLength(0) == ChunksX && _chunkFilters.GetLength(1) == ChunksY)
            {
                var chunks = new HashSet<Vector2Int>();
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) chunks.Add(new Vector2Int(x / ChunkSize, y / ChunkSize));
                foreach (var ch in chunks) { RebuildChunk(ch.x, ch.y); ChunkRebuilds++; }
            }
            RelocateUnitsOn(cells);
            TerrainVersion++;
            OnTerrainChanged?.Invoke(this);
        }

        /// <summary>Quantas malhas de chunk foram refeitas por quedas (teste: tem de ser 1 por chunk, não 1 por célula).</summary>
        public int ChunkRebuilds { get; private set; }

        /// <summary>Unidades vivas cujo corpo cobre uma célula alterada: acompanham o chão; corpo inválido vai para a âncora livre mais perto.</summary>
        private void RelocateUnitsOn(List<Vector2Int> cells, bool notOnRidge = false)
        {
            var map = _fall ?? new Dictionary<Vector2Int, bool>();
            foreach (var c in cells) map[c] = notOnRidge || (map.TryGetValue(c, out bool was) && was);
            if (_fall == null) RelocateUnits(map);
        }

        private void RelocateUnits(Dictionary<Vector2Int, bool> cells)
        {
            if (cells.Count == 0) return;
            var hit = new List<Unit>();
            foreach (var u in UnitRegistry.Tracked)
            {
                if (u == null || u.IsDead || (u.Grid != null && u.Grid != this)) continue;
                foreach (var c in FootprintCellsOf(u.anchor, u.stats.Footprint)) if (cells.ContainsKey(c)) { hit.Add(u); break; }
            }
            hit.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var u in hit)
            {
                int fp = u.stats.Footprint;
                if (!Stands(u.anchor, fp))
                {
                    bool Empty(Vector2Int a) { foreach (var o in UnitRegistry.Tracked) if (o != null && o != u && !o.IsDead && (o.Grid == null || o.Grid == this) && FootprintsOverlap(a, fp, o.anchor, o.stats.Footprint)) return false; return true; }
                    bool notOnRidge = FootprintCellsOf(u.anchor, fp).Exists(c => cells.TryGetValue(c, out bool low) && low);
                    var to = NearestFreeAnchor(u.anchor, fp, notOnRidge, Empty);
                    var before = u.anchor;
                    u.TeleportTo(to);
                    SpellResolver.ShiftQueuedMoves(u, before, this);
                }
                else u.SnapToAnchor();
            }
        }

        /// <summary>
        /// Expansão: as faixas novas do gerador veem a crista inteira, mas um bloco que já caiu e cruza a costura tem de ficar caído
        /// também nas células novas. Aplica a queda ao <paramref name="map"/> novo (fora da área antiga, que já exporta a altura baixa).
        /// </summary>
        public void LowerDeadRidgesInto(MapData map, Vector2Int newOrigin, RectInt oldArea)
        {
            foreach (var kv in DamagedBlocks())
            {
                if (kv.Key.Kind != BlockKind.Ridge || kv.Value > 0) continue;
                for (int dx = 0; dx < RidgeBlockSize; dx++)
                    for (int dy = 0; dy < RidgeBlockSize; dy++)
                    {
                        int x = kv.Key.Gx + dx - newOrigin.x, y = kv.Key.Gy + dy - newOrigin.y;
                        if (x < 0 || y < 0 || x >= map.width || y >= map.height || oldArea.Contains(new Vector2Int(x, y))) continue;
                        int f = map.Flat(x, y);
                        if (map.wallCells == null || !map.wallCells[f]) continue;
                        map.heights[f] -= ForestGenerator.WallRise;
                        map.terrainNames[f] = "forest_mossdirt";
                    }
            }
            ForestGenerator.ComputeRamps(map, 0, 0, map.width, map.height);
        }
    }
}
