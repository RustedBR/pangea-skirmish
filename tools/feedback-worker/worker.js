// Pangea Skirmish — recebe o feedback do jogo e abre uma issue no GitHub.
// O jogador não precisa de conta: o token fica só aqui (secret GITHUB_TOKEN), nunca no build.
//
// Variáveis (wrangler.toml / painel): GITHUB_REPO = "RustedBR/pangea-skirmish"
// Secret: GITHUB_TOKEN = fine-grained token com "Issues: Read and write" só nesse repositório.
// KV opcional FEEDBACK_RL: limite de envios por IP.

const MAX_BODY = 200_000;      // bytes aceitos do jogo
const MAX_ISSUE = 64_000;      // o GitHub recusa corpo de issue acima de 65 536 caracteres
const PER_IP_PER_HOUR = 5;

const CORS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
};

const reply = (status, obj) =>
  new Response(JSON.stringify(obj), { status, headers: { ...CORS, "Content-Type": "application/json" } });

export default {
  async fetch(req, env) {
    if (req.method === "OPTIONS") return new Response(null, { headers: CORS });
    if (req.method !== "POST") return reply(405, { ok: false, error: "use POST" });

    const raw = await req.text();
    if (raw.length > MAX_BODY) return reply(413, { ok: false, error: "grande demais" });
    let fb;
    try { fb = JSON.parse(raw); } catch { return reply(400, { ok: false, error: "json inválido" }); }

    // Limite por IP (só se o KV estiver ligado).
    if (env.FEEDBACK_RL) {
      const ip = req.headers.get("CF-Connecting-IP") || "?";
      const key = `rl:${ip}:${new Date().toISOString().slice(0, 13)}`;
      const n = parseInt((await env.FEEDBACK_RL.get(key)) || "0", 10);
      if (n >= PER_IP_PER_HOUR) return reply(429, { ok: false, error: "muitos envios, tente mais tarde" });
      await env.FEEDBACK_RL.put(key, String(n + 1), { expirationTtl: 3700 });
    }

    const r = fb.ratings || {};
    const clean = (s, n) => String(s ?? "").replace(/@/g, "@​").slice(0, n); // sem @menções
    const comment = clean(fb.comment, 4000);
    const b = fb.build ?? null;
    const build = JSON.stringify(b, null, 2).slice(0, 20_000);
    // Título: o comentário, ou — quando o jogador não escreve nada — quem jogou e como saiu.
    // Antes as três issues de uma mesma partida viravam "[feedback] sem comentário" (#86-#88).
    const firstLine = comment.split("\n")[0].trim().slice(0, 70);
    const who = clean(b && b.presetName, 24).trim();
    const outcome = clean(fb.result, 90).replace(/^Saiu no meio da partida\s*/i, "").replace(/^\((.*)\)$/, "$1").trim();
    const fallback = [who || "jogador", outcome].filter(Boolean).join(" — ").slice(0, 90);
    const title = `[feedback] ${firstLine || fallback || "sem comentário"}`;

    const body = [
      `**Versão:** ${clean(fb.version, 40)} · **Plataforma:** ${clean(fb.platform, 40)} · **Resultado:** ${clean(fb.result, 120)}`,
      "",
      "| Dificuldade | Magias elementais | Magias físicas | Diversão |",
      "|---|---|---|---|",
      `| ${r.difficulty ?? "-"} | ${r.elemental ?? "-"} | ${r.physical ?? "-"} | ${r.fun ?? "-"} |`,
      "",
      "### Comentário",
      comment || "_(vazio)_",
      "",
      "<details><summary>Build do personagem</summary>\n\n```json\n" + build + "\n```\n</details>",
      "",
    ].join("\n");
    // O log vai por último e fica com o espaço que sobrar: cabeçalho + o FIM da partida (o que mais importa).
    const room = MAX_ISSUE - body.length - 120;
    let log = String(fb.gameLog ?? "").replace(/@/g, "@\u200b");
    if (log.length > room) {
      const cut = log.indexOf("========================================");
      const head = cut > 0 ? log.slice(0, Math.min(cut + 41, 600)) : "";
      let tail = log.slice(log.length - Math.max(0, room - head.length - 40));
      const nl = tail.indexOf("\n"); if (nl >= 0 && nl < 400) tail = tail.slice(nl + 1);
      log = head + "… (início cortado) …\n" + tail;
    }
    const fullBody = body + "\n\n<details><summary>GameLog</summary>\n\n```\n" + (log || "(sem log)") + "\n```\n</details>";

    const gh = await fetch(`https://api.github.com/repos/${env.GITHUB_REPO}/issues`, {
      method: "POST",
      headers: {
        Authorization: `Bearer ${env.GITHUB_TOKEN}`,
        Accept: "application/vnd.github+json",
        "User-Agent": "pangea-feedback-worker",
        "Content-Type": "application/json",
      },
      body: JSON.stringify({ title, body: fullBody, labels: ["feedback", "balanceamento"] }),
    });
    if (!gh.ok) return reply(502, { ok: false, error: `github ${gh.status}` });
    const issue = await gh.json();
    return reply(200, { ok: true, id: issue.number });
  },
};
