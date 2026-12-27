using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// A câmera lenta da batalha tem um dono só (2026-12-27). Antes cada rotina guardava o Time.timeScale e o devolvia no fim: com duas ao mesmo tempo (a
    /// Explosão e a esquiva dela) a que acabava por último devolvia a lentidão da outra, e o jogo ficava a 25% até o fim da batalha. Agora cada uma pede
    /// a sua velocidade e depois a solta: vale a mais lenta das que estão de pé e, sem nenhuma, o tempo é 1. Só desenho: a regra nunca lê isto.
    /// </summary>
    public static class SlowMotion
    {
        /// <summary>Um pedido de câmera lenta, de quem o abriu até ele soltar.</summary>
        public sealed class Hold { internal float Scale; }
        private static readonly List<Hold> _holds = new List<Hold>();

        /// <summary>Quantos pedidos estão de pé (testes).</summary>
        public static int Active => _holds.Count;

        public static Hold Begin(float scale)
        {
            var h = new Hold { Scale = scale }; _holds.Add(h); Apply(); return h;
        }
        /// <summary>Muda a velocidade de um pedido que ainda está de pé (a aceleração no fim). Depois de um Reset não faz nada.</summary>
        public static void Set(Hold h, float scale)
        {
            if (h == null || !_holds.Contains(h)) return;
            h.Scale = scale; Apply();
        }
        /// <summary>Solta o pedido; null ou já solto não faz nada.</summary>
        public static void End(Hold h)
        {
            if (h != null && _holds.Remove(h)) Apply();
        }
        /// <summary>Solta todos: fim do round, rotinas canceladas no meio, saída da batalha.</summary>
        public static void Reset() { _holds.Clear(); Time.timeScale = 1f; }

        private static void Apply()
        {
            float s = 1f; foreach (var h in _holds) s = Mathf.Min(s, h.Scale);
            Time.timeScale = s;
        }
    }
}
