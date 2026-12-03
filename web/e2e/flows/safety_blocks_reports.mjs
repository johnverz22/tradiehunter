// Admin scenes for safety_blocks_reports (plan 12 U6.3).
// After the homeowner reports and blocks the tradie, staff find the tradie in
// Users, read the Abuse flag (3 reports hit the threshold) and resolve it.
//
// Not used on purpose: the "Flagged accounts only" checkbox. The web sends
// `flaggedOnly` but GET /api/admin/users has no such parameter, so the filter
// does nothing (recorded as a gap in plan 12 U6.3; covered by U6.4).
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const tradie = ctx.readManifest().personas?.find((p) => p.role === 'tradie');
  if (!tradie) throw new Error('safety flow: manifest has no tradie persona');
  const tradieId = await ctx.waitData('tradie_id');
  await ctx.waitSignal('reported');

  const flagsCard = ctx.page.locator('section.card', {
    has: ctx.page.getByRole('heading', { name: 'Account flags' }),
  });
  const abuseRow = flagsCard.locator('tr', { hasText: 'Abuse' });

  await ctx.scene('flagged_accounts', async () => {
    await ctx.caption('Admin: finds the reported tradie in Users');
    await ctx.goto('/users');
    const search = ctx.page.getByPlaceholder(/search name or email/i);
    await ctx.type(search, tradie.email);
    const row = ctx.page.locator('table tbody tr', { hasText: tradie.email });
    await row.first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat();
    await ctx.click(row.first());
    await ctx.page.waitForURL(new RegExp(`/users/${tradieId}$`), { timeout: 15_000 });

    await ctx.caption('Admin: the Abuse flag shows three reports and the threshold hit');
    await flagsCard.waitFor({ state: 'visible', timeout: 15_000 });
    await abuseRow.first().waitFor({ state: 'visible', timeout: 10_000 });
    const text = await abuseRow.first().innerText();
    if (!/ThresholdHit/.test(text) || !/\b3\b/.test(text)) {
      throw new Error(`Abuse flag row should read counter 3 and ThresholdHit, got: ${text}`);
    }
    await ctx.beat(2);
  });

  await ctx.scene('resolve_flag', async () => {
    await ctx.caption('Admin: resolves the flag after review');
    await ctx.click(ctx.page.getByRole('button', { name: 'Resolve Flags' }).first());
    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat();
    await ctx.click(dialog.getByRole('button', { name: 'Resolve Flags' }));
    await abuseRow.first().getByText('Resolved').waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
}
