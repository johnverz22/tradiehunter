export const IDLE_LIMIT_MS = 15 * 60_000;

/** Shared by all tabs, so working in one keeps the others signed in. */
const KEY = 'tradiehunter-admin-last-activity';

/** Records that a person did something. Background requests never call this. */
export function markActivity(now = Date.now()): void {
  localStorage.setItem(KEY, String(now));
}

/** False when nothing has been recorded yet. */
export function isIdle(now = Date.now()): boolean {
  const last = Number(localStorage.getItem(KEY));
  return last > 0 && now - last >= IDLE_LIMIT_MS;
}
