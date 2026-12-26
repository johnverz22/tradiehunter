import React, { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ExternalLink } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { ConfirmModal } from '../../../components/ConfirmModal';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import { Field } from '../../../components/Field';
import { PageHeader } from '../../../components/PageHeader';
import { StatusBadge } from '../../../components/StatusBadge';
import { identityLabel } from '../../users/lib/identityLabel';
import { useReviewCredential } from '../../credentials/hooks/useCredentials';
import {
  EMPTY_LICENCE_FORM,
  KNOWN_BOARDS,
  insuranceFormError,
  insuranceRequestFields,
  licenceFormError,
  licenceRequestFields,
  todayIso,
  type LicenceFormValues,
} from '../../credentials/lib/licenceForm';
import {
  useOverrideVerify,
  useRevokeVerifyOverride,
  useVerifyBank,
} from '../../users/hooks/useUsers';
import { BankAccountReviewModal } from '../../payouts/components/BankAccountReviewModal';
import { usePaymentSettings } from '../../settings/hooks/usePaymentSettings';
import { useUserRealtime } from '../../users/hooks/useUserRealtime';
import { EligibilityReasonsList } from '../../users/components/EligibilityReasons';
import type { ApplicationCredential } from '../../../services/adminApi';
import { formatDate, formatDateTime } from '../../../utils/format';
import {
  useApplication,
  useClaimApplication,
  useReleaseApplication,
} from '../hooks/useApplications';
import {
  READINESS_ITEM_LABEL,
  SLA_LABEL,
  SLA_TONE,
  STATE_LABEL,
  describeApplicationError,
  formatWaiting,
} from '../lib/applicationUi';
import { safeHref } from '../../../utils/safeHref';

const NOTE_MAX = 500;

/** P14: Declared items count already but still wait for staff. */
const isOpen = (status: string) => status === 'Pending' || status === 'Declared';
const isCounting = (status: string) => status === 'Approved' || status === 'Declared';

type Dialog =
  | { kind: 'approve'; credential: ApplicationCredential }
  | { kind: 'reject'; credential: ApplicationCredential }
  | { kind: 'override' }
  | { kind: 'revoke' }
  | null;

