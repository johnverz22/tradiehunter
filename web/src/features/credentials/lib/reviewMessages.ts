import axios from 'axios';
import type { ReviewedCredential } from '../../../services/adminApi';
import { formatDate } from '../../../utils/format';

/**
 * The backend answers 400/404 with `{ message }` and validation failures with a
 * FluentValidation error array — surface whichever one it sent.
 */
export function describeReviewError(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status;

    if (!error.response) {
      return `Cannot reach the API at ${error.config?.baseURL ?? 'the configured URL'}. Check the backend is running and VITE_API_URL is correct.`;
    }

    const data: unknown = error.response.data;
    if (Array.isArray(data)) {
      const firstError = data.find(
        (entry) => typeof entry === 'object' && entry !== null && 'errorMessage' in entry,
      ) as { errorMessage?: unknown } | undefined;
      if (firstError?.errorMessage) return String(firstError.errorMessage);
    }
    if (typeof data === 'object' && data !== null && 'message' in data) {
      return String((data as { message: unknown }).message);
    }

    if (status === 401 || status === 403)
      return 'Your session is not authorized to review credentials (401/403). Try logging in again.';
    if (status === 404) return 'That credential no longer exists (404). Reload the queue.';
    return `Request failed with status ${status}.`;
  }
  return error instanceof Error ? error.message : 'Unknown error.';
}

/** Confirmation line shown after a successful review — verification state comes from the backend. */
export function reviewSummary(reviewed: ReviewedCredential): string {
  const name = reviewed.tradieName;
  const what = `${name}'s ${reviewed.type.toLowerCase()}`;
  if (reviewed.status === 'Approved') {
    if (reviewed.type === 'Identity') return `Approved ${what}. ${name} is verified.`;
    if (reviewed.type === 'License') {
      return `Approved ${what}. It unlocks ${reviewed.licenceBoard ?? ''} services until ${formatDate(reviewed.licenceExpiresUtc)}. ${name} ${reviewed.tradieIsVerified ? 'is verified' : 'is not verified until their identity is approved'}.`;
    }
    if (reviewed.type === 'Insurance') {
      return `Approved ${what}. The insurance badge shows until ${formatDate(reviewed.licenceExpiresUtc)}. This does not change whether ${name} is verified.`;
    }
    return `Approved ${what}. This does not change whether ${name} is verified.`;
  }
  if (reviewed.type !== 'Identity') return `Rejected ${what}. ${name}'s verification is unchanged.`;
  return reviewed.tradieIsVerified
    ? `Rejected ${what}. ${name} still has another approved identity document.`
    : `Rejected ${what}. ${name} is no longer verified.`;
}
