// Shared browser, signal-server, and scene helpers for web/e2e/flows/ (plan 12 U2.5).
//
// Unlike the legacy admin_pov.mjs, `scene(label, fn)` FAILS the flow on error
// unless `{ fallbackReason: '...' }` is explicitly declared.

import fs from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { requireEnv } from '../fixtures/env.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const webRequire = createRequire(path.resolve(here, '../../package.json'));
const { chromium } = webRequire('@playwright/test');

const OVERLAY = `
(() => {
  const mount = () => {
    if (document.getElementById('__demo_cursor')) return;
    const c = document.createElement('div');
    c.id = '__demo_cursor';
    c.style.cssText = 'position:fixed;z-index:2147483647;width:22px;height:22px;border-radius:50%;' +
      'background:rgba(255,160,0,.55);border:2px solid #ff9f00;pointer-events:none;left:-40px;top:-40px;' +
      'transform:translate(-50%,-50%);transition:left .05s linear,top .05s linear;';
    const cap = document.createElement('div');
    cap.id = '__demo_caption';
    cap.style.cssText = 'position:fixed;z-index:2147483647;left:50%;bottom:22px;transform:translateX(-50%);' +
      'background:rgba(15,23,42,.92);color:#fff;font:600 16px system-ui;padding:10px 20px;border-radius:999px;' +
      'pointer-events:none;display:none;box-shadow:0 6px 24px rgba(0,0,0,.35);';
    document.documentElement.append(c, cap);
    addEventListener('mousemove', (e) => { c.style.left = e.clientX + 'px'; c.style.top = e.clientY + 'px'; }, true);
    addEventListener('mousedown', () => { c.style.transform = 'translate(-50%,-50%) scale(.7)'; }, true);
    addEventListener('mouseup', () => { c.style.transform = 'translate(-50%,-50%)'; }, true);
  };
  if (document.documentElement) mount(); else addEventListener('DOMContentLoaded', mount);
  window.__demoCaption = (t) => { mount(); const cap = document.getElementById('__demo_caption');
    cap.textContent = t; cap.style.display = t ? 'block' : 'none'; };
})();`;

