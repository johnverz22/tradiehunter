// Admin scenes for direct_fee_statement (plan 15 E3.5).
import { adminLogin } from './scenes/auth.mjs';
import { openFeeStatementDetail, openFeeStatements, verifyFeeReceipt } from './scenes/fees.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);
  const statementId = await ctx.waitData('statement_id');
  await ctx.waitSignal('tradie_fees_checked');

  await openFeeStatements(ctx);
  if (statementId) {
    await openFeeStatementDetail(ctx, statementId);
    const hasVerify = await ctx.page.getByRole('button', { name: /^verify$/i }).count();
    if (hasVerify > 0) {
      await verifyFeeReceipt(ctx);
    }
  }
}
