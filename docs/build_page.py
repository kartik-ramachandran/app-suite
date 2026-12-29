"""Builds docs/index.html from tools/standalone/manifest.json + the hand-built apps.

Run from the repo root:  python docs/build_page.py
"""
import html
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
REPO = "https://github.com/kartik-ramachandran/app-suite"

HAND_BUILT = [
    {"slug": "travel-manager", "title": "Travel Manager", "icon": "bi-airplane",
     "palette": ["#0284c7"], "fePort": 5273, "bePort": 5320,
     "blurb": "Trip planning, flight prices and live travel intel, with packing lists built from the clothes you own."},
    {"slug": "wardrobe-manager", "title": "Wardrobe Manager", "icon": "bi-handbag",
     "palette": ["#9333ea"], "fePort": 5274, "bePort": 5321,
     "blurb": "Catalogue your clothes from photos and get daily outfits matched to the live weather."},
    {"slug": "inkreel", "title": "InkReel", "icon": "bi-film",
     "palette": ["#e11d48"], "fePort": 5275, "bePort": 5322,
     "blurb": "Napkin-style visual documents, plus Video Studio: turn a document and its images into a narrated video."},
    {"slug": "pdf-services", "title": "PDF Services", "icon": "bi-file-earmark-pdf",
     "palette": ["#126f78"], "fePort": 5302, "bePort": 5352,
     "blurb": "Convert, merge, split, shrink, protect and redact PDFs, fill forms, and read scanned pages with OCR, all on your computer."},
    {"slug": "signature-studio", "title": "Signature Studio", "icon": "bi-pen",
     "palette": ["#7c3aed"], "fePort": 5304, "bePort": 5354,
     "blurb": "Ten AI-designed email signatures at a time from your details and logo or photo. Shortlist the best and paste them into Gmail or Outlook."},
    {'slug': 'today', 'title': 'Today', 'icon': 'bi-sunrise', 'palette': ['#126f78'], 'fePort': 5305, 'bePort': 5355, 'blurb': "One morning page: what is due, today's meetings and follow-ups, plants to water and people to catch up with, from all your apps."},
    {'slug': 'people', 'title': 'People', 'icon': 'bi-people', 'palette': ['#126f78'], 'fePort': 5306, 'bePort': 5356, 'blurb': 'Everyone you know from cards, Life Manager and meetings in one place, with catch-up and birthday nudges.'},
    {'slug': 'home-garage', 'title': 'Home & Garage', 'icon': 'bi-car-front', 'palette': ['#126f78'], 'fePort': 5307, 'bePort': 5357, 'blurb': 'Vehicle registration, inspection, insurance and services, plus the jobs around the house that come round again.'},
    {'slug': 'home-inventory', 'title': 'Home Inventory', 'icon': 'bi-box-seam', 'palette': ['#126f78'], 'fePort': 5308, 'bePort': 5358, 'blurb': 'Everything you own, room by room, with values, receipts and an insurance report.'},
    {'slug': 'pet-care', 'title': 'Pet Care', 'icon': 'bi-heart', 'palette': ['#126f78'], 'fePort': 5309, 'bePort': 5359, 'blurb': 'Vaccinations, vet visits, medications and weight for every pet, with reminders.'},
    {'slug': 'subscriptions', 'title': 'Subscriptions', 'icon': 'bi-arrow-repeat', 'palette': ['#126f78'], 'fePort': 5310, 'bePort': 5360, 'blurb': 'Find the recurring charges in your bank statements, see what they cost, and decide which you still use.'},
    {'slug': 'tax-pack', 'title': 'Tax Pack', 'icon': 'bi-receipt-cutoff', 'palette': ['#0f565e'], 'fePort': 5311, 'bePort': 5361, 'blurb': 'Your receipts, bills and subscription charges as categorised yearly totals for your accountant. Not tax advice.'},
    {'slug': 'ai-usage', 'title': 'AI Usage', 'icon': 'bi-bar-chart', 'palette': ['#158a92'], 'fePort': 5312, 'bePort': 5362, 'blurb': 'Tokens and estimated cost of the AI calls your Atrium apps make, by day, app and model.'},
    {'slug': 'backup-restore', 'title': 'Backup & Restore', 'icon': 'bi-safe', 'palette': ['#126f78'], 'fePort': 5313, 'bePort': 5363, 'blurb': 'Back up every app’s data into one encrypted file — on demand or daily — and restore the apps you choose, with a rollback copy.'},
    {'slug': 'local-models', 'title': 'Local Models', 'icon': 'bi-cpu', 'palette': ['#334155'], 'fePort': 5314, 'bePort': 5364, 'blurb': 'Pull, try and remove the Ollama models your apps run on this computer, and choose the one every app uses.'},
    {'slug': 'job-hunt', 'title': 'Job Hunt', 'icon': 'bi-briefcase', 'palette': ['#126f78'], 'fePort': 5315, 'bePort': 5365, 'blurb': 'CV versions, job ads, honest tailoring with a claim check, an applications board and spoken interview practice.'},
    {'slug': 'fitness-log', 'title': 'Fitness Log', 'icon': 'bi-activity', 'palette': ['#126f78'], 'fePort': 5316, 'bePort': 5366, 'blurb': 'Workouts, estimated maxes, pace and records, body weight, and your Kitchen Manager meals beside your training.'},
    {'slug': 'contract-explainer', 'title': 'Contract Explainer', 'icon': 'bi-file-earmark-text', 'palette': ['#126f78'], 'fePort': 5317, 'bePort': 5367, 'blurb': 'Contracts in plain language, with verified quotes, computed notice deadlines and reminders. Not legal advice.'},
]