export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export async function createAdminContext() {
  const CTL = process.env.DEMO_CTL ?? 'http://127.0.0.1:5099';
  const WEB = process.env.DEMO_WEB_URL ?? 'http://localhost:8090';
  const API = process.env.DEMO_API_URL ?? 'http://localhost:5000/api';
  const PACE = Number(process.env.DEMO_PACE ?? 3) * 1000;
  const MANIFEST_PATH = process.env.E2E_MANIFEST;
  if (!MANIFEST_PATH || !fs.existsSync(MANIFEST_PATH)) {
    throw new Error('admin flow: E2E_MANIFEST is not set or the file is missing');
  }

  const readManifest = () => JSON.parse(fs.readFileSync(MANIFEST_PATH, 'utf8'));
  const staff = readManifest().personas?.find((p) => p.role === 'staff');
  if (!staff) {
    throw new Error('admin flow: manifest has no staff persona (provision with --staff 1)');
  }

  // Superadmin for scenes that staff may not do (quote-settings write, staff invite). Read when a
  // flow first uses it; run.py passes the same values as scripts/e2e. Staff stays the default login.
  const superadmin = {
    get email() {
      return requireEnv('FIXO_ADMIN_EMAIL');
    },
    get password() {
      return requireEnv('FIXO_ADMIN_PASSWORD');
    },
  };

  const win = (process.env.DEMO_WINDOW ?? '1280x860+0+0').match(/(\d+)x(\d+)\+(\d+)\+(\d+)/);
  const [W, H, X, Y] = win ? win.slice(1).map(Number) : [1280, 860, 0, 0];

  const browser = await chromium.launch({
    headless: false,
    args: [`--window-size=${W},${H}`, `--window-position=${X},${Y}`],
  });
  const context = await browser.newContext({ viewport: null });
  await context.addInitScript(OVERLAY);
  const page = await context.newPage();

  const beat = (m = 1) => sleep(PACE * m);

  async function ctl(method, p, body) {
    const res = await fetch(`${CTL}${p}`, {
      method,
      headers: { 'content-type': 'application/json' },
      body: body ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(10_000),
    });
    return res.json().catch(() => ({}));
  }

  const signal = (n) => ctl('POST', `/signal/${n}`);
  const note = (message) => ctl('POST', '/note', { actor: 'admin', message });

  async function waitSignal(name, timeoutMs = 15 * 60_000) {
    const end = Date.now() + timeoutMs;
    while (Date.now() < end) {
      if ((await ctl('GET', '/state')).signals?.[name]) return;
      await sleep(500);
    }
    throw new Error(`timed out waiting for demo signal "${name}"`);
  }

  async function waitData(key, timeoutMs = 15 * 60_000) {
    const end = Date.now() + timeoutMs;
    while (Date.now() < end) {
      const v = (await ctl('GET', '/state')).data?.[key];
      if (v != null) return v;
      await sleep(500);
    }
    throw new Error(`timed out waiting for demo data "${key}"`);
  }

  async function apiToken(email = staff.email, password = staff.password) {
    const res = await fetch(`${API}/auth/login`, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ email, password }),
      signal: AbortSignal.timeout(10_000),
    });
    return (await res.json()).token;
  }

  async function apiGet(p, token) {
    const res = await fetch(`${API}${p}`, {
      headers: { authorization: `Bearer ${token}` },
      signal: AbortSignal.timeout(10_000),
    });
    return res.ok ? res.json() : null;
  }

  /** Any API call as `token`. Never throws on HTTP errors: returns { status, body } so a flow can assert a 403/400. */
  async function apiRequest(method, p, token, body) {
    const res = await fetch(`${API}${p}`, {
      method,
      headers: {
        ...(token ? { authorization: `Bearer ${token}` } : {}),
        ...(body !== undefined ? { 'content-type': 'application/json' } : {}),
      },
      body: body !== undefined ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(10_000),
    });
    const text = await res.text();
    let parsed = null;
    try { parsed = text ? JSON.parse(text) : null; } catch { parsed = text; }
    return { status: res.status, body: parsed };
  }

  /** Drop the admin session (AdminCookie) and land on /login, so the next scene can sign in as someone else. */
  async function signOut() {
    await context.clearCookies();
    await page.goto(`${WEB}/login`);
    await page.evaluate(() => { try { localStorage.clear(); sessionStorage.clear(); } catch { /* none */ } }).catch(() => {});
    await page.goto(`${WEB}/login`);
    await page.waitForLoadState('networkidle').catch(() => {});
  }

  function assertManifestJob(id, what) {
    const jobs = readManifest().jobs ?? [];
    const hit = jobs.find((j) => Number(j.id) === Number(id));
    if (!hit) {
      throw new Error(`${what} job ${id} is not in manifest (${jobs.map((j) => j.id).join(', ') || 'none'})`);
    }
    return hit;
  }

  async function caption(text) {
    console.log(`__DEMO_STEP__ admin | ${text}`);
    await ctl('POST', '/step', { actor: 'admin', title: text });
    await page.evaluate((t) => window.__demoCaption?.(t), text).catch(() => {});
  }

  async function glide(locator) {
    await locator.scrollIntoViewIfNeeded();
    const box = await locator.boundingBox();
    if (box) await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 25 });
    await sleep(350);
  }

  async function click(locator) {
    await glide(locator);
    await locator.click();
    await beat(0.5);
  }

  async function type(locator, text) {
    await glide(locator);
    await locator.click();
    await locator.pressSequentially(text, { delay: 70 });
    await beat(0.4);
  }

  async function goto(p) {
    await page.goto(`${WEB}${p}`);
    await page.waitForLoadState('networkidle').catch(() => {});
    await beat();
  }

  /**
   * Run a UI scene. By default, a failed scene FAILS the flow (plan 12 U2.5).
   * Pass `{ fallbackReason: '...' }` only for declared, documented fallbacks.
   */
  async function scene(label, fn, { fallbackReason } = {}) {
    try {
      await fn();
    } catch (err) {
      const msg = String(err?.message ?? err).split('\n')[0];
      if (fallbackReason) {
        console.error(`[admin] scene "${label}" failed (declared fallback: ${fallbackReason}): ${msg}`);
        await note(`scene "${label}" failed (${fallbackReason}): ${msg}`);
        return;
      }
      console.error(`[admin] scene "${label}" failed: ${msg}`);
      throw err;
    }
  }

  async function close() {
    await page.evaluate(() => window.__demoCaption?.('')).catch(() => {});
    await sleep(1500);
    await browser.close();
  }

  return {
    WEB,
    API,
    staff,
    superadmin,
    page,
    context,
    browser,
    readManifest,
    assertManifestJob,
    beat,
    ctl,
    signal,
    note,
    waitSignal,
    waitData,
    apiToken,
    apiGet,
    apiRequest,
    signOut,
    caption,
    glide,
    click,
    type,
    goto,
    scene,
    close,
  };
}
