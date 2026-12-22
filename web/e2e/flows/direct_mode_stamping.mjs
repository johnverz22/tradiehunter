// Admin scenes for direct_mode_stamping (plan 15 E3.7).
import { adminLogin } from './scenes/auth.mjs';
import { switchPaymentSettings } from './scenes/fees.mjs';

export default async function run(ctx) {
  await adminLogin(ctx, ctx.superadmin, { who: 'Superadmin' });
  await ctx.waitData('platform_job');

  await switchPaymentSettings(ctx, { mode: 'Direct' });
  await ctx.signal('admin_switched_direct');
  await ctx.waitSignal('direct_job_posted');
}
