# TradieHunter landing page

Single static page for **tradiehunter.nz**. No build step, no dependencies.

```
landing/
├── index.html        # the whole page (inline CSS + JS)
├── assets/
│   ├── fonts/        # Lexend + Source Sans 3 (self-hosted, copied from web/public/fonts)
│   ├── brand/        # logo.svg, logo-white.svg (byte-for-byte from docs/design/brand/svg)
│   ├── img/          # webp images + og-image.jpg (prompts in IMAGE_PROMPTS.md)
│   └── favicon*, apple-touch-icon.png
├── IMAGE_PROMPTS.md  # prompts for each image asset + exact filenames/sizes
├── terms/ privacy/   # legal pages (draft), styled by assets/legal.css
├── robots.txt
└── sitemap.xml
```

## Preview locally

```bash
cd landing && python3 -m http.server 8080   # open http://localhost:8080
```

## Before launch

1. **Store links:** edit `STORE_LINKS` at the bottom of `index.html`. While a value is `#`, tapping a store button shows a "coming soon" toast.
2. **Images:** all in `assets/img/`. To replace one, keep the filename and size (see `IMAGE_PROMPTS.md`). `og-image.jpg` was rendered from the page itself; re-export it if the headline changes.
3. **Terms / Privacy:** drafts live in `terms/index.html` and `privacy/index.html` (served at `/terms/` and `/privacy/`, matching `backend/appsettings.json`). They are **unreviewed drafts**: have a NZ lawyer review them, fill every yellow `<mark class="review">` item, then delete the `.draft-banner` and the highlights. Keep them in step with `docs/SPECS.md` (cancellation fee, commission, retention, providers). The retention periods are specified but the purge jobs aren't built yet.
4. **Hosting:** any static host works (Cloudflare Pages, Netlify, GitHub Pages, Azure Static Web Apps). Point the publish directory at `landing/` and the `tradiehunter.nz` domain at it.

## Design notes

- Tokens (colours, radii, fonts) mirror `docs/design/mobile/tokens/tokens.json` v2 (Trust Navy + Gold), light and dark.
- Fonts are self-hosted, no CDN requests. Copies of `web/public/fonts`; if the design system fonts change, re-copy them.
- Copy follows `docs/PRD.md` v1.7 (hourly rates, pay after approval, blind two-way reviews, Auckland pilot, six trades). Update it if those decisions change.
