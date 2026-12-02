# Landing page image prompts

Generate each image, save it with the **exact filename** into `landing/assets/img/`, and commit. The page shows a labelled placeholder until each file exists, so you can add them one at a time.

**Format:** WebP, quality ~80, each under 200 KB (the OG image is PNG). Export at the size shown.

## Shared style block (paste at the start of every prompt)

> Clean modern product illustration style, flat vector with soft shadows, friendly and trustworthy. Palette: deep trust navy #1E3A8A, periwinkle #8FA8F2, warm amber/gold #E8A04C and #FFD495, off-white #F4F6FB. Rounded shapes, generous whitespace, no text overlays unless stated, no logos, no watermarks. New Zealand suburban setting.

## App screens (shown inside phones)

If you have real screenshots, prefer those: export from the mockups in `docs/design/mobile/mockups/index.html` and place them in a phone frame. The prompts below are fallbacks.

### 1. `hero-phone.webp` (900 x 1200, portrait 3:4, transparent or navy background)
> [Shared style] A modern smartphone shown straight-on, cropped at the bottom edge, floating on a deep navy gradient background with a soft amber glow behind it. The screen shows a mobile app "tradie match" screen: a card with a friendly avatar of a tradie in a navy work shirt, five gold stars, a "Licence verified" badge with a shield icon, a "$85/hr incl. GST" price tag, and a large amber "Book now" button. Light theme UI, rounded cards. Screen text can be placeholder shapes, not real words.

### 2. `homeowner-phone.webp` (800 x 1000, 4:5)
> [Shared style] A smartphone on a soft periwinkle-tinted background, showing a job status screen: a progress stepper (Booked, On the way, In progress, Approved), a chat bubble thread with a tradie, and a green "Approved" price confirmation card. Calm and reassuring. Text as abstract placeholder lines.

### 3. `tradie-phone.webp` (800 x 1000, 4:5)
> [Shared style] A smartphone on a soft warm off-white background with an amber accent shape, showing a "new job nearby" offer screen for a tradie: job type icon (a tap/wrench), distance badge, a small photo thumbnail, estimated time, a countdown ring, and two big buttons: green "Accept" and outlined "Decline". Text as abstract placeholder lines.

## Step illustrations (how it works)

### 4. `step-1-describe.webp` (800 x 800, square)
> [Shared style] Isometric-style illustration of a homeowner's hand holding a phone, with floating job chips around it (a tap, a light bulb, a paintbrush) and a small photo of a leaking tap attached. Soft navy and periwinkle background shapes, amber highlight on the chips.

### 5. `step-2-match.webp` (800 x 800, square)
> [Shared style] A single tradie profile card in the centre, slightly tilted, with an avatar of a smiling tradie in a hi-vis vest, five gold stars, a shield "verified" badge, and a price tag. Faint map pins and a radar-style ring behind it suggesting nearby matching. Navy and gold.

### 6. `step-3-pay-review.webp` (800 x 800, square)
> [Shared style] A completed-job scene: a big green checkmark in a circle, a receipt card with a bank-transfer symbol, and two overlapping speech-bubble review cards with five stars each (one navy, one amber), suggesting a two-way review. Confetti dots in gold.

## Photography (optional, unused in the current layout but ready for future sections)

### 7. `trust-photo.webp` (1600 x 1000, 16:10)
> Photorealistic, natural light, candid. A friendly New Zealand tradie in a navy work shirt (no visible brand logos) chatting with a smiling homeowner at the front door of a weatherboard villa in Auckland, tradie holding a phone and tool bag. Warm late-afternoon light, shallow depth of field, authentic and unposed. Diverse, realistic people. No text.

## Social share image

### 8. `og-image.png` (1200 x 630, PNG)
> [Shared style] Wide banner. Left: large bold headline text "A trusted tradie, booked in minutes." in white on a deep navy gradient (#1E3A8A to #2849B5), with "minutes." in gold (#FFD495). Below it a small line "tradiehunter.nz". Right: a tilted smartphone showing a tradie match card, with an amber glow behind it. The TradieHunter house-and-hammer emblem (use `assets/brand/logo-white.svg`, place it yourself afterwards rather than asking the model to draw it) in the top-left corner. Keep key content inside the central 1000 x 500 safe area.

## Notes

- Never let the image model draw the logo or any real text; add those yourself so spelling and brand art stay exact (`docs/design/brand/README.md`: never re-trace the logo).
- Avoid stock-looking "thumbs up" hi-vis clichés; the tone is calm, local, trustworthy.
- Alt text for each image is already in `index.html`.
