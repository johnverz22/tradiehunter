// Admin scenes for direct_payment_part_and_reject (plan 15 E3.2).
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const jobId = Number(await ctx.waitData('job'));
  await ctx.waitSignal('direct_escalated');

  await ctx.scene('admin_resolve_direct_dispute', async () => {
    await ctx.caption('Admin: opens escalated Direct payment dispute and resolves it');
    await ctx.goto(`/disputes/${jobId}`);
    await ctx.page.locator('h1, h2, h3').first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(1.5);

    const resolveBtn = ctx.page.getByRole('button', { name: /complete|resolve|no action/i }).first();
    await resolveBtn.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(resolveBtn);

    const dialog = ctx.page.getByRole('dialog');
    if (await dialog.waitFor({ state: 'visible', timeout: 5_000 }).then(() => true).catch(() => false)) {
      const confirmBtn = dialog.getByRole('button', { name: /complete|resolve|confirm|no action/i }).first();
      await ctx.click(confirmBtn);
    }
    await ctx.beat(2);
  });

  await ctx.signal('direct_dispute_resolved');
}
