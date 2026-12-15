// Admin scenes for admin_payouts_refunds (plan 12 U6.4).
// Payout queue (amounts, masked bank, held-from-batches note) -> follow the note to the application ->
// confirm the account name -> process the payout (empty reference blocked first) -> batches -> refunds.
//
// The pre-roll left a Pending payout for the fabric tradie and cleared their bank check by a bank-number edit.
// The bank check is a state other flows rely on, so this module restores it in a `finally` whatever happens.
import { adminLogin } from './scenes/auth.mjs';
import { visitPage } from './scenes/admin.mjs';
import { processJobPayout } from './scenes/ops.mjs';

const HELD_NOTE = 'Account name not checked: held from batches';
const MONEY = /^-?−?\$\d{1,3}(,\d{3})*\.\d{2}$/;

export default async function run(ctx) {
  await adminLogin(ctx);

  const d = {
    jobId: Number(await ctx.waitData('job_id')),
    jobRef: await ctx.waitData('job_ref'),
    jobTitle: await ctx.waitData('job_title'),
    tradieId: await ctx.waitData('tradie_id'),
    net: Number(await ctx.waitData('net')),
    last4: await ctx.waitData('last4'),
    batchId: await ctx.waitData('batch_id'),
    refundRows: Number(await ctx.waitData('refund_rows')),
  };

  const page = ctx.page;
  const rowText = d.jobRef || d.jobTitle;
  const payoutRow = () => page.locator('table tbody tr', { hasText: rowText }).first();
  const nextPage = () => page.getByRole('button', { name: /next page/i });
  const dialog = () => page.getByRole('dialog');
  const nzd = (n) => new Intl.NumberFormat('en-NZ', { style: 'currency', currency: 'NZD' }).format(n);

  /** Open /payouts and page forward until the pre-roll's row is visible (the queue is oldest-first). */
  const findRow = async () => {
    await ctx.goto('/payouts');
    await page.getByRole('heading', { name: 'Payout queue' }).first().waitFor({ state: 'visible', timeout: 15_000 });
    for (let i = 0; i < 20; i++) {
      if (await payoutRow().waitFor({ state: 'visible', timeout: 3_000 }).then(() => true).catch(() => false)) return;
      if (!(await nextPage().isEnabled().catch(() => false))) break;
      await ctx.click(nextPage());
      await ctx.beat(0.5);
    }
    throw new Error(`payout row for job ${d.jobId} (${rowText}) not found on any /payouts page`);
  };

  try {
    await ctx.scene('payout_queue', async () => {
      await ctx.caption('Admin: the payout queue — what each tradie is owed, after the platform fee');
      await findRow();
      const row = payoutRow();
      const amounts = (await row.locator('.money').allInnerTexts()).map((t) => t.split('\n')[0].trim());
      if (!amounts.length) throw new Error('payout row shows no amounts');
      for (const a of amounts) {
        if (!MONEY.test(a)) throw new Error(`payout amount "${a}" is not shown as $x.xx`);
      }
      if (!amounts.includes(nzd(d.net))) throw new Error(`payout row does not show the net ${nzd(d.net)}: ${amounts.join(', ')}`);
      await ctx.caption('Only the last four digits of the bank account are shown');
      const masked = `····${d.last4}`;
      await row.getByText(masked).first().waitFor({ state: 'visible', timeout: 5_000 });
      const text = await row.innerText();
      if (/\d{2}-\d{4}-\d{7}-\d{2,3}/.test(text)) throw new Error('payout row shows a full bank account number');
      await ctx.caption('The tradie changed their bank number, so the payout is held from batches until staff check it');
      await row.getByText(HELD_NOTE).waitFor({ state: 'visible', timeout: 5_000 });
      await ctx.beat(2);
    });

    await ctx.scene('application_link', async () => {
      await ctx.caption('Admin: the note links straight to the tradie’s application');
      await ctx.click(payoutRow().getByRole('link', { name: HELD_NOTE }));
      await page.waitForURL(`**/applications/${d.tradieId}`, { timeout: 15_000 });
      await page.getByRole('heading', { name: 'Payout account' }).waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(1);
    });

    await ctx.scene('bank_check', async () => {
      const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Payout account' }) });
      await ctx.caption('Admin: checks the account name against the identity document, then confirms it');
      await card.getByText('Unverified', { exact: true }).first().waitFor({ state: 'visible', timeout: 10_000 });
      // The payout account is reviewed in a modal: Review opens it, "Account
      // name matches" switches to the confirm step, and the same button submits.
      await ctx.click(card.getByRole('button', { name: 'Review', exact: true }));
      const bankDialog = dialog();
      const matches = bankDialog.getByRole('button', { name: 'Account name matches', exact: true });
      await matches.waitFor({ state: 'visible', timeout: 10_000 });
      await ctx.click(matches);
      await ctx.click(matches);
      await page.getByText('Payout account confirmed.').first().waitFor({ state: 'visible', timeout: 15_000 });
      // The modal closes on success; reopen it — the verified account offers "Withdraw check".
      await ctx.click(card.getByRole('button', { name: 'Review', exact: true }));
      await bankDialog.getByRole('button', { name: 'Withdraw check', exact: true }).waitFor({ state: 'visible', timeout: 10_000 });
      // Two "Close" buttons exist (header X and footer); take the footer one.
      await ctx.click(bankDialog.getByRole('button', { name: 'Close', exact: true }).last());
      await ctx.beat(1.5);
      await ctx.caption('Back on the queue, the payout is no longer held');
      await findRow();
      if (await payoutRow().getByText(HELD_NOTE).count()) throw new Error('the held-from-batches note is still shown after the bank check');
      await ctx.beat(2);
    });

    await ctx.scene('process_validation', async () => {
      await ctx.caption('Admin: a payout cannot be marked processed without the bank transfer reference');
      await findRow();
      await ctx.click(payoutRow().getByRole('button', { name: /^process$/i }));
      const confirm = dialog().getByRole('button', { name: /mark as processed/i });
      await confirm.waitFor({ state: 'visible', timeout: 10_000 });
      if (!(await confirm.isDisabled())) throw new Error('"Mark as processed" must be disabled while the reference is empty');
      const reference = dialog().getByLabel(/bank transfer reference/i);
      await ctx.type(reference, '   ');
      if (!(await confirm.isDisabled())) throw new Error('"Mark as processed" must stay disabled for a blank reference');
      await ctx.beat(1.5);
      await ctx.click(dialog().getByRole('button', { name: /cancel/i }));
      await dialog().waitFor({ state: 'hidden', timeout: 10_000 });

      await processJobPayout(ctx, d.jobId);
      await page.getByText(/as processed\. They've been notified\./).first().waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(1);
    });

    await ctx.scene('batches', async () => {
      await visitPage(ctx, '/payouts/batches', 'Payout batches', {
        caption: 'Admin: payout batches — the weekly run groups payouts for one bank file',
        label: 'visit payout batches',
      });
      if (d.batchId) {
        await ctx.caption('Opens the latest batch: it can only be completed once every payout is processed');
        await ctx.goto(`/payouts/batches/${d.batchId}`);
        await page.getByRole('button', { name: /mark batch complete|batch complete/i }).waitFor({ state: 'visible', timeout: 15_000 });
      } else {
        await ctx.caption('No batches yet: the weekly job creates them, nothing here can trigger it');
        await page.getByText('No payout batches yet.', { exact: false }).waitFor({ state: 'visible', timeout: 15_000 });
      }
      await ctx.beat(2);
    });

    await ctx.scene('refund_queue', async () => {
      await visitPage(ctx, '/refunds', 'Refund queue', {
        caption: 'Admin: the refund queue',
        label: 'visit refunds',
      });
      if (d.refundRows === 0) {
        await ctx.caption('Nothing to refund: current jobs never create refund rows (disputes resolve without one)');
        await page.getByText('No pending refunds — all caught up.').waitFor({ state: 'visible', timeout: 15_000 });
        await ctx.beat(2);
        return;
      }
      await ctx.caption('Older refunds: amounts in exact dollars and cents, a reference is required');
      const first = page.locator('table tbody tr').first();
      await first.waitFor({ state: 'visible', timeout: 15_000 });
      for (const a of (await first.locator('.money').allInnerTexts()).map((t) => t.trim())) {
        if (!MONEY.test(a)) throw new Error(`refund amount "${a}" is not shown as $x.xx`);
      }
      await ctx.click(first.getByRole('button', { name: /^process$/i }));
      const submit = dialog().getByRole('button', { name: 'Process refund' });
      await submit.waitFor({ state: 'visible', timeout: 10_000 });
      if (!(await submit.isDisabled())) throw new Error('"Process refund" must be disabled until a transfer reference is entered');
      await ctx.beat(1.5);
      await ctx.click(dialog().getByRole('button', { name: 'Cancel' }));
    });
  } finally {
    // The fabric tradie must never stay held from batches: re-check the account if a scene stopped early.
    // (The original account number is put back by the post-asserts, which hold the tradie's token.)
    try {
      const token = await ctx.apiToken();
      const app = await ctx.apiGet(`/admin/applications/${d.tradieId}`, token);
      if (!app || app.bankAccountVerified !== true) {
        const res = await ctx.apiRequest('POST', `/admin/applications/${d.tradieId}/bank-verification`, token, {
          verified: true,
          note: 'e2e admin_payouts_refunds: restore the payout account check',
        });
        if (res.status !== 204) console.error(`[admin] could not restore the bank check: HTTP ${res.status}`);
      }
    } catch (err) {
      console.error(`[admin] bank check restore failed: ${err}`);
    }
  }
}
