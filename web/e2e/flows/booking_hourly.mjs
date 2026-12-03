// Admin scenes for booking_hourly (plan 12 U4.1).
// Verifies bank-transfer receipt, inspects the Offers card ("Why this tradie (rule v1)"),
// and processes the tradie payout.
import { adminLogin } from './scenes/auth.mjs';
import { assertJobStepper, processJobPayout } from './scenes/ops.mjs';
import { verifyPaymentReceipt } from './scenes/payments.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  await ctx.waitSignal('receipt_uploaded');
  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'booking_hourly');

  await verifyPaymentReceipt(ctx, jobId);
  await ctx.signal('payment_verified');

  await ctx.waitSignal('completed');
  await ctx.scene('offers_card', async () => {
    await ctx.caption('Admin: opens job Offers card ("Why this tradie (rule v1)")');
    await ctx.goto('/jobs');
    // Newest first, so this run's job is on the first page.
    await ctx.click(ctx.page.locator(`a[href="/jobs/${jobId}"]`).filter({ visible: true }).first());
    await ctx.page.waitForURL(`**/jobs/${jobId}`, { timeout: 10_000 });
    const summary = ctx.page.locator('summary', { hasText: /why this tradie/i }).first();
    const visible = await summary.waitFor({ state: 'visible', timeout: 8_000 })
      .then(() => true)
      .catch(() => false);
    if (visible) {
      await ctx.click(summary);
      await ctx.beat(2);
    }
  });

  // Completed job: the stepper's active step is Done (job-progress.spec.ts, U7.1).
  await assertJobStepper(ctx, jobId, 'Done');

  await processJobPayout(ctx, jobId);
}
