// Scenes shared by more than one admin flow (plan 12 U6.4, T1.3). No flow-specific selectors here.

/**
 * Open a console route and assert it rendered: the URL stayed on the route (no redirect to /login or /403),
 * a heading matching `heading` is visible, and no error banner is showing.
 * Returns once the page is settled; the caller adds its own beats and assertions.
 */
export async function visitPage(ctx, path, heading, { caption, label } = {}) {
  await ctx.scene(label ?? `visit ${path}`, async () => {
    await ctx.caption(caption ?? `Admin: opens ${path}`);
    await ctx.goto(path);
    const at = new URL(ctx.page.url()).pathname;
    if (at !== path.split('?')[0]) throw new Error(`expected ${path}, landed on ${at}`);
    await ctx.page
      .getByRole('heading', { name: heading })
      .first()
      .waitFor({ state: 'visible', timeout: 15_000 });
    const alert = ctx.page.getByRole('alert').filter({ hasText: /error|failed|something went wrong/i });
    if (await alert.count()) throw new Error(`${path} shows an error banner: ${(await alert.first().innerText()).slice(0, 120)}`);
    await ctx.beat();
  });
}
