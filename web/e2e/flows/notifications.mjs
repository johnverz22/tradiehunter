// Admin scene for notifications (plan 12 U6.2 / plan 09 N6.3): the staff bell.
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  await ctx.scene('bell_opens_credential', async () => {
    await ctx.caption('Admin: the bell shows unread alerts from real events');
    const bell = ctx.page.getByRole('button', { name: /Notifications \(\d+ unread\)/i });
    await bell.waitFor({ state: 'visible', timeout: 30_000 });
    await ctx.beat();
    await ctx.click(bell);

    const panel = ctx.page.getByRole('dialog', { name: 'Staff notifications' });
    await panel.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat();

    await ctx.caption('Admin: opens the document upload alert and lands on the queue');
    const row = panel
      .getByRole('button')
      .filter({ hasText: /document|credential|insurance/i })
      .first();
    await row.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(row);
    await ctx.page.waitForURL(/\/(credentials|applications|users)/, { timeout: 15_000 });
    await ctx.beat(2);
  });
}
