// Admin scenes for payment_receipt_resubmit (plan 12 U4.6).
// Rejects the first receipt with a reason, waits for resubmission, then verifies.
import { adminLogin } from './scenes/auth.mjs';
import { verifyPaymentReceipt } from './scenes/payments.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'payment_receipt_resubmit');

  await ctx.scene('reject_receipt', async () => {
    await ctx.caption('Admin: rejects the blurry bank-transfer receipt with a reason');
    const token = await ctx.apiToken();
    const pending = await ctx.apiGet('/admin/payments/pending?pageSize=100', token);
    const payment = (pending?.items ?? pending?.data ?? []).find((p) => p.jobId === jobId);
    if (!payment) {
      throw new Error(`no pending payment for manifest job ${jobId}`);
    }
    await ctx.goto('/payments');
    const row = ctx.page.locator('table tbody tr', { hasText: payment.reference });
    await row.first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(row.first().getByRole('button', { name: /^reject$/i }));
    await ctx.beat();

    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 5_000 });
    const reason = dialog.locator('textarea, input[type="text"]').first();
    await ctx.type(reason, 'Blurry image, please re-upload');
    await ctx.click(dialog.getByRole('button', { name: /reject/i }));
    await ctx.beat(2);
  });

  await ctx.signal('receipt_rejected');

  await ctx.waitSignal('receipt_resubmitted');
  await verifyPaymentReceipt(ctx, jobId);
  await ctx.signal('payment_verified');
}
