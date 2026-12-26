/**
 * Read-only sections of the admin user page: everything the user supplied from the app,
 * credential status, the review summary and suggestion eligibility.
 * Presentation only — data comes from `useUserDetail`.
 */
import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { DataTable, type ColumnDef } from '../../../components/DataTable';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import { Modal } from '../../../components/Modal';
import { StatusBadge } from '../../../components/StatusBadge';
import type {
  AdminCredential,
  AdminReviewSummary,
  AdminScheduleSlot,
  AdminTradieDetails,
  AdminTradieRate,
  AdminUserDetail,
  CredentialType,
  PendingCredential,
  ReviewCredentialRequest,
} from '../../../services/adminApi';
import { CredentialReviewModal } from '../../credentials/components/CredentialReviewModal';
import { BankAccountReviewModal } from '../../payouts/components/BankAccountReviewModal';
import { EligibilityReasonsList } from './EligibilityReasons';
import { useReviewCredential } from '../../credentials/hooks/useCredentials';
import { describeReviewError, reviewSummary } from '../../credentials/lib/reviewMessages';
import { safeHref } from '../../../utils/safeHref';

const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

const money = (amount: number) =>
  new Intl.NumberFormat('en-NZ', { style: 'currency', currency: 'NZD' }).format(amount);

const yesNo = (value: boolean) => (value ? 'Yes' : 'No');

const isInsuranceSelfDeclared = (t: AdminTradieDetails) =>
  t.credentials.some((c) => c.type === 'Insurance' && c.status === 'Declared') &&
  !t.credentials.some((c) => c.type === 'Insurance' && c.status === 'Approved');

const MISSING = <span className="muted">Not provided</span>;

const Stars: React.FC<{ rating: number }> = ({ rating }) => (
  <span aria-label={`${rating} out of 5 stars`}>
    <span aria-hidden="true">{'★'.repeat(rating)}{'☆'.repeat(5 - rating)}</span>
  </span>
);

// ── Profile the user filled in on mobile ──────────────────────────────────────

export const ProfileDetailsCard: React.FC<{
  user: AdminUserDetail;
  /** 13b A7: confirm or withdraw that the payout account matches the tradie. Rejects on failure. */
  onVerifyBank?: (verified: boolean, note?: string) => Promise<void>;
  bankBusy?: boolean;
}> = ({ user, onVerifyBank, bankBusy }) => {
  const t = user.tradieDetails;
  const [bankReview, setBankReview] = useState(false);
  const [bankNotice, setBankNotice] = useState<{ kind: 'success' | 'error'; text: string } | null>(null);
  return (
    <section className="card">
      <div className="card-head">
        <h2>Profile details</h2>
      </div>
      <div className="card-body">
        {bankNotice && <Banner variant={bankNotice.kind}>{bankNotice.text}</Banner>}
        <DescriptionList>
          <InfoRow label="Phone">{user.phoneNumber || MISSING}</InfoRow>
          <InfoRow label="Email verified">{yesNo(user.emailVerified)}</InfoRow>
          {t && (
            <>
              <InfoRow label="Trade">{user.tradeType || MISSING}</InfoRow>
              <InfoRow label="Registration no.">{t.registrationNumber || MISSING}</InfoRow>
              <InfoRow label="About">{t.bio || MISSING}</InfoRow>
              <InfoRow label="Base address">{t.address || MISSING}</InfoRow>
              <InfoRow label="Service radius">{`${t.serviceRadiusKm} km`}</InfoRow>
              <InfoRow label="Available for work">{yesNo(t.isAvailable)}</InfoRow>
              <InfoRow label="Online now">
                {t.online ? 'Yes' : 'No'}
                {t.lastSeenAtUtc ? ` (last seen ${new Date(t.lastSeenAtUtc).toLocaleString()})` : ''}
              </InfoRow>
              <InfoRow label="Insurance">
                {yesNo(t.hasInsurance)}
                {t.hasInsurance && isInsuranceSelfDeclared(t) ? ' (self-declared)' : ''}
              </InfoRow>
              <InfoRow label="GST registered">{yesNo(t.isGstRegistered)}</InfoRow>
              <InfoRow label="Cancellations">{t.cancellationCount}</InfoRow>
              <InfoRow label="Payout account">
                {t.bankAccountMasked ? (
                  <>
                    {t.bankAccountName ? `${t.bankAccountName} · ` : ''}
                    <span className="mono">{t.bankAccountMasked}</span>{' '}
                    <StatusBadge status={t.bankAccountVerified ? 'Verified' : 'Unverified'} />
                    {t.bankAccountVerified && t.bankVerifiedAtUtc && (
                      <span className="t-meta muted"> checked {new Date(t.bankVerifiedAtUtc).toLocaleDateString()}</span>
                    )}
                    {onVerifyBank && (
                      <>
                        {' '}
                        <Button kind="secondary" size="sm" onClick={() => setBankReview(true)}>
                          Review
                        </Button>
                      </>
                    )}
                  </>
                ) : (
                  MISSING
                )}
              </InfoRow>
            </>
          )}
        </DescriptionList>
      </div>
      {bankReview && t && (
        <BankAccountReviewModal
          userId={user.id}
          tradieName={user.fullName}
          accountName={t.bankAccountName}
          accountMasked={t.bankAccountMasked}
          verified={t.bankAccountVerified}
          verifiedAtUtc={t.bankVerifiedAtUtc}
          busy={!!bankBusy}
          onSubmit={async (verified, note) => {
            try {
              await onVerifyBank?.(verified, note);
              setBankNotice({
                kind: 'success',
                text: verified ? 'Payout account confirmed.' : 'Payout check withdrawn.',
              });
              setBankReview(false);
            } catch {
              setBankNotice({ kind: 'error', text: 'Could not update the payout account check.' });
              setBankReview(false);
            }
          }}
          onClose={() => setBankReview(false)}
        />
      )}
    </section>
  );
};

