// Admin scenes for warning_dispute (P14, X8.2): read the dispute and withdraw the warning.
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);
  const tradieId = await ctx.waitData('tradie_id');
  const reason = await ctx.waitData('reason');
  await ctx.waitSignal('warning_disputed');

  const page = ctx.page;
  const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Warnings' }) });
  const warning = card.locator('.card-body > div', { hasText: reason });
  const dialog = page.getByRole('dialog');

  await ctx.scene('admin_withdraws', async () => {
    await ctx.caption('Admin: reads the dispute and withdraws the warning, with a note');
    await ctx.goto(`/users/${tradieId}`);
    await warning.getByText(/^Disputed /).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
    await ctx.click(warning.getByRole('button', { name: 'Withdraw', exact: true }));
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.type(dialog.locator('textarea'), 'Card confirmed with the board.');
    await ctx.click(dialog.getByRole('button', { name: 'Withdraw warning' }));
    await warning.getByText(/Withdrawn: Card confirmed/).waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
  await ctx.signal('warning_decided');
}
