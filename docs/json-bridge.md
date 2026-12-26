# Local JSON for your own dashboards

NeonMon can share its numbers with a web page on your PC, as JSON. This is off by default.

[Back to the README](../README.md)

Enable **HTML bridge** in **Settings → General**, then fetch the local JSON endpoint:

```javascript
const metrics = await fetch('http://127.0.0.1:27171/api/v1/metrics')
  .then(response => response.json());
```

Quota data is available at `http://127.0.0.1:27171/api/v1/quota`, under `claude`, `codex`, `antigravityGemini` and `antigravityClaudeGpt`.

The bridge is disabled by default, binds only to `127.0.0.1`, and accepts no commands. Browser pages can read it only from loopback origins (`http://localhost:*`, `http://127.0.0.1:*`). To allow another page, such as a hosted dashboard, add its exact origin to `HtmlBridgeAllowedOrigins` in `settings.json`:

```json
"HtmlBridgeAllowedOrigins": ["https://dashboard.example"]
```