// ── Credentials ───────────────────────────────────────────────────────────────

const credentialColumns: ColumnDef<AdminCredential>[] = [
  { key: 'type', header: 'Type', priority: 'primary', cell: (c) => c.type },
  {
    key: 'status',
    header: 'Status',
    priority: 'secondary',
    cell: (c) => (
      <div>
        <StatusBadge status={c.status === 'Declared' ? 'Self-declared' : c.status} />
        {c.status === 'Rejected' && c.rejectReason && <span className="block t-meta muted">{c.rejectReason}</span>}
      </div>
    ),
  },
  { key: 'file', header: 'File', priority: 'detail', cell: (c) => <span className="mono">{c.originalFileName}</span> },
  {
    key: 'reviewed',
    header: 'Reviewed',
    priority: 'detail',
    cell: (c) => (c.reviewedAtUtc ? new Date(c.reviewedAtUtc).toLocaleDateString() : '—'),
  },
];

const isPdfName = (name: string) => name.toLowerCase().endsWith('.pdf');

const CredentialDocumentModal: React.FC<{ credential: AdminCredential; onClose: () => void }> = ({
  credential,
  onClose,
}) => (
  <Modal
    open
    size="lg"
    onClose={onClose}
    title={`${credential.type} document`}
    footer={
      <Button kind="secondary" onClick={onClose}>
        Close
      </Button>
    }
  >
    <div className="stack">
      <p className="mono">{credential.originalFileName}</p>
      {credential.serviceName && <p>Covers: {credential.serviceName}</p>}
      {credential.eligibilityWarning && <Banner variant="warn">{credential.eligibilityWarning}</Banner>}
      {!credential.downloadUrl ? (
        <Banner variant="error">The file could not be loaded.</Banner>
      ) : (
        <>
          {!isPdfName(credential.originalFileName) && (
            <img src={credential.downloadUrl} alt={`${credential.type} document`} className="receipt-img" />
          )}
          <a href={safeHref(credential.downloadUrl)} target="_blank" rel="noopener noreferrer" className="btn btn-secondary btn-block">
            Open in new tab
          </a>
        </>
      )}
    </div>
  </Modal>
);

