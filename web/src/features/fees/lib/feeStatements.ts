export type DueBand = 'settled' | 'overdue' | 'soon' | 'ok';

const DAY_MS = 86_400_000;

/** Where a statement stands against its due date: past due and unpaid, due within 24 h, or fine. */
export function dueBand(
  s: { status: string; dueAtUtc: string; balance: number },
  now: number = Date.now(),
): DueBand {
  if (s.status === 'Settled' || s.balance <= 0) return 'settled';
  const due = new Date(s.dueAtUtc).getTime();
  if (Number.isNaN(due)) return 'ok';
  if (due < now) return 'overdue';
  return due - now <= DAY_MS ? 'soon' : 'ok';
}

export const MAX_RECEIVED = 1_000_000;

/** The amount staff saw arrive: dollars and cents, above zero, as the API requires. */
export function parseAmountReceived(raw: string): { value?: number; error?: string } {
  const text = raw.trim().replace(/^\$/, '').replace(/,/g, '');
  if (!text) return { error: 'Enter the amount received.' };
  if (!/^\d+(\.\d{1,2})?$/.test(text)) return { error: 'Use dollars and cents, like 12.50.' };
  const value = Number(text);
  if (value <= 0) return { error: 'The amount must be more than zero.' };
  if (value > MAX_RECEIVED) return { error: 'That amount is too large.' };
  return { value };
}

/** Mirrors `RejectFeeReceiptRequest`: a reason, at most 500 characters. */
export const REJECT_REASON_MAX = 500;

export const reasonError = (raw: string): string | undefined =>
  raw.trim() ? undefined : 'Say why, so the tradie knows what to fix.';

/** First day of the month as an ISO instant for the ledger period filter, or undefined for a blank. */
export function monthRange(month: string): { fromUtc?: string; toUtc?: string } {
  const m = /^(\d{4})-(\d{2})$/.exec(month);
  if (!m) return {};
  const y = Number(m[1]);
  const mo = Number(m[2]);
  return {
    fromUtc: new Date(Date.UTC(y, mo - 1, 1)).toISOString(),
    toUtc: new Date(Date.UTC(y, mo, 1)).toISOString(),
  };
}