GROUPS = [
    ("Everyday life", ["today", "people", "home-garage", "home-inventory", "pet-care", "fitness-log",
                       "subscriptions", "tax-pack", "travel-manager", "wardrobe-manager", "kitchen-manager", "money-manager",
                       "life-manager", "plant-doctor", "event-planner", "room-redesign"]),
    ("Snap it", ["card-scanner", "label-scanner", "price-checker", "email-tasks", "whiteboard"]),
    ("Learn & read", ["study-manager", "book-reader", "research", "cosmos"]),
    ("Create", ["inkreel", "media-studio", "content-studio", "prompt-studio", "emmd-studio", "signature-studio"]),
    ("Work & data", ["pdf-services", "meeting-manager", "interaction-intelligence", "prism",
                     "agent-hub", "kit-builder", "colony", "job-hunt", "contract-explainer",
                     "ai-usage", "backup-restore", "local-models"]),
]


def load_apps():
    generated = json.loads((ROOT / "tools" / "standalone" / "manifest.json").read_text(encoding="utf-8"))["apps"]
    apps = {a["slug"]: a for a in HAND_BUILT + generated}
    grouped = [s for _, slugs in GROUPS for s in slugs]
    missing = set(apps) - set(grouped)
    unknown = set(grouped) - set(apps)
    if missing or unknown:
        raise SystemExit(f"group mismatch: missing={missing} unknown={unknown}")
    return apps


def card(a):
    e = html.escape
    colour = a["palette"][0]
    return f"""
      <a class="card" href="{REPO}/tree/main/{e(a['slug'])}" style="--c:{e(colour)}">
        <span class="ico"><i class="bi {e(a['icon'])}"></i></span>
        <h3>{e(a['title'])}</h3>
        <p>{e(a['blurb'])}</p>
        <span class="meta">:{a['fePort']} · :{a['bePort']} <b>View code →</b></span>
      </a>"""


def main():
    apps = load_apps()
    sections = []
    for name, slugs in GROUPS:
        cards = "".join(card(apps[s]) for s in slugs)
        sections.append(f"""
    <section class="group">
      <h2>{html.escape(name)} <small>{len(slugs)}</small></h2>
      <div class="grid">{cards}
      </div>
    </section>""")

    page = TEMPLATE.replace("{{COUNT}}", str(len(apps))) \
                   .replace("{{REPO}}", REPO) \
                   .replace("{{SECTIONS}}", "".join(sections))
    (ROOT / "docs" / "index.html").write_text(page, encoding="utf-8")
    print(f"wrote docs/index.html with {len(apps)} apps")


