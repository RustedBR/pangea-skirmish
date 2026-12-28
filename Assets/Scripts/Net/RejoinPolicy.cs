// Net/RejoinPolicy.cs
// Regras puras (sem NGO/Unity) de quem pode voltar a uma sala e de como a votação "esperar x IA" é contada.
// 2026-12-05: separado para ser testável em EditMode. O relógio entra como parâmetro (segundos unix do HOST).

using System.Collections.Generic;

namespace PangeaSkirmish
{
    public enum RejoinDecision { Reassume, Espectador, NovoJogador }

    public enum DropVoteResult { Pendente, Esperar, IA }

    public static class RejoinPolicy
    {
        /// <summary>Tempo que a vaga de quem caiu fica reservada (Marcus, 2026-12-05: 5 minutos).</summary>
        public const int GraceSeconds = 300;

        /// <summary>Montagem do time: quanto a partida espera quem caiu sem ter posicionado (2026-12-27). Cobre a volta pelo menu e uma segunda tentativa.</summary>
        public const int PlacementSeconds = 60;

        /// <summary>Quem entra numa sala: chave de quem caiu e ainda no prazo reassume; em partida, o resto assiste.</summary>
        public static RejoinDecision Decide(string playerKey, bool inBattle, IReadOnlyDictionary<string, long> expireAtByKey, long nowUnix)
        {
            if (!string.IsNullOrEmpty(playerKey) && expireAtByKey != null
                && expireAtByKey.TryGetValue(playerKey, out var exp) && nowUnix <= exp)
                return RejoinDecision.Reassume;
            return inBattle ? RejoinDecision.Espectador : RejoinDecision.NovoJogador;
        }

        /// <summary>
        /// Mostra "Voltar à partida"? Só para quem NÃO era host (a partida acaba se o host cai), com sessão guardada e vista
        /// viva há no máximo GraceSeconds (a vaga expira nesse prazo).
        /// </summary>
        public static bool CanOfferResume(bool hasPending, bool wasHost, long lastSeenUnix, long nowUnix) =>
            hasPending && !wasHost && lastSeenUnix > 0 && nowUnix - lastSeenUnix <= GraceSeconds;

        /// <summary>Segundos que faltam (nunca negativo).</summary>
        public static int SecondsLeft(long expireAtUnix, long nowUnix) => (int)System.Math.Max(0, expireAtUnix - nowUnix);

        /// <summary>
        /// Contagem da votação entre os jogadores que continuam na partida. Maioria simples dos ELEGÍVEIS decide assim
        /// que não dá mais para virar; empate ou ninguém votar, ao acabar o tempo, vira Esperar (padrão seguro).
        /// </summary>
        public static DropVoteResult Tally(int votesAi, int votesWait, int eligible, bool timedOut)
        {
            if (eligible <= 0) return DropVoteResult.Esperar;
            int majority = eligible / 2 + 1;
            if (votesAi >= majority) return DropVoteResult.IA;
            if (votesWait >= majority) return DropVoteResult.Esperar;
            if (!timedOut && votesAi + votesWait < eligible) return DropVoteResult.Pendente;
            return votesAi > votesWait ? DropVoteResult.IA : DropVoteResult.Esperar;
        }
    }
}
