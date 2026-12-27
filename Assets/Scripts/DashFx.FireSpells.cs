using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>As magias com gesto e efeito próprios: cinco de fogo e, desde 2026-12-26, quatro de água (DashFx.WaterSpells.cs) três de terra (DashFx.EarthSpells.cs) duas de ar (DashFx.AirSpells.cs) e a Visão arcana (DashFx.Arcane.cs).</summary>
    public enum FireKind { Snap, Burst, Boil, Magma, Lance, Jet, Cure, Mire, Tide, Shard, Sand, Wall, Gust, Step, Sight }

    /// <summary>
    /// Coreografia das magias de fogo (2026-12-26, escolhas do Marcus). Brasa = estalo de dedos: a faísca corre num risco fino e o alvo explode em
    /// chamas. Explosão = a esfera chega, puxa o ar, fica tudo quieto um instante e estoura. Vapor = a gota vai ao alto, um fio de fogo a acerta, ela
    /// ferve e estoura. Magma = punho de lava em arco que se espalha. Chama arcana = círculo mágico, o fogo violeta estica numa lança e atravessa.
    /// Os marcos abaixo são os mesmos dos clipes, em todas as armas.
    /// </summary>
    public sealed partial class DashFx
    {
        /// <summary>Segundos do gesto até a magia sair do corpo.</summary>
        public static float FireLaunch(FireKind k) => k == FireKind.Snap ? 0.24f : k == FireKind.Burst ? 0.20f : k == FireKind.Boil ? 0.18f : k == FireKind.Magma ? 0.36f : k == FireKind.Lance ? 0.38f : k == FireKind.Jet ? 0.32f : k == FireKind.Cure ? 0.34f : k == FireKind.Mire ? 0.34f : k == FireKind.Tide ? 0.36f : k == FireKind.Shard ? 0.34f : k == FireKind.Sand || k == FireKind.Gust ? 0.42f : k == FireKind.Step ? SkyUp : k == FireKind.Sight ? 0.34f : 0.40f;
        /// <summary>Segundos do gesto até o efeito acontecer: é aqui que o jogo aplica o dano ou cria a zona.</summary>
        public static float FireContact(FireKind k) => k == FireKind.Snap ? 0.45f : k == FireKind.Burst ? 0.64f : k == FireKind.Boil ? 0.78f : k == FireKind.Magma ? 0.66f : k == FireKind.Lance ? 0.47f : k == FireKind.Jet ? 0.42f : k == FireKind.Cure ? 0.92f : k == FireKind.Mire ? 0.64f : k == FireKind.Tide ? 0.62f : k == FireKind.Shard ? 0.70f : k == FireKind.Sand ? 0.80f : k == FireKind.Gust ? 0.56f : k == FireKind.Step ? SkyGone : k == FireKind.Sight ? 0.62f : 0.52f;

        /// <summary>Uma magia acontecendo: relógio próprio, de onde sai e onde cai (lidos a cada quadro).</summary>
        public sealed class Cast
        {
            /// <summary>O efeito já aconteceu: é a hora do dano.</summary>
            public bool Landed;
            /// <summary>Alguém está escolhendo se esquiva: a magia espera um passo antes de chegar.</summary>
            public bool Hold;
            /// <summary>Já saiu da mão de quem conjura.</summary>
            public bool Flying => T >= FireLaunch(Kind);
            /// <summary>Maré mental que vai mesmo tirar Mana de alguém.</summary>
            public bool Drains => Kind == FireKind.Tide && Extra > 0;
            /// <summary>Até onde o gesto pode ir enquanto alguém escolhe se esquiva (o relógio da magia para no mesmo ponto).</summary>
            public float Waits => FireArrive(Kind) - 0.03f;
            /// <summary>O que está voando, para a câmera seguir (só no Teleguiado).</summary>
            public Transform Head;
            /// <summary>Segundos de magia que já passaram.</summary>
            public float Clock => T;
            internal FireKind Kind; internal Object Owner; internal System.Func<Vector3> Hand, Feet; internal float Size, Mass, Reach, Grow = 1f, Rate = 1f, T, Next; internal int Step; internal Vector3 From, At, Dir = Vector3.forward, Last;
            internal bool Homing, Bent; internal Vector3 Turn, Via;
            internal int Extra; internal System.Func<(Vector3, Vector3)> Rod; internal List<(System.Func<Vector3>, float)> Folk; internal Vector3[] Ends; internal bool[] Gone; internal readonly List<(Vector3, System.Func<Vector3>, float, float, int)> Hops = new List<(Vector3, System.Func<Vector3>, float, float, int)>();
            internal readonly List<Vector3> Path = new List<Vector3>(); internal readonly List<Flake> Loose = new List<Flake>(); internal float PathAge; internal GameObject Fist; internal float Seed;
            internal void End() { Landed = true; if (Fist != null) Kill(Fist); Fist = null; if (Head != null) Kill(Head.gameObject); Head = null; }
            /// <summary>Ponto do voo em k (0..1): reto, ou a curva do Teleguiado em volta da cobertura.</summary>
            internal Vector3 Way(Vector3 to, float k) => Bent ? ActionFx.HomingPoint(From, Turn, Via, to, Mathf.Clamp01(k)) : Vector3.Lerp(From, to, k);
            /// <summary>O mesmo, saindo de um ponto que se mexe (o jato acompanha a mão).</summary>
            internal Vector3 Way0(Vector3 from, Vector3 to, float k) { if (!Bent) return Vector3.Lerp(from, to, k); From = from; return Way(to, k); }
            internal void Lead(Vector3 at) { if (Head == null) return; var d = at - Head.position; Head.position = at; if (d.sqrMagnitude > 1e-6f) Head.rotation = Quaternion.LookRotation(d); }
        }
        private readonly List<Cast> _casts = new List<Cast>();

        /// <summary>
        /// Começa a magia junto com o gesto. <paramref name="owner"/> = o corpo que conjura (se ele sair de cena, a magia acaba); <paramref name="hand"/> = ponta da mão ou da arma; <paramref name="feet"/> = chão no ponto do alvo;
        /// <paramref name="size"/> = altura de quem conjura, <paramref name="mass"/> = altura do alvo; <paramref name="reach"/> = meia largura da área, em
        /// mundo (0 = alvo único); <paramref name="grow"/> = tamanho da magia (1 = sem incremento), que aumenta tudo e deixa o gesto mais pesado.
        /// </summary>
        public Cast CastFire(FireKind kind, Object owner, System.Func<Vector3> hand, System.Func<Vector3> feet, float size, float mass, float reach, float grow = 1f, int extra = 0, System.Func<(Vector3, Vector3)> rod = null, List<(System.Func<Vector3>, float)> folk = null)
        {
            var c = new Cast { Extra = extra, Rod = rod, Folk = folk, Kind = kind, Owner = owner, Hand = hand, Feet = feet, Size = size, Mass = mass, Reach = reach, Grow = grow, Rate = FireRate(grow), Seed = Rnd(0f, 9f), At = feet() };
            if (Light) c.T = kind == FireKind.Step ? SkyGone : FireLaunch(kind) - 0.04f;   // batalha dos exércitos: sem preparo; no Passo do vento a regra já levou o corpo, então ele começa sumido
            if (kind == FireKind.Step && owner is Component w) c.Last = w.transform.position;   // de onde ele salta
            _casts.Add(c); return c;
        }
        /// <summary>Magia maior, gesto um pouco mais lento e pesado.</summary>
        public static float FireRate(float grow) => 1f / (0.78f + 0.22f * Mathf.Max(1f, grow));
        /// <summary>Tamanho da magia: cada raio de área e cada nível de Potência ou de Alcance aumentam o efeito.</summary>
        public static float FireGrow(int radius, int power, int range = 0) => 1f + 0.27f * Mathf.Max(0, radius - 1) + 0.16f * power + 0.07f * range;
        /// <summary>Quando a magia chega, e em quanto tempo ela voa: na curva do Teleguiado o voo dura <see cref="ActionFx.CurveSpellSeconds"/>.</summary>
        private static float FireArrive(FireKind k) => k == FireKind.Snap ? 0.40f : k == FireKind.Burst ? 0.34f : k == FireKind.Jet || k == FireKind.Shard ? 0.34f : FireContact(k);

        /// <summary>Até quando a magia está no ar.</summary>
        private static float FlightEnd(FireKind k) => k == FireKind.Jet ? FireContact(k) - 0.02f : k == FireKind.Cure ? FireLaunch(k) + 0.20f : k == FireKind.Mire ? 0.60f : k == FireKind.Boil ? FireLaunch(k) + 0.26f : k == FireKind.Shard || k == FireKind.Wall ? FireLaunch(k) : FireArrive(k);   // cada lasca tem o próprio voo; a Muralha não voa
        /// <summary>Alvo longe: o voo leva mais tempo, para a magia ser vista atravessando o campo (até o dobro). Perto, 1.</summary>
        private static float Farness(Cast c) { if (Light) return 1f; Vector3 d = c.Feet() - c.Hand(); d.y = 0f; return Mathf.Clamp(Mathf.Pow(d.magnitude / Mathf.Max(0.1f, 2.4f * c.Size), 0.75f), 1f, 2f); }

        /// <summary>Teleguiado: a magia leva as fitas de vento e, com <paramref name="bent"/>, contorna a cobertura por turn e via.</summary>
        public void Home(Cast c, bool bent, Vector3 turn, Vector3 via)
        {
            if (c == null) return; c.Homing = true; c.Bent = bent; c.Turn = turn; c.Via = via; c.Head = new GameObject("FogoVoando").transform; c.Head.SetParent(transform, false); c.Head.position = c.Hand();
        }

        /// <summary>Só o efeito final, sem gesto nem voo (o relançamento do Teleguiado).</summary>
        public void FireImpact(FireKind kind, Vector3 feet, Vector3 dir, float size, float mass, float reach, float grow, int extra = 0)
        {
            switch (kind)
            {
                case FireKind.Snap: Ignite(feet, mass * grow); break;
                case FireKind.Burst: Blast(feet, size, reach); break;
                case FireKind.Boil: SteamPop(feet + Vector3.up * size * 1.12f, feet, size, reach); break;
                case FireKind.Magma: Splash(feet, size, reach); break;
                case FireKind.Jet when extra > 0: Billow(feet, dir, mass * grow, extra, mass); break;
                case FireKind.Jet: Drench(feet, dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward, mass * grow, mass); break;
                case FireKind.Mire: Sink(feet, size, reach); break;
                case FireKind.Tide: Seize(feet, mass); break;
                case FireKind.Cure: Soothe(feet, mass); break;
                case FireKind.Shard: Chip(feet + Vector3.up * mass * 0.48f, -dir.normalized, mass * grow, feet.y, true); Rift(feet, mass * 0.40f * grow, 1.8f); break;
                case FireKind.Sand: SandBurst(feet, size, reach); break;
                case FireKind.Wall: case FireKind.Step: case FireKind.Sight: break;
                case FireKind.Gust: Gusted(feet, dir, mass * grow, mass); break;
                default: Pierce(feet + Vector3.up * mass * 0.48f, dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward, mass * grow); break;
            }
        }

        private static float Ease01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
        private Vector3 Ball3() { float a = Rnd(0f, 6.2832f), y = Rnd(-1f, 1f), r = Mathf.Sqrt(1f - y * y); return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r); }
        private Vector3 Flat3(float a) => new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

        private void StepCasts(float dt, Vector3 fwd)
        {
            for (int i = _casts.Count - 1; i >= 0; i--)
            {
                var c = _casts[i]; if (c.Owner == null) { c.End(); _casts.RemoveAt(i); continue; }   // quem conjurava saiu de cena
                float go = FireLaunch(c.Kind), arrive = FireArrive(c.Kind), flown = FlightEnd(c.Kind); bool flying = c.T >= go && c.T < flown;
                if (c.Kind == FireKind.Step)
                {   // o salto demora mais quando o destino é longe; e nunca passa num quadro só do alto para a queda, senão o corpo cairia de volta onde estava
                    bool up = c.T < SkyGone; c.T += dt * c.Rate * (!up && c.T < SkyDrop ? 1f / Mathf.Max(1f, c.PathAge) : 1f); if (up) c.T = Mathf.Min(c.T, SkyGone);
                }
                else c.T += dt * c.Rate * (!flying ? 1f : c.Bent ? (flown - go) / ActionFx.CurveSpellSeconds : 1f / Farness(c)); if (c.Hold) c.T = Mathf.Min(c.T, arrive - 0.03f);
                bool on = c.Kind == FireKind.Snap ? StepSnap(c, dt, fwd) : c.Kind == FireKind.Burst ? StepBurst(c, dt, fwd) : c.Kind == FireKind.Boil ? StepBoil(c, dt, fwd) : c.Kind == FireKind.Magma ? StepMagma(c, dt, fwd) : c.Kind == FireKind.Lance ? StepLance(c, dt, fwd)
                    : c.Kind == FireKind.Jet ? StepJet(c, dt, fwd) : c.Kind == FireKind.Cure ? StepCure(c, dt, fwd) : c.Kind == FireKind.Mire ? StepMire(c, dt, fwd) : c.Kind == FireKind.Tide ? StepTide(c, dt, fwd) : c.Kind == FireKind.Shard ? StepShard(c, dt, fwd) : c.Kind == FireKind.Sand ? StepSand(c, dt, fwd) : c.Kind == FireKind.Gust ? StepGust(c, dt, fwd) : c.Kind == FireKind.Step ? StepSky(c, dt, fwd) : c.Kind == FireKind.Sight ? StepSight(c, dt, fwd) : StepWall(c, dt, fwd);
                if (!on) { c.End(); _casts.RemoveAt(i); }
            }
        }

        // ---------------------------------------------------------------- Brasa: estalo de dedos

        private bool StepSnap(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Snap), hit = FireContact(FireKind.Snap), fly = hit - 0.05f - go; Vector3 hand = c.Hand(); if (t < hit) c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.48f;
            if (t < go)
            {   // a ponta dos dedos esquenta
                float k = Ease01(t / go) * c.Grow; if (k > 0.15f) Sheet(hand - fwd * 0.9f, _right * s * 0.10f * k, _up * s * 0.10f * k, Fk.Glow, 0f, 0f, 0.8f, 1f, Flames.Outer, Flames.Core, 0.55f * k);
                if (!Light && (c.Next -= dt) <= 0f && k > 0.2f) { c.Next = 0.022f; var d = Ball3() * s * Rnd(0.10f, 0.18f); Spark(hand + d, -d / 0.12f, Flames, s * 0.006f, 0.11f, 0f, 0f, 0f); }
                return true;
            }
            if (c.Step == 0)
            {   // estalou
                c.Step = 1; c.From = hand; c.Path.Add(hand); Say("sfx_snap"); if (c.Homing) Escort(c.Head, s, 0.70f);
                Halo(hand, Flames, s * 0.30f, s * 0.12f, 0.16f, 0.95f, 1f); Lamp(hand, s * 1.6f, 1.1f, 0.16f, Flames.Outer);
                _puffs.Add(new Puff { Pos = hand, R0 = s * 0.05f, R1 = s * 0.17f, Life = 0.11f, Alpha = 1f, Color = Flames.Core, Seed = Rnd(0f, 6.28f), Star = true });
                for (int i = 0; i < (Light ? 3 : 10); i++) Spark(hand, (Ball3() + Vector3.up * 0.4f) * s * Rnd(1.0f, 2.4f), Flames, s * Rnd(0.007f, 0.012f), Rnd(0.14f, 0.30f), s * 5f);
            }
            if (c.Step == 1)
            {   // a faísca corre pelo ar, tremendo como um pavio
                float k = Mathf.Clamp01((t - go) / fly); Vector3 d = chest - c.From, side = Vector3.Cross(d, fwd).normalized; float len = d.magnitude;
                for (float q = c.PathAge; q < k; q += 0.06f)
                {
                    float w = Mathf.Sin(q * Mathf.PI); var p = c.Way(chest, q) + (side * Hash((int)(q * 97) + (int)(c.Seed * 1000)) + Vector3.up * 0.4f * Hash((int)(q * 61) + 77)) * Mathf.Min(len * 0.05f, s * 0.12f) * w; c.Path.Add(p); c.PathAge = q + 0.06f;
                    if (!Light) { Spark(p, Ball3() * s * Rnd(0.15f, 0.6f), Flames, s * Rnd(0.005f, 0.009f), Rnd(0.18f, 0.40f), s * 1.6f); Halo(p, Flames, s * 0.05f, s * 0.02f, 0.22f, 0.6f); }
                }
                Vector3 head = c.Way(chest, k); c.Lead(head); Glim(head, s * 1.2f, 0.9f, Flames.Outer);
                Sheet(head - fwd * 1.0f, _right * s * 0.13f, _up * s * 0.13f, Fk.Glow, 0f, 0f, 1.4f, 1f, Flames.Outer, Flames.Core, 1f);
                if (k >= 1f)
                {   // chegou: o ponto encolhe por um piscar
                    c.Step = 2; var g = Halo(chest, Flames, s * 0.55f, s * 0.10f, 0.12f, 1f, 1.6f); g.Near = 2f;
                    if (!Light) _rings.Add(new Ring { At = chest, R0 = s * 0.42f, R1 = s * 0.08f, Width = s * 0.014f, Life = 0.07f, Alpha = 0.9f, Seed = Rnd(0f, 6f), Color = Flames.Core, Facing = true });
                }
            }
            if (c.Path.Count > 1 && t < hit + 0.12f) Streamer(c.Path, s * 0.016f, Mathf.Clamp01((t - go - 0.05f) / (hit + 0.12f - go)), 1f, 3f, Flames, 1f, c.Seed, fwd, 0.5f, 0.5f);
            if (c.Step == 2 && t >= hit) { c.Step = 3; c.Landed = true; Ignite(c.At, c.Mass * c.Grow); }
            return t < hit + 0.15f;
        }

        /// <summary>Brasa: o corpo inteiro é engolido por uma coluna de fogo.</summary>
        public void Ignite(Vector3 feet, float s)
        {
            Say("sfx_ignite"); Vector3 chest = feet + Vector3.up * s * 0.45f;
            Lamp(chest + Vector3.up * s * 0.2f - Vector3.forward * s * 0.5f, s * 3.4f, 1.9f, 0.70f, new Color(1f, 0.50f, 0.18f)); Burnt(feet, Flames, s * 0.62f, 2.6f);
            Ground(feet, s, 0.12f, 1.25f, 0.09f, 0.34f, 0f, Flames.Core, 0.85f, 0.07f); Ground(feet, s, 0.08f, 0.95f, 0.05f, 0.30f, 0.06f, Flames.Outer, 0.9f, 0.10f);
            int n = Light ? 4 : 10;
            for (int i = 0; i < n; i++) { var d = Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / n); Fire(chest + d * s * Rnd(0.05f, 0.20f) + Vector3.up * s * Rnd(-0.25f, 0.25f), (d * Rnd(0.8f, 1.7f) + Vector3.up * Rnd(0.5f, 1.8f)) * s, Flames, s * 0.18f, s * Rnd(0.26f, 0.40f), Rnd(0.36f, 0.60f), Rnd(0f, 0.02f)); }
            n = Light ? 5 : 15;
            for (int i = 0; i < n; i++)
            {   // coroa de labaredas em volta dos pés, mais altas no meio
                float a = 6.2832f * (i + Rnd(-0.4f, 0.4f)) / n, r = Rnd(0.08f, 0.36f); var d = Flat3(a); var f = Lick(feet + d * s * r, Flames, s * Rnd(0.16f, 0.26f), s * Mathf.Lerp(0.60f, 0.34f, r / 0.36f) * Rnd(0.85f, 1.2f), Rnd(0.42f, 0.78f), Rnd(0f, 0.09f)); f.Vel = (Vector3.up * 0.05f + d * 0.20f) * s; f.Near = 0.3f + Rnd(0f, 0.5f) + (d.z < 0f ? 0.6f : 0f);
            }
            if (Light) return;
            for (int i = 0; i < 3; i++) { var f = Lick(feet + new Vector3(Rnd(-0.08f, 0.08f), 0f, -0.05f) * s, Flames, s * Rnd(0.38f, 0.46f), s * Rnd(0.70f, 0.84f), 0.46f + 0.10f * i, 0.03f * i); f.Vel = Vector3.up * s * 0.08f; f.Near = 0.9f; }
            var sh = Put(Fk.Shell, Fl.Light, chest, Flames, s * 0.30f, s * 0.86f, 0.20f); sh.Near = 2.5f; sh.Alpha = 0.8f; sh.FadeIn = 0f; Halo(chest, Flames, s * 0.9f, s * 1.5f, 0.24f, 0.85f, 1f);
            _puffs.Add(new Puff { Pos = chest, R0 = s * 0.16f, R1 = s * 0.52f, Life = 0.12f, Alpha = 1f, Color = Flames.Core, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 9; i++) Smog(chest + new Vector3(Rnd(-0.22f, 0.22f), Rnd(0.1f, 0.5f), Rnd(-0.1f, 0.1f)) * s, (Vector3.up * Rnd(0.8f, 1.5f) + _right * Rnd(-0.3f, 0.3f)) * s, Soot, s * 0.12f, s * Rnd(0.30f, 0.50f), Rnd(0.8f, 1.35f), 0.62f, Rnd(0.10f, 0.38f));
            Embers(chest, s, Flames, 30, 1f);
            for (int i = 0; i < 12; i++) { var d = Flat3(6.2832f * i / 12f); Add(feet + d * s * 0.25f, (d * Rnd(1.8f, 3.2f) + Vector3.up * 0.25f) * s, s * 0.03f, s * Rnd(0.07f, 0.12f), Rnd(0.35f, 0.55f), 0.40f, Dust * 0.8f, 0f); }
        }

        /// <summary>Faíscas que sobem dançando e caem.</summary>
        private void Embers(Vector3 at, float s, Tone tone, int n, float force)
        {
            for (int i = 0; i < n; i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) * 1.3f; Spark(at + d * s * 0.15f, d * s * Rnd(0.9f, 3.0f) * force, tone, s * Rnd(0.007f, 0.015f), Rnd(0.40f, 1.10f), s * Rnd(-0.3f, 2.6f), Rnd(0f, 0.12f), 2.4f); }
        }

        // ---------------------------------------------------------------- Explosão: implode e estoura

        private bool StepBurst(Cast c, float dt, Vector3 fwd)
        {
            const float Arrive = 0.34f, Still = 0.59f; float s = c.Size, t = c.T, go = FireLaunch(FireKind.Burst), hit = FireContact(FireKind.Burst), area = BlastRadius(s, c.Reach); if (t < hit) c.At = c.Feet(); Vector3 mid = c.At + Vector3.up * s * 0.42f;
            if (t < go)
            {   // a esfera se forma na mão
                float k = Ease01(t / go); Orb(c.Hand(), s * 0.095f * c.Grow * k, k, fwd, c.Seed); return true;
            }
            if (c.Step == 0) { c.Step = 1; c.From = c.Hand(); Say("sfx_burst_throw"); if (c.Homing) Escort(c.Head, s, 0.70f); if (!Light) { Halo(c.From, Flames, s * 0.26f, s * 0.10f, 0.14f, 0.9f, 1f); _rings.Add(new Ring { At = c.From, R0 = s * 0.05f, R1 = s * 0.30f, Width = s * 0.02f, Life = 0.18f, Alpha = 0.7f, Seed = 1f, Color = Breeze, Facing = true }); } }
            if (t < Arrive)
            {
                float k = (t - go) / (Arrive - go); Vector3 p = c.Way(mid, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * s * 0.10f; c.Path.Add(p); c.Lead(p); Orb(p, s * 0.095f * c.Grow, 1f, fwd, c.Seed);
                if (c.Path.Count > 1) Streamer(c.Path, s * 0.065f * c.Grow, 0f, 0.6f, 2f, Flames, 0.9f, c.Seed, fwd, 0.3f, 0.1f); return true;
            }
            if (t < Still)
            {   // puxa o ar, a poeira e a luz para dentro
                if (c.Step == 1) { c.Step = 2; Say("sfx_implode"); }
                float k = (t - Arrive) / (Still - Arrive), r = s * c.Grow * Mathf.Lerp(0.12f, 0.030f, k * k) * (1f + 0.10f * Mathf.Sin(t * 90f)); Orb(mid, r, 1f, fwd, c.Seed, k); Glim(mid, s * Mathf.Lerp(1.8f, 0.7f, k), Mathf.Lerp(0.9f, 0.5f, k), Flames.Outer);
                if (Light) return true;
                if (_veil == null || _veil.Life > 0.5f) _veil = new Veil { Life = 0.60f, Age = 0.09f, Alpha = 0.42f * k, Color = HakiCore };
                for (c.Next -= dt; c.Next <= 0f; c.Next += 0.0045f)
                {
                    var d = Ball3(); d.y = Mathf.Abs(d.y) * 0.8f + 0.05f; float far = area * Rnd(1.0f, 1.9f), life = Mathf.Min(Rnd(0.13f, 0.20f), Still - t + 0.01f); if (life < 0.04f) continue;
                    var b = Spark(mid + d * far, -d * far / life, Rnd(0f, 1f) < 0.45f ? Flames : new Tone(Breeze, Color.white), s * Rnd(0.007f, 0.015f), life, 0f, 0f, 0f); b.Stretch = 0.070f; b.Alpha = 0.95f;
                    var g = Flat3(Rnd(0f, 6.2832f)); float gf = area * Rnd(1.1f, 1.8f); Add(c.At + g * gf, -g * gf * 4.6f, s * 0.05f, s * 0.03f, 0.20f, 0.45f, Dust, 0f);
                }
                if (c.PathAge <= t) { c.PathAge = t + 0.075f; Ground(c.At, area, Mathf.Lerp(1.9f, 1.3f, k), 0.15f, 0.05f, 0.15f, 0f, Color.Lerp(Breeze, Flames.Core, k), 0.55f + 0.4f * k, 0.03f); }
                return true;
            }
            if (t < hit) { float r = s * 0.030f; Sheet(mid - fwd * 3f, _right * r * 3f, _up * r * 3f, Fk.Glow, 0f, 0f, 2.5f, 1f, Flames.Core, Color.white, 1f); return true; }   // tudo quieto
            if (c.Step < 3) { c.Step = 3; c.Landed = true; Blast(c.At, s, c.Reach); }
            return false;
        }

        /// <summary>A esfera de fogo comprimido. <paramref name="squeeze"/>: 0 solta, 1 quase um ponto branco.</summary>
        private void Orb(Vector3 at, float r, float k, Vector3 fwd, float seed, float squeeze = 0f)
        {
            if (r <= 0f) return; at -= fwd * 1.2f; Color core = Color.Lerp(Flames.Core, Color.white, 0.4f + 0.6f * squeeze);
            Sheet(at, _right * r * (2.6f + 2.2f * squeeze), _up * r * (2.6f + 2.2f * squeeze), Fk.Glow, 0f, 0f, 0.8f, 1f, Flames.Outer, core, 0.85f * k);
            Sheet(at, _right * r * 1.35f, _up * r * 1.35f, Fk.Ball, seed, 0.02f + 0.02f * squeeze, 1f + squeeze, 1f, Flames.Outer, core, k); Glim(at, r * 14f, 0.7f * k, Flames.Outer);
        }

        /// <summary>Raio da cúpula de fogo: maior que as células da regra (2026-12-26, Marcus: as misturas podem ser maiores) e cresce com elas.</summary>
        public static float BlastRadius(float size, float reach) => size * 0.32f + reach * 1.12f;

        /// <summary>O estouro da Explosão: cúpula de fogo do tamanho da área, onda de choque, vento, pedras e fumaça.</summary>
        public void Blast(Vector3 feet, float s, float area)
        {
            Say("sfx_blast"); float R = BlastRadius(s, area); Vector3 mid = feet + Vector3.up * R * 0.35f;
            Lamp(feet + Vector3.up * R * 0.9f - Vector3.forward * R * 0.4f, R * 3.2f + s * 2.4f, 2.8f, 0.95f, new Color(1f, 0.52f, 0.20f)); Burnt(feet, Flames, R * 1.25f, 3.4f);
            Ground(feet, R, 0.15f, 2.1f, 0.10f, 0.42f, 0f, Color.white, 0.9f, 0.04f); Ground(feet, R, 0.10f, 1.75f, 0.16f, 0.46f, 0.04f, Flames.Outer, 0.8f, 0.10f); Ground(feet, R, 0.2f, 2.9f, 0.06f, 0.55f, 0.06f, Breeze, 0.6f, 0.06f);
            int n = Light ? 9 : 30;
            for (int i = 0; i < n; i++)
            {   // a cúpula: bolas de fogo para todos os lados de cima
                var d = Ball3(); d.y = Mathf.Abs(d.y) * 0.95f + 0.05f; float v = Rnd(2.4f, 4.6f);
                Fire(mid + d * R * 0.38f, d * R * v, Flames, R * 0.34f, R * Rnd(0.48f, 0.74f), Rnd(0.46f, 0.85f), i < 12 ? 0f : Rnd(0f, 0.05f), 5f).Heat = Rnd(0.80f, 1.1f);
            }
            for (int i = 0; i < (Light ? 0 : 7); i++) Fire(mid + Vector3.up * R * Rnd(0f, 0.5f) + _right * R * Rnd(-0.25f, 0.25f), Vector3.up * R * Rnd(2.2f, 3.6f), Flames, R * 0.30f, R * Rnd(0.55f, 0.75f), Rnd(0.70f, 1.0f), Rnd(0.03f, 0.12f), 3.4f);
            n = Light ? 6 : 18; for (int i = 0; i < n; i++) { var d = Flat3(6.2832f * (i + Rnd(-0.4f, 0.4f)) / n); var f = Lick(feet + d * R * Rnd(0.45f, 1.0f), Flames, R * Rnd(0.20f, 0.32f), R * Rnd(0.32f, 0.56f), Rnd(0.40f, 0.75f), Rnd(0.02f, 0.14f)); f.Vel = d * R * 0.6f; f.Drag = 3f; f.Turn = -Vector3.Dot(d, _right) * 0.45f; }
            n = Light ? 10 : 26; for (int i = 0; i < n; i++) { var d = Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / n); Add(feet + d * R * 0.4f, (d * Rnd(5.5f, 8.5f) + Vector3.up * Rnd(0.2f, 0.8f)) * R, R * 0.06f, R * Rnd(0.14f, 0.24f), Rnd(0.45f, 0.75f), 0.50f, Dust * 0.85f, Rnd(0f, 0.03f)); }
            if (Light) return;
            _veil = new Veil { Life = 0.05f, Alpha = 0.20f, Color = new Color(1f, 0.86f, 0.62f) };
            var sh = Put(Fk.Shell, Fl.Light, mid, Flames, R * 0.45f, R * 1.7f, 0.24f); sh.Near = 3f; sh.Alpha = 0.8f; sh.FadeIn = 0f; var sw = Put(Fk.Shell, Fl.Light, mid, new Tone(Breeze, Color.white), R * 0.35f, R * 2.5f, 0.30f, 0.03f); sw.Near = 3f; sw.Alpha = 0.35f; sw.FadeIn = 0f; Halo(mid, Flames, R * 1.6f, R * 2.6f, 0.30f, 0.75f, 0.7f);
            _puffs.Add(new Puff { Pos = mid, R0 = R * 0.4f, R1 = R * 1.25f, Life = 0.13f, Alpha = 1f, Color = Flames.Core, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 16; i++) { var d = (Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / 16f) + Vector3.up * Rnd(0.05f, 0.5f)).normalized; _lines.Add(new Line { Off = d * R * Rnd(7f, 11f), Dir = d, Head = mid + d * R * 0.8f, Tail = mid + d * R * 0.35f, Width = R * Rnd(0.014f, 0.028f), Life = Rnd(0.20f, 0.34f), Free = true, Front = true, Color = i % 3 == 0 ? Flames.Core : Wind }); }
            for (int i = 0; i < 15; i++) Smog(mid + new Vector3(Rnd(-0.6f, 0.6f), Rnd(0.1f, 0.9f), Rnd(-0.4f, 0.4f)) * R, (Vector3.up * Rnd(1.1f, 2.2f) + _right * Rnd(-0.5f, 0.5f)) * R, Soot, R * 0.30f, R * Rnd(0.55f, 0.95f), Rnd(1.1f, 1.9f), 0.66f, Rnd(0.16f, 0.45f));
            for (int i = 0; i < 18; i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) + 0.35f; _shards.Add(new Shard { Pos = feet + new Vector3(d.x, 0f, d.z) * R * 0.5f, Vel = d * R * Rnd(2.4f, 4.6f), Size = R * Rnd(0.020f, 0.050f), Turn = Rnd(0f, 6.28f), Spin = Rnd(-14f, 14f), Life = Rnd(0.6f, 1.0f), Weight = 8f * R, Color = Dust * Rnd(0.25f, 0.45f) }); }
            Embers(mid, R * 1.4f, Flames, 46, 1.5f);
        }

        // ---------------------------------------------------------------- Vapor: a gota que ferve

        private bool StepBoil(Cast c, float dt, Vector3 fwd)
        {
            const float Up = 0.44f, Lit = 0.50f, Touch = 0.60f; float s = c.Size, t = c.T, go = FireLaunch(FireKind.Boil), hit = FireContact(FireKind.Boil), area = c.Reach; if (t < hit) c.At = c.Feet(); Vector3 top = c.At + Vector3.up * s * (0.95f + 0.20f * c.Grow), hand = c.Hand();
            if (t < go) { float k = Ease01((t - 0.03f) / (go - 0.03f)); if (k > 0f) Sheet(hand - fwd, _right * s * 0.10f * c.Grow * k, _up * s * 0.10f * c.Grow * k, Fk.Drop, c.Seed, 0f, 0f, 1f, Pond.Outer, Pond.Core, 1f); return true; }
            if (c.Step == 0) { c.Step = 1; c.From = hand; c.Last = hand; Say("sfx_drop"); for (int i = 0; i < (Light ? 2 : 9); i++) Spark(hand, (Vector3.up * Rnd(0.6f, 1.8f) + Ball3() * 0.7f) * s, Pond, s * Rnd(0.010f, 0.018f), Rnd(0.25f, 0.45f), s * 5f); }
            if (t < hit)
            {
                float u = Mathf.Clamp01((t - go) / (Up - go)), e = 1f - (1f - u) * (1f - u), heat = Mathf.Clamp01((t - Touch) / (hit - Touch)); Vector3 p = Vector3.Lerp(c.From, top, u); p.y = Mathf.Lerp(c.From.y, top.y, e); p += Vector3.up * Mathf.Sin(t * 13f) * s * 0.012f + (_right * Mathf.Sin(t * 97f) + _up * Mathf.Sin(t * 83f)) * s * 0.02f * heat;
                float r = s * c.Grow * Mathf.Lerp(0.11f, 0.20f, u) * (1f + 0.75f * heat * heat); Vector3 v = p - c.Last; c.Last = p; float st = u < 1f ? 1f + Mathf.Min(0.5f, v.magnitude / Mathf.Max(dt, 1e-3f) / s * 0.10f) : 1f; Vector3 y = u < 1f && v.sqrMagnitude > 1e-8f ? (v - fwd * Vector3.Dot(v, fwd)).normalized : _up, x = Vector3.Cross(y, fwd).normalized;
                Sheet(p - fwd * 1.3f, _right * r * 1.9f, _up * r * 1.9f, Fk.Glow, 0f, 0f, 0.2f, 1f, Color.Lerp(Pond.Outer, Flames.Outer, heat), Pond.Core, 0.35f + 0.6f * heat); Sheet(p - fwd * 1.4f, x * r / st, y * r * st, Fk.Drop, c.Seed, 0f, heat, 1f, Pond.Outer, Color.Lerp(Pond.Core, Color.white, heat), 1f);
                if (!Light && u < 1f && (c.Next -= dt) <= 0f) { c.Next = 0.03f; Spark(p, Ball3() * s * 0.3f, Pond, s * Rnd(0.008f, 0.014f), Rnd(0.25f, 0.4f), s * 4f); }
                if (t >= Lit && t < Touch + 0.10f)
                {   // o fio de fogo
                    if (c.Step == 1) { c.Step = 2; c.From = hand; c.Path.Clear(); Say("sfx_fire_thread"); Halo(hand, Flames, s * 0.24f, s * 0.08f, 0.14f, 0.95f, 1f); Lamp(hand, s * 1.6f, 0.9f, 0.16f, Flames.Outer); }
                    float k = Mathf.Clamp01((t - Lit) / (Touch - Lit)); Vector3 d = top - c.From, side = Vector3.Cross(d, fwd).normalized; c.Path.Clear(); int m = 14; float back = Mathf.Clamp01((t - Lit - 0.05f) / 0.13f);
                    for (int i = 0; i <= m; i++) { float q = Mathf.Lerp(back * 0.9f, k, i / (float)m); c.Path.Add(c.From + d * q + side * Mathf.Sin(q * 13f - t * 40f) * s * 0.035f * Mathf.Sin(q * Mathf.PI)); }
                    Streamer(c.Path, s * 0.06f * c.Grow, back * 0.6f, 1f, 3f, Flames, 1f, c.Seed, fwd, 0.8f, 0.35f); var head = c.Path[m]; Sheet(head - fwd * 1.6f, _right * s * 0.12f, _up * s * 0.12f, Fk.Glow, 0f, 0f, 1.2f, 1f, Flames.Outer, Flames.Core, 1f - back); Glim(head, s * 1.8f, 0.8f, Flames.Outer);
                    if (!Light) for (int i = 0; i < 2; i++) Spark(Vector3.Lerp(c.From, head, Rnd(0f, 1f)), Ball3() * s * 0.5f, Flames, s * 0.008f, Rnd(0.15f, 0.3f), s * 2f);
                }
                if (t >= Touch)
                {   // ferve: apita e solta jatos finos para todos os lados
                    if (c.Step == 2) { c.Step = 3; Say("sfx_boil"); Halo(top, Flames, s * 0.30f, s * 0.50f, 0.16f, 0.9f, 1f); for (int i = 0; i < (Light ? 0 : 12); i++) Spark(top, Ball3() * s * Rnd(1.2f, 2.4f), i % 2 == 0 ? Flames : Pond, s * 0.011f, Rnd(0.15f, 0.3f), s * 3f); }
                    Glim(top, s * 2.0f, 0.5f + 0.7f * heat, Color.Lerp(Flames.Outer, Color.white, heat * 0.5f)); if (Light) return true;
                    for (c.PathAge -= dt; c.PathAge <= 0f; c.PathAge += 0.014f) { var d = Ball3(); Smog(p + d * r * 0.9f, d * s * Rnd(1.6f, 3.0f), Vapor, s * 0.02f, s * Rnd(0.06f, 0.12f), Rnd(0.16f, 0.30f), 0.75f).Layer = Fl.Back; }
                }
                return true;
            }
            c.Landed = true; SteamPop(top, c.At, s, area); return false;
        }

        /// <summary>A gota estourou: nuvem branca que desce e enche a área.</summary>
        public void SteamPop(Vector3 top, Vector3 feet, float s, float area)
        {
            Say("sfx_steam"); float R = s * 0.24f + area * 1.05f, z = Mathf.Max(1f, R / (s * 0.54f)); Lamp(top, s * 2.8f, 0.8f, 0.35f, new Color(0.85f, 0.93f, 1f)); Ground(feet, R, 0.2f, 1.7f, 0.10f, 0.50f, 0.10f, Vapor.Core, 0.65f, 0.08f);
            int n = Light ? 6 : 18; for (int i = 0; i < n; i++) { var d = Ball3(); Smog(top + d * s * 0.10f, new Vector3(d.x * 3.2f * R, d.y * 1.1f * s, d.z * 3.2f * R), Vapor, s * 0.18f * z, s * z * Rnd(0.32f, 0.48f), Rnd(0.55f, 0.95f), 0.75f, Rnd(0f, 0.03f)).Drag = 5f; }
            n = Light ? 8 : 34; for (int i = 0; i < n; i++)
            {   // a fumaça escorre até o chão, abre pela área e assenta onde a nuvem vai ficar
                var d = Flat3(6.2832f * (i + Rnd(-0.4f, 0.4f)) / n) * Rnd(0.10f, 0.95f); var b = Smog(top + d * R * 0.22f, d * R * 2.6f + Vector3.down * s * Rnd(3.4f, 4.6f), Vapor, s * 0.16f * z, s * z * Rnd(0.32f, 0.48f), Rnd(1.1f, 2.0f), 0.62f, Rnd(0.0f, 0.12f)); b.Drag = 4.2f;
            }
            if (Light) return;
            var sh = Put(Fk.Shell, Fl.Light, top, Vapor, s * 0.24f * z, s * 0.90f * z, 0.20f); sh.Near = 3f; sh.Alpha = 0.6f; sh.FadeIn = 0f; Halo(top, new Tone(Vapor.Core, Color.white), s * 0.7f, s * 1.1f, 0.18f, 0.7f, 1f);
            _puffs.Add(new Puff { Pos = top, R0 = s * 0.12f, R1 = s * 0.42f, Life = 0.10f, Alpha = 0.7f, Color = Vapor.Core, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 24; i++) Spark(top, (Ball3() + Vector3.up * 0.2f) * s * Rnd(1.2f, 3.2f), Pond, s * Rnd(0.008f, 0.015f), Rnd(0.35f, 0.7f), s * 5.5f);
        }

        // ---------------------------------------------------------------- Magma: o punho

        private static Mesh _fistMesh; private static Material _fistMaterial; private static readonly int HeatId = Shader.PropertyToID("_Heat"), ClockId = Shader.PropertyToID("_Clock");
        private static readonly Tone Molten = new Tone(new Color(1f, 0.20f, 0.02f), new Color(1f, 0.74f, 0.20f));

        private bool StepMagma(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Magma), hit = FireContact(FireKind.Magma), area = c.Reach; if (t < hit) c.At = c.Feet(); Vector3 hand = c.Hand();
            if (t < go)
            {   // o braço esquenta e pinga
                float k = Ease01((t - 0.05f) / 0.22f); if (k <= 0f) return true; if (c.Step == 0) { c.Step = 1; Say("sfx_magma_arm"); }
                Glim(hand, s * 1.5f * k, 0.75f * k, Molten.Outer); Sheet(hand - fwd * 0.6f, _right * s * 0.24f * k, _up * s * 0.24f * k, Fk.Glow, 0f, 0f, 0.3f, 1f, Molten.Outer, Molten.Core, 0.50f * k); if (Light) return true;
                for (c.Next -= dt; c.Next <= 0f; c.Next += 0.020f) { Spark(hand + Ball3() * s * 0.07f, (Vector3.down * 0.3f + Ball3() * 0.4f) * s, Molten, s * Rnd(0.010f, 0.020f), Rnd(0.2f, 0.4f), s * 5f); var f = Lick(hand + Ball3() * s * 0.06f, Molten, s * 0.045f, s * Rnd(0.06f, 0.11f), Rnd(0.14f, 0.24f)); f.Vel = Vector3.up * s * 0.5f; f.Near = 0.8f; if (Rnd(0f, 1f) < 0.4f) Smog(hand, (Vector3.up * 1.2f + Ball3() * 0.3f) * s, Soot, s * 0.04f, s * 0.15f, 0.55f, 0.5f); }
                return true;
            }
            if (c.Step <= 1)
            {
                c.Step = 2; c.From = c.Last = hand; Say("sfx_magma_throw"); c.Fist = MakeFist(); Lamp(hand, s * 2.4f, 1.3f, 0.25f, Molten.Outer); Halo(hand, Molten, s * 0.5f, s * 0.2f, 0.16f, 0.9f, 1f); Vector3 d = (c.At - hand).normalized;
                for (int i = 0; i < (Light ? 3 : 9); i++) Fire(hand, (d * Rnd(0.5f, 2.4f) + Ball3() * 0.9f) * s, Molten, s * 0.06f, s * Rnd(0.12f, 0.20f), Rnd(0.25f, 0.42f)); for (int i = 0; i < (Light ? 0 : 14); i++) Spark(hand, (d * 1.6f + Ball3()) * s * Rnd(0.8f, 1.8f), Molten, s * Rnd(0.010f, 0.022f), Rnd(0.25f, 0.55f), s * 5f);
            }
            if (t < hit)
            {   // voa em arco e cresce no caminho
                float k = (t - go) / (hit - go); Vector3 to = c.At + Vector3.up * s * 0.10f, p = Vector3.Lerp(c.From, to, k) + Vector3.up * Mathf.Sin(Mathf.Pow(k, 0.85f) * Mathf.PI) * s * (0.42f + 0.24f * c.Grow), v = p - c.Last; if (v.sqrMagnitude < 1e-8f) v = to - c.From; c.Last = p; c.Path.Add(p); if (c.Path.Count > 9) c.Path.RemoveAt(0);
                float z = s * Mathf.Lerp(0.22f, 0.74f * c.Grow, Ease01(k * 1.6f)); var look = Quaternion.LookRotation(v.normalized, Vector3.up); if (c.Fist != null) { c.Fist.transform.SetPositionAndRotation(p, look * Quaternion.Euler(0f, 0f, 24f * Mathf.Sin(k * 5f))); c.Fist.transform.localScale = Vector3.one * z; }
                if (_fistMaterial != null) { _fistMaterial.SetFloat(ClockId, _fireClock); _fistMaterial.SetFloat(HeatId, 1f); }
                if (c.Path.Count > 1) Streamer(c.Path, z * 0.50f, 0.05f, 0.8f, 2.4f, Molten, 0.95f, c.Seed, fwd, -0.7f, 0.10f); Glim(p, s * 2.4f, 1.2f, Molten.Outer); Sheet(p + fwd * 0.4f, _right * z * 1.5f, _up * z * 1.5f, Fk.Glow, 0f, 0f, 0f, 1f, Molten.Outer, Molten.Core, 0.55f);
                if (Light) return true;
                for (c.Next -= dt; c.Next <= 0f; c.Next += 0.010f) { Vector3 q = p - v.normalized * z * 0.55f + Ball3() * z * 0.30f; Spark(q, Ball3() * s * 0.7f, Molten, s * Rnd(0.008f, 0.018f), Rnd(0.25f, 0.5f), s * 5f); if (Rnd(0f, 1f) < 0.55f) Fire(q, Ball3() * s * 0.4f, Molten, z * 0.12f, z * Rnd(0.16f, 0.30f), Rnd(0.12f, 0.26f)); if (Rnd(0f, 1f) < 0.3f) Smog(q, Vector3.up * s * 0.5f, Soot, z * 0.2f, z * 0.6f, 0.7f, 0.5f, 0.05f); }
                return true;
            }
            c.End(); Splash(c.At, s, area); return false;   // End também marca Landed
        }

        private GameObject MakeFist()
        {
            if (_fistMesh == null) _fistMesh = Resources.Load<Mesh>("Models/Fx/MagmaFist"); if (_fistMesh == null) return null;
            if (_fistMaterial == null) { var sh = Resources.Load<Shader>("Shaders/PangeaMagma"); if (sh == null) return null; _fistMaterial = new Material(sh) { name = "Magma" }; }
            var go = new GameObject("PunhoDeMagma"); go.transform.SetParent(transform, false); go.AddComponent<MeshFilter>().sharedMesh = _fistMesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = _fistMaterial; r.sortingOrder = World3D.MeshSortingOrder + 12;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; return go;
        }

        /// <summary>O punho bateu no chão: a lava espirra e corre para a área inteira.</summary>
        public void Splash(Vector3 feet, float s, float area)
        {
            Say("sfx_magma_hit"); float R = s * 0.20f + area * 1.12f; Lamp(feet + Vector3.up * s * 0.5f - Vector3.forward * s * 0.3f, R * 2.6f + s * 1.8f, 1.9f, 0.75f, new Color(1f, 0.42f, 0.12f)); Ground(feet, R, 0.2f, 1.9f, 0.11f, 0.38f, 0f, Molten.Core, 0.85f, 0.09f);
            int n = Light ? 4 : 11; for (int i = 0; i < n; i++) { var d = Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / n); Fire(feet + d * R * 0.25f + Vector3.up * s * 0.08f, (d * Rnd(1.2f, 2.6f) + Vector3.up * Rnd(0.8f, 2.0f)) * R, Molten, R * 0.18f, R * Rnd(0.30f, 0.46f), Rnd(0.35f, 0.60f)); }
            n = Light ? 8 : 34; for (int i = 0; i < n; i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) * 1.4f + 0.5f; var b = Spark(feet + new Vector3(d.x, 0.1f, d.z) * R * 0.3f, new Vector3(d.x * 2.2f * R, d.y * 2.6f * s, d.z * 2.2f * R), Molten, s * Rnd(0.007f, 0.018f), Rnd(0.45f, 0.85f), s * 8f, Rnd(0f, 0.05f), 0.4f); b.Stretch = 0.035f; b.W1 = b.W0 * 0.5f; b.Heat = 0f; }
            for (int i = 0; i < (Light ? 0 : 9); i++) { var f = Lick(feet + Flat3(Rnd(0f, 6.28f)) * R * Rnd(0.1f, 0.9f), Molten, R * Rnd(0.20f, 0.32f), s * Rnd(0.16f, 0.28f), Rnd(0.35f, 0.65f), Rnd(0.0f, 0.15f)); f.Vel = Vector3.up * s * 0.05f; }
            if (Light) return;
            Halo(feet + Vector3.up * s * 0.15f, Molten, R * 1.2f, R * 2.2f, 0.26f, 0.9f, 1f); _puffs.Add(new Puff { Pos = feet + Vector3.up * s * 0.2f, R0 = R * 0.25f, R1 = R * 0.85f, Life = 0.12f, Alpha = 1f, Color = Molten.Core, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 12; i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) + 0.4f; _shards.Add(new Shard { Pos = feet + new Vector3(d.x, 0f, d.z) * R * 0.4f, Vel = new Vector3(d.x * 2.4f * R, d.y * 2.6f * s, d.z * 2.4f * R), Size = s * Rnd(0.020f, 0.045f), Turn = Rnd(0f, 6.28f), Spin = Rnd(-14f, 14f), Life = Rnd(0.5f, 0.8f), Weight = 8f * s, Color = Dust * Rnd(0.18f, 0.34f) }); }
            for (int i = 0; i < 8; i++) Smog(feet + new Vector3(Rnd(-0.6f, 0.6f), 0.1f, Rnd(-0.5f, 0.5f)) * R, (Vector3.up * Rnd(0.8f, 1.4f) + _right * Rnd(-0.2f, 0.2f)) * s, Soot, s * 0.12f, s * Rnd(0.26f, 0.42f), Rnd(0.9f, 1.5f), 0.55f, Rnd(0.08f, 0.35f));
        }

        // ---------------------------------------------------------------- Chama arcana: a lança violeta

        private bool StepLance(Cast c, float dt, Vector3 fwd)
        {
            const float Open = 0.10f, Away = 0.62f; float s = c.Size, t = c.T, go = FireLaunch(FireKind.Lance), hit = FireContact(FireKind.Lance); Vector3 hand = c.Hand(); if (t < hit) c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.48f; if (t < Open) return true;
            if (t < go || c.Step == 0) { Vector3 d = chest - hand; d.y *= 0.4f; if (d.sqrMagnitude > 1e-4f) c.Dir = d.normalized; c.From = Vector3.Lerp(c.From == Vector3.zero ? hand : c.From, hand, 0.35f); }
            Vector3 dir = c.Dir, ring = c.From + dir * s * 0.34f, face = Vector3.Slerp(dir, -fwd, 0.42f), side = Vector3.Cross(Vector3.up, face).normalized, up = Vector3.Cross(face, side);   // meio virado para a câmera: de perfil o desenho sumia
            if (c.Step == 0) { c.Step = 1; Say("sfx_circle"); }
            float open = Ease01((t - Open) / 0.13f), fade = 1f - Ease01((t - go - 0.06f) / 0.22f), pull = Mathf.Clamp01((t - 0.15f) / (go - 0.15f));
            if (fade > 0f)
            {   // o círculo, de pé na frente da arma, virado para o alvo; um menor na frente
                float R = s * 0.40f * c.Grow * (0.6f + 0.4f * open) * (t > go ? 1f + 0.5f * Ease01((t - go) / 0.2f) : 1f);
                Sheet(ring, side * R, up * R, Fk.Circle, c.Seed, 0f, open, 1f, Violet.Outer, Violet.Core, fade); Sheet(ring + dir * s * 0.16f * pull, side * R * 0.52f, up * R * 0.52f, Fk.Circle, c.Seed + 3f, 0f, Mathf.Clamp01(pull * 1.6f), 1f, Violet.Outer, Violet.Core, fade * 0.9f);
                Sheet(ring - fwd * 0.5f, _right * R * 1.2f, _up * R * 1.2f, Fk.Glow, 0f, 0f, 0.1f, 1f, Violet.Outer, Violet.Core, 0.32f * fade); if (t < go) Glim(ring, s * 1.9f, 0.35f + 0.75f * pull, Violet.Outer);
            }
            if (t < go)
            {   // o fogo entra em espiral no círculo e estica para trás, virando lança
                float L = s * Mathf.Lerp(0.20f, 0.95f, Ease01(pull)), w = s * c.Grow * Mathf.Lerp(0.12f, 0.21f, pull); if (pull > 0f) SpearAt(ring + dir * s * 0.10f - dir * L * 0.5f, dir, L * 0.62f, w, 0f, fwd, c.Seed, pull); if (Light) return true;
                for (c.Next -= dt; c.Next <= 0f; c.Next += 0.013f) { float a = Rnd(0f, 6.2832f), r = s * Rnd(0.30f, 0.52f), life = Rnd(0.12f, 0.20f); Vector3 o = side * Mathf.Cos(a) + up * Mathf.Sin(a), tan = up * Mathf.Cos(a) - side * Mathf.Sin(a); Spark(ring + o * r, (-o * r + tan * r * 0.7f) / life, Violet, s * Rnd(0.008f, 0.015f), life, 0f, 0f, 0f); if (Rnd(0f, 1f) < 0.35f) { var f = Lick(ring + dir * s * 0.1f - dir * L * Rnd(0f, 0.9f), Violet, s * 0.035f, s * Rnd(0.05f, 0.09f), Rnd(0.12f, 0.20f)); f.Vel = (Vector3.up * 0.5f - dir * 1.2f) * s; f.Near = 0.7f; } }
                return true;
            }
            if (c.Step == 1)
            {
                c.Step = 2; Say("sfx_lance"); c.From = ring; c.Path.Add(ring); c.Last = ring; if (c.Homing) Escort(c.Head, s, 0.70f); Lamp(ring, s * 2.6f, 1.4f, 0.22f, Violet.Outer); Halo(ring, Violet, s * 0.55f, s * 0.25f, 0.16f, 0.95f, 1f);
                if (!Light) { for (int i = 0; i < 3; i++) _rings.Add(new Ring { At = ring + dir * s * 0.12f * i, R0 = s * 0.08f, R1 = s * (0.55f - 0.12f * i), Width = s * 0.022f, Life = 0.22f, Wait = 0.025f * i, Alpha = 0.8f, Seed = i, Color = Violet.Core, Facing = true }); for (int i = 0; i < 14; i++) Spark(ring, (-dir * Rnd(0.6f, 2f) + Ball3() * 1.1f) * s, Violet, s * Rnd(0.008f, 0.014f), Rnd(0.2f, 0.4f), s); }
            }
            // dispara, atravessa o corpo e some longe, sem parar
            float reach = Vector3.Distance(c.From, chest), speed = Mathf.Max(reach, s) / Mathf.Max(0.02f, hit - go), end = s * 1.7f, past = Mathf.Min(Mathf.Max(0f, t - hit) * speed, end), k2 = past / end;
            Vector3 tip = c.Way(chest, Mathf.Clamp01((t - go) / (hit - go))), way = c.Bent ? (t < hit && (tip - c.Last).sqrMagnitude > 1e-6f ? (tip - c.Last).normalized : c.Dir) : (chest - c.From).normalized; if (c.Bent) { if (t < hit) c.Dir = way; c.Last = tip; } tip += way * past; c.Lead(tip);
            if (t < Away) { if (k2 < 1f) { c.Path.Add(tip); SpearAt(tip - way * s * 0.36f, way, s * 0.60f, s * c.Grow * 0.20f * (1f - 0.5f * k2), k2 * 0.8f, fwd, c.Seed, 1f); Glim(tip, s * 2.4f, 1.3f * (1f - k2), Violet.Outer); if (!Light) for (int i = 0; i < 3; i++) Spark(tip - way * s * Rnd(0f, 0.7f), Ball3() * s * Rnd(0.3f, 1.0f), Violet, s * Rnd(0.007f, 0.013f), Rnd(0.2f, 0.5f), s * 0.6f); } }
            if (c.Path.Count > 2) Streamer(c.Path, s * 0.075f, Mathf.Clamp01((t - hit + 0.04f) / (Away + 0.10f - hit)), 1f, 4f, Violet, 0.95f, c.Seed, fwd, 0.4f, 0.4f);
            if (c.Step == 2 && t >= hit) { c.Step = 3; c.Landed = true; Pierce(chest, way, c.Mass * c.Grow); }
            return t < Away + 0.10f;
        }

        private void SpearAt(Vector3 mid, Vector3 dir, float half, float w, float k, Vector3 fwd, float seed, float a)
        {
            Vector3 x = dir - fwd * Vector3.Dot(dir, fwd); float sh = Mathf.Max(0.35f, x.magnitude); if (x.sqrMagnitude < 1e-6f) x = _up; x = x.normalized; Vector3 y = Vector3.Cross(fwd, x).normalized;
            Sheet(mid - fwd * 0.9f, x * half * sh, y * w, Fk.Spear, seed, k, 1f, half / Mathf.Max(0.01f, w), Violet.Outer, Violet.Core, a);
        }

        /// <summary>A lança passou: selo no peito, chamas que saem pelas costas e o selo que se parte.</summary>
        public void Pierce(Vector3 chest, Vector3 dir, float s)
        {
            Say("sfx_pierce"); Lamp(chest - Vector3.forward * s * 0.4f, s * 3.2f, 2.0f, 0.55f, Violet.Outer); Halo(chest, Violet, s * 0.75f, s * 1.25f, 0.24f, 0.9f, 1f); Vector3 side = Vector3.Cross(Vector3.up, dir).normalized, up = Vector3.Cross(dir, side);
            for (int i = 0; i < (Light ? 4 : 13); i++) { float w = Rnd(0f, 1f); Fire(chest + dir * s * 0.12f, (dir * Mathf.Lerp(1.6f, 5.2f, w) + (side * Rnd(-1f, 1f) + up * Rnd(-1f, 1f)) * Mathf.Lerp(1.1f, 0.35f, w)) * s, Violet, s * 0.07f, s * Rnd(0.13f, 0.24f), Rnd(0.24f, 0.44f), Rnd(0f, 0.03f)).Asp = 0f; }
            if (Light) return;
            _puffs.Add(new Puff { Pos = chest, R0 = s * 0.14f, R1 = s * 0.50f, Life = 0.13f, Alpha = 1f, Color = Violet.Core, Seed = Rnd(0f, 6.28f), Star = true }); var sh = Put(Fk.Shell, Fl.Light, chest, Violet, s * 0.20f, s * 0.66f, 0.18f); sh.Near = 2.5f; sh.Alpha = 0.7f; sh.FadeIn = 0f;
            for (int i = 0; i < 26; i++) { var d = (dir * Rnd(0.4f, 2.2f) + Ball3()).normalized; Spark(chest, d * s * Rnd(1.6f, 4.2f), Violet, s * Rnd(0.008f, 0.016f), Rnd(0.25f, 0.60f), s * 1.2f); }
            for (int i = 0; i < 16; i++) { float a = 6.2832f * i / 16f; Vector3 o = side * Mathf.Cos(a) + up * Mathf.Sin(a); _shards.Add(new Shard { Pos = chest + o * s * 0.24f - dir * s * 0.1f, Vel = (o * Rnd(0.8f, 1.7f) + dir * 0.5f + Vector3.up * 0.4f) * s, Size = s * Rnd(0.016f, 0.034f), Turn = a, Spin = Rnd(-12f, 12f), Life = Rnd(0.35f, 0.6f), Weight = 2.4f * s, Color = Color.Lerp(Violet.Outer, Violet.Core, Rnd(0.2f, 1f)) }); }
            for (int i = 0; i < 7; i++) { var f = Lick(chest + (side * Rnd(-0.15f, 0.15f) + Vector3.up * Rnd(-0.25f, 0.15f)) * s, Violet, s * Rnd(0.09f, 0.14f), s * Rnd(0.16f, 0.28f), Rnd(0.24f, 0.42f), Rnd(0f, 0.12f)); f.Vel = Vector3.up * s * 0.5f; f.Near = 0.9f; }
        }

        // ---------------------------------------------------------------- Lâmina em brasa (Fúria + Queimando)

        private sealed class Blade { public object Key; public Vector3 A, B; public float Size, Level, Fed, Next, Seed; public bool Swing; public readonly List<Vector3> In = new List<Vector3>(), Out = new List<Vector3>(); public readonly List<float> Born = new List<float>(); }
        private readonly List<Blade> _blades = new List<Blade>();

        /// <summary>Mantém a arma em chamas neste quadro, do cabo <paramref name="a"/> à ponta <paramref name="b"/>; no golpe (<paramref name="swing"/>) ela deixa um arco de fogo no ar.</summary>
        public void KeepBlade(object key, Vector3 a, Vector3 b, float size, float level, bool swing)
        {
            var x = _blades.Find(q => q.Key.Equals(key)); if (x == null) { if (level <= 0.01f) return; _blades.Add(x = new Blade { Key = key, Seed = Rnd(0f, 9f) }); }
            x.A = a; x.B = b; x.Size = size; x.Level = level; x.Swing = swing; x.Fed = 0f;
        }

        private void StepBlades(float dt, Vector3 fwd)
        {
            const float Keep = 0.20f;
            for (int i = _blades.Count - 1; i >= 0; i--)
            {
                var x = _blades[i]; bool fed = (x.Fed += dt) <= 0.10f && x.Level > 0.01f; float s = x.Size;
                if (fed && x.Swing) { x.In.Add(Vector3.Lerp(x.A, x.B, 0.45f)); x.Out.Add(x.B + (x.B - x.A) * 0.10f); x.Born.Add(_fireClock); }
                while (x.Born.Count > 0 && _fireClock - x.Born[0] > Keep) { x.Born.RemoveAt(0); x.In.RemoveAt(0); x.Out.RemoveAt(0); }
                if (!fed && x.Born.Count == 0) { _blades.RemoveAt(i); continue; }
                int m = x.Born.Count; if (m >= 2 && !Light)
                {   // o arco: da lâmina para trás, com a borda rasgada
                    int n = _fv.Count; var c = L(Flames.Outer, Mathf.Clamp01(x.Level * 1.5f)); var core = L4(Flames.Core, 0f);
                    for (int j = 0; j < m; j++)
                    {
                        float u = j / (float)(m - 1), age = (_fireClock - x.Born[j]) / Keep; var k = new Vector4(age * 0.8f, _fireClock + x.Seed, 1f, 3f); _fv.Add(x.In[j] - fwd * 0.5f); _fv.Add(x.Out[j] - fwd * 0.5f);
                        for (int e = 0; e < 2; e++) { _fc.Add(c); _f0.Add(new Vector4(u * 1.7f - 1f, e == 0 ? -1f : 0.55f, (int)Fk.Ribbon, x.Seed)); _f1.Add(k); _f2.Add(core); }
                        if (j > 0) { int a = n + j * 2; _ft.Add(a - 2); _ft.Add(a - 1); _ft.Add(a + 1); _ft.Add(a - 2); _ft.Add(a + 1); _ft.Add(a); }
                    }
                }
                if (!fed || Light) continue;
                for (x.Next -= dt; x.Next <= 0f; x.Next += x.Swing ? 0.012f : 0.030f)
                {
                    float q = Rnd(0.15f, 1.05f); Vector3 p = Vector3.LerpUnclamped(x.A, x.B, q); var f = Lick(p, Flames, s * Rnd(0.030f, 0.052f), s * Rnd(0.055f, 0.105f), Rnd(0.18f, 0.32f)); f.Vel = Vector3.up * s * 0.25f; f.Near = 0.45f; f.Alpha = x.Level;
                    if (Rnd(0f, 1f) < 0.45f) Spark(p, (Vector3.up * Rnd(-0.3f, 0.7f) + Ball3() * 0.4f) * s, Flames, s * Rnd(0.005f, 0.010f), Rnd(0.25f, 0.55f), s * 2.2f);
                }
                Glim(x.B, s * 1.5f, 0.45f * x.Level, Flames.Outer);
            }
        }

        /// <summary>A lâmina em brasa acertou: estouro curto de fogo no ponto do golpe.</summary>
        public void BladeHit(Vector3 at, float s)
        {
            Say("sfx_ignite", 0.6f); Lamp(at, s * 2.2f, 1.2f, 0.35f, Flames.Outer); int n = Light ? 3 : 8;
            for (int i = 0; i < n; i++) { var d = Ball3(); Fire(at + d * s * 0.05f, (d * Rnd(0.6f, 1.6f) + Vector3.up * 0.5f) * s, Flames, s * 0.08f, s * Rnd(0.14f, 0.24f), Rnd(0.26f, 0.44f)); }
            if (Light) return; Halo(at, Flames, s * 0.45f, s * 0.75f, 0.18f, 0.8f, 1f); Embers(at, s * 0.7f, Flames, 18, 1f);
            for (int i = 0; i < 6; i++) { var f = Lick(at + Ball3() * s * 0.12f, Flames, s * Rnd(0.08f, 0.13f), s * Rnd(0.16f, 0.26f), Rnd(0.24f, 0.42f), Rnd(0f, 0.05f)); f.Vel = Vector3.up * s * 0.3f; f.Near = 0.9f; }
        }

        // ---------------------------------------------------------------- Queimando e as zonas

        /// <summary>Corpo em chamas: alimentado a cada quadro pelo modelo (<see cref="KeepBurn"/>).</summary>
        private sealed class Ember { public object Key; public Transform[] At; public float Size, Strength, Fed, Next, Puff, Boost; }
        private readonly List<Ember> _embers = new List<Ember>();

        /// <summary>Mantém o corpo queimando neste quadro: chaminhas nos ossos dados, fumacinha e faíscas. <paramref name="hurt"/> = o fogo tirou vida agora.</summary>
        public void KeepBurn(object key, Transform[] bones, float size, float strength, bool hurt)
        {
            var e = _embers.Find(x => x.Key == key); if (e == null) { if (strength <= 0.01f) return; _embers.Add(e = new Ember { Key = key, Puff = 0.2f }); }
            e.At = bones; e.Size = size; e.Strength = strength; e.Fed = 0f; if (hurt) { e.Boost = 1f; e.Next = 0f; }
        }

        private void StepEmbers(float dt)
        {
            for (int i = _embers.Count - 1; i >= 0; i--)
            {
                var e = _embers[i]; if ((e.Fed += dt) > 0.12f || e.Strength <= 0.01f || e.At == null || e.At.Length == 0) { _embers.RemoveAt(i); continue; }
                float s = e.Size; e.Boost = Mathf.MoveTowards(e.Boost, 0f, dt / 0.45f); float rate = Mathf.Lerp(0.055f, 0.012f, e.Boost) * (Light ? 3f : 1f);
                for (e.Next -= dt; e.Next <= 0f; e.Next += rate)
                {
                    var b = e.At[(int)Rnd(0f, e.At.Length - 0.01f)]; if (b == null) continue; float big = 1f + 1.1f * e.Boost;
                    var f = Lick(Vector3.zero, Flames, s * Rnd(0.045f, 0.075f) * big, s * Rnd(0.10f, 0.17f) * big, Rnd(0.26f, 0.44f)); f.Body = b; f.Off = new Vector3(Rnd(-0.06f, 0.06f), Rnd(-0.03f, 0.05f), Rnd(-0.06f, 0.03f)) * s; f.Vel = Vector3.up * s * 0.12f; f.Near = 0.5f; f.Alpha = 0.95f * e.Strength;
                    if (Light) continue;
                    if (Rnd(0f, 1f) < 0.35f + 0.5f * e.Boost) Spark(b.position + Ball3() * s * 0.05f, (Vector3.up * Rnd(0.4f, 1.3f) + Ball3() * 0.35f) * s, Flames, s * Rnd(0.005f, 0.009f), Rnd(0.35f, 0.75f), -s * 0.2f);
                }
                if (!Light && (e.Puff -= dt) <= 0f) { e.Puff = Mathf.Lerp(0.24f, 0.07f, e.Boost); var b = e.At[0]; if (b != null) Smog(b.position + new Vector3(Rnd(-0.10f, 0.10f), 0.12f, 0f) * s, (Vector3.up * Rnd(0.45f, 0.8f) + _right * Rnd(-0.12f, 0.12f)) * s, Soot, s * 0.03f, s * Rnd(0.10f, 0.16f), Rnd(0.7f, 1.1f), 0.42f * e.Strength); }
                if (e.Boost > 0f) Glim(e.At[0] != null ? e.At[0].position : Vector3.zero, s * 1.7f, 0.9f * e.Boost, Flames.Outer);
            }
        }

        /// <summary>Área que fica no chão: a lava do Magma e a nuvem do Vapor. Alimentada a cada quadro por <see cref="FireZone"/>.</summary>
        private sealed class Zone { public object Key; public Vector3 At, X, Y; public float Half, Size, Age, Fed, Next, Fade = 1f, Seed; public bool Lava, Mud, Storm, Out, Warm; public List<(Vector3, float)> Feet; }
        private readonly List<Zone> _zones = new List<Zone>();

        /// <param name="x">meia largura da área ao longo das colunas da grade (mundo)</param><param name="y">o mesmo ao longo das linhas</param>
        public void KeepZone(object key, Vector3 at, Vector3 x, Vector3 y, float size, bool lava, bool mud = false, List<(Vector3, float)> feet = null, bool storm = false)
        {
            var z = _zones.Find(x => x.Key == key); if (z == null) _zones.Add(z = new Zone { Key = key, Lava = lava, Seed = Rnd(0f, 9f) }); z.At = at; z.X = x; z.Y = y; z.Half = (x.magnitude + y.magnitude) * 0.5f; z.Size = size; z.Fed = 0f; z.Out = false; z.Mud = mud; z.Feet = feet; z.Storm = storm;
        }

        private void StepZones(float dt, Vector3 fwd)
        {
            for (int i = _zones.Count - 1; i >= 0; i--)
            {
                var z = _zones[i]; z.Age += dt; if ((z.Fed += dt) > 0.12f) z.Out = true; if (z.Out && (z.Fade -= dt / 0.7f) <= 0f) { _zones.RemoveAt(i); continue; }
                float s = z.Size, H = z.Half;
                if (z.Storm) StepStorm(z, dt, fwd);
                else if (z.Mud)
                {   // grossa e escura: abre do centro, gira devagar, solta bolhas e sobe pelas pernas de quem está dentro
                    float open = 1f - Mathf.Pow(1f - Mathf.Clamp01(z.Age / 0.42f), 3f); Sheet(z.At + Vector3.up * 0.06f, z.X * 1.12f, z.Y * 1.12f, Fk.Mud, z.Seed, z.Out ? 1f - z.Fade : 0f, open, Mathf.Max(1.2f, H / Mathf.Max(0.1f, s) * 5.2f), Mire.Outer, Mire.Core, Mathf.Clamp01(z.Fade * 1.6f));
                    if (z.Out) continue; if (!Light) for (z.Next -= dt; z.Next <= 0f; z.Next += 0.16f / Mathf.Clamp(H / (s * 0.29f), 0.5f, 4f)) Boil(z.At + (z.X * Rnd(-0.8f, 0.8f) + z.Y * Rnd(-0.8f, 0.8f)) * open, s * Rnd(0.030f, 0.070f));
                    if (z.Feet != null) foreach (var (f, tall) in z.Feet) Clutch(f, tall, Mathf.Clamp01((z.Age - 0.12f) / 0.5f), z.Seed, fwd);
                }
                else if (z.Lava)
                {   // corre do centro para as bordas; depois esfria devagar, com bolhas
                    float spread = 1f - Mathf.Pow(1f - Mathf.Clamp01(z.Age / 0.34f), 3f), cool = z.Out ? 1f - z.Fade : Mathf.Min(0.30f, z.Age * 0.12f);
                    Sheet(z.At + Vector3.up * 0.06f, z.X * 1.12f, z.Y * 1.12f, Fk.Lava, z.Seed, cool, 1f, Mathf.Max(1.2f, H / Mathf.Max(0.1f, s) * 5.2f), Molten.Outer, Molten.Core, Mathf.Clamp01(z.Fade * 1.6f)); Vector3 up = Vector3.up * s * 0.35f; Glim(z.At + up, H * 1.7f + s * 0.5f, (0.42f + 0.05f * Mathf.Sin(_fireClock * 5f)) * z.Fade, Molten.Outer);
                    if (Light || z.Out) continue;
                    for (z.Next -= dt; z.Next <= 0f; z.Next += 0.085f / Mathf.Clamp(H / (s * 0.29f), 0.5f, 4f))
                    {
                        Vector3 p = z.At + (z.X * Rnd(-0.85f, 0.85f) + z.Y * Rnd(-0.85f, 0.85f)) * spread + Vector3.up * 0.02f; float q = Rnd(0f, 1f);
                        if (q < 0.45f) { Fire(p + Vector3.up * s * 0.01f, Vector3.up * s * 0.05f, Molten, s * 0.012f, s * Rnd(0.030f, 0.055f), Rnd(0.22f, 0.34f), 0f, 0f).Heat = 0.8f; for (int j = 0; j < 3; j++) Spark(p, (Vector3.up * Rnd(0.5f, 1.2f) + Ball3() * 0.3f) * s, Molten, s * Rnd(0.006f, 0.012f), Rnd(0.2f, 0.4f), s * 4f, 0.2f); }
                        else if (q < 0.75f) { var f = Lick(p, Molten, s * Rnd(0.05f, 0.08f), s * Rnd(0.08f, 0.16f), Rnd(0.3f, 0.5f)); f.Alpha = 0.9f; }
                        else Spark(p, Vector3.up * s * Rnd(0.2f, 0.6f) + Ball3() * s * 0.1f, Molten, s * Rnd(0.004f, 0.008f), Rnd(0.6f, 1.1f), -s * 0.15f);
                    }
                }
                else
                {   // a nuvem do Vapor fica: um véu rente ao chão na área toda e tufos baixos que rolam devagar, até a zona acabar
                    float born = Mathf.Clamp01(z.Age / 0.5f) * z.Fade; Sheet(z.At + Vector3.up * 0.10f, z.X * 1.45f, z.Y * 1.45f, Fk.Smoke, z.Seed, 0.10f, 0f, 1f, Vapor.Outer, Vapor.Core, 0.50f * born);
                    if (z.Out) continue;
                    int alive = Mathf.RoundToInt(Mathf.Clamp(20f * (H / (s * 0.29f)) * (H / (s * 0.29f)), 14f, 62f)); if (Light) alive /= 4;
                    if (!z.Warm) { z.Warm = true; for (int j = 0; j < alive; j++) { var b = Fog(z, s, H); b.Age = b.Life * Rnd(0f, 0.55f); b.Wait = Rnd(0f, 0.35f); } }   // já nasce cheia, sem buraco entre o estouro e a nuvem
                    for (z.Next -= dt; z.Next <= 0f; z.Next += 2.6f / Mathf.Max(1, alive)) Fog(z, s, H);
                }
            }
        }

        private Bit Fog(Zone z, float s, float H)
        {
            Vector3 p = z.At + z.X * Rnd(-0.85f, 0.85f) + z.Y * Rnd(-0.85f, 0.85f) + Vector3.up * s * Rnd(0.05f, 0.36f); float w = Mathf.Min(H * 1.05f, s * Rnd(0.26f, 0.38f)), thin = Mathf.Clamp01((H / (s * 0.29f) - 1f) / 1.3f);   // área pequena: mais densa; grande: rala, para ver quem está dentro
            var b = Smog(p, (Vector3.up * Rnd(0.01f, 0.05f) + _right * Rnd(-0.07f, 0.07f)) * s, Vapor, w * 0.72f, w, Rnd(2.4f, 3.4f), Rnd(0.24f, 0.34f) * Mathf.Lerp(1f, 0.72f, thin)); b.FadeIn = 0.22f; b.Drag = 0f; b.Spin = Rnd(-0.22f, 0.22f); b.Layer = Fl.Mid; return b;
        }
    }
}
