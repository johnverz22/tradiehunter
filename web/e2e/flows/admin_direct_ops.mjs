// Admin scenes for admin_direct_ops (plan 15 E3.8 / E5).
import { adminLogin } from './scenes/auth.mjs';
import {
  assertDirectNavItems,
  openFeeLedger,
  openFeeStatementDetail,
  openFeeStatements,
} from './scenes/fees.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const jobId = Number(await ctx.waitData('job_id'));
  const statementId = await ctx.waitData('statement_id');

  await assertDirectNavItems(ctx, { expectDirect: true });
  await openFeeLedger(ctx);
  await openFeeStatements(ctx);
  if (statementId) {
    await openFeeStatementDetail(ctx, statementId);
  }

  await ctx.scene('direct_job_card', async () => {
    await ctx.caption(`Admin: inspects Direct payment card on job #${jobId}`);
    await ctx.goto(`/jobs/${jobId}`);
    await ctx.page.locator('h1, h2').first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
}
