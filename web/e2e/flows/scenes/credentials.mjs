export async function reviewDemoCredentials(ctx) {
  await ctx.scene('credentials', async () => {
    await ctx.caption('Admin: reviews tradie credentials — approve one, reject one');
    await ctx.goto('/credentials');
    const cert = ctx.page.locator('table tbody tr', { hasText: /demo-tour-certification/ });
    const insurance = ctx.page.locator('table tbody tr', { hasText: /demo-tour-insurance/ });
    await cert.first().waitFor({ state: 'visible', timeout: 10_000 });
    await ctx.click(cert.first().getByRole('button', { name: /approve/i }));
    await ctx.click(ctx.page.getByRole('dialog').getByRole('button', { name: /approve/i }));
    await ctx.beat(1.5);
    if ((await insurance.count()) > 0) {
      await ctx.click(insurance.first().getByRole('button', { name: /reject/i }));
      const dialog = ctx.page.getByRole('dialog');
      await ctx.type(dialog.getByRole('textbox').first(), 'Document is blurry — please re-upload a clear copy.');
      await ctx.click(dialog.getByRole('button', { name: /reject/i }));
      await ctx.beat(1.5);
    }
  });
}
