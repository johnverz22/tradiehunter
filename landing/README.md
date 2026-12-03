# TradieHunter landing page

Single static page for **tradiehunter.com**. No build step, no dependencies.

```
landing/
├── index.html        # the whole page (page-specific inline CSS + JS)
├── assets/
│   ├── site.css      # shared tokens, base, sticky header, buttons, footer (used by all 3 pages)
│   ├── site.js       # shared: header scroll shadow, footer year
│   ├── app-ui.css    # animated app mockups (.tph): app components + scene animations, index.html only
│   ├── app-ui.js     # scales the mockups and plays their scenes in a loop
│   ├── legal.css     # terms/privacy document styles only (scoped to <main>)
│   ├── fonts/        # Lexend + Source Sans 3 (self-hosted, copied from web/public/fonts)
│   ├── brand/        # logo.svg, logo-white.svg (byte-for-byte from docs/design/brand/svg)
│   ├── img/          # trust-photo.webp + og-image.jpg (prompt in IMAGE_PROMPTS.md)
│   ├── video/        # hero-bg.webm + hero-bg.mp4 + hero-poster.jpg (looping hero background);
│   │                 # tradiehunter-promo-720p.webm + .mp4 + tradiehunter-promo-poster.jpg (hero slide 2)
│   └── favicon*, apple-touch-icon.png
├── IMAGE_PROMPTS.md  # prompt for the one remaining photo, and how og-image.jpg is made
├── terms/ privacy/   # legal pages (draft), styled by assets/site.css + assets/legal.css
├── robots.txt
└── sitemap.xml
```

## Coming-soon page (swap in and out)

`coming-soon.html` mirrors the full page's marketing sections and interactive mockups, but is framed as a launch page: app-store badges are replaced with a `mailto:` "Notify me" CTA, and the footer omits the Terms/Privacy links. It is not served until you swap it in:

```bash
cd landing
./swap.sh soon   # index.html becomes the coming-soon page; the full page is kept as live.html
./swap.sh live   # put the full page back
```

Safe to run twice. Commit and deploy after swapping. While swapped, edit the coming-soon copy in `coming-soon.html`, and keep `live.html` as the source of truth for the full page (edit it, not `index.html`). Every "Notify me" CTA is a `mailto:` to support@tradiehunter.com (no waitlist backend). The page is indexable by default: add `<meta name="robots" content="noindex">` if you don't want it in search while it's up.

## Deploying on Vercel

`vercel.json` adds security + cache headers and returns the 404 page for helper files; `.vercelignore` keeps `swap.sh`, `*.md`, `live.html` and `coming-soon.html` out of the deployment entirely, so they can't be downloaded from the live site. `index.html` is the only page that has to ship, so `./swap.sh` still works locally before you deploy. Add any new internal file to `.vercelignore`.

## Preview locally

```bash
cd landing && python3 -m http.server 8080   # open http://localhost:8080
```

## Before launch

1. **Store links:** edit `STORE_LINKS` at the bottom of `index.html`. While a value is `#`, tapping a store button shows a "coming soon" toast.
2. **Images:** the only raster images left are `trust-photo.webp` (a photo, see `IMAGE_PROMPTS.md`) and `og-image.jpg`. Keep filenames and sizes when replacing. `og-image.jpg` is a render of the real app screen: re-export it if the headline or the Choose-a-tradie screen changes.
3. **Terms / Privacy:** drafts live in `terms/index.html` and `privacy/index.html` (served at `/terms/` and `/privacy/`, matching `backend/appsettings.json`). They are **unreviewed drafts**: have a NZ lawyer review them, fill every yellow `<mark class="review">` item, then delete the `.draft-banner` and the highlights. Keep them in step with `docs/SPECS.md` (cancellation fee, commission, retention, providers). The retention periods are specified but the purge jobs aren't built yet.
4. **Hosting:** any static host works (Cloudflare Pages, Netlify, GitHub Pages, Azure Static Web Apps). Point the publish directory at `landing/` and the `tradiehunter.com` domain at it.

## Hero slider

The hero is a two-slide carousel (`<div class="hs" data-hs>` in `live.html`, `index.html` and `coming-soon.html`; the markup, CSS and the "Hero slider" script are identical in all three, so edit them together). Slide 1 is the original hero, untouched (`.hero`, the phone scene pager, the `hero-bg` clip). Slide 2 is the promo video, full-bleed, with its headline, logo and store badges baked into the video, so there is no HTML overlay copy.

