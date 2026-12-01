using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace PangeaSkirmish
{
    /// <summary>
    /// Feedback de balanceamento (2026-12-01): notas do jogador + build do personagem + GameLog,
    /// enviados como JSON para o Worker da Cloudflare (tools/feedback-worker), que abre uma issue
    /// no GitHub. O jogador não precisa de conta; o token fica só no Worker.
    /// Sem endpoint ou com falha, grava o JSON em arquivo para não perder nada.
    /// </summary>
    public static class FeedbackReporter
    {
        /// <summary>URL do Worker publicado. Vazio = só salva em arquivo.</summary>
        public const string Endpoint = "https://pangea-feedback.rusted.workers.dev";

        [Serializable]
        public class Ratings { public int difficulty, elemental, physical, fun; }

        [Serializable]
        public class Payload
        {
            public string version, platform, result, comment, gameLog;
            public Ratings ratings = new Ratings();
            public CharacterPreset build;
        }

        /// <summary>Monta o pacote com o que estiver disponível agora.</summary>
        public static Payload Build(Ratings ratings, string comment, string result, bool includeBuild, bool includeLog)
        {
            return new Payload
            {
                version = Application.version,
                platform = Application.platform.ToString(),
                result = result ?? "",
                comment = comment ?? "",
                ratings = ratings ?? new Ratings(),
                build = includeBuild ? (RuntimeSelectedCharacter.Active ?? PlayerProfile.Selected) : null,
                gameLog = includeLog ? Tail(GameLog.Dump(), MaxLogChars) : "",
            };
        }

        /// <summary>O Worker aceita 200 KB; o log cheio (3000 linhas) passa disso. Fica o cabeçalho e o FIM da partida.</summary>
        public const int MaxLogChars = 120_000;

        public static string Tail(string log, int max)
        {
            if (string.IsNullOrEmpty(log) || log.Length <= max) return log ?? "";
            int headEnd = log.IndexOf("========================================", StringComparison.Ordinal);
            string head = headEnd > 0 ? log.Substring(0, Mathf.Min(headEnd + 41, 600)) : "";
            string tail = log.Substring(log.Length - (max - head.Length - 60));
            int nl = tail.IndexOf('\n'); if (nl >= 0 && nl < 400) tail = tail.Substring(nl + 1);   // começa numa linha inteira
            return head + "… (início do log cortado) …\n" + tail;
        }

        /// <summary>Envia; <paramref name="done"/> recebe (ok, mensagem para o jogador).</summary>
        public static IEnumerator Send(Payload p, Action<bool, string> done)
        {
            string json = JsonUtility.ToJson(p);
            if (string.IsNullOrEmpty(Endpoint))
            {
                string path = SaveLocal(json);
                done?.Invoke(false, $"Envio ainda não configurado. Feedback salvo em {path}");
                yield break;
            }
            using var req = new UnityWebRequest(Endpoint, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 20,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                done?.Invoke(true, "Obrigado! Feedback enviado.");
            }
            else
            {
                string path = SaveLocal(json);
                done?.Invoke(false, $"Não deu para enviar ({req.responseCode}). Salvo em {path}");
            }
        }

        private static string SaveLocal(string json)
        {
            try { return WebBridge.SaveText($"feedback-{DateTime.Now:yyyyMMdd-HHmmss}.json", json); }
            catch (Exception e) { Debug.LogWarning("[Feedback] falha ao salvar: " + e.Message); return "(não salvo)"; }
        }
    }
}
