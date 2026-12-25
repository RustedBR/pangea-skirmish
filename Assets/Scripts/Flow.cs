using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Rotinas aninhadas sem quadro perdido (2026-12-25, Marcus: "uma ação deve emendar na outra"). Na Unity, cada "yield return OutraRotina()"
    /// custa um quadro mesmo quando a outra não faz nada. A andada fazia isso a cada casa de cada corpo (44 soldados: ~570 quadros, 10 s
    /// parados e retomados), e cada ação passava por uma dúzia de rotinas vazias. Aqui a rotina de dentro roda na hora, e só espera quem
    /// pediu para esperar (null, WaitForSeconds, Coroutine...). A ordem das regras não muda.
    /// </summary>
    public static class Flow
    {
        public static IEnumerator Smooth(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(root);
            while (stack.Count > 0)
            {
                var top = stack.Peek();
                if (!top.MoveNext()) { stack.Pop(); continue; }
                // WaitForSecondsRealtime, WaitUntil... também são IEnumerator: esses a Unity espera.
                if (top.Current is IEnumerator inner && !(inner is CustomYieldInstruction)) stack.Push(inner);
                else yield return top.Current;
            }
        }
    }
}
