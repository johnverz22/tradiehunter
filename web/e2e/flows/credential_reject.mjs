// Admin scenes for credential_reject (P14, X8.2): the report from a rejected licence check.
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);
  const tradieId = await ctx.waitData('tradie_id');
  const reason = await ctx.waitData('reason');
  await ctx.waitSignal('check_rejected');

  const page = ctx.page;
  const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Homeowner reports' }) });
  const report = card.locator('.card-body > div', { hasText: reason });

  await ctx.scene('admin_reviews_report', async () => {
    await ctx.caption('Admin: the rejected check is on the tradie’s page; closes it with no action');
    await ctx.goto(`/users/${tradieId}`);
    await report.getByText('Credential check rejected').waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
    await ctx.click(report.getByRole('button', { name: 'No action' }));
    await report.getByRole('button', { name: 'No action' }).waitFor({ state: 'detached', timeout: 15_000 });
    await ctx.beat(2);
  });
}
