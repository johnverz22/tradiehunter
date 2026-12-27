// Admin scenes for tradie_verification (plan 12 U3.3 / 13b A1, A3, A5, A7, A9, A13).
import { adminLogin } from './scenes/auth.mjs';

function credentialBlock(page, type) {
  return page
    .locator('section.card', { has: page.locator('h2', { hasText: 'Documents' }) })
    .locator('div.card-body > div.stack')
    .filter({ has: page.locator('span.badge', { hasText: new RegExp(`^${type}$`) }) })
    .filter({ has: page.getByRole('button', { name: /^(approve|reject)$/i }) });
}

export default async function run(ctx) {
  await adminLogin(ctx);

  const userId = await ctx.waitData('tradie_user_id');

  await ctx.scene('credential_queue', async () => {
    await ctx.caption('Admin: the credential queue lists documents awaiting review');
    await ctx.goto('/credentials');
    await ctx.page.getByRole('heading', { name: 'Credential queue' }).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.page.locator('table tbody tr').first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat();
  });

  await ctx.scene('applications_queue', async () => {
    await ctx.caption('Admin: opens Applications queue, finds fresh tradie application');
    await ctx.goto('/applications');
    await ctx.page.locator('h1', { hasText: 'Applications' }).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat();
    await ctx.goto(`/applications/${encodeURIComponent(userId)}`);
    await ctx.page.locator('h2', { hasText: 'Documents' }).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat();
  });

  await ctx.scene('take_over_and_review', async () => {
    await ctx.caption('Admin: takes over claimed application, approves Identity & Licence, rejects Insurance with code');

    const takeOverBtn = ctx.page.getByRole('button', { name: /take over/i });
    if (await takeOverBtn.isVisible().catch(() => false)) {
      await ctx.click(takeOverBtn);
      await ctx.beat();
    } else {
      const claimBtn = ctx.page.getByRole('button', { name: /claim application/i });
      if (await claimBtn.isVisible().catch(() => false)) {
        await ctx.click(claimBtn);
        await ctx.beat();
      }
    }

    // 1. Approve Identity (sets isVerified = true).
    const idBlock = credentialBlock(ctx.page, 'Identity').first();
    await idBlock.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(idBlock.getByRole('button', { name: /^approve$/i }));
    await ctx.click(ctx.page.getByRole('dialog').getByRole('button', { name: /^approve$/i }));
    await ctx.beat(1.5);

    // 2. Approve License with board, number, and future expiry.
    const licBlock = credentialBlock(ctx.page, 'License').first();
    await licBlock.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(licBlock.getByRole('button', { name: /^approve$/i }));
    const licDialog = ctx.page.getByRole('dialog');
    await licDialog.getByLabel('Board').fill('PGDB');
    await licDialog.getByLabel('Licence number').fill('LIC-2026-01');
    await licDialog.getByLabel('Expiry date').fill('2028-12-31');
    await ctx.click(licDialog.getByRole('button', { name: /^approve$/i }));
    await ctx.beat(1.5);

    // 3. Reject Insurance with a reason code only (no note required for non-`other`).
    const insBlock = credentialBlock(ctx.page, 'Insurance').first();
    await insBlock.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(insBlock.getByRole('button', { name: /^reject$/i }));
    const rejDialog = ctx.page.getByRole('dialog');
    const select = rejDialog.getByLabel('Reason');
    const firstNonOther = await select.locator('option').evaluateAll((opts) => {
      const found = opts.find((o) => o.value && o.value !== 'other');
      return found ? found.value : '';
    });
    if (!firstNonOther) {
      throw new Error('No non-other rejectReasonCode option found in Reject dialog');
    }
    await select.selectOption(firstNonOther);
    await ctx.click(rejDialog.getByRole('button', { name: /^reject$/i }));
    await ctx.beat(1.5);
  });

  await ctx.signal('admin_reviewed');
  await ctx.waitSignal('tradie_resubmitted');

  await ctx.scene('approve_and_verify_bank', async () => {
    await ctx.caption('Admin: approves re-submitted Insurance and verifies payout bank account');
    await ctx.goto(`/applications/${encodeURIComponent(userId)}`);

    const insBlock = credentialBlock(ctx.page, 'Insurance').first();
    await insBlock.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(insBlock.getByRole('button', { name: /^approve$/i }));
    const insDialog = ctx.page.getByRole('dialog');
    await insDialog.getByLabel('Expiry date').fill('2028-12-31');
    await ctx.click(insDialog.getByRole('button', { name: /^approve$/i }));
    await ctx.beat(1.5);

    // The payout account is reviewed in a modal: Review opens it, "Account
    // name matches" switches to the confirm step, and the same button submits.
    // Direct mode relabels the card "Pay-to bank details" — accept either.
    const payoutCard = ctx.page.locator('section.card', {
      has: ctx.page.getByRole('heading', { name: /Payout account|Pay-to bank details/ }),
    });
    await ctx.click(payoutCard.getByRole('button', { name: 'Review', exact: true }));
    const bankDialog = ctx.page.getByRole('dialog');
    const matches = bankDialog.getByRole('button', { name: 'Account name matches', exact: true });
    await matches.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(matches);
    await ctx.click(matches);
    await ctx.page.getByText('Bank details confirmed.').first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(1.5);
  });
}
