using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Desenho das zonas no chão (2026-12-26): a lava do Magma, a nuvem do Vapor, a Lama e a Tempestade de areia, do tamanho exato das células da regra. Fica nos
    /// Visuals da zona, então some com ela; a cada quadro só avisa o <see cref="DashFx"/>. Nada aqui é lido pela regra.
    /// </summary>
    public sealed class FireZone : MonoBehaviour
    {
        private GridManager _grid; private Vector2Int _min; private int _w, _h; private bool _lava, _mud, _storm; private readonly List<(Vector3, float)> _inside = new List<(Vector3, float)>();

        /// <summary>Cria o desenho da zona, se ela for de lava, de vapor, de lama ou de areia.</summary>
        public static bool Attach(SpellZone z, GridManager grid)
        {
            if (grid == null || z == null || z.Cells.Count == 0 || (z.Kind != SpellEffect.ZoneLava && z.Kind != SpellEffect.ZoneSteam && z.Kind != SpellEffect.ZoneMud && z.Kind != SpellEffect.ZoneSandstorm)) return false;
            Vector2Int min = z.Cells[0], max = min; foreach (var c in z.Cells) { min = Vector2Int.Min(min, c); max = Vector2Int.Max(max, c); }
            var g = new GameObject($"FireZone_{z.Name}"); var f = g.AddComponent<FireZone>(); f._grid = grid; f._min = min; f._w = max.x - min.x + 1; f._h = max.y - min.y + 1; f._lava = z.Kind == SpellEffect.ZoneLava; f._mud = z.Kind == SpellEffect.ZoneMud; f._storm = z.Kind == SpellEffect.ZoneSandstorm;
            z.Visuals.Add(g); return true;
        }

        /// <summary>O mapa cresceu: a área anda junto com as células da zona.</summary>
        public void Shift(Vector2Int off) => _min += off;

        /// <summary>Centro e meios lados da área no mundo, na orientação da vista de agora (Q/E giram o mapa).</summary>
        public static void Frame(GridManager grid, Vector2Int min, int w, int h, out Vector3 at, out Vector3 x, out Vector3 y)
        {
            Vector3 a = grid.AnchorToWorldCenter(min, 1), b = grid.AnchorToWorldCenter(min + new Vector2Int(w - 1, h - 1), 1), right = grid.AnchorToWorldCenter(min + Vector2Int.right, 1) - a, up = grid.AnchorToWorldCenter(min + Vector2Int.up, 1) - a;
            right.y = up.y = 0f; at = (a + b) * 0.5f; at.y = Mathf.Max(a.y, b.y); x = right * (w * 0.5f); y = up * (h * 0.5f);
        }

        private void Update()
        {
            if (_grid == null) return;
            Frame(_grid, _min, _w, _h, out var at, out var x, out var y);
            if (_storm && _w > 4)
            {   // área grande em chão irregular: a roda fica na altura média, não no canto mais alto
                float sum = 0f; for (int i = 0; i < 9; i++) sum += _grid.AnchorToWorldCenter(_min + new Vector2Int((i % 3) * (_w - 1) / 2, (i / 3) * (_h - 1) / 2), 1).y; at.y = sum / 9f;
            }
            if (_mud)
            {   // quem está dentro: a lama sobe pelas pernas (só leitura, para o desenho)
                _inside.Clear(); foreach (var u in UnitRegistry.Tracked) if (u != null && !u.IsDead && u.Grid == _grid && u.Model3D != null && u.anchor.x < _min.x + _w && u.anchor.y < _min.y + _h && u.anchor.x + u.stats.Footprint > _min.x && u.anchor.y + u.stats.Footprint > _min.y) _inside.Add((u.transform.position, u.Model3D.ModelScale));
            }
            DashFx.Runner.KeepZone(this, at, x, y, x.magnitude / _w * 2f * BodyCells, _lava, _mud, _mud ? _inside : null, _storm);
        }
        /// <summary>Altura de um corpo médio em células: a medida das bolhas, tufos e faíscas.</summary>
        public const float BodyCells = 5.1f;
    }
}
