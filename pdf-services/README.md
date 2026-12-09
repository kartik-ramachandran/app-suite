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
| `backend/PdfAI.API/` | The Document Suite API (.NET 10), unchanged except that on Windows it finds Tesseract in its install folder even when it isn't on PATH (`Services/PdfToolRunner.cs`). |
| `frontend/` | The tool screens: React + Vite, styled with the suite design system (`src/styles/tokens`). `src/tools.ts` lists every tool and the API route it calls. |

The launcher starts the API on port 5352 and the screens on 5302; the screens
reach the API through Vite's `/api` proxy, so they share one origin.

## What each feature needs on the computer

| Feature | Needs |
|---|---|
| Most tools (merge, split, rotate, watermark, passwords, redact, forms, PDF → Word/Excel/PowerPoint/text) | Nothing extra |
| PDF → pictures, compress | Poppler (`pdftoppm`) |
| Read scans (OCR), make searchable | Tesseract OCR (`C:\Program Files\Tesseract-OCR`, English by default; add languages with its installer) |
| Word/Excel/PowerPoint → PDF | LibreOffice, or Microsoft Office |

When something is missing, the tool says so in plain words with a download link.
