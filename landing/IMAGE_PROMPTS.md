# Landing page image prompts

Generate each image, save it with the **exact filename** into `landing/assets/img/`, and commit. The page shows a labelled placeholder until each file exists, so you can add them one at a time.

**Format:** WebP, quality ~80, each under 200 KB (the OG image is PNG). Export at the size shown.

## Shared style block (paste at the start of every prompt)

> Clean modern product illustration style, flat vector with soft shadows, friendly and trustworthy. Palette: deep trust navy #1E3A8A, periwinkle #8FA8F2, warm amber/gold #E8A04C and #FFD495, off-white #F4F6FB. Rounded shapes, generous whitespace, no text overlays unless stated, no logos, no watermarks. New Zealand suburban setting.

## App screens and step illustrations

No longer images. They are animated HTML built from the app's design mockups (see `README.md`, "Design notes"). Do not generate them with an image model.

## Photography

### `trust-photo.webp` (1600 x 1000, 16:10)
> Photorealistic, natural light, candid. A friendly New Zealand tradie in a navy work shirt (no visible brand logos) chatting with a smiling homeowner at the front door of a weatherboard villa in Auckland, tradie holding a phone and tool bag. Warm late-afternoon light, shallow depth of field, authentic and unposed. Diverse, realistic people. No text.

## Social share image

### `og-image.jpg` (1200 x 630)

Rendered from the real app: the Choose-a-tradie screen from `assets/app-ui.css` in a tilted phone on the hero gradient, headline "A trusted tradie, booked in minutes." and `tradiehunter.com`. Re-render it (headless browser, 1200 x 630) if the headline or that screen changes. Keep key content inside the central 1000 x 500 safe area.

## Notes

- Never let the image model draw the logo or any real text; add those yourself so spelling and brand art stay exact (`docs/design/brand/README.md`: never re-trace the logo).
- Avoid stock-looking "thumbs up" hi-vis clichés; the tone is calm, local, trustworthy.
- Alt text for each image is already in `index.html`.
