import { sleep } from '../_lib.mjs';

export async function viewJobDetail(ctx, jobId) {
  await ctx.scene('job', async () => {
    await ctx.caption('Admin: completed job — timeline and details');
    await ctx.goto(`/jobs/${jobId}`);
    await ctx.beat(2);
  });
}

/**
 * Job progress stepper on the admin job page shows the expected active step.
 * Absorbs the "active step per status" tests of job-progress.spec.ts (plan 12 U7.1).
 * `expected` is the active step's exact text, e.g. "Done" for a Completed job.
 */
export async function assertJobStepper(ctx, jobId, expected) {
  await ctx.scene('stepper', async () => {
    await ctx.caption(`Admin: job progress stepper shows “${expected}”`);
    await ctx.goto(`/jobs/${jobId}`);
    const stepper = ctx.page.getByRole('list', { name: 'Job progress' });
    await stepper.waitFor({ state: 'visible', timeout: 10_000 });
    const active = stepper.locator('[aria-current="step"]');
    await active.waitFor({ state: 'visible', timeout: 10_000 });
    const text = ((await active.textContent()) ?? '').trim();
    if (text !== expected) {
      throw new Error(`job ${jobId}: active step is "${text}", expected "${expected}"`);
    }
    await ctx.beat(2);
  });
}

export async function processJobPayout(ctx, jobId) {
  await ctx.scene('payout', async () => {
    await ctx.caption('Admin: processes the tradie payout');
    const token = await ctx.apiToken();
    let item;
    for (let i = 0; i < 10 && !item; i++) {
      const q = await ctx.apiGet('/admin/payouts/pending?pageSize=100', token);
      item = (q?.items ?? q?.data ?? []).find((p) => p.jobId === jobId);
      if (!item) await sleep(1500);
    }
    await ctx.goto('/payouts');
    if (!item) {
      throw new Error(`no payout row found for job ${jobId}`);
    }
    // The queue is paged oldest-first (20/page) and mixes Scheduled rows in, so
    // accumulated payouts can push a fresh row onto a later page.
    const row = ctx.page.locator('table tbody tr', { hasText: item.jobReferenceCode ?? item.jobTitle });
    const btn = row.first().getByRole('button', { name: /^process$/i });
    const next = ctx.page.getByRole('button', { name: /next page/i });
    for (let i = 0; i < 10; i++) {
      if (await btn.first().waitFor({ state: 'visible', timeout: 3_000 }).then(() => true).catch(() => false)) break;
      if (!(await next.isEnabled().catch(() => false))) break;
      await ctx.click(next);
      await ctx.beat();
    }
    await btn.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(btn);
    const dialog = ctx.page.getByRole('dialog');
    const reference = dialog.getByLabel(/bank transfer reference/i).or(dialog.getByPlaceholder(/FP-2026/i));
    await ctx.type(reference.first(), `DEMO-${Date.now().toString().slice(-6)}`);
    await ctx.click(dialog.getByRole('button', { name: /mark as processed/i }));
    await ctx.beat(2);
  });
}

export async function resolveDisputeNoAction(ctx, disputeJob) {
  await ctx.scene('dispute', async () => {
    await ctx.caption('Admin: reviews and resolves the homeowner’s dispute');
    await ctx.goto('/disputes');
    await ctx.goto(`/disputes/${disputeJob}`);
    await ctx.beat(2);
    await ctx.page.mouse.wheel(0, 700);
    await ctx.beat();
    await ctx.click(ctx.page.getByRole('button', { name: /no action/i }));
    await ctx.click(ctx.page.getByRole('dialog').getByRole('button', { name: /no action/i }));
    await ctx.beat(2);
  });
}

export async function viewAuditAndSettings(ctx) {
  await ctx.scene('audit', async () => {
    await ctx.caption('Admin: audit log and settings — everything above is recorded');
    await ctx.goto('/audit-logs');
    await ctx.goto('/settings');
    await ctx.goto('/dashboard');
    await ctx.beat(2);
  });
}
