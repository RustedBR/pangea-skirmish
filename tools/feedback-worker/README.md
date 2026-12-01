# Feedback → GitHub Issues

O jogo manda um POST anônimo para este Worker; o Worker abre uma issue com as labels
`feedback` e `balanceamento`. O jogador não precisa de conta e o token nunca entra no build.

## Deploy (uma vez)

1. Crie as labels `feedback` e `balanceamento` no repositório (ou deixe o GitHub criar na primeira issue).
2. GitHub → Settings → Developer settings → **Fine-grained token**: só o repositório
   `RustedBR/pangea-skirmish`, permissão **Issues: Read and write**.
3. Nesta pasta:
   ```bash
   npx wrangler login
   npx wrangler secret put GITHUB_TOKEN   # cole o token
   npx wrangler deploy
   ```
4. Copie a URL que o deploy mostra (`https://pangea-feedback.<sua-conta>.workers.dev`) para
   `FeedbackReporter.Endpoint` em `Assets/Scripts/Feedback/FeedbackReporter.cs`.

## Testar

```bash
curl -X POST https://pangea-feedback.<sua-conta>.workers.dev -H 'Content-Type: application/json' \
  -d '{"comment":"teste","ratings":{"fun":5},"version":"dev","platform":"curl"}'
```

Sem endpoint configurado (ou se o envio falhar), o jogo salva o feedback em arquivo
(`persistentDataPath/feedback/` ou download no WebGL), para nada se perder.
