/**
 * jobProgress.ts
 *
 * Maps the backend JobStatus enum to the progress stepper on the Job Detail
 * page. Mirrors mobile/lib/ui/shared/job_progress.dart: change them together.
 *
 * Pay-at-completion jobs (flow version 2):
 *   Requested → Booked → In progress → Review & approve → Pay → Completed
 * Legacy upfront-payment jobs (flow version 1):
 *   Requested → Booked → In progress → Done
 *
 * Terminal statuses (Cancelled, Expired, Disputed) derive their reached step
 * from the status history: the last non-terminal `toStatus` before the
 * terminal transition.  Falls back to step 1 if the history is empty.
 */

import type { AdminStatusHistory } from '../services/adminApi';

// ── Types ─────────────────────────────────────────────────────────────────────

export interface StepInfo {
  label: string;
  /** 0-based index of this step. */
  index: number;
}

export type StepState =
  | 'pending'    // not yet reached
  | 'done'       // completed and passed
  | 'active'     // currently at this step
  | 'cancelled'  // reached, but job cancelled here
  | 'expired'    // reached, but job expired here
  | 'disputed';  // reached, but job is disputed here

export interface JobProgressResult {
  /** The ordered steps: 6 for flow version 2, 4 for version 1. */
  steps: StepInfo[];
  /** 0-based index of the step the job is currently at. */
  currentIndex: number;
  /** State of the *active/terminal* step (all others are 'done' or 'pending'). */
  state: StepState;
  /** Short label for the active state, e.g. "Booked", "Cancelled". */
  label: string;
  /**
   * Optional sub-label surfaced under the active step dot, e.g.
   * "Awaiting payment", "Payment review", "Awaiting confirmation".
   * null for the common case where no sub-label is needed.
   */
  sublabel: string | null;
  /** Screen-reader summary: "Step 3 of 4, In progress". */
  summary: string;
}

// ── Constants ─────────────────────────────────────────────────────────────────

const toSteps = (labels: string[]): StepInfo[] =>
  labels.map((label, index) => ({ label, index }));

const TERMINAL_STATUSES = new Set(['Cancelled', 'Expired', 'Disputed']);

interface Flow {
  steps: StepInfo[];
  /** Maps each active backend status to a 0-based step index. */
  activeStep: Record<string, number>;
}

const FLOW_V1: Flow = {
  steps: toSteps(['Requested', 'Booked', 'In progress', 'Done']),
  activeStep: {
    Requested:            0,
    AwaitingPayment:      0,
    PaymentReview:        0,
    Booked:               1,
    InProgress:           2,
    AwaitingConfirmation: 2,
    Completed:            3,
  },
};

const FLOW_V2: Flow = {
  steps: toSteps(['Requested', 'Booked', 'In progress', 'Review & approve', 'Pay', 'Completed']),
  activeStep: {
    Requested:            0,
    Booked:               1,
    InProgress:           2,
    AwaitingConfirmation: 3,
    AwaitingPayment:      4,
    PaymentReview:        4,
    Completed:            5,
  },
};

/** Human sublabel for substatus stages (shown under the active dot). */
const SUBLABEL: Record<string, string> = {
  AwaitingPayment:      'Awaiting payment',
  PaymentReview:        'Payment review',
  AwaitingConfirmation: 'Awaiting confirmation',
};

// ── Helper: derive reached step from history ──────────────────────────────────

/**
 * For a terminal job, find the step index it had *reached* just before the
 * terminal transition by scanning the status history for the last non-terminal
 * `toStatus`.
 */
function reachedStepFromHistory(history: AdminStatusHistory[], activeStep: Flow['activeStep']): number {
  if (!history.length) return 0;

  const sorted = [...history].sort(
    (a, b) => new Date(a.changedAtUtc).getTime() - new Date(b.changedAtUtc).getTime(),
  );

  // Walk backwards to find the last non-terminal toStatus.
  for (let i = sorted.length - 1; i >= 0; i--) {
    const toStatus = sorted[i].toStatus;
    if (!TERMINAL_STATUSES.has(toStatus) && activeStep[toStatus] !== undefined) {
      return activeStep[toStatus];
    }
  }

  return 0;
}

// ── Main export ────────────────────────────────────────────────────────────────

export function getJobProgress(
  status: string,
  history: AdminStatusHistory[],
  flowVersion = 2,
): JobProgressResult {
  const { steps, activeStep } = flowVersion >= 2 ? FLOW_V2 : FLOW_V1;

  // --- Terminal statuses ---
  if (TERMINAL_STATUSES.has(status)) {
    const reachedIndex = reachedStepFromHistory(history, activeStep);
    const stepLabel = steps[reachedIndex]?.label ?? 'Requested';
    const terminalState: StepState =
      status === 'Cancelled' ? 'cancelled'
      : status === 'Expired'    ? 'expired'
      : 'disputed';

    return {
      steps,
      currentIndex: reachedIndex,
      state:        terminalState,
      label:        status,                       // "Cancelled" / "Expired" / "Disputed"
      sublabel:     null,
      summary:      `${stepLabel}, ${status}`,
    };
  }

  // --- Active / normal statuses ---
  if (activeStep[status] === undefined) {
    if (import.meta.env.DEV) {
      console.warn(`[jobProgress] Unknown JobStatus: "${status}" — falling back to step 1.`);
    }
  }

  const idx = activeStep[status] ?? 0;
  const isCompleted = status === 'Completed';
  const stepLabel = steps[idx]?.label ?? 'Requested';

  return {
    steps,
    currentIndex: idx,
    state:        isCompleted ? 'done' : 'active',
    label:        stepLabel,
    sublabel:     SUBLABEL[status] ?? null,
    summary:      isCompleted
      ? `Step ${steps.length} of ${steps.length}, ${stepLabel}`
      : `Step ${idx + 1} of ${steps.length}, ${SUBLABEL[status] ?? stepLabel}`,
  };
}
