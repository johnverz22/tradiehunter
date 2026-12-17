import { describe, expect, it } from 'vitest';
import { paymentSettingsSchema } from './paymentSettingsSchema';

const valid = {
  mode: 'Platform',
  homeownerPercent: 1,
  tradiePercent: 1,
  trialActive: true,
  periodDay: 'Monday',
  dueDays: 3,
  autoConfirmHours: 72,
  accountName: '',
  accountNumber: '',
  referenceFormat: '',
};

const ok = (patch: object) => paymentSettingsSchema.safeParse({ ...valid, ...patch }).success;

describe('paymentSettingsSchema', () => {
  it('accepts the defaults and the percentage limits', () => {
    expect(ok({})).toBe(true);
    expect(ok({ homeownerPercent: 0, tradiePercent: 20 })).toBe(true);
    expect(ok({ homeownerPercent: 0.29 })).toBe(true);
  });

  it('rejects out-of-range or over-precise percentages', () => {
    expect(ok({ homeownerPercent: -1 })).toBe(false);
    expect(ok({ tradiePercent: 20.01 })).toBe(false);
    expect(ok({ tradiePercent: 1.005 })).toBe(false);
  });

  it('needs positive whole numbers for days and hours', () => {
    expect(ok({ dueDays: 0 })).toBe(false);
    expect(ok({ autoConfirmHours: 1.5 })).toBe(false);
  });
});
