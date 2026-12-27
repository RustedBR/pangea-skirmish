using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Animação da expansão do mapa: a faixa nova surge em onda a partir da borda antiga (uma camada de anel por vez).
    /// Cada célula começa escondida (sem topo nem parede), aparece com fade a partir do fundo e sobe até a altura do terreno.
    /// Só muda o desenho; a lógica já está no lugar. Roda em paralelo ao round.
    /// </summary>
    public partial class GridManager
    {
        /// <summary>Quanto a célula nova começa abaixo do chão (unidades de mundo).</summary>
        public const float ExpansionRiseFrom = 0.9f;
        /// <summary>Duração de subida de cada célula.</summary>
        public const float ExpansionRiseSeconds = 1.0f;
        /// <summary>Atraso entre uma "camada" de distância da borda antiga e a seguinte.</summary>
        public const float ExpansionStaggerPerRing = 0.05f;
        /// <summary>Maior passo de tempo por frame usado na animação (travadas não pulam trechos).</summary>
        public const float ExpansionMaxFrameStep = 0.05f;
        /// <summary>Cor de onde a célula nova surge (fundo escuro da batalha).</summary>
        public static readonly Color ExpansionFadeColor = new Color(0.08f, 0.09f, 0.11f, 1f);

        /// <summary>Progresso de cada célula na animação: -1 = ainda escondida, 0..1 = subindo, 1 = no lugar (null = sem animação).</summary>
        private float[,] _expansionProgress;
        private int _expansionRun;

        /// <summary>
        /// Inicia a subida da faixa nova. <paramref name="shift"/> é quanto as células antigas andaram
        /// (esquerda/baixo) e <paramref name="oldW"/>/<paramref name="oldH"/> são as dimensões antigas.
        /// Chamar DEPOIS de RebuildFromMap.
        /// </summary>
        public void AnimateExpansion(Vector2Int shift, int oldW, int oldH)
        {
            if (!isActiveAndEnabled) return;
            _expansionRun++;
            StartCoroutine(ExpansionRoutine(_expansionRun, shift, oldW, oldH));
        }

        private IEnumerator ExpansionRoutine(int run, Vector2Int shift, int oldW, int oldH)
        {
            int w = width, h = height;
            var ring = new float[w, h];          // distância (em anéis) da célula nova até a borda antiga; -1 = célula antiga
            var fresh = new List<Vector2Int>();
            int maxRing = 0;
            var affected = new HashSet<Vector2Int>();
            for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                int ox = x - shift.x, oy = y - shift.y;
                if (ox >= 0 && oy >= 0 && ox < oldW && oy < oldH) { ring[x, y] = -1f; continue; }
                int dx = Mathf.Max(0, Mathf.Max(-ox, ox - (oldW - 1)));
                int dy = Mathf.Max(0, Mathf.Max(-oy, oy - (oldH - 1)));
                int r = Mathf.Max(dx, dy);
                ring[x, y] = r;
                maxRing = Mathf.Max(maxRing, r);
                fresh.Add(new Vector2Int(x, y));
            }
            // Chunks das células novas E dos vizinhos (a borda antiga): a parede de costura muda junto com a faixa.
            foreach (var c in fresh)
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = c.x + dx, ny = c.y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    affected.Add(new Vector2Int(nx / ChunkSize, ny / ChunkSize));
                }
            if (fresh.Count == 0) yield break;

            var progress = new float[w, h];
            for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                progress[x, y] = 1f;                       // células antigas: já no lugar
            foreach (var c in fresh) progress[c.x, c.y] = -1f;   // novas: escondidas até o anel delas começar
            _expansionProgress = progress;

            float total = maxRing * ExpansionStaggerPerRing + ExpansionRiseSeconds;
            float elapsed = 0f;
            while (elapsed < total)
            {
                if (run != _expansionRun || width != w || height != h || _expansionProgress != progress) yield break;   // outra expansão/rebuild tomou conta
                foreach (var c in fresh)
                {
                    float start = ring[c.x, c.y] * ExpansionStaggerPerRing;
                    if (elapsed < start) continue;         // ainda escondida
                    float t = Mathf.Clamp01((elapsed - start) / ExpansionRiseSeconds);
                    progress[c.x, c.y] = t * t * (3f - 2f * t);   // smoothstep: começa e termina devagar
                }
                foreach (var a in affected) RebuildChunk(a.x, a.y);
                // Ghosts de planejamento presos a células da faixa acompanham a subida.
                foreach (var g in GridAnchored.All) g.Refresh();
                // Limitado: o frame que carrega a cena (ou uma travada) tem dt grande; somar tudo pularia parte da animação de uma vez.
                elapsed += Mathf.Min(Time.unscaledDeltaTime, ExpansionMaxFrameStep);
                yield return null;
            }

            if (run != _expansionRun || width != w || height != h) yield break;
            _expansionProgress = null;
            foreach (var a in affected) RebuildChunk(a.x, a.y);
            foreach (var g in GridAnchored.All) g.Refresh();
        }

        /// <summary>
        /// Mapa contínuo (2026-12-27): antes de cortar o mapa, os chunks que ficam inteiros fora de <paramref name="keep"/> (coordenada de
        /// agora) saem da grade e afundam até sumir. Chamar ANTES do RebuildFromMap. Só visual.
        /// </summary>
        public void SinkChunksOutside(RectInt keep)
        {
            if (_chunkFilters == null) return;
            Transform parent = _gridRig != null ? _gridRig : transform;
            var sinking = new List<MeshFilter>();
            for (int cx = 0; cx < _chunkFilters.GetLength(0); cx++)
                for (int cy = 0; cy < _chunkFilters.GetLength(1); cy++)
                {
                    var f = _chunkFilters[cx, cy];
                    if (f == null) continue;
                    int x0 = cx * ChunkSize, y0 = cy * ChunkSize, x1 = Mathf.Min(width, x0 + ChunkSize), y1 = Mathf.Min(height, y0 + ChunkSize);
                    bool outside = x1 <= keep.xMin || x0 >= keep.xMax || y1 <= keep.yMin || y0 >= keep.yMax;
                    if (!outside) continue;
                    _chunkFilters[cx, cy] = null;   // o rebuild não destrói: quem cuida agora é a rotina abaixo
                    f.transform.SetParent(parent, true);
                    var mr = f.GetComponent<MeshRenderer>();
                    if (mr != null && _chunkMaterial != null)
                    {   // material próprio: o da grade troca de tamanho no rebuild e a máscara de destaque não vale mais aqui
                        var m = new Material(_chunkMaterial) { name = "TerrainChunkSinking" };
                        m.SetTexture("_HighlightTex", Texture2D.blackTexture);
                        mr.sharedMaterial = m;
                    }
                    sinking.Add(f);
                }
            if (sinking.Count == 0) return;
            if (Application.isPlaying && isActiveAndEnabled) StartCoroutine(SinkRoutine(sinking));
            else foreach (var f in sinking) DropSunkChunk(f);
        }

        private IEnumerator SinkRoutine(List<MeshFilter> chunks)
        {
            var start = new List<Vector3>(chunks.Count);
            foreach (var f in chunks) start.Add(f != null ? f.transform.position : Vector3.zero);
            float elapsed = 0f;
            while (elapsed < ExpansionRiseSeconds)
            {
                float t = Mathf.Clamp01(elapsed / ExpansionRiseSeconds), k = t * t * (3f - 2f * t);
                for (int i = 0; i < chunks.Count; i++)
                    if (chunks[i] != null) chunks[i].transform.position = start[i] + Vector3.down * (ExpansionRiseFrom * 2f * k);
                elapsed += Mathf.Min(Time.unscaledDeltaTime, ExpansionMaxFrameStep);
                yield return null;
            }
            foreach (var f in chunks) DropSunkChunk(f);
        }

        private static void DropSunkChunk(MeshFilter f)
        {
            if (f == null) return;
            var mr = f.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial != null && mr.sharedMaterial.name == "TerrainChunkSinking") DestroyAsset(mr.sharedMaterial);
            if (f.sharedMesh != null) DestroyAsset(f.sharedMesh);
            DestroyGO(f.gameObject);
        }

        /// <summary>
        /// Centro do footprint já com a subida da expansão. Só para os ghosts de planejamento (GridAnchored):
        /// unidades continuam usando AnchorToWorldCenter, que é inalterado.
        /// </summary>
        public Vector3 AnchorToWorldCenterAnimated(Vector2Int anchor, int footprint)
        {
            Vector3 p = AnchorToWorldCenter(anchor, footprint);
            if (_expansionProgress == null) return p;
            float sum = 0f; int n = 0;
            for (int x = 0; x < footprint; x++)
            for (int y = 0; y < footprint; y++)
            {
                int cx = anchor.x + x, cy = anchor.y + y;
                if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
                sum += ExpansionVisibleProgress(cx, cy);
                n++;
            }
            float avg = n > 0 ? sum / n : 1f;
            p.y += -ExpansionRiseFrom * (1f - avg);
            return p;
        }

        /// <summary>Célula ainda escondida pela animação: não tem topo nem parede.</summary>
        private bool IsExpansionHidden(int x, int y)
        {
            var p = _expansionProgress;
            return p != null && p.GetLength(0) == width && p.GetLength(1) == height && p[x, y] < 0f;
        }

        /// <summary>Progresso visível da célula: 1 fora da animação, 0..1 durante a subida, 0 se ainda escondida.</summary>
        private float ExpansionVisibleProgress(int x, int y)
        {
            var p = _expansionProgress;
            if (p == null || p.GetLength(0) != width || p.GetLength(1) != height) return 1f;
            return Mathf.Max(0f, p[x, y]);
        }
    }
}
