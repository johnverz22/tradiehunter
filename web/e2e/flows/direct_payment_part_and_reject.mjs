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

    // Direct-payment disputes offer staff money decisions, not refund actions.
    // Receipts were rejected, so "Payment received" needs an admin note.
    const note = ctx.page.getByLabel(/admin note/i);
    await note.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.type(note, 'Tradie confirms the money arrived; closing as paid.');

    await ctx.click(ctx.page.getByRole('button', { name: 'Payment received', exact: true }));

    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(dialog.getByRole('button', { name: 'Payment received', exact: true }));
    await ctx.beat(2);
  });

  await ctx.signal('direct_dispute_resolved');
}
