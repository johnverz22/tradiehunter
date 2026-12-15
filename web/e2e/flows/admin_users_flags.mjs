// Admin scenes for admin_users_flags (plan 12 U6.4).
// Users list -> flagged filter -> user page (flag + eligibility card) -> manual verification on and off ->
// resolve the flag -> deactivate and reactivate with a required note -> public /403 page.
//
// The tradie is a throwaway account from the flow's pre-roll: unverified (so "Verify manually" is offered),
// not eligible (so the card lists reason codes) and reported three times (so the Abuse flag hit its threshold).
import { adminLogin } from './scenes/auth.mjs';
import { visitPage } from './scenes/admin.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const d = {
    prefix: await ctx.waitData('prefix'),
    tradieEmail: await ctx.waitData('tradie_email'),
    tradieId: await ctx.waitData('tradie_id'),
    homeownerEmail: await ctx.waitData('homeowner_email'),
    reasonCode: await ctx.waitData('reason_code'),
    reasonMessage: await ctx.waitData('reason_message'),
    deactivateNote: await ctx.waitData('deactivate_note'),
    reactivateNote: await ctx.waitData('reactivate_note'),
    overrideReason: await ctx.waitData('override_reason'),
    revokeReason: await ctx.waitData('revoke_reason'),
  };

  const page = ctx.page;
  const row = (email) => page.locator('table tbody tr', { hasText: email });
  const flagsCard = page.locator('section.card', { has: page.getByRole('heading', { name: 'Account flags' }) });
  const abuseRow = flagsCard.locator('tr', { hasText: 'Abuse' });
  const dialog = page.getByRole('dialog');

  await ctx.scene('users_list', async () => {
    await ctx.caption('Admin: finds the two new accounts in Users');
    await ctx.goto('/users');
    await ctx.type(page.getByPlaceholder(/search name or email/i), d.prefix);
    await row(d.tradieEmail).first().waitFor({ state: 'visible', timeout: 15_000 });
    await row(d.homeownerEmail).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });

  await ctx.scene('flagged_filter', async () => {
    await ctx.caption('Admin: "Flagged accounts only" keeps the reported tradie and drops the clean homeowner');
    await ctx.click(page.getByLabel('Flagged accounts only'));
    await row(d.homeownerEmail).first().waitFor({ state: 'detached', timeout: 15_000 });
    await row(d.tradieEmail).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
    await ctx.click(row(d.tradieEmail).first());
    await page.waitForURL(new RegExp(`/users/${d.tradieId}$`), { timeout: 15_000 });
  });

  await ctx.scene('user_detail', async () => {
    await ctx.caption('Admin: the Abuse flag shows three reports, the card says why this tradie is not offered');
    await abuseRow.first().waitFor({ state: 'visible', timeout: 15_000 });
    const flag = await abuseRow.first().innerText();
    if (!/ThresholdHit/.test(flag) || !/\b3\b/.test(flag)) {
      throw new Error(`Abuse flag row should read counter 3 and ThresholdHit, got: ${flag}`);
    }
    const card = page.locator('section.card', { has: page.getByRole('heading', { name: 'Job suggestions' }) });
    await card.waitFor({ state: 'visible', timeout: 10_000 });
    await card.getByText(/Not suggested to homeowners right now/i).waitFor({ state: 'visible', timeout: 10_000 });
    // The card shows a human label plus the server's message, not the raw code.
    await card.getByText(d.reasonMessage).first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
  });

  await ctx.scene('verify_override', async () => {
    await ctx.caption('Admin: verifies the tradie by hand — a reason is required');
    await ctx.click(page.getByRole('button', { name: 'Verify manually', exact: true }).first());
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    const confirm = dialog.getByRole('button', { name: 'Verify manually', exact: true });
    if (!(await confirm.isDisabled())) throw new Error('Verify manually must stay disabled until a reason is typed');
    await ctx.type(dialog.locator('textarea'), d.overrideReason);
    await ctx.click(confirm);
    await page.getByText(/Verified by hand/i).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);

    await ctx.caption('Admin: removes the manual verification — also with a reason');
    await ctx.click(page.getByRole('button', { name: 'Remove manual verification' }).first());
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.type(dialog.locator('textarea'), d.revokeReason);
    await ctx.click(dialog.getByRole('button', { name: 'Remove verification' }));
    await page.getByRole('button', { name: 'Verify manually', exact: true }).first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });

  await ctx.scene('resolve_flags', async () => {
    await ctx.caption('Admin: resolves the flag after review');
    await ctx.click(page.getByRole('button', { name: 'Resolve Flags' }).first());
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(dialog.getByRole('button', { name: 'Resolve Flags' }));
    await abuseRow.first().getByText('Resolved').waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });

  await ctx.scene('deactivate', async () => {
    await ctx.caption('Admin: deactivates the account — a note is required and stays out of the email');
    await ctx.click(page.getByRole('button', { name: 'Deactivate', exact: true }).first());
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    const confirm = dialog.getByRole('button', { name: 'Deactivate', exact: true });
    if (!(await confirm.isDisabled())) throw new Error('Deactivate must stay disabled until a note is typed');
    await ctx.type(dialog.locator('textarea'), d.deactivateNote);
    await ctx.click(confirm);
    await page.getByText('Account deactivated').first().waitFor({ state: 'visible', timeout: 15_000 });
    await page.getByText(d.deactivateNote).first().waitFor({ state: 'visible', timeout: 10_000 });
    // A deactivated account is no longer offered. `account_not_active` also covers "not verified", so wait for
    // the deactivation wording itself.
    await page.getByText('Account is deactivated.').first().waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });

  await ctx.scene('reactivate', async () => {
    await ctx.caption('Admin: reactivates the account with a note');
    await ctx.click(page.getByRole('button', { name: 'Reactivate', exact: true }).first());
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.type(dialog.locator('textarea'), d.reactivateNote);
    await ctx.click(dialog.getByRole('button', { name: 'Reactivate', exact: true }));
    await page.getByText('Previously deactivated, then reactivated').first().waitFor({ state: 'visible', timeout: 15_000 });
    await page.getByText(d.reactivateNote).first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
  });

  await ctx.scene('rbac_403', async () => {
    await ctx.caption('Admin: the access-denied page people without admin access land on');
    await visitPage(ctx, '/403', 'Access denied', { label: 'visit /403' });
    await page.getByText(/Admin access is required/i).first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
  });
}
