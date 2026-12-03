// Admin scenes for admin_staff_invite (plan 12 U6.4).
// Superadmin finds the invited (inactive) staff account -> the invited email cannot sign in yet -> the invite is
// accepted through the API (no set-password page exists) -> the new staff member signs in -> role limits.
//
// The pre-roll sent the invite by API (there is no invite screen) and read the token from MailHog.
// If any scene fails, this module deactivates the throwaway account (post-asserts do not run then).
import { adminLogin, adminLoginRejected } from './scenes/auth.mjs';

export default async function run(ctx) {
  const d = {
    email: await ctx.waitData('staff_email'),
    password: await ctx.waitData('staff_password'),
    userId: await ctx.waitData('staff_user_id'),
    token: await ctx.waitData('invite_token'),
    activationPath: await ctx.waitData('activation_path'),
    deactivateReason: await ctx.waitData('deactivate_reason'),
  };
  const page = ctx.page;
  const newStaff = { email: d.email, password: d.password };

  try {
    await ctx.goto('/login');
    await adminLogin(ctx, ctx.superadmin, { who: 'Superadmin' });

    await ctx.scene('invite_pending', async () => {
      await ctx.caption('Superadmin: there is no invite screen, so the invite was sent through the API');
      await ctx.goto('/users');
      await ctx.type(page.getByPlaceholder(/search name or email/i), d.email);
      const row = page.locator('table tbody tr', { hasText: d.email }).first();
      await row.waitFor({ state: 'visible', timeout: 15_000 });
      await row.getByText('Staff', { exact: true }).first().waitFor({ state: 'visible', timeout: 5_000 });
      await ctx.caption('The invited account is a Staff account, inactive until the invite is accepted');
      await row.getByText('Inactive', { exact: true }).first().waitFor({ state: 'visible', timeout: 5_000 });
      await ctx.beat(2);
    });

    await ctx.signOut();

    await ctx.scene('signin_before_accept', async () => {
      await adminLoginRejected(ctx, d.email, d.password);
      await ctx.goto('/login');
    });

    await ctx.scene('accept_invite', async () => {
      await ctx.caption(
        `The emailed link points to ${d.activationPath || 'a set-password page'}, which the console does not have`,
      );
      await ctx.beat(2);
      await ctx.caption('So the invite is accepted through the API, with the emailed token and a new password');
      const res = await ctx.apiRequest('POST', '/admin/staff/set-password', null, {
        email: d.email,
        token: d.token,
        newPassword: d.password,
      });
      if (res.status !== 200 || !res.body?.token) {
        throw new Error(`set-password should be 200 with a token, got ${res.status}: ${JSON.stringify(res.body).slice(0, 160)}`);
      }
      await ctx.beat(1);
    });

    await adminLogin(ctx, newStaff, { who: 'New staff member' });

    await ctx.scene('staff_signin', async () => {
      await ctx.caption('New staff member: signed in and on the dashboard');
      if (!/\/dashboard/.test(page.url())) throw new Error(`expected /dashboard after sign-in, at ${page.url()}`);
      await ctx.beat(2);
    });

    await ctx.scene('staff_role_limits', async () => {
      await ctx.caption('Staff can read the quote settings, but only a Superadmin can change them');
      await ctx.goto('/settings');
      const quotes = page.getByRole('region', { name: 'Quotes' });
      const board = quotes.getByLabel('Board window (hours)');
      await board.waitFor({ state: 'visible', timeout: 15_000 });
      const current = Number(await board.inputValue());
      await ctx.glide(board);
      await board.fill(String(current >= 720 ? current - 1 : current + 1));
      await ctx.click(quotes.getByRole('button', { name: 'Save quote settings' }));
      await quotes
        .getByText('Failed to save quote settings. Only a Superadmin can change them.')
        .waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(2);
    });
  } catch (err) {
    // A failed scene skips the post-asserts, so never leave an active throwaway staff account behind.
    try {
      const token = await ctx.apiToken();
      const res = await ctx.apiRequest('POST', `/admin/users/${d.userId}/deactivate`, token, { reason: d.deactivateReason });
      if (res.status >= 300) console.error(`[admin] could not deactivate throwaway staff ${d.email}: HTTP ${res.status}`);
    } catch (cleanupErr) {
      console.error(`[admin] throwaway staff cleanup failed: ${cleanupErr}`);
    }
    throw err;
  }
}
