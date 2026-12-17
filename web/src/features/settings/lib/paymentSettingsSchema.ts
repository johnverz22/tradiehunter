import { z } from 'zod';

export const WEEKDAYS = [
  'Monday',
  'Tuesday',
  'Wednesday',
  'Thursday',
  'Friday',
  'Saturday',
  'Sunday',
] as const;

const percent = z
  .number({ invalid_type_error: 'Required' })
  .min(0, 'Minimum 0')
  .max(20, 'Maximum 20')
  .refine((v) => Math.abs(v * 100 - Math.round(v * 100)) < 1e-7, 'At most two decimals');

const positiveWhole = z
  .number({ invalid_type_error: 'Required' })
  .int('Whole numbers only')
  .min(1, 'Minimum 1');

const text = z.string().max(200, 'At most 200 characters');

/** Mirrors the API rules in PaymentSettings.Validate. */
export const paymentSettingsSchema = z.object({
  mode: z.enum(['Platform', 'Direct']),
  homeownerPercent: percent,
  tradiePercent: percent,
  trialActive: z.boolean(),
  periodDay: z.enum(WEEKDAYS),
  dueDays: positiveWhole,
  autoConfirmHours: positiveWhole,
  accountName: text,
  accountNumber: text,
  referenceFormat: text,
});

export type PaymentSettingsForm = z.infer<typeof paymentSettingsSchema>;
