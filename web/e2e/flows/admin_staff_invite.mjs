// Admin scenes for admin_staff_invite (plan 12 U6.4, U6.7 T8.2).
// Superadmin finds the invited (inactive) staff account -> the invited email cannot sign in yet and is told the
// invite is pending -> the invite is accepted on the /staff/activate page the email links to -> the new staff
// member signs in -> role limits.
//
// The pre-roll sent the invite by API (there is no invite screen) and read the token from MailHog.
// If any scene fails, this module deactivates the throwaway account (post-asserts do not run then).
import { adminLogin, adminLoginRejected } from './scenes/auth.mjs';

const PENDING_INVITE = /This invite hasn't been accepted yet\. Use the link in your invite email\./;
const ACTIVATE_PATH = '/staff/activate';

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
      await ctx.caption('Superadmin: the invite was sent through the API (there is no invite screen)');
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
      await adminLoginRejected(ctx, d.email, d.password, {
        alertText: PENDING_INVITE,
        caption: 'The invited email cannot sign in yet, and the console says the invite is still pending',
      });
      await ctx.goto('/login');
    });

    await ctx.scene('accept_invite', async () => {
      // The path comes from the emailed link, so a wrong link in the email fails here rather than being papered over.
      if (d.activationPath !== ACTIVATE_PATH) {
        throw new Error(`the invite email should link to ${ACTIVATE_PATH}, it links to ${d.activationPath || '(no link)'}`);
      }
      await ctx.caption(`New staff member: opens the link from the invite email (${d.activationPath})`);
      await ctx.goto(`${d.activationPath}?token=${encodeURIComponent(d.token)}`);
      await page.getByRole('heading', { name: 'Activate your account' }).waitFor({ state: 'visible', timeout: 15_000 });

      const confirm = page.getByLabel('Confirm password');
      await ctx.type(page.getByLabel('Email Address'), d.email);
      await ctx.type(page.getByLabel('New password', { exact: true }), d.password);

      await ctx.caption('A confirmation that does not match is refused before anything is sent');
      await ctx.type(confirm, `${d.password}x`);
      await ctx.click(page.getByRole('button', { name: 'Activate account' }));
      await page.getByText('Passwords do not match').waitFor({ state: 'visible', timeout: 5_000 });
      await ctx.beat(1);

      await ctx.caption('With the matching password the account is activated');
      await confirm.fill('');
      await ctx.type(confirm, d.password);
      await ctx.click(page.getByRole('button', { name: 'Activate account' }));
      await page.getByRole('heading', { name: 'Account activated' }).waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.beat(2);

      await ctx.click(page.getByRole('link', { name: 'Go to sign in' }));
      await page.waitForURL('**/login', { timeout: 10_000 });
    });

    await adminLogin(ctx, newStaff, { who: 'New staff member' });

    await ctx.scene('staff_signin', async () => {
      await ctx.caption('New staff member: signed in and on the dashboard');
      if (!/\/dashboard/.test(page.url())) throw new Error(`expected /dashboard after sign-in, at ${page.url()}`);
      await ctx.beat(2);
    });

    await ctx.scene('staff_role_limits', async () => {
      await ctx.caption('Staff can read the quote settings, but only a Superadmin can change them');
      await ctx.goto('/settings?tab=quotes');
      const quotes = page.getByRole('region', { name: 'Quotes' });
      const board = quotes.getByLabel('Board window (hours)');
      await board.waitFor({ state: 'visible', timeout: 15_000 });
      await quotes
        .getByText('Only a Superadmin can change quote settings.')
        .waitFor({ state: 'visible', timeout: 15_000 });
      await ctx.glide(board);
      if (await board.isEditable()) throw new Error('Staff must not be able to edit the board window');
      if ((await quotes.getByRole('button', { name: 'Save quote settings' }).count()) !== 0) {
        throw new Error('Staff must not be offered a Save button');
      }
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
