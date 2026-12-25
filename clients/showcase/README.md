# Showcase page

One static page that lets anyone use a live Liveforge server without installing a game: play a run, try to cheat, pay
twice, and read each request and its answer. Next to it, the season's ranking updates live over SignalR.

It is plain HTML, CSS and JavaScript modules: no dependencies and no build step. What is in `public/` is what gets
served.

| File | What it does |
|---|---|
| `public/js/attempts.js` | The three attempts, step by step, with no knowledge of the page |
| `public/js/api.js` | HTTP calls, guest sign-in (device id + secret) and token renewal |
| `public/js/signing.js` | The match signature ([ADR-0007](../../docs/adr/0007-server-validated-score-submission.md)) |
| `public/js/signalr.js` | The part of SignalR's JSON protocol the page needs |
| `public/js/live.js` | Live connections: open while someone is looking, closed otherwise |
| `public/js/app.js` | Everything visible |
| `public/js/config.js` | Which server to talk to |

## Try it locally

```bash
dotnet run --project src/Liveforge.AppHost                    # API on http://localhost:5262
python3 -m http.server 4173 -d clients/showcase/public        # any static file server will do
```

Open <http://localhost:4173>. In Development the API already accepts pages served from localhost.

```bash
cd clients/showcase && npm test                               # Node 22+, nothing to install
```

## How it behaves

- **It is honest about the run.** The page waits as long as the server says a match must last, then sends a believable
  score. It does not pretend to be the game.
- **It waits for a sleeping server.** The page keeps asking `/alive` for up to three minutes and says so, while the
  design notes stay readable.
- **It lets the server sleep again.** The live connections close after a minute in a hidden tab or five without any
  activity, and come back when the visitor does.
- **It collects nothing.** Visitors are anonymous guests. The device id and its secret stay in the browser's local
  storage, and there are no cookies, analytics or third-party requests.
- **It cannot be used to inject anything.** Player names are only ever written as text, and `public/_headers` sets a
  content security policy that allows no inline or third-party scripts.

## Publish it

Nothing publishes this page automatically. To do it by hand on Cloudflare (static assets, no Worker code):

1. Set `API_URL` in `public/js/config.js` to the server's HTTPS address.
2. Add the page's origin to the server's `Cors:AllowedOrigins`.
3. Run `npx wrangler deploy` in this folder.

The [Barlow](https://github.com/jpt/barlow) typeface in `public/fonts` is under the SIL Open Font License
(`public/fonts/OFL.txt`).