export const ApplicationDetail: React.FC = () => {
  const { userId = '' } = useParams<{ userId: string }>();
  const { data, isLoading, isError, error, refetch } = useApplication(userId);
  // In Direct mode these bank details are the pay-to account shown to the homeowner.
  const { data: paymentSettings } = usePaymentSettings();
  const directMode = paymentSettings?.mode === 'Direct';
  const claimMutation = useClaimApplication();
  const releaseMutation = useReleaseApplication();
  const reviewMutation = useReviewCredential();
  const overrideMutation = useOverrideVerify();
  const revokeMutation = useRevokeVerifyOverride();
  const bankMutation = useVerifyBank();
  useUserRealtime();

  const [dialog, setDialog] = useState<Dialog>(null);
  const [bankReview, setBankReview] = useState(false);
  const [licence, setLicence] = useState<LicenceFormValues>(EMPTY_LICENCE_FORM);
  const [rejectCode, setRejectCode] = useState('');
  const [note, setNote] = useState('');
  const [message, setMessage] = useState<{ tone: 'success' | 'error'; text: string } | null>(null);

  if (isLoading)
    return (
      <p className="muted" role="status" aria-busy="true">
        Loading application…
      </p>
    );

  if (isError || !data) {
    return (
      <div className="stack">
        <Link to="/applications" className="cell-link">
          ← Back to Applications
        </Link>
        <Banner variant="error" action={{ label: 'Retry', onClick: () => refetch() }}>
          Could not load this application: {describeApplicationError(error)}
        </Banner>
      </div>
    );
  }

  const claimedByOther = !!data.claim && !data.claim.isMine;
  const setLicenceField = (field: keyof LicenceFormValues, value: string) =>
    setLicence((prev) => ({ ...prev, [field]: value }));

  const closeDialog = () => {
    setDialog(null);
    setLicence(EMPTY_LICENCE_FORM);
    setRejectCode('');
    setNote('');
  };

  const run = async (label: string, action: () => Promise<unknown>) => {
    setMessage(null);
    try {
      await action();
      setMessage({ tone: 'success', text: label });
    } catch (err) {
      setMessage({ tone: 'error', text: describeApplicationError(err) });
    } finally {
      closeDialog();
    }
  };

  const confirmDialog = () => {
    if (!dialog) return;
    if (dialog.kind === 'approve') {
      const c = dialog.credential;
      return run(`Approved ${c.type.toLowerCase()}.`, () =>
        reviewMutation.mutateAsync({
          id: c.id,
          request:
            c.type === 'License'
              ? { status: 'Approved', ...licenceRequestFields(licence) }
              : c.type === 'Insurance'
                ? { status: 'Approved', ...insuranceRequestFields(licence) }
                : { status: 'Approved' },
        }),
      );
    }
    if (dialog.kind === 'reject') {
      const c = dialog.credential;
      return run(`Rejected ${c.type.toLowerCase()}. The tradie can upload a replacement.`, () =>
        reviewMutation.mutateAsync({
          id: c.id,
          request: {
            status: 'Rejected',
            rejectReasonCode: rejectCode,
            rejectReason: note.trim() || undefined,
          },
        }),
      );
    }
    if (dialog.kind === 'override') {
      return run(`${data.tradieName} is verified by hand.`, () =>
        overrideMutation.mutateAsync({ id: userId, reason: note.trim() }),
      );
    }
    return run(isAuto ? 'Automatic verification removed.' : 'Manual verification removed.', () =>
      revokeMutation.mutateAsync({ id: userId, reason: note.trim() }),
    );
  };

  const isAuto = data.verificationSource === 'Auto' && data.isVerified;
  const needsLicence = dialog?.kind === 'approve' && dialog.credential.type === 'License';
  const needsInsurance = dialog?.kind === 'approve' && dialog.credential.type === 'Insurance';
  const licenceError = needsLicence
    ? licenceFormError(licence, todayIso())
    : needsInsurance
      ? insuranceFormError(licence, todayIso())
      : null;
  const needsNote = dialog?.kind === 'override' || dialog?.kind === 'revoke';
  const rejecting = dialog?.kind === 'reject';
  const confirmDisabled =
    (needsNote && note.trim().length === 0) ||
    (rejecting && (rejectCode === '' || (rejectCode === 'other' && note.trim().length === 0))) ||
    licenceError !== null;

  const dialogTitle = !dialog
    ? ''
    : dialog.kind === 'approve'
      ? `Approve ${dialog.credential.type.toLowerCase()}?`
      : dialog.kind === 'reject'
        ? `Reject ${dialog.credential.type.toLowerCase()}?`
        : dialog.kind === 'override'
          ? `Verify ${data.tradieName} manually?`
          : `Remove ${isAuto ? 'automatic' : 'manual'} verification for ${data.tradieName}?`;

  const dialogMessage = !dialog
    ? ''
    : dialog.kind === 'approve'
      ? dialog.credential.type === 'Identity'
        ? 'The tradie becomes verified. Check the name matches their profile and bank account name.'
        : dialog.credential.type === 'License'
          ? 'It unlocks only the services that need a licence from the board you enter. Check the public register first.'
          : dialog.credential.type === 'Insurance'
            ? 'The insurance badge shows until the expiry date you enter. This does not change whether the tradie is verified.'
            : 'This does not change whether the tradie is verified.'
      : dialog.kind === 'reject'
        ? 'Choose why. The tradie sees this and can upload a replacement.'
        : dialog.kind === 'override'
          ? 'Use this only when you have checked their identity another way. They stay verified even if an Identity document is later rejected. Your reason is recorded in the audit log.'
          : 'Verification will then depend on an approved Identity document alone, so the tradie may stop receiving work. Your reason is recorded in the audit log.';

  return (
    <div className="stack">
      <Link to="/applications" className="cell-link">
        ← Back to Applications
      </Link>

      <PageHeader
        title={data.tradieName}
        description={`${data.tradeType || 'No trade yet'}${data.businessName ? ` · ${data.businessName}` : ''} · ${data.tradieEmail}`}
      />

      {message && <Banner variant={message.tone}>{message.text}</Banner>}

      <section className="card">
        <div className="card-head">
          <h2>Review status</h2>
          <div className="row">
            {data.waitingMinutes > 0 && (
              <Badge tone={SLA_TONE[data.sla]} dot>
                {formatWaiting(data.waitingMinutes)} · {SLA_LABEL[data.sla]}
              </Badge>
            )}
            <Badge tone="neutral">{STATE_LABEL[data.readiness.state]}</Badge>
          </div>
        </div>
        <div className="card-body stack">
          {data.claim ? (
            <p>
              {data.claim.isMine
                ? 'You are reviewing this application.'
                : `${data.claim.claimedByName} is reviewing this application since ${formatDateTime(data.claim.claimedAtUtc)}.`}
            </p>
          ) : (
            <p className="muted">Nobody has claimed this application.</p>
          )}
          <div className="row">
            {!data.claim && (
              <Button
                kind="primary"
                loading={claimMutation.isPending}
                onClick={() =>
                  run('You are now reviewing this application.', () =>
                    claimMutation.mutateAsync({ userId }),
                  )
                }
              >
                Claim application
              </Button>
            )}
            {claimedByOther && (
              <Button
                kind="secondary"
                loading={claimMutation.isPending}
                onClick={() =>
                  run('You took over this application.', () =>
                    claimMutation.mutateAsync({ userId, takeOver: true }),
                  )
                }
              >
                Take over
              </Button>
            )}
            {data.claim?.isMine && (
              <Button
                kind="secondary"
                loading={releaseMutation.isPending}
                onClick={() =>
                  run('Application released.', () => releaseMutation.mutateAsync(userId))
                }
              >
                Release
              </Button>
            )}
          </div>
        </div>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>Documents</h2>
        </div>
        <div className="card-body stack">
          {data.credentials.length === 0 && <p className="muted">No documents uploaded.</p>}
          {data.credentials.map((c) => (
            <div key={c.id} className="stack">
              <div className="row">
                <Badge tone="info">{c.type}</Badge>
                <StatusBadge
                  status={
                    c.status === 'Rejected'
                      ? 'Cancelled'
                      : c.status === 'Approved'
                        ? 'Verified'
                        : c.status === 'Declared'
                          ? 'Self-declared'
                          : 'Open'
                  }
                />
                <span className="t-meta muted">Uploaded {formatDateTime(c.submittedAtUtc)}</span>
              </div>
              {c.downloadUrl && (
                <a
                  href={safeHref(c.downloadUrl)}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="cell-link inline-flex items-center gap-1.5"
                >
                  <ExternalLink size={16} aria-hidden="true" />
                  <span>{c.originalFileName || 'View document'}</span>
                </a>
              )}
              {c.type === 'License' && c.licenceBoard && (
                <p className="t-meta muted">
                  {c.licenceBoard} {c.licenceNumber}
                  {c.licenceClass ? ` · ${c.licenceClass}` : ''} · expires{' '}
                  {formatDate(c.licenceExpiresUtc)}
                </p>
              )}
              {c.type === 'Insurance' && isCounting(c.status) && c.licenceExpiresUtc && (
                <p className="t-meta muted">Insurance expires {formatDate(c.licenceExpiresUtc)}</p>
              )}
              {c.status === 'Rejected' && c.rejectReason && (
                <p className="t-meta muted">
                  Rejected{c.rejectReasonCode ? ` (${c.rejectReasonCode})` : ''}: {c.rejectReason}
                </p>
              )}
              {isOpen(c.status) && (
                <div className="row">
                  <Button
                    kind="accent"
                    size="sm"
                    disabled={claimedByOther}
                    onClick={() => setDialog({ kind: 'approve', credential: c })}
                  >
                    Approve
                  </Button>
                  <Button
                    kind="danger-outline"
                    size="sm"
                    disabled={claimedByOther}
                    onClick={() => setDialog({ kind: 'reject', credential: c })}
                  >
                    Reject
                  </Button>
                </div>
              )}
            </div>
          ))}
          {claimedByOther && data.credentials.some((c) => isOpen(c.status)) && (
            <p className="t-meta muted">
              {data.claim?.claimedByName} is reviewing this. Take it over to approve or reject.
            </p>
          )}
        </div>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>Setup checklist</h2>
        </div>
        <div className="card-body">
          <DescriptionList>
            {data.readiness.items.map((item) => (
              <InfoRow key={item.code} label={READINESS_ITEM_LABEL[item.code] ?? item.code}>
                {item.done ? 'Done' : `To do${item.detail ? ` (${item.detail.replace('_', ' ')})` : ''}`}
                {!item.required && <span className="t-meta muted"> · optional</span>}
              </InfoRow>
            ))}
          </DescriptionList>
        </div>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>Job suggestions</h2>
          <StatusBadge status={data.isOfferable ? 'Active' : 'Inactive'} />
        </div>
        <div className="card-body">
          {data.isOfferable ? (
            data.eligibilityReasons.length === 0 ? (
              <p>Eligible to be suggested to homeowners within their service area.</p>
            ) : (
              <>
                <p>
                  Eligible for {data.offerableServiceCount} of {data.serviceCount}{' '}
                  {data.serviceCount === 1 ? 'service' : 'services'}.
                </p>
                <p className="t-label c-soft">Still hidden</p>
                <EligibilityReasonsList reasons={data.eligibilityReasons} />
              </>
            )
          ) : (
            <EligibilityReasonsList reasons={data.eligibilityReasons} />
          )}
        </div>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>Verification</h2>
          <StatusBadge status={identityLabel(data)} />
        </div>
        <div className="card-body stack">
          {data.verifiedOverrideAtUtc ? (
            <p>
              Verified by hand
              {data.verifiedOverrideByName ? ` by ${data.verifiedOverrideByName}` : ''} on{' '}
              {formatDate(data.verifiedOverrideAtUtc)}: {data.verifiedOverrideReason}
            </p>
          ) : isAuto ? (
            <p>Approved automatically. Staff have not checked this tradie yet.</p>
          ) : data.isVerified ? (
            <p>Verified through an approved Identity document.</p>
          ) : (
            <p className="muted">Not verified yet. Approving an Identity document verifies them.</p>
          )}
          <div className="row">
            {(!data.isVerified || isAuto) && (
              <Button kind="secondary" onClick={() => setDialog({ kind: 'override' })}>
                Verify manually
              </Button>
            )}
            {(data.verifiedOverrideAtUtc || isAuto) && (
              <Button kind="secondary" onClick={() => setDialog({ kind: 'revoke' })}>
                {isAuto ? 'Remove automatic verification' : 'Remove manual verification'}
              </Button>
            )}
          </div>
        </div>
      </section>

      <section className="card">
        <div className="card-head">
          <h2>{directMode ? 'Pay-to bank details' : 'Payout account'}</h2>
          <StatusBadge status={data.bankAccountVerified ? 'Verified' : 'Unverified'} />
        </div>
        <div className="card-body stack">
          {data.bankAccountMasked ? (
            <>
              <p>
                {data.bankAccountName ? `${data.bankAccountName} · ` : ''}
                <span className="mono">{data.bankAccountMasked}</span>
              </p>
              <p className="t-meta muted">
                Check the account name matches the name on their Identity document. Only the last four
                digits are shown.
                {data.bankVerifiedAtUtc ? ` Checked ${formatDate(data.bankVerifiedAtUtc)}.` : ''}
              </p>
              <div className="row">
                <Button kind="secondary" onClick={() => setBankReview(true)}>
                  Review
                </Button>
              </div>
            </>
          ) : (
            <p className="muted">No bank details added yet.</p>
          )}
        </div>
      </section>

      {bankReview && data.bankAccountMasked && (
        <BankAccountReviewModal
          userId={userId}
          tradieName={data.tradieName}
          accountName={data.bankAccountName}
          accountMasked={data.bankAccountMasked}
          verified={data.bankAccountVerified}
          verifiedAtUtc={data.bankVerifiedAtUtc}
          busy={bankMutation.isPending}
          onSubmit={async (verified, bankNote) => {
            try {
              await bankMutation.mutateAsync({ id: userId, verified, note: bankNote });
              setMessage({
                tone: 'success',
                text: verified ? 'Bank details confirmed.' : 'Bank check withdrawn.',
              });
              setBankReview(false);
            } catch (err) {
              setMessage({ tone: 'error', text: describeApplicationError(err) });
              setBankReview(false);
            }
          }}
          onClose={() => setBankReview(false)}
        />
      )}

      {dialog && (
        <ConfirmModal
          open
          destructive={dialog.kind === 'reject' || dialog.kind === 'revoke'}
          title={dialogTitle}
          message={dialogMessage}
          confirmLabel={
            dialog.kind === 'approve'
              ? 'Approve'
              : dialog.kind === 'reject'
                ? 'Reject'
                : dialog.kind === 'override'
                  ? 'Verify manually'
                  : 'Remove verification'
          }
          confirmDisabled={confirmDisabled}
          onConfirm={confirmDialog}
          onCancel={closeDialog}
        >
          {needsLicence && (
            <div className="grid c2">
              <Field label="Board" help="The register you checked, e.g. EWRB or PGDB.">
                {(a11y) => (
                  <>
                    <input
                      {...a11y}
                      className="field"
                      list="application-licence-boards"
                      value={licence.board}
                      maxLength={20}
                      autoFocus
                      data-autofocus
                      onChange={(e) => setLicenceField('board', e.target.value)}
                    />
                    <datalist id="application-licence-boards">
                      {KNOWN_BOARDS.map((b) => (
                        <option key={b} value={b} />
                      ))}
                    </datalist>
                  </>
                )}
              </Field>
              <Field label="Licence number">
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    value={licence.number}
                    maxLength={50}
                    onChange={(e) => setLicenceField('number', e.target.value)}
                  />
                )}
              </Field>
              <Field label="Class" optional>
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    value={licence.licenceClass}
                    maxLength={50}
                    onChange={(e) => setLicenceField('licenceClass', e.target.value)}
                  />
                )}
              </Field>
              <Field
                label="Expiry date"
                error={licence.expiresOn && licenceError?.includes('expired') ? licenceError : undefined}
              >
                {(a11y) => (
                  <input
                    {...a11y}
                    className="field"
                    type="date"
                    min={todayIso()}
                    value={licence.expiresOn}
                    onChange={(e) => setLicenceField('expiresOn', e.target.value)}
                  />
                )}
              </Field>
            </div>
          )}
          {needsInsurance && (
            <Field
              label="Expiry date"
              help="From the certificate of currency."
              error={licence.expiresOn && licenceError ? licenceError : undefined}
            >
              {(a11y) => (
                <input
                  {...a11y}
                  className="field"
                  type="date"
                  min={todayIso()}
                  value={licence.expiresOn}
                  autoFocus
                  data-autofocus
                  onChange={(e) => setLicenceField('expiresOn', e.target.value)}
                />
              )}
            </Field>
          )}
          {rejecting && (
            <Field label="Reason">
              {(a11y) => (
                <span className="select-wrap">
                  <select
                    {...a11y}
                    className="select"
                    value={rejectCode}
                    onChange={(e) => setRejectCode(e.target.value)}
                    autoFocus
                    data-autofocus
                  >
                    <option value="">Choose a reason…</option>
                    {data.rejectReasonCodes.map((r) => (
                      <option key={r.code} value={r.code}>
                        {r.label}
                      </option>
                    ))}
                  </select>
                </span>
              )}
            </Field>
          )}
          {(rejecting || needsNote) && (
            <Field
              label={rejecting ? 'Note to the tradie' : 'Reason'}
              optional={rejecting && rejectCode !== 'other'}
              help={
                rejecting
                  ? `Shown to the tradie. Required for “other”. ${note.length}/${NOTE_MAX} characters.`
                  : `Required. Recorded in the audit log. ${note.length}/${NOTE_MAX} characters.`
              }
            >
              {(a11y) => (
                <textarea
                  {...a11y}
                  className="textarea"
                  rows={3}
                  value={note}
                  maxLength={NOTE_MAX}
                  onChange={(e) => setNote(e.target.value)}
                  autoFocus={needsNote}
                  data-autofocus={needsNote ? true : undefined}
                />
              )}
            </Field>
          )}
        </ConfirmModal>
      )}
    </div>
  );
};
