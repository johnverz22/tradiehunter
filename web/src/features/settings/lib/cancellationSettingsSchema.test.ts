import { describe, expect, it } from 'vitest';
import { cancellationSettingsSchema } from './cancellationSettingsSchema';

const valid = {
  graceMinutes: 30,
  freeBeforeStartHours: 24,
  bookedFeePercent: 10,
  bookedFeeMin: 20,
  bookedFeeMax: 100,
  minBillableHours: 1,
  hoursRounding: 0.25,
  capPercentOfEstimate: 100,
  tradieSharePercent: 80,
  waivedReasonCodes: '',
};

const messages = (patch: Partial<typeof valid>) =>
  cancellationSettingsSchema
    .safeParse({ ...valid, ...patch })
    .error?.issues.map((i) => i.message) ?? [];

describe('cancellationSettingsSchema', () => {
  it('accepts the defaults', () => {
    expect(messages({})).toEqual([]);
  });

  it('says Required for an empty number field', () => {
    expect(messages({ bookedFeePercent: Number.NaN })).toEqual(['Required']);
  });

  it('does not say Required for range or whole-number errors', () => {
    const patches = [{ bookedFeePercent: -1 }, { bookedFeePercent: 101 }, { graceMinutes: 1.5 }];
    for (const patch of patches) {
      const result = messages(patch);
      expect(result).toHaveLength(1);
      expect(result[0]).not.toBe('Required');
    }
  });

  it('keeps the maximum fee at or above the minimum', () => {
    expect(messages({ bookedFeeMax: 10 })).toEqual(['Max fee must be >= min fee']);
  });
});
