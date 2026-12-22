// Shared Direct-payment & Fee-statement admin scenes (plan 15 E5).

export async function assertDirectNavItems(ctx, { expectDirect = true } = {}) {
  await ctx.scene('direct_nav', async () => {
    await ctx.caption(
      expectDirect
        ? 'Admin: sidebar shows Direct fee items (Fee statements, Fee ledger)'
        : 'Admin: sidebar shows Platform items without Direct fee items',
    );
    const nav = ctx.page.getByRole('navigation');
    await nav.waitFor({ state: 'visible', timeout: 10_000 });
    const feeStatementsLink = nav.getByRole('link', { name: /fee statements/i });
    const feeLedgerLink = nav.getByRole('link', { name: /fee ledger/i });
    if (expectDirect) {
      await feeStatementsLink.waitFor({ state: 'visible', timeout: 10_000 });
      await feeLedgerLink.waitFor({ state: 'visible', timeout: 10_000 });
    } else {
      const count = (await feeStatementsLink.count()) + (await feeLedgerLink.count());
      if (count !== 0) {
        throw new Error(`expected Direct fee nav links to be hidden in Platform mode, found ${count}`);
      }
    }
    await ctx.beat(1.5);
  });
}

export async function openFeeLedger(ctx) {
  await ctx.scene('fee_ledger', async () => {
    await ctx.caption('Admin: opens the Fee ledger');
    await ctx.goto('/fee-ledger');
    await ctx.page.getByRole('heading', { name: /fee ledger/i }).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
}

export async function openFeeStatements(ctx) {
  await ctx.scene('fee_statements', async () => {
    await ctx.caption('Admin: opens the Fee statements queue');
    await ctx.goto('/fee-statements');
    await ctx.page.getByRole('heading', { name: /fee statements/i }).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
}

export async function openFeeStatementDetail(ctx, statementId) {
  await ctx.scene('fee_statement_detail', async () => {
    await ctx.caption(`Admin: opens Fee statement #${statementId}`);
    await ctx.goto(`/fee-statements/${statementId}`);
    await ctx.page.getByRole('heading', { name: /amounts/i }).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });
}

export async function verifyFeeReceipt(ctx, amountReceived) {
  await ctx.scene('verify_fee_receipt', async () => {
    await ctx.caption('Admin: verifies a tradie fee receipt with the received amount');
    const verifyBtn = ctx.page.getByRole('button', { name: /^verify$/i }).first();
    await verifyBtn.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(verifyBtn);
    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    if (amountReceived !== undefined && amountReceived !== null) {
      const input = dialog.getByLabel(/amount received/i);
      await input.fill(String(amountReceived));
    }
    await ctx.click(dialog.getByRole('button', { name: /verify payment/i }));
    await ctx.beat(2);
  });
}

export async function rejectFeeReceipt(ctx, reason) {
  await ctx.scene('reject_fee_receipt', async () => {
    await ctx.caption('Admin: rejects a tradie fee receipt with a reason');
    const rejectBtn = ctx.page.getByRole('button', { name: /^reject$/i }).first();
    await rejectBtn.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(rejectBtn);
    const dialog = ctx.page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    const reasonInput = dialog.locator('textarea, input').first();
    await reasonInput.fill(reason);
    await ctx.click(dialog.getByRole('button', { name: /reject receipt/i }));
    await ctx.beat(2);
  });
}

export async function switchPaymentSettings(ctx, { mode, trialActive } = {}) {
  await ctx.scene('payment_settings', async () => {
    await ctx.caption(`Admin: updates Payments settings (mode=${mode ?? 'unchanged'})`);
    await ctx.goto('/settings?tab=payments');
    const region = ctx.page.getByRole('region', { name: 'Payments' });
    await region.waitFor({ state: 'visible', timeout: 15_000 });
    if (mode) {
      const select = region.getByLabel('Payment mode');
      await select.selectOption(mode);
      await ctx.beat(0.5);
    }
    if (typeof trialActive === 'boolean') {
      const sw = region.getByRole('switch');
      const checked = await sw.isChecked();
      if (checked !== trialActive) {
        await ctx.click(sw);
      }
    }
    const saveBtn = region.getByRole('button', { name: /save payment settings/i });
    if (await saveBtn.isEnabled()) {
      await ctx.click(saveBtn);
      await region.getByText('Payment settings saved and audited.').waitFor({ state: 'visible', timeout: 15_000 });
    }
    await ctx.beat(2);
  });
}
