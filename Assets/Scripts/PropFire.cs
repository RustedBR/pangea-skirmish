using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Objeto de madeira em chamas (2026-12-24): o modelo pulsa em laranja enquanto queima. Só desenho; a regra está no GridManager.</summary>
    public class PropFire : MonoBehaviour
    {
        private static readonly int Tint = Shader.PropertyToID("_Tint");
        private static MaterialPropertyBlock _block;
        private Renderer[] _renderers;

        public static void Set(GameObject go, bool on)
        {
            if (go == null) return;
            var f = go.GetComponent<PropFire>();
            if (on && f == null) f = go.AddComponent<PropFire>();
            if (f == null) return;
            f.enabled = on;
            f.Paint(on ? new Color(1.5f, 0.75f, 0.42f) : Color.white);
        }

        private void Update()
        {
            float k = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f + transform.position.x) * Mathf.Sin(Time.time * 5.3f);
            Paint(Color.Lerp(new Color(1.15f, 0.62f, 0.38f), new Color(1.9f, 0.95f, 0.45f), k));
        }

        private void Paint(Color c)
        {
            if (_renderers == null) _renderers = GetComponentsInChildren<Renderer>();
            if (_block == null) _block = new MaterialPropertyBlock();
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetColor(Tint, c);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
