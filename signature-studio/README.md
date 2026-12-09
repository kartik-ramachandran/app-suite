# Signature Studio

Email signatures designed by AI. Fill in your details, add your company logo or
your photo, and get ten designs in your colours. Shortlist the ones you like —
they're saved on this computer — and generate ten more as often as you want.

- **Ten at a time, all different.** The designs are asked for in two batches,
  each with its own set of layouts (logo left with a divider, centred and
  stacked, bordered card, colour band…). "Generate 10 more" tells the AI what
  you've already seen so the new ones differ.
- **Your colours.** The main colours of the uploaded picture are picked out in
  the page and handed to the AI. Photos are cropped square and shown round.
- **Paste-ready.** Each design is table-based HTML with inline styles and
  web-safe fonts, the kind Gmail, Outlook and Apple Mail keep intact. Copy puts
  the rendered signature on the clipboard; Download saves an .html file.
- **Safe previews.** What the AI returns is cleaned on the server (no scripts,
  styles, frames or event handlers) and previewed in a sandboxed frame.
- **Any AI service.** Claude (your Claude Code sign-in via Atrium, or an API
  key), OpenAI, Azure OpenAI, or a free local model through Ollama — whichever
  is chosen in Atrium's Settings, with the others as fallbacks.

| Part | What it is |
|---|---|
| `backend/SignatureStudio.Api/` | .NET 8 API: `POST /api/signatures/generate`, `GET/POST/DELETE /api/shortlist`, `GET /api/status`. The shortlist is `shortlist.json` in the app's data folder. |
| `frontend/` | React + Vite screens (Create, Saved), styled with the suite's design tokens. |

Atrium starts the API on 5354 and the screens on 5304 (Vite proxies `/api`).
Images embedded as data URLs paste fine into Outlook and Apple Mail; Gmail
needs images hosted online, so for Gmail use a logo URL in your details or
upload the image in Gmail's signature editor after pasting.
