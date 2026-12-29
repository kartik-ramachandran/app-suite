# PDF Services

PDF tools that run on this computer, opened from the App Launcher: read scans
(OCR), make PDFs, convert PDFs to Word/Excel/PowerPoint/pictures/text, merge,
split, reorder, rotate, shrink, repair, watermark, number pages, black out words,
add or remove passwords, fill forms, and edit document details. Files never leave
the computer.

Ported from Document Suite (`C:\Others\promptdashboard_MyPDFService`), without
its viewer: the service is that project's API, and the screens are new.

| Part | What it is |
|---|---|
| `backend/PdfAI.API/` | The Document Suite API (.NET 10), unchanged except for the security hardening below and that on Windows it finds Tesseract in its install folder even when it isn't on PATH (`Services/PdfToolRunner.cs`). |
| `frontend/` | The tool screens: React + Vite, styled with the suite design system (`src/styles/tokens`). `src/tools.ts` lists every tool and the API route it calls. |

The launcher starts the API on port 5352 and the screens on 5302; the screens
reach the API through Vite's `/api` proxy, so they share one origin.
## This computer only

The service has no sign-in, so `backend/PdfAI.API/Middleware/LocalMode.cs` keeps
it to this computer **by default** (`LocalMode:Enabled` is `true` unless set):
it refuses to start on anything but a localhost address, and refuses (403) any
request that isn't from this machine, whose `Host` isn't `localhost` /
`127.0.0.1` / `[::1]` with its own port, that carries proxy headers
(`X-Forwarded-*`, `Forwarded`, `X-Real-IP`, `Via`, …), or whose `Origin` isn't
its own screens (port 5302 or its own port). A website you visit can't use it,
even through DNS rebinding. CORS allows only `Cors:AllowedOrigins` (default
`http://localhost:5302`). The HTTP MCP endpoint is under the same rule.

HTML and Markdown are rendered with scripts and the network off: only pictures
embedded in the file (`data:` images) appear, not ones linked from the web or
the disk. The browser's `--no-sandbox` is used only when running as root on Linux.

To run it on a server or in a container, put it behind your own authentication
and set `LocalMode__Enabled=false`.

Settings: copy `backend/PdfAI.API/appsettings.example.json` to
`appsettings.json` (ignored by git) or use environment variables
(`AzureOpenAI__ApiKey`, …).

## What each feature needs on the computer

| Feature | Needs |
|---|---|
| Most tools (merge, split, rotate, watermark, passwords, redact, forms, PDF → Word/Excel/PowerPoint/text) | Nothing extra |
| PDF → pictures, compress | Poppler (`pdftoppm`) |
| Read scans (OCR), make searchable | Tesseract OCR (`C:\Program Files\Tesseract-OCR`, English by default; add languages with its installer) |
| Word/Excel/PowerPoint → PDF | LibreOffice, or Microsoft Office |

When something is missing, the tool says so in plain words with a download link.
