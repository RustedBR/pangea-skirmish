using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// A Muralha no mapa (2026-12-26). A lista viva é <see cref="SpellResolver.WallBlocks"/>; aqui fica o índice por célula e as três mudanças
    /// de terreno (subir, cair, andar), sempre em lote. Topo plano: um corpo 4×4
    /// cabe inteiro num bloco. Não mexe em rampa nem no nome do terreno, então tudo volta igual quando ela cai.
    /// </summary>
    public partial class GridManager
    {
        private SpellResolver.WallBlockData[,] _wallAt;
        /// <summary>Como o mapa cresceu desde o começo da luta (esquerda, direita, baixo, cima de cada vez): quem reconecta refaz igual.</summary>
        public readonly List<int> Growths = new List<int>();
        /// <summary>Quanto vale um nível de altura no mundo (só desenho).</summary>
        public float HeightStep => _heightStep;

        /// <summary>Há alguma Muralha de pé neste mapa? Sem ela, todas as contas daqui saem na hora.</summary>
        public bool AnyWall => _wallAt != null && SpellResolver.WallBlocks.Count > 0;

        public SpellResolver.WallBlockData WallAt(Vector2Int c) => WallAt(c.x, c.y);
        public SpellResolver.WallBlockData WallAt(int x, int y) =>
            AnyWall && x >= 0 && y >= 0 && x < _wallAt.GetLength(0) && y < _wallAt.GetLength(1) ? _wallAt[x, y] : null;

        /// <summary>Quantas células do corpo n×n estão sobre Muralha.</summary>
        public int WallUnder(Vector2Int a, int n)
        {
            if (!AnyWall) return 0;
            int k = 0; for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) if (WallAt(a.x + dx, a.y + dy) != null) k++;
            return k;
        }

        /// <summary>
        /// A Muralha barra este passo? Quem está fora não entra; quem já está em cima anda e sai, menos para o alto de uma parede do mapa: de lá não
        /// há como descer quando a Muralha acaba.
        /// </summary>
        public bool WallBars(Vector2Int from, Vector2Int to, int n)
        {
            if (!AnyWall) return false;
            return WallUnder(from, n) == 0 ? WallUnder(to, n) > 0 : OnRidge(to, n);
        }

        /// <summary>Parede do mapa ainda de pé nesta célula (sem contar Muralha por cima do lugar de uma que já caiu).</summary>
        private bool StandingRidge(int x, int y) => IsRidgeCell(x, y) && GetHeight(x, y) >= ForestGenerator.WallRise && WallAt(x, y) == null;
        private bool OnRidge(Vector2Int a, int n)
        {
            for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) if (StandingRidge(a.x + dx, a.y + dy)) return true;
            return false;
        }

        /// <summary>A parede em que o corpo está inteiro (0 = nenhuma, ou meio fora). Entre blocos da mesma parede anda-se mesmo com degrau entre eles.</summary>
        private int WallHolding(Vector2Int a, int n)
        {
            int id = 0;
            for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) { var b = WallAt(a.x + dx, a.y + dy); if (b == null || (id != 0 && b.wallId != id)) return 0; id = b.wallId; }
            return id;
        }

        /// <summary>O corpo cabe inteiro no chão deste lugar, sem contar a parede <paramref name="ignoreWallId"/>, que está saindo dali? Outra Muralha e parede do mapa não valem.</summary>
        public bool GroundFits(Vector2Int a, int n, int ignoreWallId)
        {
            if (a.x < 0 || a.y < 0 || a.x + n > width || a.y + n > height) return false;
            for (int dx = 0; dx < n; dx++)
                for (int dy = 0; dy < n; dy++)
                {
                    int x = a.x + dx, y = a.y + dy, h = GroundHeight(x, y); var w = WallAt(x, y);
                    if (IsVoid(x, y) || (_collision != null && !_collision.IsWalkable(x, y)) || (w != null && w.wallId != ignoreWallId) || StandingRidge(x, y)) return false;
                    if ((dx + 1 < n && Mathf.Abs(GroundHeight(x + 1, y) - h) > MaxStepClimb) || (dy + 1 < n && Mathf.Abs(GroundHeight(x, y + 1) - h) > MaxStepClimb)) return false;
                }
            return true;
        }

        /// <summary>Altura do chão embaixo da Muralha (a própria altura onde não há parede).</summary>
        public int GroundHeight(int x, int y)
        {
            var b = WallAt(x, y); int i = b != null ? (y - b.y) * SpellResolver.WallSize + x - b.x : 0;
            return b != null && i < b.baseHeights.Count ? b.baseHeights[i] : GetHeight(x, y);
        }

        /// <summary>Soma das alturas sob o corpo. Inteira de propósito: a média arredonda e deixaria "subir" sem perceber.</summary>
        public int HeightSum(Vector2Int a, int n)
        {
            int s = 0; for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) s += GetHeight(a.x + dx, a.y + dy); return s;
        }

        /// <summary>Um bloco 4×4 pode subir aqui? Precisa de chão livre: sem objeto, sem vazio, sem parede do mapa de pé e sem outra Muralha. Corpos não contam.</summary>
        public bool CanRaiseWall(Vector2Int p, int ignoreWallId = 0)
        {
            int s = SpellResolver.WallSize;
            if (_heights == null || p.x < 0 || p.y < 0 || p.x + s > width || p.y + s > height) return false;
            for (int dx = 0; dx < s; dx++)
                for (int dy = 0; dy < s; dy++)
                {
                    int x = p.x + dx, y = p.y + dy; var w = WallAt(x, y);
                    if (IsVoid(x, y) || (_collision != null && !_collision.IsWalkable(x, y))) return false;
                    if (w != null) { if (ignoreWallId == 0 || w.wallId != ignoreWallId) return false; }
                    else if (BlocksBody(x, y)) return false;
                }
            return true;
        }

        /// <summary>O bloco em <paramref name="p"/> pode andar para <paramref name="next"/>? O chão não pode ter degrau maior que o de andar.</summary>
        public bool CanShiftWall(Vector2Int p, Vector2Int next, int wallId)
        {
            if (!CanRaiseWall(next, wallId)) return false;
            for (int dx = 0; dx < SpellResolver.WallSize; dx++)
                for (int dy = 0; dy < SpellResolver.WallSize; dy++)
                    if (Mathf.Abs(GroundHeight(next.x + dx, next.y + dy) - GroundHeight(p.x + dx, p.y + dy)) > MaxStepClimb) return false;
            return true;
        }

        /// <summary>Refaz o índice por célula a partir da lista viva (só dos blocos deste mapa: a lista é estática).</summary>
        public void IndexWalls()
        {
            _wallAt = null;
            foreach (var b in SpellResolver.WallBlocks)
            {
                if (b.grid != this) continue;
                if (_wallAt == null) _wallAt = new SpellResolver.WallBlockData[width, height];
                foreach (var c in SpellResolver.BlockCells(b.x, b.y)) if (c.x >= 0 && c.y >= 0 && c.x < width && c.y < height) _wallAt[c.x, c.y] = b;
            }
        }

        /// <summary>O mapa foi refeito (expansão) com o chão de baixo: põe as paredes vivas de pé de novo, antes da colisão.</summary>
        private void RestoreWalls()
        {
            IndexWalls(); if (!AnyWall) return;
            LiftWalls(SpellResolver.WallBlocks.FindAll(b => b.grid == this), new List<Vector2Int>());
        }

        /// <summary>Sobe os blocos (guardando o chão de antes) e os põe na lista viva. Não mexe em unidade.</summary>
        internal void RaiseWalls(List<SpellResolver.WallBlockData> bs)
        {
            if (bs == null || bs.Count == 0 || _heights == null) return;
            var cells = new List<Vector2Int>(); LiftWalls(bs, cells); IndexWalls(); WallsChanged();
        }

        /// <summary>Baixa os blocos, devolvendo o chão. Com <paramref name="relocate"/>, quem estava em cima desce sem dano.</summary>
        internal void LowerWalls(List<SpellResolver.WallBlockData> bs, bool relocate)
        {
            if (bs == null || bs.Count == 0 || _heights == null) return;
            var cells = new List<Vector2Int>(); SinkWalls(bs, cells); IndexWalls();
            if (relocate) RelocateUnitsOn(cells, true);
            WallsChanged();
        }

        /// <summary>Anda com os blocos juntos: o chão do lugar velho volta e o do novo é guardado. Não mexe em unidade.</summary>
        internal void MoveWalls(List<SpellResolver.WallBlockData> bs, Vector2Int by)
        {
            if (bs == null || bs.Count == 0 || by == Vector2Int.zero || _heights == null) return;
            var order = new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks); var cells = new List<Vector2Int>();
            SinkWalls(bs, cells); foreach (var b in bs) { b.x += by.x; b.y += by.y; b.baseHeights.Clear(); } LiftWalls(bs, cells);
            SpellResolver.WallBlocks.Clear(); SpellResolver.WallBlocks.AddRange(order);   // a ordem em que foram erguidas não muda
            IndexWalls(); WallsChanged();
        }

        private void LiftWalls(List<SpellResolver.WallBlockData> bs, List<Vector2Int> cells)
        {
            foreach (var b in bs)
            {
                b.grid = this; bool known = b.baseHeights.Count == SpellResolver.WallSize * SpellResolver.WallSize; int top = int.MinValue;
                if (!known) { b.baseHeights.Clear(); foreach (var c in SpellResolver.BlockCells(b.x, b.y)) b.baseHeights.Add(GetHeight(c.x, c.y)); }
                foreach (int h in b.baseHeights) top = Mathf.Max(top, h);
                foreach (var c in SpellResolver.BlockCells(b.x, b.y)) SetWallHeight(c, top + b.height, cells);
                if (!SpellResolver.WallBlocks.Contains(b)) SpellResolver.WallBlocks.Add(b);
            }
        }

        private void SinkWalls(List<SpellResolver.WallBlockData> bs, List<Vector2Int> cells)
        {
            foreach (var b in bs)
            {
                int i = 0; foreach (var c in SpellResolver.BlockCells(b.x, b.y)) { if (i < b.baseHeights.Count) SetWallHeight(c, b.baseHeights[i], cells); i++; }
                SpellResolver.WallBlocks.Remove(b);
            }
        }

        private void SetWallHeight(Vector2Int c, int h, List<Vector2Int> cells)
        {
            if (c.x < 0 || c.y < 0 || c.x >= width || c.y >= height) return;
            _dream?.Note(c, _heights[c.x, c.y]); _heights[c.x, c.y] = h; cells.Add(c); if (_collision != null) _collision.SetZLevel(c.x, c.y, h);
        }

        /// <summary>Só a regra muda: o terreno desenhado é o de baixo (SkinYOf), então nenhuma malha é refeita.</summary>
        private void WallsChanged()
        {
            TerrainVersion++; OnTerrainChanged?.Invoke(this);
        }

        /// <summary>Muralhas no hash do lockstep, ordenadas por lugar: quem reconecta pode ter a lista em outra ordem.</summary>
        private ulong MixWallHash(ulong hash, ulong prime)
        {
            var l = new List<SpellResolver.WallBlockData>(); foreach (var b in SpellResolver.WallBlocks) if (b.grid == this) l.Add(b);
            l.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            hash = (hash ^ (ulong)(uint)l.Count) * prime;
            foreach (var b in l)
            {
                hash = (hash ^ (ulong)(uint)(b.x + GenOrigin.x)) * prime; hash = (hash ^ (ulong)(uint)(b.y + GenOrigin.y)) * prime; hash = (hash ^ (ulong)(uint)b.hp) * prime;
                hash = (hash ^ (ulong)(uint)b.wallId) * prime; hash = (hash ^ b.caster) * prime; hash = (hash ^ (ulong)(uint)b.roundsLeft) * prime; hash = (hash ^ (ulong)(uint)b.spikes) * prime;
            }
            return hash;
        }

        // ------------------------------------------------------------------ campo previsto (só planejamento)

        private WallDream _dream;

        /// <summary>
        /// O campo como vai estar depois das Muralhas que a fila ainda vai erguer, empurrar ou explodir (2026-12-26). Só o planejamento usa, dentro de um
        /// <c>using</c>: as contas de sempre (rota, alcance, tiro) leem o campo previsto, e ao sair tudo volta exatamente como era. Nenhum aviso é
        /// disparado e a regra nunca roda aqui dentro.
        /// </summary>
        public WallDream DreamWalls() => new WallDream(this);

        public sealed class WallDream : System.IDisposable
        {
            private readonly GridManager _g; private readonly WallDream _outer; private readonly List<SpellResolver.WallBlockData> _real; private List<SpellResolver.WallBlockData> _mine; private readonly SpellResolver.WallBlockData[,] _realIndex; private SpellResolver.WallBlockData[,] _mineIndex;
            private readonly Dictionary<Vector2Int, int> _ground = new Dictionary<Vector2Int, int>(), _dreamt = new Dictionary<Vector2Int, int>(); private int _made;

            internal WallDream(GridManager g)
            {
                _g = g; _outer = g._dream; _outer?.Pause(); g._dream = this; _real = new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks); _realIndex = g._wallAt;
                for (int i = 0; i < _real.Count; i++) { var b = _real[i]; if (b.grid != g) continue; var c = b.Clone(); c.grid = g; c.zone = b.zone; c.field = b.field; SpellResolver.WallBlocks[i] = c; }   // cópias: o de verdade não é tocado
                g.IndexWalls();
            }

            internal void Note(Vector2Int c, int h) { if (!_ground.ContainsKey(c)) _ground[c] = h; }

            /// <summary>Blocos que a fila vai pôr: barram e sustentam, mas ainda não são de ninguém.</summary>
            public void Raise(List<Vector2Int> at, int height)
            {
                _made--; var l = new List<SpellResolver.WallBlockData>(); foreach (var p in at) l.Add(new SpellResolver.WallBlockData { x = p.x, y = p.y, hp = 1, hpMax = 1, height = height, wallId = _made });
                _g.LiftWalls(l, new List<Vector2Int>()); _g.IndexWalls();
            }
            public void Push(int wallId, Vector2Int by)
            {
                var l = SpellResolver.WallsOf(_g, wallId); if (l.Count == 0 || by == Vector2Int.zero) return; var cells = new List<Vector2Int>();
                _g.SinkWalls(l, cells); foreach (var b in l) { b.x += by.x; b.y += by.y; b.baseHeights.Clear(); } _g.LiftWalls(l, cells); _g.IndexWalls();
            }
            public void Gone(int wallId) { _g.SinkWalls(SpellResolver.WallsOf(_g, wallId), new List<Vector2Int>()); _g.IndexWalls(); }

            private void Put(Dictionary<Vector2Int, int> from) { foreach (var kv in from) { _g._heights[kv.Key.x, kv.Key.y] = kv.Value; if (_g._collision != null) _g._collision.SetZLevel(kv.Key.x, kv.Key.y, kv.Value); } }
            /// <summary>Volta por um instante ao campo de agora (o clique cai no que está na tela).</summary>
            internal void Pause()
            {
                _dreamt.Clear(); foreach (var c in _ground.Keys) _dreamt[c] = _g._heights[c.x, c.y]; Put(_ground); _mine = new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks); _mineIndex = _g._wallAt;
                SpellResolver.WallBlocks.Clear(); SpellResolver.WallBlocks.AddRange(_real); _g._wallAt = _realIndex;
            }
            internal void Resume() { Put(_dreamt); SpellResolver.WallBlocks.Clear(); SpellResolver.WallBlocks.AddRange(_mine); _g._wallAt = _mineIndex; }

            public void Dispose()
            {
                if (_g._dream != this) return; Put(_ground); SpellResolver.WallBlocks.Clear(); SpellResolver.WallBlocks.AddRange(_real); _g._wallAt = _realIndex; _g._dream = _outer; _outer?.Resume();
            }
        }

        /// <summary>A Muralha que está mesmo nesta célula agora, com ou sem campo previsto por cima.</summary>
        public SpellResolver.WallBlockData StandingWallAt(Vector2Int c)
        {
            if (_dream == null) return WallAt(c); _dream.Pause(); try { return WallAt(c); } finally { _dream.Resume(); }
        }

        // ------------------------------------------------------------------ dano num bloco

        private BlockId WallBlockId(SpellResolver.WallBlockData b) => new BlockId(BlockKind.Wall, b.x + GenOrigin.x, b.y + GenOrigin.y);
        private SpellResolver.WallBlockData WallById(BlockId id) => WallAt(id.Gx - GenOrigin.x, id.Gy - GenOrigin.y);

        private DestructResult HitWall(SpellResolver.WallBlockData b, Vector2Int cell, int dmg, SpellElement[] elements)
        {
            var id = WallBlockId(b); int signed = BlockElements.Stone(dmg, elements, ref b.heat), left = Mathf.Min(b.hpMax, b.hp - signed);
            var r = new DestructResult { Hit = true, Id = id, Name = "muralha", HpMax = b.hpMax, HpLeft = Mathf.Max(0, left), Pos = cell, Destroyed = left <= 0, Cured = signed < 0, Healed = signed < 0 ? left - b.hp : 0 };
            b.hp = r.HpLeft; if (b.zone != null) b.zone.Hp = b.hp;
            BattleFeedback.Terrain(CellTopCorner(cell, cell.x + 0.5f, cell.y + 0.5f) + Vector3.up * 1.2f, "Muralha", r.HpLeft, r.HpMax, r.Destroyed, cured: r.Cured);
            WallFx.Hurt(b, cell, r.Cured);
            if (r.Destroyed) SpellResolver.DropWalls(this, b.field, new List<SpellResolver.WallBlockData> { b });
            return r;
        }
    }
}
