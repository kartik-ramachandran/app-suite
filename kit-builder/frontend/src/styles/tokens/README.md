# App Suite design tokens

The suite's own design system, shared by Atrium (the launcher) and every app:

| File | What's in it |
|---|---|
| `colours.css` | `--ds-colors-*`: primitives (teal brand, navy, neutral greys, red/yellow/green/blue) and the semantic roles built on them (page, card, nav, text, borders, actions, states) |
| `typography.css` | `--ds-typography-*`: sizes, line heights, weights, font families |
| `spacing-radius.css` | `--ds-spacing-*` (4px steps) and `--ds-radius-*` |
| `fonts.css`, `fonts/open-sans/` | Open Sans 400/500/600/700 |

`tools/standalone/templates/tokens/` is the source; Atrium keeps a copy in
`launcher/renderer/tokens/` and each app in `frontend/src/styles/tokens/`.
Change the source, then copy it over those.

Open Sans is © The Open Sans Project Authors, licensed under the SIL Open Font
License 1.1 (https://openfontlicense.org), which allows bundling and
redistribution.
