/** Boards staff usually check a licence against. Free text is still allowed for any other board. */
export const KNOWN_BOARDS = ['EWRB', 'PGDB', 'LBP'] as const;

export interface LicenceFormValues {
  board: string;
  licenceClass: string;
  number: string;
  /** `YYYY-MM-DD` from a date input. */
  expiresOn: string;
}

export const EMPTY_LICENCE_FORM: LicenceFormValues = {
  board: '',
  licenceClass: '',
  number: '',
  expiresOn: '',
};

/** Mirrors the API: board, number and a future expiry day are needed to approve a licence. */
export function licenceFormError(v: LicenceFormValues, today: string): string | null {
  if (!v.board.trim()) return 'Enter the board the licence was checked with.';
  if (!v.number.trim()) return 'Enter the licence number.';
  if (!v.expiresOn) return 'Enter the expiry date.';
  if (v.expiresOn < today) return 'That licence has already expired.';
  return null;
}

/** Request fields for `POST /admin/credentials/{id}/review`. */
export function licenceRequestFields(v: LicenceFormValues) {
  return {
    licenceBoard: v.board.trim().toUpperCase(),
    licenceClass: v.licenceClass.trim() || undefined,
    licenceNumber: v.number.trim(),
    licenceExpiresOn: `${v.expiresOn}T00:00:00`,
  };
}

/** Mirrors the API: an insurance certificate needs a future expiry day to be approved (13b A9). */
export function insuranceFormError(v: LicenceFormValues, today: string): string | null {
  if (!v.expiresOn) return 'Enter the expiry date on the certificate.';
  if (v.expiresOn < today) return 'That certificate has already expired.';
  return null;
}

/** Request fields for approving an `Insurance` document: the API reads the expiry from `licenceExpiresOn`. */
export function insuranceRequestFields(v: LicenceFormValues) {
  return { licenceExpiresOn: `${v.expiresOn}T00:00:00` };
}

/** Local calendar day as `YYYY-MM-DD` (what a date input compares against). */
export function todayIso(now: Date = new Date()): string {
  const m = String(now.getMonth() + 1).padStart(2, '0');
  const d = String(now.getDate()).padStart(2, '0');
  return `${now.getFullYear()}-${m}-${d}`;
}
