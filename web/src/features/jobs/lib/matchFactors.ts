import type { AdminMatchFactors } from '../../../services/adminApi';

/**
 * Display rules for the saved match snapshot (13b R2). The weights are the version 1 values from the
 * API (`MatchScoring`); they are shown for context only, and the snapshot's `version` says which rule
 * the numbers were made under.
 */
export interface FactorRow {
  key: keyof Omit<AdminMatchFactors, 'newTradieBoost'>;
  label: string;
  /** Share of the score this factor carries, in percent (version 1). */
  weightPct: number;
}

export const FACTOR_ROWS: FactorRow[] = [
  { key: 'distance', label: 'Distance', weightPct: 30 },
  { key: 'rating', label: 'Rating', weightPct: 25 },
  { key: 'hours', label: 'Hours fit', weightPct: 15 },
  { key: 'responsiveness', label: 'Responsiveness', weightPct: 10 },
  { key: 'reliability', label: 'Reliability', weightPct: 10 },
  { key: 'trust', label: 'Trust', weightPct: 5 },
  { key: 'load', label: 'Current load', weightPct: 5 },
];

const REASON_LABELS: Record<string, string> = {
  close: 'Close to the job',
  highly_rated: 'Highly rated',
  works_that_time: 'Works at the time asked',
  quick_replies: 'Replies quickly',
  reliable: 'Finishes jobs they take',
  insured: 'Insured',
  free_that_day: 'Free that day',
  new_to_platform: 'New to the platform',
};

/** Staff wording for a saved reason code; an unknown code is shown as it is, never hidden. */
export const reasonLabel = (code: string): string => REASON_LABELS[code] ?? code;

/** A 0 to 1 factor as a whole percent, or an em dash when the factor did not apply (flexible job). */
export const factorPercent = (value: number | null | undefined): string =>
  value === null || value === undefined || Number.isNaN(value) ? '—' : `${Math.round(value * 100)}%`;

/** The overall score as a percent with one decimal ("81.2%"). */
export const scorePercent = (score: number): string => `${(score * 100).toFixed(1)}%`;

/** The new-tradie boost, shown only when it was applied ("+3.0 pts"). */
export const boostLabel = (boost: number): string | null =>
  boost > 0 ? `+${(boost * 100).toFixed(1)} pts` : null;
