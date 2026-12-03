// Entry point for admin scenes in unified E2E flows (plan 12 U2.5).
// Invoked by scripts/e2e/run.py with FLOW=<flow_id>.

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

import { createAdminContext } from './_lib.mjs';

const flowId = process.env.FLOW ?? '';
if (!flowId || !/^[a-z0-9_]+$/i.test(flowId)) {
  console.error(`web flow runner: invalid or missing FLOW=${JSON.stringify(flowId)}`);
  process.exit(2);
}

const here = path.dirname(fileURLToPath(import.meta.url));
const flowFile = path.join(here, `${flowId}.mjs`);
if (!fs.existsSync(flowFile)) {
  console.error(`web flow runner: no admin flow module at ${flowFile}`);
  process.exit(2);
}

const mod = await import(pathToFileURL(flowFile).href);
if (typeof mod.default !== 'function') {
  console.error(`web flow runner: ${flowFile} must export a default async function(ctx)`);
  process.exit(2);
}

const ctx = await createAdminContext();
try {
  await ctx.page.goto(`${ctx.WEB}/login`);
  await ctx.signal('admin_ready');
  await ctx.waitSignal('go');

  await mod.default(ctx);

  await ctx.signal('admin_done');
  console.log('__DEMO_DONE__ admin');
} finally {
  await ctx.close();
}
