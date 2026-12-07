# LANDING-PAGE

The presentation site for **Miles** (مايلز), the university project formerly called Local AI Server: problem, how it works,
architecture, security, local AI, device sharing, screenshots, measured results, technology, documentation links and the project
description. `brand.html` is the identity guide (mark, colours, type, elements, voice); the cloud serves it at `/brand`.

It is a plain static site: `index.html`, `brand.html`, `styles.css`, a small `script.js` (menu, language switch, reveal on scroll)
and `assets/` (screenshots, `miles-mark.svg`, and IBM Plex Sans Arabic under `assets/fonts/`, SIL OFL). No build step, no frameworks,
and no external fonts, CDNs or trackers, so it works offline.

Identity in one line: Paper `#F6F2EA` canvas, Night `#10202F` ink, Signal `#FF5B24` for the one primary action (Night text on it),
a route mark (home square → M → signal dot), dashed road lines and mile-marker section numbers. No AI imagery.
Icons: [Phosphor](https://phosphoricons.com) (MIT), the same set as the dashboard, as `<symbol id="ph-…">` in the page's hidden SVG defs.

## Open it

- Double-click `index.html`, or
- serve the folder: `python -m http.server 8080` inside `LANDING-PAGE/`, then open http://localhost:8080

Documentation links point to `../DOCS/…` and `../README.md`, so keep the folder inside the repository (or serve the repository root and open
`/LANDING-PAGE/`).

## Update the screenshots

The images in `assets/` are copies of `DOCS/screenshots/` (captured from the running dashboard and phone client with Playwright). After
re-capturing them, copy the files used here again:

```powershell
foreach ($f in 'dashboard-overview','dashboard-ai','dashboard-devices','dashboard-usage','client-pair','client-waiting','client-chat') {
  Copy-Item "..\DOCS\screenshots\$f.png" "assets\$f.png"
}
```

The "Measured results" numbers come only from `DOCS/evidence/E2E_RESULTS.md`; update both together after a new end-to-end run.
