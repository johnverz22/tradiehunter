import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Modal } from '../../../components/Modal';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { StatusBadge } from '../../../components/StatusBadge';
import { formatDate } from '../../../utils/format';

/** Mirrors `ApplicationReview.MaxNoteLength`. */
const NOTE_MAX = 500;

type ReviewMode = 'view' | 'confirm';

interface BankAccountReviewModalProps {
  userId: string;
  tradieName: string;
  accountName?: string | null;
  accountMasked?: string | null;
  verified: boolean;
  verifiedAtUtc?: string | null;
  busy: boolean;
  /** Builds and submits the bank-verification request; rejects on failure (the page shows the error). */
  onSubmit: (verified: boolean, note?: string) => Promise<void>;
  onClose: () => void;
}

/**
 * Payout account review dialog (13b A7): shows the masked account the tradie
 * entered and the name they gave it, with a confirm step for "Account name
 * matches" / "Withdraw check". Only the last four digits are ever shown — the
 * full number stays private. An optional note is kept in the audit log.
 */
export const BankAccountReviewModal: React.FC<BankAccountReviewModalProps> = ({
  userId,
  tradieName,
  accountName,
  accountMasked,
  verified,
  verifiedAtUtc,
  busy,
  onSubmit,
  onClose,
}) => {
  const [mode, setMode] = useState<ReviewMode>('view');
  const [note, setNote] = useState('');
  const confirming = mode === 'confirm';
  // Confirming the current state is meaningless; the action flips it.
  const nextVerified = !verified;

  const handleConfirm = () => {
    const trimmed = note.trim();
    void onSubmit(nextVerified, trimmed || undefined);
  };

  return (
    <Modal
      open
      onClose={onClose}
      title={confirming ? (nextVerified ? 'Confirm payout account?' : 'Withdraw payout check?') : 'Payout account'}
      footer={
        mode === 'view' ? (
          <>
            <Button kind="secondary" onClick={onClose}>
              Close
            </Button>
            <Button
              kind={verified ? 'danger-outline' : 'accent'}
              onClick={() => setMode('confirm')}
              disabled={busy}
            >
              {verified ? 'Withdraw check' : 'Account name matches'}
            </Button>
          </>
        ) : (
          <>
            <Button kind="secondary" onClick={() => setMode('view')} disabled={busy}>
              Back
            </Button>
            <Button
              kind={nextVerified ? 'accent' : 'danger'}
              onClick={handleConfirm}
              disabled={busy}
              loading={busy}
            >
              {nextVerified ? 'Account name matches' : 'Withdraw check'}
            </Button>
          </>
        )
      }
    >
      <div className="stack">
        {confirming && (
          <p>
            {nextVerified
              ? `Confirm ${tradieName}'s payout account? Check the account name matches the name on their approved Identity document first.`
              : `Withdraw the payout account check for ${tradieName}? Payouts will be held until the account is checked again.`}
          </p>
        )}

        <dl className="dl">
          <div>
            <dt>Tradie</dt>
            <dd>
              <Link to={`/users/${userId}`} className="cell-link">
                {tradieName}
              </Link>
            </dd>
          </div>
          <div>
            <dt>Account name</dt>
            <dd>{accountName || '—'}</dd>
          </div>
          <div>
            <dt>Account number</dt>
            <dd>
              <span className="mono">{accountMasked ?? '—'}</span>{' '}
              <StatusBadge status={verified ? 'Verified' : 'Unverified'} />
            </dd>
          </div>
          {verified && verifiedAtUtc && (
            <div>
              <dt>Checked</dt>
              <dd>{formatDate(verifiedAtUtc)}</dd>
            </div>
          )}
        </dl>

        {!confirming && (
          <p className="t-meta muted">
            Only the last four digits are shown. Compare the account name with the name on their Identity
            document before confirming — payouts to an unchecked account are held back.
          </p>
        )}

        {confirming && (
          <Field
            label="Note"
            optional
            help={`Kept in the audit log. ${note.length}/${NOTE_MAX} characters.`}
          >
            {(a11y) => (
              <textarea
                {...a11y}
                className="textarea"
                rows={2}
                maxLength={NOTE_MAX}
                value={note}
                onChange={(e) => setNote(e.target.value)}
                placeholder="e.g. Name matches the licence document."
              />
            )}
          </Field>
        )}
      </div>
    </Modal>
  );
};
