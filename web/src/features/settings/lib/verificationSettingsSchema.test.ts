import { describe, expect, it } from 'vitest';
import { verificationSettingsSchema } from './verificationSettingsSchema';

const valid = { adminEnabled: false, disputeWindowDays: 7, checkReminderHours: 24 };
const accepts = (patch: Partial<typeof valid>) =>
  verificationSettingsSchema.safeParse({ ...valid, ...patch }).success;

describe('verificationSettingsSchema', () => {
  it('accepts the defaults and the range edges', () => {
    expect(accepts({})).toBe(true);
    expect(accepts({ disputeWindowDays: 1, checkReminderHours: 1 })).toBe(true);
    expect(accepts({ disputeWindowDays: 90, checkReminderHours: 168 })).toBe(true);
  });

  it('refuses values outside the ranges and fractions', () => {
    expect(accepts({ disputeWindowDays: 0 })).toBe(false);
    expect(accepts({ disputeWindowDays: 91 })).toBe(false);
    expect(accepts({ checkReminderHours: 169 })).toBe(false);
    expect(accepts({ checkReminderHours: 1.5 })).toBe(false);
    expect(accepts({ disputeWindowDays: Number.NaN })).toBe(false);
  });
});
