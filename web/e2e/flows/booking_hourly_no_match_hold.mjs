// Admin scene for booking_hourly_no_match_hold (plan 12 U4.8).
// Views the held-open Requested job on the existing admin job screen (no re-run matching button).
import { adminLogin } from './scenes/auth.mjs';
import { viewJobDetail } from './scenes/ops.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  await ctx.waitSignal('hold_observed');
  const jobId = Number(await ctx.waitData('job'));
  ctx.assertManifestJob(jobId, 'booking_hourly_no_match_hold');

  await viewJobDetail(ctx, jobId);
}
