// AI/Sim/SimOutcome.cs
// Resultado de SimExecutor.RunRound (2026-12-06): média ponderada (‰) das ordens de iniciativa avaliadas.
// Tudo por índice de SimState.Units. HP/dano em centi-HP; variância em centi². Reusar com Reset (sem alocar).

using UnityEngine;

namespace PangeaSkirmish
{
    public sealed class SimOutcome
    {
        public int Count;
        public int TotalWeight;           // soma dos pesos (‰) já acumulados
        public int Orders;                // ordens avaliadas
        public long[] HpStart = new long[0], HpEnd = new long[0];
        public long[] DmgTaken = new long[0], DmgDealt = new long[0], Heal = new long[0];
        public long[] DmgFromBeasts = new long[0], DmgFromOpp = new long[0];
        public long[] DmgVar = new long[0];
        public long[] ManaEnd = new long[0], StaEnd = new long[0];
        public long[] DeathPermille = new long[0];
        public long[] Interrupts = new long[0], InterruptRisk = new long[0], AooTaken = new long[0], Reactions = new long[0], Delays = new long[0];
        public long[] EndX = new long[0], EndY = new long[0];
        /// <summary>Âncora final da ordem esperada (a de maior peso).</summary>
        public Vector2Int[] EndAnchor = new Vector2Int[0];
        private int _bestW = -1;
        /// <summary>Vida somada das Muralhas no fim (média das ordens): a fera presa mede por aqui se está abrindo caminho.</summary>
        public long WallHp;
        /// <summary>Vida tirada de cristas e objetos no round (média das ordens): mede quem está embaixo de um inimigo no alto e derruba o apoio dele.</summary>
        public long TopCut;

        public void Reset(int n)
        {
            if (HpStart.Length != n)
            {
                HpStart = new long[n]; HpEnd = new long[n]; DmgTaken = new long[n]; DmgDealt = new long[n]; Heal = new long[n];
                DmgFromBeasts = new long[n]; DmgFromOpp = new long[n]; DmgVar = new long[n]; ManaEnd = new long[n]; StaEnd = new long[n];
                DeathPermille = new long[n]; Interrupts = new long[n]; InterruptRisk = new long[n]; AooTaken = new long[n];
                Reactions = new long[n]; Delays = new long[n]; EndX = new long[n]; EndY = new long[n]; EndAnchor = new Vector2Int[n];
            }
            else
            {
                System.Array.Clear(HpStart, 0, n); System.Array.Clear(HpEnd, 0, n); System.Array.Clear(DmgTaken, 0, n); System.Array.Clear(DmgDealt, 0, n);
                System.Array.Clear(Heal, 0, n); System.Array.Clear(DmgFromBeasts, 0, n); System.Array.Clear(DmgFromOpp, 0, n); System.Array.Clear(DmgVar, 0, n);
                System.Array.Clear(ManaEnd, 0, n); System.Array.Clear(StaEnd, 0, n); System.Array.Clear(DeathPermille, 0, n); System.Array.Clear(Interrupts, 0, n);
                System.Array.Clear(InterruptRisk, 0, n); System.Array.Clear(AooTaken, 0, n); System.Array.Clear(Reactions, 0, n); System.Array.Clear(Delays, 0, n);
                System.Array.Clear(EndX, 0, n); System.Array.Clear(EndY, 0, n);
            }
            Count = n; TotalWeight = 0; Orders = 0; _bestW = -1; WallHp = 0; TopCut = 0;
        }

        /// <summary>Soma o fim de uma simulação com peso <paramref name="w"/> (‰).</summary>
        public void AddWeighted(SimState end, int w)
        {
            Orders++;
            TotalWeight += w; WallHp += (long)end.Field.BarrierHp() * w; TopCut += (long)end.Field.TopCut() * w;
            for (int i = 0; i < Count && i < end.Count; i++)
            {
                var u = end.Units[i];
                long hpEnd = Mathf.Max(0, u.Hp);
                HpStart[i] += (long)u.HpStart * w; HpEnd[i] += hpEnd * w;
                DmgTaken[i] += (long)u.AccTaken * w; DmgDealt[i] += (long)u.AccDealt * w; Heal[i] += (long)u.AccHeal * w;
                DmgFromBeasts[i] += (long)u.AccFromBeasts * w; DmgFromOpp[i] += (long)u.AccFromOpp * w;
                DmgVar[i] += u.AccVar * w;
                ManaEnd[i] += (long)u.Mana * w; StaEnd[i] += (long)u.Sta * w;
                long net = u.HpStart - hpEnd;
                int death = u.IsDead ? Mathf.Max(500, SimRules.DeathPermille(u.HpStart, net, u.AccVar)) : SimRules.DeathPermille(u.HpStart, net, u.AccVar);
                DeathPermille[i] += (long)death * w;
                Interrupts[i] += (long)u.AccInterrupts * 1000 * w; InterruptRisk[i] += (long)u.AccInterruptRisk * w;
                AooTaken[i] += (long)u.AccAooTaken * 1000 * w; Reactions[i] += (long)u.AccReactions * 1000 * w; Delays[i] += (long)u.AccDelays * 1000 * w;
                EndX[i] += (long)u.Anchor.x * w; EndY[i] += (long)u.Anchor.y * w;
            }
            if (w > _bestW) { _bestW = w; for (int i = 0; i < Count && i < end.Count; i++) EndAnchor[i] = end.Units[i].Anchor; }
        }

        /// <summary>Divide pelos pesos: depois disto os arrays valem médias (contadores ×1000 viram ‰).</summary>
        public void Finish()
        {
            if (TotalWeight <= 0) return;
            long W = TotalWeight; WallHp /= W; TopCut /= W;
            for (int i = 0; i < Count; i++)
            {
                HpStart[i] /= W; HpEnd[i] /= W; DmgTaken[i] /= W; DmgDealt[i] /= W; Heal[i] /= W; DmgFromBeasts[i] /= W; DmgFromOpp[i] /= W;
                DmgVar[i] /= W; ManaEnd[i] /= W; StaEnd[i] /= W; DeathPermille[i] /= W; Interrupts[i] /= W; InterruptRisk[i] /= W;
                AooTaken[i] /= W; Reactions[i] /= W; Delays[i] /= W; EndX[i] /= W; EndY[i] /= W;
            }
            TotalWeight = 1000;
        }
    }
}
