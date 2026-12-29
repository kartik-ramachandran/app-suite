# Signature Studio

Email signatures and business cards designed by AI. Fill in your details, add
your company logo or your photo, and get ten designs in your colours. Shortlist
the ones you like — they're saved on this computer — and generate ten more as
often as you want.

- **Business cards.** Switch Create to *Business card* for ten print-ready
  cards, front and back, in US (3.5 × 2 in) or European (85 × 55 mm) size.
  Each is an SVG at 300 dpi: download PNGs (front and back), the SVGs for a
  print shop, or **Print** at true size (the print dialog can also save a PDF).
- **Copy a design you like.** Upload a screenshot of a signature or a photo of
  a business card: the first five designs recreate its format closely and the
  next five vary it. Only the layout and style are copied — never the
  reference's own names, details or logo. Your logo's colours replace the
  reference's; without a logo its colour scheme is kept. (The AI needs to see
  pictures for this: Claude, OpenAI and Azure do; with Ollama use a vision
  model such as `llama3.2-vision`.)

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
| `backend/SignatureStudio.Api/` | .NET 10 API (shortlist in its own SQLite database, `app.db` in the app's data folder): `POST /api/signatures/generate`, `POST /api/cards/generate` (SVG cards, cleaned of anything but drawing), `GET/POST/DELETE /api/shortlist`, `GET /api/status`. Both generators take an optional `reference` picture to copy. |
| `frontend/` | React + Vite screens (Create, Saved), styled with the suite's design tokens. |

Atrium starts the API on 5354 and the screens on 5304 (Vite proxies `/api`).

## This computer only

There is no sign-in, so `backend/SignatureStudio.Api/Middleware/LocalMode.cs`
keeps the API to this computer **by default** (`LocalMode:Enabled` is `true`
unless set): it refuses to start on anything but a localhost address, and
refuses (403) any request that isn't from this machine, whose `Host` isn't
`localhost` / `127.0.0.1` / `[::1]` with its own port, that carries proxy
headers (`X-Forwarded-*`, `Forwarded`, `X-Real-IP`, `Via`, …), or whose
`Origin` isn't its own screens (port 5304 or its own port) — so a website you
visit can't spend your AI quota or read your shortlist. To run it on a server,
put it behind your own authentication and set `LocalMode__Enabled=false`.

Settings: copy `backend/SignatureStudio.Api/appsettings.example.json` to
`appsettings.json` (ignored by git), or use environment variables
(`Anthropic__ApiKey`, `OpenAI__ApiKey`, …). Atrium passes them for you.
Images embedded as data URLs paste fine into Outlook and Apple Mail; Gmail
needs images hosted online, so for Gmail use a logo URL in your details or
upload the image in Gmail's signature editor after pasting.
