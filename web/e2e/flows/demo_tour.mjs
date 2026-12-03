// Composed admin scenes for the legacy full demo tour (plan 12 U2.5).
import { adminLogin, adminOverview } from './scenes/auth.mjs';
import { reviewDemoCredentials } from './scenes/credentials.mjs';
import { processJobPayout, resolveDisputeNoAction, viewAuditAndSettings, viewJobDetail } from './scenes/ops.mjs';
import { verifyPaymentReceipt } from './scenes/payments.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);
  await adminOverview(ctx);
  await reviewDemoCredentials(ctx);
  await ctx.signal('admin_creds_done');

  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'demo');
  await ctx.waitSignal('receipt_uploaded');
  await verifyPaymentReceipt(ctx, jobId);
  await ctx.signal('payment_verified');

  await ctx.waitSignal('completed');
  await viewJobDetail(ctx, jobId);
  await processJobPayout(ctx, jobId);

  await ctx.waitSignal('dispute_opened');
  const disputeJob = await ctx.waitData('dispute_job');
  ctx.assertManifestJob(disputeJob, 'dispute');
  await resolveDisputeNoAction(ctx, disputeJob);
  await viewAuditAndSettings(ctx);
}
