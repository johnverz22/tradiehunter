import { z } from 'zod';

// A schema-level `error` also replaces the default message of any check that has none,
// so "Required" is limited to non-numbers. Range and whole-number checks keep their own.
const num = () =>
  z.number({
    error: (issue) =>
      issue.code === 'invalid_type' && issue.expected === 'number' ? 'Required' : undefined,
  });

export const cancellationSettingsSchema = z
  .object({
    graceMinutes: num().int().min(0).max(1440),
    freeBeforeStartHours: num().int().min(0).max(72),
    bookedFeePercent: num().min(0).max(100),
    bookedFeeMin: num().min(0),
    bookedFeeMax: num().min(0),
    minBillableHours: num().min(0).max(24),
    hoursRounding: num().min(0.01).max(1),
    capPercentOfEstimate: num().min(1).max(200),
    tradieSharePercent: num().min(0).max(100),
    waivedReasonCodes: z.string().nullable().optional(),
  })
  .refine((v) => v.bookedFeeMax >= v.bookedFeeMin, {
    message: 'Max fee must be >= min fee',
    path: ['bookedFeeMax'],
  });

export type CancellationSettingsForm = z.infer<typeof cancellationSettingsSchema>;