export const CredentialsCard: React.FC<{
  user: AdminUserDetail;
  credentials: AdminCredential[];
}> = ({ user, credentials }) => {
  const [viewing, setViewing] = useState<AdminCredential | null>(null);
  const [reviewing, setReviewing] = useState<PendingCredential | null>(null);
  const [notice, setNotice] = useState<{ kind: 'success' | 'error'; text: string } | null>(null);
  const reviewMutation = useReviewCredential();

  const openReview = (c: AdminCredential) => {
    setNotice(null);
    setReviewing({
      id: c.id,
      type: c.type as CredentialType,
      tradieUserId: user.id,
      tradieName: user.fullName,
      tradieEmail: user.email,
      tradeType: user.tradeType,
      businessName: user.businessName,
      originalFileName: c.originalFileName,
      submittedAtUtc: c.submittedAtUtc ?? '',
      licenceBoard: c.licenceBoard,
      licenceClass: c.licenceClass,
      licenceNumber: c.licenceNumber,
      licenceExpiresUtc: c.licenceExpiresUtc,
      serviceId: c.serviceId,
      serviceName: c.serviceName,
      eligibilityWarning: c.eligibilityWarning,
      downloadUrl: c.downloadUrl ?? '',
    });
  };

  const handleSubmit = async (request: ReviewCredentialRequest) => {
    if (!reviewing) return;
    const { id, tradieName, type } = reviewing;
    const kind = request.status === 'Approved' ? 'approve' : 'reject';
    try {
      const reviewed = await reviewMutation.mutateAsync({ id, request });
      setNotice({ kind: 'success', text: reviewSummary(reviewed) });
      setReviewing(null);
    } catch (err) {
      setNotice({
        kind: 'error',
        text: `Could not ${kind} ${tradieName}'s ${type.toLowerCase()}: ${describeReviewError(err)}`,
      });
      setReviewing(null);
    }
  };

  return (
    <section className="card flush">
      <div className="card-head">
        <h2>Credentials</h2>
        <Link to="/credentials" className="btn btn-ghost btn-sm">
          Review queue
        </Link>
      </div>
      <div className="card-body">
        {notice && <Banner variant={notice.kind}>{notice.text}</Banner>}
        <DataTable
          columns={credentialColumns}
          rows={credentials}
          getRowKey={(c) => c.id}
          onRowClick={(c) =>
            c.status === 'Pending' || c.status === 'Declared' ? openReview(c) : setViewing(c)
          }
          rowActions={(c) =>
            c.status === 'Pending' || c.status === 'Declared'
              ? [{ label: 'Review', onClick: () => openReview(c), primary: true }]
              : [{ label: 'View document', onClick: () => setViewing(c), primary: true }]
          }
          empty="No credentials uploaded."
        />
      </div>
      {viewing && <CredentialDocumentModal credential={viewing} onClose={() => setViewing(null)} />}
      {reviewing && (
        <CredentialReviewModal
          key={reviewing.id}
          credential={reviewing}
          busy={reviewMutation.isPending}
          onSubmit={handleSubmit}
          onClose={() => setReviewing(null)}
        />
      )}
    </section>
  );
};

// ── Services and rates ────────────────────────────────────────────────────────

const rateColumns: ColumnDef<AdminTradieRate>[] = [
  { key: 'service', header: 'Service', priority: 'primary', cell: (r) => r.serviceName },
  {
    key: 'licence',
    header: 'Licence needed',
    priority: 'detail',
    cell: (r) => yesNo(r.requiresLicence),
  },
  {
    key: 'rate',
    header: 'Hourly rate',
    priority: 'secondary',
    align: 'right',
    cell: (r) => money(r.hourlyRate),
  },
];

export const RatesCard: React.FC<{ rates: AdminTradieRate[] }> = ({ rates }) => (
  <section className="card flush">
    <div className="card-head">
      <h2>Services and rates</h2>
    </div>
    <div className="card-body">
      <DataTable columns={rateColumns} rows={rates} getRowKey={(r) => r.serviceId} empty="No services listed." />
    </div>
  </section>
);

// ── Weekly availability ───────────────────────────────────────────────────────

export const ScheduleCard: React.FC<{ schedule: AdminScheduleSlot[] }> = ({ schedule }) => (
  <section className="card">
    <div className="card-head">
      <h2>Weekly availability</h2>
    </div>
    <div className="card-body">
      {schedule.length === 0 ? (
        <p className="muted">No working hours set.</p>
      ) : (
        <DescriptionList>
          {schedule.map((slot, i) => (
            <InfoRow key={`${slot.weekday}-${slot.startTime}-${i}`} label={WEEKDAYS[slot.weekday] ?? `Day ${slot.weekday}`}>
              <span className="mono">
                {slot.startTime}–{slot.endTime}
              </span>
            </InfoRow>
          ))}
        </DescriptionList>
      )}
    </div>
  </section>
);

// ── Suggestion eligibility ────────────────────────────────────────────────────

