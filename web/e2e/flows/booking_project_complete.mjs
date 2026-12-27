// Admin scenes for booking_project_complete (plan 18 T2.4).
import { adminLogin } from './scenes/auth.mjs';
import { verifyPaymentReceipt } from './scenes/payments.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  await ctx.waitSignal('receipt_uploaded');
  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'booking_project_complete');

  await verifyPaymentReceipt(ctx, jobId);
  await ctx.signal('payment_verified');
}
