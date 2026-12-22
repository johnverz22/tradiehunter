import { z } from 'zod';

const wholeBetween = (min: number, max: number) =>
  z
    .number({ invalid_type_error: 'Required' })
    .int('Whole numbers only')
    .min(min, `Minimum ${min}`)
    .max(max, `Maximum ${max}`);

/** Mirrors the API rules in VerificationSettings.Validate. */
export const verificationSettingsSchema = z.object({
  adminEnabled: z.boolean(),
  disputeWindowDays: wholeBetween(1, 90),
  checkReminderHours: wholeBetween(1, 168),
});

export type VerificationSettingsForm = z.infer<typeof verificationSettingsSchema>;