export const EligibilityCard: React.FC<{ details: AdminTradieDetails }> = ({ details }) => (
  <section className="card">
    <div className="card-head">
      <h2>Job suggestions</h2>
      <StatusBadge status={details.isOfferable ? 'Active' : 'Inactive'} />
    </div>
    <div className="card-body">
      {details.verifiedOverrideAtUtc && (
        <p className="t-meta muted">
          Verified by hand on {new Date(details.verifiedOverrideAtUtc).toLocaleDateString()}
          {details.verifiedOverrideReason ? `: ${details.verifiedOverrideReason}` : ''}
        </p>
      )}
      {details.isOfferable ? (
        details.eligibilityReasons.length === 0 ? (
          <p>Eligible to be suggested to homeowners within their service area.</p>
        ) : (
          <>
            <p>
              Eligible for {details.offerableServiceCount} of {details.rates.length}{' '}
              {details.rates.length === 1 ? 'service' : 'services'}.
            </p>
            <p className="t-label c-soft">Still hidden</p>
            <EligibilityReasonsList reasons={details.eligibilityReasons} />
          </>
        )
      ) : (
        <>
          <p>Not suggested to homeowners right now:</p>
          <EligibilityReasonsList reasons={details.eligibilityReasons} />
        </>
      )}
    </div>
  </section>
);

// ── Ratings and reviews ───────────────────────────────────────────────────────

export const RatingsCard: React.FC<{ user: AdminUserDetail }> = ({ user }) => (
  <section className="card">
    <div className="card-head">
      <h2>Ratings</h2>
    </div>
    <div className="card-body">
      {user.reviewCount === 0 ? (
        <p className="muted">No reviews yet.</p>
      ) : (
        <>
          <p>
            <strong className="money">★ {user.averageRating.toFixed(1)}</strong>{' '}
            <span className="muted">
              from {user.reviewCount} {user.reviewCount === 1 ? 'review' : 'reviews'}
            </span>
          </p>
          <ul className="stack list-none p-0 m-0">
            {[5, 4, 3, 2, 1].map((star) => {
              const count = user.ratingBreakdown?.[String(star)] ?? 0;
              return (
                <li key={star} className="flex items-center gap-3 text-sm">
                  <span className="shrink-0 mono">{star} ★</span>
                  <progress
                    className="flex-1 min-w-0"
                    max={user.reviewCount}
                    value={count}
                    aria-label={`${count} ${star}-star reviews`}
                  />
                  <span className="shrink-0 mono">{count}</span>
                </li>
              );
            })}
          </ul>
        </>
      )}
    </div>
  </section>
);

export const TopReviewsCard: React.FC<{ reviews: AdminReviewSummary[] }> = ({ reviews }) => (
  <section className="card">
    <div className="card-head">
      <h2>Top reviews</h2>
    </div>
    <div className="card-body">
      {reviews.length === 0 ? (
        <p className="muted">No reviews yet.</p>
      ) : (
        <ul className="stack list-none p-0 m-0">
          {reviews.map((r) => (
            <li key={r.id} className="stack">
              <div className="flex items-baseline justify-between gap-3">
                <Stars rating={r.rating} />
                <span className="muted text-sm">{new Date(r.createdAtUtc).toLocaleDateString()}</span>
              </div>
              {r.comment ? <p>{r.comment}</p> : <p className="muted">No comment.</p>}
              <p className="muted text-sm">
                {r.reviewerName} ·{' '}
                <Link to={`/jobs/${r.jobId}`} className="cell-link">
                  JOB-{String(r.jobId).padStart(5, '0')}
                </Link>
              </p>
            </li>
          ))}
        </ul>
      )}
    </div>
  </section>
);

// ── Account state notices ─────────────────────────────────────────────────────

export const AccountNotices: React.FC<{ user: AdminUserDetail; onReactivate?: () => void }> = ({
  user,
  onReactivate,
}) => (
  <>
    {!user.isActive && (
      <Banner variant="error" title="Account deactivated" action={onReactivate && { label: 'Reactivate', onClick: onReactivate }}>
        {user.deactivation ? (
          <>
            {user.deactivation.note || 'No note recorded.'}
            <span className="muted">
              {' '}
              — {user.deactivation.byName ?? 'Staff'}, {new Date(user.deactivation.atUtc).toLocaleString()}
            </span>
          </>
        ) : (
          'No deactivation note was recorded for this account.'
        )}
      </Banner>
    )}
    {user.isActive && user.reactivation && (
      <Banner variant="info" title="Previously deactivated, then reactivated">
        {user.reactivation.note || 'No note recorded.'}
        <span className="muted">
          {' '}
          — {user.reactivation.byName ?? 'Staff'}, {new Date(user.reactivation.atUtc).toLocaleString()}
        </span>
      </Banner>
    )}
    {user.emailBouncedAtUtc && (
      <Banner variant="warn" title="Emails to this user are bouncing">
        Notifications such as deactivation and credential decisions will not reach {user.email}. Contact them another
        way.
      </Banner>
    )}
  </>
);
