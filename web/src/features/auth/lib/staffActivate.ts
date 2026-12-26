import axios from 'axios';

export const MIN_PASSWORD_LENGTH = 12;

export interface ActivationValues {
  email: string;
  password: string;
  confirm: string;
}

export type ActivationErrors = Partial<Record<keyof ActivationValues, string>>;

const EMAIL_SHAPE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/**
 * Client-side checks before `POST /admin/staff/set-password`. The server still decides:
 * it also applies the Identity password rules (upper, lower, digit, symbol) and the token.
 */
export function validateActivation(v: ActivationValues): ActivationErrors {
  const errors: ActivationErrors = {};
  if (!v.email.trim()) errors.email = 'Email is required';
  else if (!EMAIL_SHAPE.test(v.email.trim())) errors.email = 'Enter a valid email address';

  if (!v.password) errors.password = 'Password is required';
  else if (v.password.length < MIN_PASSWORD_LENGTH)
    errors.password = `Use at least ${MIN_PASSWORD_LENGTH} characters`;

  if (!v.confirm) errors.confirm = 'Confirm your password';
  else if (v.password && v.confirm !== v.password) errors.confirm = 'Passwords do not match';
  return errors;
}

export const hasErrors = (e: ActivationErrors): boolean => Object.keys(e).length > 0;

/** Request body for `POST /admin/staff/set-password` (`SetStaffPasswordRequest`). */
export function activationRequest(v: ActivationValues, token: string) {
  return { email: v.email.trim(), token, newPassword: v.password };
}

/**
 * Text for the error banner. The backend answers 400 with `{ message }` for a bad token,
 * an already-activated account or an Identity password rule, and with a FluentValidation
 * array of `{ errorMessage }` for a malformed body.
 */
export function activationErrorMessage(err: unknown): string {
  if (!axios.isAxiosError(err)) return 'Could not activate the account. Try again.';
  if (!err.response) {
    return `Cannot reach the API at ${err.config?.baseURL ?? 'the configured URL'}. Check your connection and try again.`;
  }
  const data: unknown = err.response.data;
  if (Array.isArray(data)) {
    const messages = data
      .map((d) => (d && typeof d === 'object' ? (d as { errorMessage?: unknown }).errorMessage : undefined))
      .filter((m): m is string => typeof m === 'string' && m.length > 0);
    if (messages.length) return messages.join(' ');
  }
  const message = data && typeof data === 'object' ? (data as { message?: unknown }).message : undefined;
  if (typeof message === 'string' && message) return message;
  return 'Could not activate the account. Try again.';
}
