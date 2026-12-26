/**
 * Refunds, payouts and invites need a recently emailed code. The API answers 403
 * `step_up_required`; the console asks for the code (StepUpDialog) and repeats the request.
 */
type Prompt = () => Promise<void>;

let prompt: Prompt | null = null;
let pending: Promise<void> | null = null;

/** Registered by the mounted dialog. Returns the matching unregister. */
export function setStepUpPrompt(next: Prompt): () => void {
  prompt = next;
  return () => {
    if (prompt === next) prompt = null;
  };
}

/** Resolves once a code is accepted. Requests refused together share one dialog. */
export function requestStepUp(): Promise<void> {
  if (!prompt) return Promise.reject(new Error('No step-up dialog is mounted.'));
  pending ??= prompt().finally(() => {
    pending = null;
  });
  return pending;
}
