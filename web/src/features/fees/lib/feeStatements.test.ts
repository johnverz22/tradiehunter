import { describe, expect, it } from 'vitest';
import type { AdminOpenItems } from '../../../services/adminApi';
import { navItemsFor } from '../../../layout/navItems';
import { dueBand, monthRange, parseAmountReceived, reasonError } from './feeStatements';

const NOW = new Date('2026-12-24T02:00:00Z').getTime();
const HOUR = 3_600_000;
const at = (offsetMs: number) => new Date(NOW + offsetMs).toISOString();

describe('dueBand', () => {
  it('is overdue only when past due with a balance', () => {
    expect(dueBand({ status: 'Issued', dueAtUtc: at(-HOUR), balance: 10 }, NOW)).toBe('overdue');
    expect(dueBand({ status: 'Overdue', dueAtUtc: at(-HOUR), balance: 0 }, NOW)).toBe('settled');
    expect(dueBand({ status: 'Settled', dueAtUtc: at(-HOUR), balance: 0 }, NOW)).toBe('settled');
  });

  it('flags the last 24 hours as soon', () => {
    expect(dueBand({ status: 'Issued', dueAtUtc: at(23 * HOUR), balance: 5 }, NOW)).toBe('soon');
    expect(dueBand({ status: 'Issued', dueAtUtc: at(25 * HOUR), balance: 5 }, NOW)).toBe('ok');
  });
});

describe('parseAmountReceived', () => {
  it('accepts dollars and cents, with a leading $ or thousands commas', () => {
    expect(parseAmountReceived('12.5').value).toBe(12.5);
    expect(parseAmountReceived(' $1,250.00 ').value).toBe(1250);
    expect(parseAmountReceived('7').value).toBe(7);
  });

  it('rejects blank, zero, negative, over-precise and absurd amounts', () => {
    for (const bad of ['', '  ', '0', '0.00', '-5', '1.234', 'abc', '1e3', '1000000.01']) {
      expect(parseAmountReceived(bad).error, bad).toBeTruthy();
    }
  });
});

describe('reasonError', () => {
  it('needs a non-blank reason', () => {
    expect(reasonError('   ')).toBeTruthy();
    expect(reasonError('Amount does not match')).toBeUndefined();
  });
});

describe('monthRange', () => {
  it('gives the month as a half-open UTC range', () => {
    expect(monthRange('2026-12')).toEqual({
      fromUtc: '2026-12-01T00:00:00.000Z',
      toUtc: '2027-01-01T00:00:00.000Z',
    });
    expect(monthRange('')).toEqual({});
  });
});

describe('navItemsFor (mode-aware menu)', () => {
  const none: AdminOpenItems = {
    pendingPayments: 0,
    pendingRefunds: 0,
    pendingPayouts: 0,
    pendingFeeReceipts: 0,
    overdueFeeStatements: 0,
  };
  const labels = (mode: 'Platform' | 'Direct' | undefined, open?: AdminOpenItems) =>
    navItemsFor(mode, open).map((i) => i.label);

  it('hides fee pages in Platform mode and keeps the platform queues', () => {
    const l = labels('Platform', none);
    expect(l).toEqual(expect.arrayContaining(['Payments', 'Payouts', 'Refunds']));
    expect(l).not.toContain('Fee statements');
    expect(l).not.toContain('Fee ledger');
  });

  it('hides empty platform queues and shows fee pages in Direct mode', () => {
    const l = labels('Direct', none);
    expect(l).not.toContain('Payments');
    expect(l).not.toContain('Payouts');
    expect(l).not.toContain('Refunds');
    expect(l).toEqual(expect.arrayContaining(['Fee statements', 'Fee ledger']));
  });

  it('keeps a queue that still holds items after a switch to Direct', () => {
    const l = labels('Direct', { ...none, pendingPayouts: 2 });
    expect(l).toContain('Payouts');
    expect(l).not.toContain('Payments');
  });

  it('keeps the fee pages in Platform mode while fee work is open', () => {
    expect(labels('Platform', { ...none, pendingFeeReceipts: 1 })).toContain('Fee statements');
    expect(labels('Platform', { ...none, overdueFeeStatements: 1 })).toContain('Fee ledger');
  });

  it('hides nothing queue-wise until the counts have loaded', () => {
    const l = labels('Direct', undefined);
    expect(l).toEqual(expect.arrayContaining(['Payments', 'Payouts', 'Refunds', 'Fee statements']));
  });
});
