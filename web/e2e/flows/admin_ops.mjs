// Admin scenes for admin_ops (plan 12 U6.4).
// Sign-in guard -> wrong credentials -> staff see the Quotes card but cannot save -> superadmin changes the
// windows (and meets the range limits) -> overdue payments -> audit log with the before/after diff.
//
// Quote windows are a global setting: the superadmin scene always puts the originals back, even on failure.
import { adminLogin, adminLoginRejected } from './scenes/auth.mjs';
import { visitPage } from './scenes/admin.mjs';

export default async function run(ctx) {
  const d = {
    origBoard: Number(await ctx.waitData('orig_board')),
    origValidity: Number(await ctx.waitData('orig_validity')),
    newBoard: Number(await ctx.waitData('new_board')),
    newValidity: Number(await ctx.waitData('new_validity')),
    staffBoard: Number(await ctx.waitData('staff_board')),
    wrongPassword: await ctx.waitData('wrong_password'),
    auditAction: await ctx.waitData('audit_action'),
  };

  const page = ctx.page;
  const quotes = () => page.getByRole('region', { name: 'Quotes' });
  const board = () => quotes().getByLabel('Board window (hours)');
  const validity = () => quotes().getByLabel('Quote validity (hours)');
  const save = () => quotes().getByRole('button', { name: 'Save quote settings' });

  /** Replace a number field's value the way a person would: glide to it, select, type. */
  const setField = async (locator, value) => {
    await ctx.glide(locator);
    await locator.fill(String(value));
    await ctx.beat(0.4);
  };

  const openQuotes = async () => {
    await ctx.goto('/settings?tab=quotes');
    await quotes().waitFor({ state: 'visible', timeout: 15_000 });
    await board().waitFor({ state: 'visible', timeout: 15_000 });
  };

  await ctx.scene('login_guard', async () => {
    await ctx.caption('Admin: without a session the console sends you to sign in');
    await ctx.goto('/dashboard');
    await page.waitForURL('**/login', { timeout: 15_000 });
    await page.getByRole('button', { name: 'Sign In' }).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
  });

  await ctx.scene('login_rejected', async () => {
    await adminLoginRejected(ctx, ctx.staff.email, d.wrongPassword);
    await ctx.goto('/login'); // a fresh form for the real sign-in
  });

  await adminLogin(ctx, ctx.staff, { who: 'Staff' });

  await ctx.scene('quote_settings_staff', async () => {
    await ctx.caption('Staff: the Quotes card is visible, but only a Superadmin can change it');
    await openQuotes();
    if ((await board().inputValue()) !== String(d.origBoard)) {
      throw new Error(`Quotes card shows ${await board().inputValue()} for the board window, API says ${d.origBoard}`);
    }
    if ((await validity().inputValue()) !== String(d.origValidity)) {
      throw new Error(`Quotes card shows ${await validity().inputValue()} for validity, API says ${d.origValidity}`);
    }
    if (!(await save().isDisabled())) throw new Error('Save must stay disabled until a value changes');
    await setField(board(), d.staffBoard);
    await ctx.click(save());
    await quotes()
      .getByText('Failed to save quote settings. Only a Superadmin can change them.')
      .waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
  });

  await ctx.signOut();

  await adminLogin(ctx, ctx.superadmin, { who: 'Superadmin' });

  try {
    await ctx.scene('quote_settings_superadmin', async () => {
      await ctx.caption('Superadmin: changes how long open projects take quotes, and how long a quote stays valid');
      await openQuotes();
      await setField(board(), d.newBoard);
      await setField(validity(), d.newValidity);
      await ctx.click(save());
      await quotes().getByText('Quote settings saved.').waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(2);

      await ctx.caption('The new windows are kept after a reload');
      await openQuotes();
      if ((await board().inputValue()) !== String(d.newBoard) || (await validity().inputValue()) !== String(d.newValidity)) {
        throw new Error(
          `after reload the card shows ${await board().inputValue()}/${await validity().inputValue()}, expected ${d.newBoard}/${d.newValidity}`,
        );
      }
      await ctx.beat(1);

      await ctx.caption('The form stops values outside 1 to 720 hours');
      let invalidPuts = 0;
      const countPut = (req) => {
        if (req.method() === 'PUT' && req.url().includes('/admin/settings/quotes')) invalidPuts += 1;
      };
      page.on('request', countPut);
      await setField(board(), 0);
      await ctx.click(save());
      await quotes().getByText('Minimum 1 hour').waitFor({ state: 'visible', timeout: 10_000 });
      await ctx.beat(1);
      await setField(board(), 721);
      await ctx.click(save());
      await quotes().getByText('Maximum 720 hours (30 days)').waitFor({ state: 'visible', timeout: 10_000 });
      page.off('request', countPut);
      if (invalidPuts !== 0) throw new Error(`the form sent ${invalidPuts} save request(s) for out-of-range values`);
      await ctx.beat(2);

      await ctx.caption('Superadmin: puts the original windows back');
      await setField(board(), d.origBoard);
      await setField(validity(), d.origValidity);
      await ctx.click(save());
      await quotes().getByText('Quote settings saved.').waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(2);
    });
  } finally {
    // Global setting: never leave the changed windows behind, whatever the scene did.
    const token = await ctx.apiToken(ctx.superadmin.email, ctx.superadmin.password);
    const now = await ctx.apiGet('/admin/settings/quotes', token);
    if (now && (now.boardWindowHours !== d.origBoard || now.validityHours !== d.origValidity)) {
      const res = await ctx.apiRequest('PUT', '/admin/settings/quotes', token, {
        boardWindowHours: d.origBoard,
        validityHours: d.origValidity,
      });
      if (res.status !== 200) console.error(`[admin] could not restore quote windows: HTTP ${res.status}`);
    }
  }

  await ctx.scene('overdue_payments', async () => {
    await visitPage(ctx, '/payments/overdue', /overdue payments/i, {
      caption: 'Admin: overdue payments — homeowners who have not paid an approved job',
      label: 'visit overdue payments',
    });
    await ctx.caption('The payment queue links to the overdue view');
    await ctx.goto('/payments');
    await ctx.click(page.getByRole('link', { name: /overdue payments/i }).first());
    await page.waitForURL('**/payments/overdue', { timeout: 10_000 });
    await page.getByRole('heading', { name: /overdue payments/i }).first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
  });

  await ctx.scene('audit_log', async () => {
    await ctx.caption('Admin: the audit log records the change — who, when, before and after');
    await ctx.goto('/audit-logs');
    await ctx.type(page.getByLabel('Filter by action'), d.auditAction);
    const row = page.locator('table tbody tr', { hasText: d.auditAction }).first();
    await row.waitFor({ state: 'visible', timeout: 15_000 });
    await ctx.beat(2);
    await ctx.click(row.getByRole('button', { name: /view diff/i }));
    const dialog = page.getByRole('dialog');
    await dialog.waitFor({ state: 'visible', timeout: 10_000 });
    await dialog.getByRole('heading', { name: 'Before' }).waitFor({ state: 'visible', timeout: 10_000 });
    const text = await dialog.innerText();
    if (!text.includes(String(d.newBoard)) && !text.includes(String(d.origBoard))) {
      throw new Error(`audit diff shows neither the old nor the new board window: ${text.slice(0, 200)}`);
    }
    await ctx.beat(3);
    await page.keyboard.press('Escape');
  });
}
