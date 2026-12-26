using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Corda do arco em dois trechos, das pontas até os dedos (2026-12-23). Fica no prefab do arco, no espaço da arma
    /// (+Y = para cima, +X = para o alvo). Sem ninguém puxando, a corda fica reta, como vem no prefab.
    /// </summary>
    public class BowString : MonoBehaviour
    {
        [Tooltip("Trechos da corda: malha de comprimento 1 ao longo de +Y, a partir da origem.")]
        public Transform Upper, Lower;
        [Tooltip("Pontas do arco onde a corda prende.")]
        public Vector3 UpperTip, LowerTip;
        [Tooltip("Onde a flecha encaixa na corda em repouso.")]
        public Vector3 Rest;

        /// <summary>Ponto da corda, no espaço do arco, que está sendo segurado agora.</summary>
        public Vector3 Nock { get; private set; }

        /// <summary>A mão neste ponto (mundo) está na corda? Atrás dela, no plano do arco e na altura da flecha.</summary>
        public bool Holds(Vector3 world)
        {
            var p = transform.InverseTransformPoint(world) - Rest;
            return Mathf.Abs(p.z) < 0.035f && Mathf.Abs(p.y) < 0.045f && p.x < 0.03f && p.x > -0.54f;
        }

        public void Pull(Vector3 world) => Shape(transform.InverseTransformPoint(world));
        public void Release() => Shape(Rest);

        private void Shape(Vector3 nock)
        {
            Nock = nock;
            Stretch(Upper, UpperTip, nock);
            Stretch(Lower, LowerTip, nock);
        }

        private static void Stretch(Transform part, Vector3 from, Vector3 to)
        {
            if (part == null) return;
            part.localPosition = from;
            part.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
            part.localScale = new Vector3(1f, (to - from).magnitude, 1f);
        }
    }
}
