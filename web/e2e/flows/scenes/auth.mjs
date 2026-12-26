// Admin sign-in scenes shared by the web flows.
// `creds` defaults to the manifest staff persona; pass ctx.superadmin for superadmin-only scenes.
// Each login assumes the browser is on /login (the runner opens it; ctx.signOut() returns there).

import { lastStaffMailId, waitForStaffCode } from '../../fixtures/staffCode.mjs';

export async function adminLogin(ctx, creds = ctx.staff, { who = 'Admin' } = {}) {
  await ctx.scene('login', async () => {
    await ctx.caption(`${who}: signs in to the web console`);
    await ctx.type(ctx.page.getByLabel('Email Address'), creds.email);
    await ctx.type(ctx.page.getByLabel('Password', { exact: true }), creds.password);
    const before = await lastStaffMailId(creds.email);
    await ctx.click(ctx.page.getByRole('button', { name: 'Sign In' }));
    await ctx.caption(`${who}: enters the code that was emailed`);
    await ctx.type(ctx.page.getByLabel('Sign-in code'), await waitForStaffCode(creds.email, before));
    await ctx.click(ctx.page.getByRole('button', { name: 'Verify code' }));
    await ctx.page.waitForURL('**/dashboard', { timeout: 15_000 });
    await ctx.beat(2);
  });
}

/**
 * Wrong credentials: the form shows an alert and stays on /login.
 * Pass `alertText` (a RegExp) and `caption` to also assert what the alert says.
 */
export async function adminLoginRejected(ctx, email, password, { alertText, caption } = {}) {
  await ctx.scene('login_rejected', async () => {
    await ctx.caption(caption ?? 'Admin: wrong credentials are refused');
    await ctx.type(ctx.page.getByLabel('Email Address'), email);
    await ctx.type(ctx.page.getByLabel('Password', { exact: true }), password);
    await ctx.click(ctx.page.getByRole('button', { name: 'Sign In' }));
    const alert = ctx.page.getByRole('alert');
    await alert.waitFor({ state: 'visible', timeout: 10_000 });
    if (alertText) {
      const shown = (await alert.first().innerText()).trim();
      if (!alertText.test(shown)) throw new Error(`sign-in alert should match ${alertText}, shows: ${shown.slice(0, 160)}`);
    }
    if (!/\/login/.test(ctx.page.url())) throw new Error(`expected to stay on /login, at ${ctx.page.url()}`);
    await ctx.beat(2);
  });
}

export async function adminOverview(ctx) {
  await ctx.scene('overview', async () => {
    await ctx.caption('Admin: platform overview — users and jobs');
    await ctx.goto('/users');
    await ctx.goto('/jobs');
    await ctx.goto('/dashboard');
  });
}
