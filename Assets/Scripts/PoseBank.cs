using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Animações próprias de um corpo em formato compacto (2026-12-26): a pose de cada osso, quadro a quadro, com o giro em quatro números de 16 bits.
    /// Um clipe da Unity ocupa uns 260 KB por gesto e um elemento inteiro de magias somava 27 MB à versão web, que tem limite de 100 MB por arquivo;
    /// aqui o mesmo gesto ocupa cerca de 20 KB, sem diferença visível. O arquivo é gerado do FBX por PoseBankPacker (menu Pangea/Animações), e um teste avisa se
    /// ele ficar velho.
    /// </summary>
    public sealed class PoseBank : ScriptableObject
    {
        [System.Serializable]
        public sealed class Clip
        {
            public string name; public float length; public int frames;
            /// <summary>Ossos que giram e que se deslocam durante o clipe (os outros têm uma pose só).</summary>
            public int[] turning = new int[0], sliding = new int[0];
            /// <summary>Uma pose de todos os ossos e depois, por quadro, só os que mudam.</summary>
            public short[] turns = new short[0]; public Vector3[] places = new Vector3[0];
        }

        [Tooltip("Caminho de cada osso a partir do Animator.")] public string[] Bones = new string[0];
        public Clip[] Clips = new Clip[0];
        /// <summary>Quadros por segundo em que as poses foram gravadas.</summary>
        public const float Rate = 30f;

        public Clip Get(string clip) { foreach (var c in Clips) if (c != null && c.name == clip) return c; return null; }

        /// <summary>Os ossos deste banco no corpo dado, na ordem dele (null onde o corpo não tem o osso).</summary>
        public Transform[] Bind(Transform root) { var t = new Transform[Bones.Length]; for (int i = 0; i < t.Length; i++) t[i] = Bones[i] == "" ? root : root.Find(Bones[i]); return t; }

        private static Quaternion Read(short[] s, int at) => new Quaternion(s[at], s[at + 1], s[at + 2], s[at + 3]);
        public static void Write(List<short> to, Quaternion q) { q.Normalize(); to.Add(Pack(q.x)); to.Add(Pack(q.y)); to.Add(Pack(q.z)); to.Add(Pack(q.w)); }
        private static short Pack(float v) => (short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f);

        /// <summary>Põe os ossos na pose do clipe no instante dado, em segundos.</summary>
        public void Sample(Clip c, float time, Transform[] bones)
        {
            int n = Bones.Length; if (c.frames < 1 || c.turns.Length < n * 4) return;
            for (int i = 0; i < n; i++) if (bones[i] != null) { bones[i].localRotation = Read(c.turns, i * 4).normalized; bones[i].localPosition = c.places[i]; }
            if (c.frames < 2) return;
            float f = Mathf.Clamp(time * (c.frames - 1) / Mathf.Max(1e-4f, c.length), 0f, c.frames - 1); int a = Mathf.Min((int)f, c.frames - 2); float k = f - a, k2 = k * k, k3 = k2 * k;
            // Curva suave por quatro quadros (Catmull-Rom), como as tangentes do clipe original: em câmera lenta a linha reta aparecia.
            float w0 = -0.5f * k + k2 - 0.5f * k3, w1 = 1f - 2.5f * k2 + 1.5f * k3, w2 = 0.5f * k + 2f * k2 - 1.5f * k3, w3 = -0.5f * k2 + 0.5f * k3; int before = Mathf.Max(0, a - 1), after = Mathf.Min(c.frames - 1, a + 2), m = c.turning.Length, g = c.sliding.Length;
            for (int i = 0; i < m; i++)
            {
                var b = bones[c.turning[i]]; if (b == null) continue; int at = n * 4 + i * 4; Quaternion x = Read(c.turns, at + before * m * 4), y = Read(c.turns, at + a * m * 4), z = Read(c.turns, at + (a + 1) * m * 4), v = Read(c.turns, at + after * m * 4);
                b.localRotation = new Quaternion(x.x * w0 + y.x * w1 + z.x * w2 + v.x * w3, x.y * w0 + y.y * w1 + z.y * w2 + v.y * w3, x.z * w0 + y.z * w1 + z.z * w2 + v.z * w3, x.w * w0 + y.w * w1 + z.w * w2 + v.w * w3).normalized;
            }
            for (int i = 0; i < g; i++) { var b = bones[c.sliding[i]]; if (b != null) { int at = n + i; b.localPosition = c.places[at + before * g] * w0 + c.places[at + a * g] * w1 + c.places[at + (a + 1) * g] * w2 + c.places[at + after * g] * w3; } }
        }
    }
}
