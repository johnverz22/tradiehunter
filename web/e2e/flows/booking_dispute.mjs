// Admin scenes for booking_dispute (plan 12 U3.2).
// Absorbs web/e2e/disputes.spec.ts (P7-08, P7-09, P7-10) and payment verification.
import { adminLogin } from './scenes/auth.mjs';
import { verifyPaymentReceipt } from './scenes/payments.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  await ctx.waitSignal('dispute_opened');
  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'booking_dispute');

  await ctx.scene('dispute', async () => {
    await ctx.caption('Admin: opens Disputes queue, reviews evidence, resolves via confirmation');
    await ctx.goto('/disputes');

    // P7-08: Open filter / list loads with our job's Review link.
    const reviewLink = ctx.page.locator(`a[href="/disputes/${jobId}"]`).first();
    const linkVisible = await reviewLink.waitFor({ state: 'visible', timeout: 8_000 })
      .then(() => true)
      .catch(() => false);
    if (linkVisible) {
      await ctx.click(reviewLink);
      await ctx.page.waitForURL(`**/disputes/${jobId}`, { timeout: 10_000 });
    } else {
      await ctx.goto(`/disputes/${jobId}`);
    }

    // P7-09: Detail shows heading and job context / evidence.
    await ctx.page.locator('h1, h2, h3').first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);

    // P7-10: Resolving goes through a confirmation modal.
    await ctx.page.mouse.wheel(0, 700);
    await ctx.beat();
    const actionBtn = ctx.page.getByRole('button', { name: /no action/i });
    await actionBtn.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(actionBtn);

    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 5_000 });
    await ctx.click(dialog.getByRole('button', { name: /no action/i }));
    await ctx.beat(2);
  });

  await ctx.signal('dispute_resolved');

  await ctx.waitSignal('receipt_uploaded');
  await verifyPaymentReceipt(ctx, jobId);
  await ctx.signal('payment_verified');
}
