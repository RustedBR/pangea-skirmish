// Net/ResyncRules.cs
// As decisões da ressincronia, sem rede nem cena (2026-12-27): quando o anfitrião responde, por quem ele espera para fechar
// o round, e o que a máquina que recebe faz com o estado. Quem manda RPC é o LockstepBattleSync; quem mexe na tela, o RoundManager.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Onde o anfitrião está. O estado dele só é bom planejando ou com o round resolvido, nunca no meio de uma ação. Round = resolvendo, na passagem
    /// de um round para o outro, ou escolhendo o lugar na camada nova; num estado que chegou, quer dizer "resolvido, o próximo já vem".
    /// </summary>
    public enum HostStage { Round, Planning, BetweenLayers, Over }

    /// <summary>Por que o estado foi mandado.</summary>
    public enum SyncReason { Mismatch, Asked, HostAll, Rejoin }

    public static class ResyncRules
    {
        /// <summary>
        /// Por quem o anfitrião espera o hash do round: donos vivos, conectados e que não estão esperando o estado dele. Quem caiu não tem como mandar,
        /// e quem pediu a ressincronia vai receber tudo de novo: esperar por ele era esperar para sempre.
        /// </summary>
        public static HashSet<ulong> Reporters(IEnumerable<ulong> aliveOwners, Func<ulong, bool> connected, ICollection<ulong> waiting)
        {
            var set = new HashSet<ulong>();
            foreach (var id in aliveOwners) if ((connected == null || connected(id)) && (waiting == null || !waiting.Contains(id))) set.Add(id);
            return set;
        }

        /// <summary>O round pode fechar? Só depois que o próprio anfitrião o resolveu (o estado dele é o que vale) e todos os esperados mandaram o hash.</summary>
        public static bool CanSettle(bool hostDone, ICollection<ulong> expected, ICollection<ulong> reported)
        {
            if (!hostDone) return false;
            foreach (var id in expected) if (reported == null || !reported.Contains(id)) return false;
            return true;
        }

        /// <summary>Os hashes de quem conta são todos iguais? (sem ninguém para comparar, sim)</summary>
        public static bool AllMatch(IDictionary<ulong, ulong> hashes, ICollection<ulong> expected)
        {
            bool first = true; ulong reference = 0;
            if (hashes != null)
                foreach (var kv in hashes)
                {
                    if (!expected.Contains(kv.Key)) continue;
                    if (first) { reference = kv.Value; first = false; }
                    else if (kv.Value != reference) return false;
                }
            return true;
        }

        /// <summary>
        /// O estado do anfitrião pode sair já? Planejando, sempre. Com a partida no fim ou a camada vencida ele também está parado e resolvido. Vale para quem
        /// volta de uma queda: a votação da descida conta com o voto dele, e a camada nova não começaria nunca.
        /// </summary>
        public static bool Ready(HostStage stage) => stage == HostStage.Planning || stage == HostStage.Over || stage == HostStage.BetweenLayers;

        /// <summary>O que fazer com o estado que chegou.</summary>
        public enum Take
        {
            /// <summary>Velho: esta máquina já está num round mais novo.</summary>
            Drop,
            /// <summary>Copia o estado e espera: o anfitrião avisa quando o próximo round começa.</summary>
            StateOnly,
            /// <summary>Já planejava este round: copia o estado e põe o plano de volta por cima.</summary>
            KeepPlan,
            /// <summary>Já tinha confirmado: o plano que o anfitrião tem continua valendo.</summary>
            KeepConfirmed,
            /// <summary>Estava animando, travado ou em outro round: corta tudo e entra no planejamento do anfitrião.</summary>
            EnterPlanning,
        }

        /// <param name="round">Último round executado: do anfitrião e daqui.</param>
        public static Take Decide(int hostRound, HostStage stage, int round, bool planningHere, bool confirmed)
        {
            if (hostRound < round) return Take.Drop;
            if (stage != HostStage.Planning) return Take.StateOnly;
            if (!planningHere || hostRound != round) return Take.EnterPlanning;
            return confirmed ? Take.KeepConfirmed : Take.KeepPlan;
        }

        /// <summary>Segundos que quem entra agora ainda tem para planejar: o que resta ao anfitrião, com um mínimo para dar tempo de confirmar.</summary>
        public static float TimeLeft(float planningTime, float elapsed, float minimum) => Mathf.Clamp(planningTime - elapsed, Mathf.Min(minimum, planningTime), planningTime);
    }

    /// <summary>Balcão do anfitrião: quem pediu, quem espera o próximo planejamento, e o intervalo mínimo entre pedidos.</summary>
    public sealed class ResyncDesk
    {
        public enum Answer { Now, Later, Ignore }

        /// <summary>Um pedido por cliente a cada tantos segundos. Menor que o do botão (<see cref="ResyncAsk.Gap"/>): só segura quem inunda.</summary>
        public const float Gap = 4f;

        private readonly Dictionary<ulong, float> _last = new Dictionary<ulong, float>(), _lastAll = new Dictionary<ulong, float>();
        private readonly SortedDictionary<ulong, SyncReason> _waiting = new SortedDictionary<ulong, SyncReason>();

        /// <summary>Quem espera o estado: não conta para fechar o round.</summary>
        public ICollection<ulong> Waiting => _waiting.Keys;

        /// <summary>Alguém quer o estado. Quem reconecta não passa pelo intervalo: sem o estado ele não tem partida.</summary>
        public Answer Ask(ulong client, SyncReason reason, HostStage stage, float now)
        {
            if (reason != SyncReason.Rejoin)
            {
                var last = reason == SyncReason.HostAll ? _lastAll : _last;   // o pedido do anfitrião para todos não gasta a vez de cada um
                if (last.TryGetValue(client, out float at) && now - at < Gap) return _waiting.ContainsKey(client) ? Answer.Later : Answer.Ignore;   // já está na fila: diga isso, não o deixe sem resposta
                last[client] = now;
            }
            // Quem voltou de uma queda continua sendo "voltou", mesmo que aperte o botão enquanto espera.
            if (_waiting.TryGetValue(client, out var was) && was == SyncReason.Rejoin) reason = was;
            if (ResyncRules.Ready(stage)) { _waiting.Remove(client); return Answer.Now; }
            _waiting[client] = reason;
            return Answer.Later;
        }

        /// <summary>O estado do anfitrião ficou bom: tira da espera quem já pode receber, em ordem de id.</summary>
        public List<(ulong client, SyncReason reason)> TakeWaiting(HostStage stage, Func<ulong, bool> connected)
        {
            var l = new List<(ulong client, SyncReason reason)>();
            foreach (var kv in _waiting) if (ResyncRules.Ready(stage)) l.Add((kv.Key, kv.Value));
            foreach (var (client, _) in l) _waiting.Remove(client);
            l.RemoveAll(x => connected != null && !connected(x.client));
            return l;
        }

        public void Forget(ulong client) { _waiting.Remove(client); _last.Remove(client); _lastAll.Remove(client); }
    }

    /// <summary>O pedido desta máquina, do clique até a resposta. Só decide o aviso e quando pode pedir de novo.</summary>
    public sealed class ResyncAsk
    {
        public enum State { Idle, Asked, Queued }

        /// <summary>Segundos entre dois pedidos, e quanto esperar por qualquer resposta. Esperando o round acabar, o limite é bem maior.</summary>
        public const float Gap = 6f, AnswerTimeout = 6f, QueueTimeout = 180f;

        public const string Asking = "Ressincronizando com o anfitrião...";
        public const string AfterRound = "Ressincronizando com o anfitrião: assim que este round acabar";
        public const string NoAnswer = "O anfitrião não respondeu";

        public State Now { get; private set; } = State.Idle;
        private float _askedAt = float.NegativeInfinity, _since;

        /// <summary>Clique no botão. true = mandar o pedido; o aviso vale nos dois casos.</summary>
        public bool TryAsk(float now, out string note)
        {
            if (Now == State.Queued) { note = AfterRound; return false; }
            if (now - _askedAt < Gap) { note = Now == State.Asked ? Asking : $"Espere {Mathf.CeilToInt(Gap - (now - _askedAt))} s para ressincronizar de novo"; return false; }
            _askedAt = _since = now; Now = State.Asked; note = Asking;
            return true;
        }

        /// <summary>O anfitrião está no meio de um round.</summary>
        public string OnLater(float now)
        {
            if (Now == State.Idle) return null;   // resposta de um pedido que já desistiu
            Now = State.Queued; _since = now;
            return AfterRound;
        }

        /// <summary>O estado chegou e foi aplicado. null = nada a avisar (correção automática, que ninguém pediu).</summary>
        public string OnApplied(SyncReason reason, int differences, int lostActions)
        {
            if (reason == SyncReason.Mismatch) return null;   // e quem pediu continua esperando a resposta dele
            if (reason == SyncReason.Rejoin && Now == State.Idle) return null;
            Now = State.Idle;
            string s = differences <= 0 ? "Você já estava igual ao anfitrião" : $"Ressincronizado: {differences} diferença{(differences == 1 ? "" : "s")} corrigida{(differences == 1 ? "" : "s")}";
            if (lostActions > 0) s += lostActions == 1 ? ". Uma ação do seu plano não cabe mais e saiu" : $". {lostActions} ações do seu plano não cabem mais e saíram";
            return s;
        }

        /// <summary>Todo quadro: o aviso de quem cansou de esperar, uma vez.</summary>
        public string Tick(float now)
        {
            if (Now == State.Idle || now - _since < (Now == State.Queued ? QueueTimeout : AnswerTimeout)) return null;
            Now = State.Idle;
            return NoAnswer;
        }
    }
}
