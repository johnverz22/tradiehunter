export async function verifyPaymentReceipt(ctx, jobId) {
  await ctx.scene('payment', async () => {
    await ctx.caption('Admin: verifies the homeowner’s bank-transfer receipt');
    const token = await ctx.apiToken();
    const pending = await ctx.apiGet('/admin/payments/pending?pageSize=100', token);
    const payment = (pending?.items ?? pending?.data ?? []).find((p) => p.jobId === jobId);
    if (!payment) {
      throw new Error(`no pending payment for manifest job ${jobId} — refusing to verify another job's receipt`);
    }
    await ctx.goto('/payments');
    const row = ctx.page.locator('table tbody tr', { hasText: payment.reference });
    await row.first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(row.first().getByRole('button', { name: /^verify$/i }));
    await ctx.beat();
    await ctx.click(ctx.page.getByRole('dialog').getByRole('button', { name: /verify payment/i }));
    await ctx.beat(2);
  });
}
