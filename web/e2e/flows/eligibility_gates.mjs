// Admin scenes for eligibility_gates (plan 12 U5.7).
// Enables insurance requirement on the target service in /settings, then
// inspects the ineligible tradie's Suggestion eligibility card on /users/:id.
import { adminLogin } from './scenes/auth.mjs';

export default async function run(ctx) {
  await adminLogin(ctx);

  const svcName = await ctx.waitData('service_name');
  const tradie1Id = await ctx.waitData('tradie1_id');

  await ctx.scene('service_requirements', async () => {
    await ctx.caption(`Admin: enables insurance requirement on ${svcName}`);
    await ctx.goto('/settings');
    await ctx.page.locator('#service-requirements-title').waitFor({ state: 'visible', timeout: 10_000 });

    const saveBtn = ctx.page.getByRole('button', { name: `Save ${svcName}` });
    const row = saveBtn.locator('xpath=ancestor::div[contains(@class,"stack") or @class][1]');
    const insCheckbox = row.getByLabel(/Needs insurance/i);
    if (!(await insCheckbox.isChecked())) {
      await insCheckbox.check();
      await ctx.click(saveBtn);
      await ctx.beat(1.5);
    }
    await ctx.signal('requirements_saved');
  });

  await ctx.scene('eligibility_card', async () => {
    await ctx.caption('Admin: inspects ineligible tradie eligibility card');
    await ctx.goto(`/users/${tradie1Id}`);
    // The card is titled "Job suggestions" (UserProfileSections EligibilityCard);
    // the ineligible tradie must show the reason list, not the eligible line.
    await ctx.page.getByText(/Job suggestions/i).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.page.getByText(/Not suggested to homeowners/i).waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.beat(2);
    await ctx.signal('eligibility_checked');
  });
}