- **Files:** `assets/video/tradiehunter-promo-720p.webm` (primary), `tradiehunter-promo-720p.mp4` (fallback) and `tradiehunter-promo-poster.jpg`. 20.0s, 16:9, with an audio track. They are used at their original size and resolution (1280x720); the ~1.5MB budget below applies only to the `hero-bg` clip, so replace these as-is without re-encoding to shrink them. They are already covered by the `/assets/video/` cache header in `vercel.json` and are not in `.vercelignore`.
- **Timing:** slide 1 dwells 10s. Slide 2 advances on the video's `ended` event (it needs its full 20s), with a 26s fallback timer if `ended` never fires, and restarts from 0:00 every time it becomes active. The loop is 1 → 2 → 1. The clock starts at `window` load.
- **Pausing:** auto-advance pauses on mouse hover, on keyboard focus inside the carousel, when the tab is hidden and when the hero is off-screen, and resumes with the time it had left. A mouse click that leaves focus on a button does not count as focus. The visible pause/play button (WCAG 2.2.2) stops rotation until pressed again. `aria-live` is `off` while rotating and `polite` once paused.
- **Controls:** the on-screen cluster (dots, prev/next, pause/play) is hidden with `.hs-ctl{display:none!important}`; delete that rule to bring it back (bottom-left, 44px hit areas). Swipe on touch/pen and left/right arrow keys (when focus is inside the hero) still work, and the sound button stays bottom-right so the bottom-centre store badges stay clear. The phone pager's own arrow keys are not hijacked. Note: without the visible pause button, auto-rotation can't be stopped except by hover or keyboard focus (WCAG 2.2.2).
- **Crossfade:** about 500ms, opacity only. Slide 1 stays in flow and sets the height; slide 2 is an overlay, so nothing shifts. Below ~900px wide the hero gets 28px extra bottom padding so the controls do not sit on the phone. In a box narrower than 3:2 the video is shown with `object-fit: contain` (cover would crop the baked-in text); otherwise it is `cover`.
- **Loading:** the video element has `preload="none"` and no sources. After `load` + idle the poster is fetched and, if autoplay is allowed, the WebM/MP4 sources are attached with `preload="metadata"`. `play()` is only called when slide 2 becomes active. The hero background clip is paused while slide 2 is showing.
- **Sound:** never autoplays with sound. The 44px speaker button (`aria-pressed`, "Turn sound on" / "Mute") is the only way to unmute while the video is playing. The choice is remembered in `sessionStorage` (`tph-hero-sound`) and only applies when the visitor themselves navigates to slide 2 (dots, arrows, swipe, keys); automatic rotation always starts muted. Leaving slide 2 pauses the video and mutes it again.
- **No autoplay (poster + big play button):** if `play()` is rejected, or under `saveData`, `prefers-reduced-data`, or a viewport under 700px, the sources are not loaded. Slide 2 shows the poster with a play button, and tapping it plays WITH sound. Rotation continues from the poster after 10s.
- **Reduced motion:** no auto-advance and no autoplay. The page starts on slide 1; slide 2 is the poster with a play button. Dots and arrows still work, and `aria-live` is `polite`.
- **No JS:** slide 1 renders as normal, slide 2 and the controls stay `hidden`.

## Design notes

- **App screens are live HTML, not images.** The phones in the hero, "How it works" and the homeowner/tradie sections are built from the app's own components (`docs/design/mobile/tools/mockup.css`) and tokens, so they follow light/dark like the app. They loop through scenes taken from the design mockups (`docs/design/mobile/mockups/index.html`): welcome splash, homeowner home (payment due), post a job, choose a tradie, booked; chat and payment; a new lead and check-in. Sample data (Mere, Aroha Plumbing, $85/hr, $261.00) is copied from those mockups, not real. When a screen changes in the mockups, update the matching scene in `index.html`.
- **How the animation works.** Each `.tph` holds `.scene` screens. `assets/app-ui.js` adds `.on` to the current scene; elements inside use `.rise/.pop/.sl/.slr/.type/.press/.tap/.fill` with `--d` (delay) for the timeline, so adding a beat is just a new delay. It only runs while the phone is on screen and the tab is visible. With JS off or `prefers-reduced-motion`, the first scene (`.base`) shows as a still, finished screen.
- Class names inside `.tph` avoid the page's own (`.card`, `.btn`, `.hero`, `.sr`...): they are `acard`, `abtn`, `ahero`, `slr`, etc. Keep it that way, otherwise page rules leak into the mockups.
- **Hero video.** `.hero-bg` is a looping, muted WebM/MP4 background under a navy tint gradient that keeps headline contrast ≥7:1. It never loads under `prefers-reduced-motion`, below 700px wide, or with `save-data` — those get `hero-poster.jpg` as a CSS background instead. Playback pauses when the hero scrolls out of view or the tab hides, starts only after `load` + idle (video decode is the page's biggest main-thread cost), and a 44px toggle button bottom-left lets visitors pause it. Skeleton shimmer covers the hero until `loadeddata`, then the video fades in over 0.6s. To replace the clip, re-encode to ~1280×720, keep both files under ~1.5MB and keep the filenames.

- **Header and footer are shared.** Edit them in `assets/site.css` (and keep the markup identical in `index.html`, `terms/` and `privacy/`); never re-declare header/footer rules per page.
- **Motion** (hero entrance, scroll reveals, hover lifts, scroll-spy) is CSS + a small inline script, and is switched off entirely under `prefers-reduced-motion`. Reveal classes are added by JS, so content is never hidden if JS fails.
- Tokens (colours, radii, fonts) mirror `docs/design/mobile/tokens/tokens.json` v2 (Trust Navy + Gold), light and dark.
- Fonts are self-hosted, no CDN requests. Copies of `web/public/fonts`; if the design system fonts change, re-copy them.
- Copy follows `docs/PRD.md` v1.7 (hourly rates, pay after approval, blind two-way reviews, Auckland pilot, six trades). Update it if those decisions change.