TEMPLATE = """<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>App Suite — {{COUNT}} free, open-source AI apps</title>
<meta name="description" content="Atrium: {{COUNT}} AI apps on your own computer, in one desktop window. Claude, OpenAI, Azure OpenAI or a free local model with Ollama. Free and open source.">
<meta property="og:title" content="App Suite — {{COUNT}} free, open-source AI apps">
<meta property="og:description" content="Run {{COUNT}} AI apps on your own machine, with your own key. No sign-in, no cloud account.">
<link rel="icon" href="data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><rect width='100' height='100' rx='24' fill='%23ff4d2e'/><text x='50' y='68' font-size='56' text-anchor='middle' fill='white' font-family='Arial' font-weight='900'>A</text></svg>">
<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/bootstrap-icons@1.11.3/font/bootstrap-icons.min.css">
<style>
  :root {
    --ink: #14110f; --paper: #fffaf3; --muted: #5b524a;
    --hot: #ff4d2e; --sun: #ffc531; --sky: #2f6bff; --mint: #12b886; --line: #14110f;
  }
  * { box-sizing: border-box; }
  html { scroll-behavior: smooth; }
  body { margin: 0; background: var(--paper); color: var(--ink);
         font: 17px/1.55 "Segoe UI", system-ui, -apple-system, Helvetica, Arial, sans-serif; }
  a { color: inherit; }
  .wrap { max-width: 1180px; margin: 0 auto; padding: 0 24px; }

  nav { position: sticky; top: 0; z-index: 10; background: var(--paper); border-bottom: 3px solid var(--line); }
  nav .wrap { display: flex; align-items: center; gap: 22px; height: 64px; }
  .logo { font-weight: 900; font-size: 22px; text-decoration: none; display: flex; gap: 10px; align-items: center; }
  .logo span { background: var(--hot); color: #fff; width: 34px; height: 34px; border-radius: 10px;
               display: grid; place-items: center; border: 3px solid var(--line); }
  nav .links { margin-left: auto; display: flex; gap: 20px; font-weight: 700; }
  nav .links a { text-decoration: none; }
  nav .links a:hover { color: var(--hot); }

  .btn { display: inline-flex; align-items: center; gap: 10px; padding: 14px 24px; font-weight: 800;
         text-decoration: none; border: 3px solid var(--line); border-radius: 14px; box-shadow: 5px 5px 0 var(--line);
         transition: transform .12s, box-shadow .12s; }
  .btn:hover { transform: translate(-2px, -2px); box-shadow: 7px 7px 0 var(--line); }
  .btn.primary { background: var(--hot); color: #fff; }
  .btn.alt { background: #fff; }

  header.hero { padding: 76px 0 64px; background:
      radial-gradient(circle at 88% 18%, var(--sun) 0 120px, transparent 121px),
      radial-gradient(circle at 6% 92%, #ffd9cf 0 150px, transparent 151px); border-bottom: 3px solid var(--line); }
  .badge { display: inline-block; background: var(--mint); color: #fff; font-weight: 800; padding: 6px 14px;
           border: 3px solid var(--line); border-radius: 999px; transform: rotate(-2deg); }
  h1 { font-size: clamp(44px, 8vw, 92px); line-height: .95; letter-spacing: -2px; margin: 22px 0 20px; font-weight: 900; }
  h1 em { font-style: normal; color: var(--hot); }
  h1 u { text-decoration-color: var(--sky); text-decoration-thickness: 10px; text-underline-offset: 6px; }
  .lede { font-size: 21px; max-width: 720px; color: var(--muted); margin: 0 0 32px; }
  .cta { display: flex; flex-wrap: wrap; gap: 16px; }

  .stats { display: grid; grid-template-columns: repeat(4, 1fr); gap: 0; border-bottom: 3px solid var(--line); }
  .stat { padding: 26px 24px; border-right: 3px solid var(--line); }
  .stat:last-child { border-right: 0; }
  .stat b { display: block; font-size: 40px; font-weight: 900; line-height: 1; }
  .stat:nth-child(1) { background: var(--sun); } .stat:nth-child(2) { background: #dfe8ff; }
  .stat:nth-child(3) { background: #d3f5e9; } .stat:nth-child(4) { background: #ffe1d9; }

  section { padding: 70px 0 10px; }
  h2 { font-size: 38px; font-weight: 900; letter-spacing: -1px; margin: 0 0 24px; }
  h2 small { font-size: 18px; background: var(--ink); color: #fff; padding: 3px 10px; border-radius: 999px; vertical-align: middle; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 20px; }
  .card { display: flex; flex-direction: column; text-decoration: none; background: #fff; padding: 22px;
          border: 3px solid var(--line); border-radius: 18px; box-shadow: 6px 6px 0 var(--c);
          transition: transform .12s, box-shadow .12s; }
  .card:hover { transform: translate(-3px, -3px); box-shadow: 9px 9px 0 var(--c); }
  .ico { width: 52px; height: 52px; border-radius: 14px; display: grid; place-items: center; font-size: 25px;
         color: #fff; background: var(--c); border: 3px solid var(--line); }
  .card h3 { margin: 16px 0 6px; font-size: 21px; font-weight: 900; }
  .card p { margin: 0 0 16px; color: var(--muted); font-size: 15.5px; flex: 1; }
  .meta { font-size: 13px; color: var(--muted); font-family: Consolas, monospace; display: flex; justify-content: space-between; }
  .meta b { font-family: "Segoe UI", system-ui, sans-serif; color: var(--c); }

  .features { display: grid; grid-template-columns: repeat(3, 1fr); gap: 20px; }
  .feature { padding: 26px; border: 3px solid var(--line); border-radius: 18px; background: #fff; }
  .feature i { font-size: 30px; color: var(--hot); }
  .feature h3 { margin: 12px 0 6px; font-size: 21px; font-weight: 900; }
  .feature p { margin: 0; color: var(--muted); }

  .steps { counter-reset: s; display: grid; gap: 16px; padding: 0; list-style: none; max-width: 860px; }
  .steps li { counter-increment: s; display: grid; grid-template-columns: 54px 1fr; gap: 16px; align-items: start;
              background: #fff; border: 3px solid var(--line); border-radius: 16px; padding: 18px; }
  .steps li::before { content: counter(s); width: 46px; height: 46px; display: grid; place-items: center; font-weight: 900;
                      font-size: 22px; background: var(--sun); border: 3px solid var(--line); border-radius: 12px; }
  .steps h4 { margin: 0 0 4px; font-size: 19px; }
  .steps p { margin: 0; color: var(--muted); }
  pre { background: var(--ink); color: #fffaf3; padding: 16px 18px; border-radius: 12px; overflow-x: auto;
        font: 14.5px/1.6 Consolas, monospace; margin: 10px 0 0; }
  code { font-family: Consolas, monospace; background: #f1e9dd; padding: 1px 6px; border-radius: 6px; }
  pre code { background: none; padding: 0; }

  .note { margin-top: 28px; padding: 20px 22px; border: 3px dashed var(--line); border-radius: 16px; background: #fff7d6; max-width: 860px; }

  footer { margin-top: 80px; padding: 34px 0; background: var(--ink); color: #fffaf3; }
  footer .wrap { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; }
  footer a { color: var(--sun); font-weight: 700; }

  @media (max-width: 820px) {
    .stats { grid-template-columns: repeat(2, 1fr); }
    .stat:nth-child(2) { border-right: 0; }
    .stat:nth-child(-n+2) { border-bottom: 3px solid var(--line); }
    .features { grid-template-columns: 1fr; }
    nav .links a:not(.gh) { display: none; }
  }
</style>
</head>
<body>

<nav>
  <div class="wrap">
    <a class="logo" href="#"><span>A</span> Atrium</a>
    <div class="links">
      <a href="#apps">Apps</a>
      <a href="#launcher">Atrium</a>
      <a href="#start">Get started</a>
      <a class="gh" href="{{REPO}}"><i class="bi bi-github"></i> GitHub</a>
    </div>
  </div>
</nav>

<header class="hero">
  <div class="wrap">
    <span class="badge">Free &amp; open source · MIT</span>
    <h1><em>{{COUNT}}</em> AI apps.<br><u>Your</u> computer. <u>Your</u> choice of AI.</h1>
    <p class="lede">PDFs with OCR, email signatures, plant care, wardrobe, travel, money, study, video and more —
      all in <b>Atrium</b>, one desktop window that keeps every app ready. Use Claude (your Claude Code sign-in or a key),
      OpenAI, Azure OpenAI, or a free model on your own computer with Ollama.</p>
    <div class="cta">
      <a class="btn primary" href="{{REPO}}/releases/latest"><i class="bi bi-download"></i> Download for Windows</a>
      <a class="btn alt" href="{{REPO}}"><i class="bi bi-github"></i> View on GitHub</a>
    </div>
  </div>
</header>

<div class="stats">
  <div class="stat"><b>{{COUNT}}</b>standalone apps</div>
  <div class="stat"><b>4</b>AI services to choose from</div>
  <div class="stat"><b>0</b>sign-ins needed locally</div>
  <div class="stat"><b>1</b>window for all</div>
</div>

<main class="wrap">

  <section>
    <h2>Why it's different</h2>
    <div class="features">
      <div class="feature"><i class="bi bi-key"></i><h3>Your choice of AI</h3>
        <p>Use the Claude Code you're signed in to (no key), a Claude, OpenAI or Azure OpenAI key, or a free local model with Ollama. Keys stay on your machine.</p></div>
      <div class="feature"><i class="bi bi-shield-lock"></i><h3>No sign-in, safely</h3>
        <p>Local mode skips the sign-in screen, and only answers requests from your own computer. The app refuses to start if it's exposed publicly.</p></div>
      <div class="feature"><i class="bi bi-box"></i><h3>Every app stands alone</h3>
        <p>Each app has its own frontend, backend and database, so you can use one, or all {{COUNT}}. A few, like Today, also read what your other apps have saved.</p></div>
    </div>
  </section>

  <section id="apps">
    <h2>The apps <small>{{COUNT}}</small></h2>
    <p class="lede" style="margin-bottom:0">Click any app to see its code and its own README.</p>
  </section>
{{SECTIONS}}

  <section id="launcher">
    <h2>Atrium</h2>
    <img src="screenshots/atrium-home.png" alt="Atrium home screen in the new look" style="width:100%;border-radius:16px;border:3px solid var(--line);margin:8px 0 24px">
    <div class="features">
      <div class="feature"><i class="bi bi-grid-3x3-gap"></i><h3>One click, every app</h3>
        <p>Press Open and the app opens in a tab inside Atrium. Every app is kept ready in the background; Close restarts one fresh, and a crashed app restarts itself.</p></div>
      <div class="feature"><i class="bi bi-box-seam"></i><h3>Nothing else to install</h3>
        <p>All {{COUNT}} apps come ready to use inside the installer, with everything they need to run.</p></div>
      <div class="feature"><i class="bi bi-phone"></i><h3>From your phone</h3>
        <p>Turn on phone access, pair with the code shown in Atrium, and use it from any phone on the same Wi-Fi. It's off by default.</p></div>
    </div>
  </section>

  <section id="start">
    <h2>Get started</h2>
    <ol class="steps">
      <li><div><h4>Download Atrium</h4>
        <p><a href="{{REPO}}/releases/latest">Atrium-Setup.exe for Windows</a> installs for your user only. It isn't code-signed yet, so if SmartScreen
          warns you, choose <b>More info → Run anyway</b>.</p></div></li>
      <li><div><h4>Start Atrium</h4>
        <p>The apps are already built and included. Atrium sets them up the first time it starts.</p></div></li>
      <li><div><h4>Choose your AI</h4>
        <p>In <b>Settings</b>: Claude Code on this computer (no key), a Claude, OpenAI or Azure OpenAI key, or Ollama for free local AI.</p></div></li>
      <li><div><h4>Open an app</h4>
        <p>Press <b>Open</b> on any app. That's it.</p></div></li>
    </ol>
    <div class="note"><b>Rather run it from source?</b> <code>git clone {{REPO}}.git</code>, then in <code>app-suite/launcher</code>:
      <code>npm install</code> and <code>npm start</code>. <code>npm run dist</code> builds the installer.</div>
    <div class="note"><b>Prefer one app on its own?</b> Every app folder has a README with its ports, settings and how to run it by hand,
      for example: <code>LocalMode__Enabled=true Anthropic__ApiKey=&lt;your key&gt; dotnet run</code>.</div>
  </section>

</main>

<footer>
  <div class="wrap">
    <span>Atrium · MIT licence · Free to use, change and share.</span>
    <a href="{{REPO}}"><i class="bi bi-github"></i> kartik-ramachandran/app-suite</a>
  </div>
</footer>

</body>
</html>
"""

if __name__ == "__main__":
    main()
