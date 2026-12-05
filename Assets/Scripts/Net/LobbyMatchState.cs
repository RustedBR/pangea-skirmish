// Net/LobbyMatchState.cs
// Estado da sala que o host publica no Lobby (UGS) para a lista de salas: "em partida", camada, round e as vagas
// abertas de quem caiu. Parte pura (sem Unity/UGS) para ser testável. 2026-12-05.

using System.Collections.Generic;
using System.Text;

namespace PangeaSkirmish
{
    public struct OpenSlotInfo
    {
        public string Name;
        public long ExpireAtUnix;
    }

    public static class LobbyMatchState
    {
        public const string StateKey = "state", LayerKey = "layer", RoundKey = "round", OpenKey = "open";
        public const string StateLobby = "lobby", StateBattle = "battle";
        private const int MaxValueChars = 480;   // o UGS aceita até 500 por valor

        /// <summary>"Nome|exp;Nome|exp" — o nome perde ';' e '|'. Corta para caber no limite do UGS.</summary>
        public static string SerializeOpen(IList<OpenSlotInfo> slots)
        {
            var sb = new StringBuilder();
            if (slots != null)
                foreach (var s in slots)
                {
                    string n = (s.Name ?? "").Replace(";", " ").Replace("|", " ").Trim();
                    if (n.Length > 20) n = n.Substring(0, 20);
                    string part = n + "|" + s.ExpireAtUnix;
                    if (sb.Length + part.Length + 1 > MaxValueChars) break;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(part);
                }
            return sb.ToString();
        }

        public static List<OpenSlotInfo> ParseOpen(string value)
        {
            var list = new List<OpenSlotInfo>();
            if (string.IsNullOrEmpty(value)) return list;
            foreach (var part in value.Split(';'))
            {
                int bar = part.LastIndexOf('|');
                if (bar <= 0 || !long.TryParse(part.Substring(bar + 1), out var exp)) continue;
                list.Add(new OpenSlotInfo { Name = part.Substring(0, bar), ExpireAtUnix = exp });
            }
            return list;
        }

        /// <summary>Texto curto da linha da sala: "Em partida · Camada 2 · Round 5".</summary>
        public static string BadgeText(bool inMatch, int layer, int round)
        {
            if (!inMatch) return "";
            string t = "Em partida";
            if (layer > 0) t += $" · Camada {layer}";
            if (round > 0) t += $" · Round {round}";
            return t;
        }

        /// <summary>"Nome 4:32" para cada vaga aberta; vagas vencidas somem.</summary>
        public static string OpenSlotsText(IList<OpenSlotInfo> slots, long nowUnix)
        {
            var sb = new StringBuilder();
            if (slots != null)
                foreach (var s in slots)
                {
                    int left = RejoinPolicy.SecondsLeft(s.ExpireAtUnix, nowUnix);
                    if (left <= 0) continue;
                    if (sb.Length > 0) sb.Append("  ·  ");
                    sb.Append($"{s.Name} {left / 60}:{left % 60:00}");
                }
            return sb.ToString();
        }

        /// <summary>Debounce puro: pode mandar agora? (mínimo de segundos entre envios; relógio injetado.)</summary>
        public static bool CanSendNow(double lastSentAt, double now, double minInterval) => lastSentAt < 0 || now - lastSentAt >= minInterval;
    }
}
