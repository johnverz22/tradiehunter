import React from 'react';
import type { EligibilityReason } from '../../../services/adminApi';

/**
 * Human label + colour class for each eligibility reason code (13b A8). Codes
 * are stable machine strings from `EligibilityReasons`; anything unmapped is
 * humanised from its snake_case form so new codes still read sensibly.
 */
const REASON_META: Record<string, { label: string; tone: string }> = {
  account_not_active: { label: 'Account inactive', tone: 'c-danger' },
  blocked: { label: 'Blocked', tone: 'c-danger' },
  unavailable: { label: 'Unavailable', tone: 'c-accent' },
  offline: { label: 'Offline', tone: 'c-accent' },
  no_location: { label: 'No location', tone: 'c-accent' },
  no_rate_for_service: { label: 'No rate', tone: 'c-accent' },
  not_licensed: { label: 'Licence needed', tone: 'c-accent' },
  no_insurance: { label: 'Insurance needed', tone: 'c-accent' },
  missing_credential: { label: 'Missing document', tone: 'c-accent' },
  out_of_area: { label: 'Out of area', tone: 'c-soft' },
};

const humanize = (code: string) => {
  const words = code.replace(/_/g, ' ').trim();
  return words.charAt(0).toUpperCase() + words.slice(1);
};

const reasonMeta = (code: string) => REASON_META[code] ?? { label: humanize(code), tone: 'c-soft' };

/** Why a tradie is not suggested to homeowners, one labelled reason per line. */
export const EligibilityReasonsList: React.FC<{ reasons: EligibilityReason[] }> = ({ reasons }) => (
  <ul className="stack">
    {reasons.map((r) => {
      const meta = reasonMeta(r.code);
      return (
        <li key={`${r.code}-${r.serviceId ?? ''}-${r.message}`}>
          <span className={`t-label ${meta.tone}`}>{meta.label}.</span> {r.message}
        </li>
      );
    })}
  </ul>
);
