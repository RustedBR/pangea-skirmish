using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Ar no corpo (2026-12-26): o salto do Passo do vento, em que o corpo sobe como um risco, some e cai no destino, e o vento nos pés de quem está com Pressa. Só leitura da unidade; nada aqui é lido pela regra.</summary>
    public partial class UnitModel3D
    {
        private float _hasteLevel;
        /// <summary>O corpo está no alto, fora de vista, no meio do Passo do vento.</summary>
        public bool InSky => _fireT >= 0f && _fireKind == FireKind.Step && _fireT >= DashFx.SkyUp && _fireT < DashFx.SkyDown;

        /// <summary>Força de um efeito preso ao corpo (espinhos, chamas, poça, fitas): no alto do salto é zero, porque ali não há corpo e ele ficaria sozinho no chão do destino.</summary>
        private float OnBody(float level) => InSky ? 0f : level;

        /// <summary>Altura, esticada e sumiço do corpo durante o salto. Chamado depois de o corpo ganhar lugar e tamanho do quadro.</summary>
        private void SkyPose()
        {
            if (!InSky || _deathT >= 0f) return; float lift = DashFx.SkyLift(_fireT, out float thin, out bool gone); if (gone) { _root.localScale = Vector3.one * 1e-4f; return; }
            _root.position += Vector3.up * lift * (_scale > 0f ? _scale : 1f); var s = _root.localScale; _root.localScale = new Vector3(s.x * (1f - 0.55f * thin), s.y * (1f + 0.85f * thin), s.z * (1f - 0.55f * thin));
        }

        private void AirEffects(float dt)
        {
            if (!(Application.isPlaying || DashFxInEditor)) return; bool on = !_unit.IsDead && _deathT < 0f && _unit.hasteRounds > 0 && !InSky; _hasteLevel = Mathf.MoveTowards(_hasteLevel, on ? 1f : 0f, dt * 4f);
            if (_hasteLevel > 0.01f) DashFx.Runner.KeepHaste(this, _root.parent != null ? _root.parent : _root, _scale > 0f ? _scale : 1f, OnBody(_hasteLevel));
        }
        /// <summary>Força do vento da Pressa no corpo agora: 0 sem Pressa (testes).</summary>
        public float HasteLevel => _hasteLevel;
    }
}
