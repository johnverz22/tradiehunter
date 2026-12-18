import React, { useState } from 'react';
import { ConfirmModal } from '../../../components/ConfirmModal';
import { Field } from '../../../components/Field';
import { formatMoney } from '../../../utils/format';
import {
  REJECT_REASON_MAX,
  parseAmountReceived,
  reasonError,
} from '../lib/feeStatements';

export type FeeReceiptDialogKind = 'verify' | 'reject';

interface FeeReceiptDialogProps {
  kind: FeeReceiptDialogKind;
  /** What the tradie said they sent. */
  declaredAmount: number;
  /** What is still owing on the statement, shown beside the amount field. */
  balance: number;
  busy?: boolean;
  /** Failure from the last attempt, shown inside the dialog. */
  error?: string | null;
  onVerify: (amountReceived: number) => void;
  onReject: (reason: string) => void;
  onCancel: () => void;
}

/**
 * Staff enter what actually reached the bank account (it can differ from the declared amount), or give
 * the reason a receipt is rejected. Nothing is sent until the input is valid.
 */
export const FeeReceiptDialog: React.FC<FeeReceiptDialogProps> = ({
  kind,
  declaredAmount,
  balance,
  busy = false,
  error,
  onVerify,
  onReject,
  onCancel,
}) => {
  const [amount, setAmount] = useState(declaredAmount.toFixed(2));
  const [reason, setReason] = useState('');
  const [touched, setTouched] = useState(false);

  const parsed = parseAmountReceived(amount);
  const reasonProblem = reasonError(reason);
  const invalid = kind === 'verify' ? parsed.value === undefined : reasonProblem !== undefined;
  const differs = parsed.value !== undefined && Math.abs(parsed.value - declaredAmount) > 0.004;

  const confirm = () => {
    setTouched(true);
    if (invalid) return;
    if (kind === 'verify') onVerify(parsed.value as number);
    else onReject(reason.trim());
  };

  return (
    <ConfirmModal
      open
      destructive={kind === 'reject'}
      title={kind === 'verify' ? 'Verify this fee payment?' : 'Reject this receipt?'}
      message={
        kind === 'verify'
          ? `The tradie says they sent ${formatMoney(declaredAmount)}. Enter what actually arrived in the account. ${formatMoney(balance)} is still owing.`
          : 'The tradie is told why and can upload a new receipt.'
      }
      confirmLabel={kind === 'verify' ? 'Verify payment' : 'Reject receipt'}
      confirmDisabled={busy}
      onConfirm={confirm}
      onCancel={onCancel}
    >
      {kind === 'verify' ? (
        <Field
          label="Amount received"
          error={touched ? parsed.error : undefined}
          help={
            differs
              ? 'This differs from the declared amount. A part payment leaves a balance; an over-payment becomes credit.'
              : 'Check the bank statement, not the receipt image.'
          }
        >
          {(a11y) => (
            <input
              {...a11y}
              className="field"
              inputMode="decimal"
              value={amount}
              onChange={(e) => setAmount(e.target.value)}
              data-autofocus
            />
          )}
        </Field>
      ) : (
        <Field
          label="Reason"
          error={touched ? reasonProblem : undefined}
          help={`Shown to the tradie. ${reason.length}/${REJECT_REASON_MAX} characters.`}
        >
          {(a11y) => (
            <textarea
              {...a11y}
              className="textarea"
              rows={3}
              maxLength={REJECT_REASON_MAX}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              data-autofocus
            />
          )}
        </Field>
      )}
      {error && (
        <p role="alert" className="t-meta c-danger">
          {error}
        </p>
      )}
    </ConfirmModal>
  );
};
