export async function adminLogin(ctx) {
  await ctx.scene('login', async () => {
    await ctx.caption('Admin: signs in to the web console');
    await ctx.type(ctx.page.getByLabel('Email Address'), ctx.staff.email);
    await ctx.type(ctx.page.getByLabel('Password', { exact: true }), ctx.staff.password);
    await ctx.click(ctx.page.getByRole('button', { name: 'Sign In' }));
    await ctx.page.waitForURL('**/dashboard', { timeout: 15_000 });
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
