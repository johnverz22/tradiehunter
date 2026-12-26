import axios from 'axios';
import type { BadgeTone } from '../../../components/Badge';
import type { ReadinessState, SlaColour } from '../../../services/adminApi';
import { UNREACHABLE_MESSAGE } from '../../../utils/messages';

/** Badge tone and the words that carry the meaning; colour only reinforces them. */
export const SLA_TONE: Record<SlaColour, BadgeTone> = {
  green: 'ok',
  amber: 'warn',
  red: 'danger',
};

export const SLA_LABEL: Record<SlaColour, string> = {
  green: 'On time',
  amber: 'Due soon',
  red: 'Overdue',
};

export const STATE_LABEL: Record<ReadinessState, string> = {
  incomplete: 'Setup incomplete',
  waiting_for_review: 'Waiting for review',
  action_needed: 'Tradie must act',
  live: 'Live',
};

export const READINESS_ITEM_LABEL: Record<string, string> = {
  work_area: 'Work area',
  hours: 'Working hours',
  trades_rates: 'Trades and rates',
  credentials: 'Documents',
  payout: 'Payout details',
  business_profile: 'Business profile',
};

/** `90` → `1h 30m`, `3000` → `2d 2h`. */
export function formatWaiting(minutes: number): string {
  if (minutes < 1) return 'just now';
  if (minutes < 60) return `${minutes}m`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ${minutes % 60}m`;
  return `${Math.floor(hours / 24)}d ${hours % 24}h`;
}

/** The API answers with `{ message }`, or a FluentValidation array — show whichever came. */
export function describeApplicationError(error: unknown): string {
  if (axios.isAxiosError(error)) {
    if (!error.response) return UNREACHABLE_MESSAGE;
    const data: unknown = error.response.data;
    if (Array.isArray(data)) {
      const first = data.find(
        (e) => typeof e === 'object' && e !== null && 'errorMessage' in e,
      ) as { errorMessage?: unknown } | undefined;
      if (first?.errorMessage) return String(first.errorMessage);
    }
    if (typeof data === 'object' && data !== null && 'message' in data) {
      return String((data as { message: unknown }).message);
    }
    if (error.response.status === 401 || error.response.status === 403)
      return 'Your session is not authorized. Try logging in again.';
    return `Request failed with status ${error.response.status}.`;
  }
  return error instanceof Error ? error.message : 'Unknown error.';
}
