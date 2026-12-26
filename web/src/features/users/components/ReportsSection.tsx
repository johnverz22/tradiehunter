/**
 * P14 (A6.1): a tradie's homeowner reports and the warnings on the account.
 * Each card hides itself while it has nothing to show.
 */
import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { ConfirmModal } from '../../../components/ConfirmModal';
import { Field } from '../../../components/Field';
import { StatusBadge } from '../../../components/StatusBadge';
import type { TradieReport, UserWarning } from '../../../services/adminApi';
import { useDecideWarning, useReviewReport, useTradieReports, useUserWarnings } from '../hooks/useReports';
import { useWarnUser } from '../hooks/useUsers';
import { safeHref } from '../../../utils/safeHref';

const REPORT_TYPES: Record<string, string> = {
  CredentialRejected: 'Credential check rejected',
  InsuranceNotShown: 'Insurance not shown',
  CredentialConcern: 'Credential concern',
};

const date = (utc: string) => new Date(utc).toLocaleDateString('en-NZ');

const JobLink: React.FC<{ id: number; title?: string | null }> = ({ id, title }) => (
  <Link to={`/jobs/${id}`} className="cell-link">
    JOB-{String(id).padStart(5, '0')}
    {title ? ` · ${title}` : ''}
  </Link>
);

const NoteDialog: React.FC<{
  open: boolean;
  title: string;
  message: string;
  confirmLabel: string;
  label: string;
  destructive?: boolean;
  busy: boolean;
  error: boolean;
  onConfirm: (note: string) => Promise<void>;
  onClose: () => void;
}> = ({ open, title, message, confirmLabel, label, destructive, busy, error, onConfirm, onClose }) => {
  const [note, setNote] = useState('');
  const close = () => {
    setNote('');
    onClose();
  };
  return (
    <ConfirmModal
      open={open}
      title={title}
      message={message}
      confirmLabel={confirmLabel}
      destructive={destructive}
      confirmDisabled={busy || note.trim().length === 0}
      onConfirm={async () => {
        try {
          await onConfirm(note.trim());
          close();
        } catch {
          // The mutation's error state shows the banner; the note is kept.
        }
      }}
      onCancel={close}
    >
      {error && <Banner variant="error">Could not save. Try again.</Banner>}
      <Field label={label} help="Required. The user can read it.">
        {(a11y) => (
          <textarea
            {...a11y}
            className="textarea"
            rows={3}
            maxLength={2000}
            value={note}
            onChange={(e) => setNote(e.target.value)}
            data-autofocus
          />
        )}
      </Field>
    </ConfirmModal>
  );
};

export const ReportsCard: React.FC<{ userId: string }> = ({ userId }) => {
  const { data: reports, isError } = useTradieReports(userId);
  const review = useReviewReport();
  const warn = useWarnUser();
  const [warning, setWarning] = useState<TradieReport | null>(null);

  if (isError) return <Banner variant="error">Could not load reports.</Banner>;
  if (!reports || reports.length === 0) return null;

  return (
    <section className="card">
      <div className="card-head">
        <h2>Homeowner reports</h2>
      </div>
      <div className="card-body stack">
        {review.isError && <Banner variant="error">Could not mark the report. Try again.</Banner>}
        {reports.map((r) => (
          <div key={r.id} className="stack">
            <div className="row">
              <strong>{REPORT_TYPES[r.type] ?? r.type}</strong>
              <StatusBadge status={r.warningId ? 'Warned' : r.reviewedAtUtc ? 'No action' : 'Open'} />
              <span className="t-meta muted">{date(r.createdAtUtc)}</span>
            </div>
            <p>{r.text}</p>
            <JobLink id={r.jobId} title={r.jobTitle} />
            {!r.reviewedAtUtc && (
              <div className="row">
                <Button kind="secondary" size="sm" disabled={review.isPending} onClick={() => review.mutate(r.id)}>
                  No action
                </Button>
                <Button kind="danger-outline" size="sm" onClick={() => setWarning(r)}>
                  Warn from report
                </Button>
              </div>
            )}
          </div>
        ))}
      </div>
      <NoteDialog
        open={warning !== null}
        title="Warn from this report?"
        message="The user is emailed the reason and can dispute the warning in the app."
        confirmLabel="Send warning"
        label="Reason"
        destructive
        busy={warn.isPending}
        error={warn.isError}
        onConfirm={async (reason) => {
          await warn.mutateAsync({ id: userId, reason, reportId: warning!.id });
        }}
        onClose={() => {
          warn.reset();
          setWarning(null);
        }}
      />
    </section>
  );
};

const warningStatus = (w: UserWarning) => w.outcome ?? (w.disputedAtUtc ? 'Disputed' : 'Open');

export const WarningsCard: React.FC<{ userId: string }> = ({ userId }) => {
  const { data: warnings, isError } = useUserWarnings(userId);
  const decide = useDecideWarning();
  const [decision, setDecision] = useState<{ id: number; outcome: 'Upheld' | 'Withdrawn' } | null>(null);

  if (isError) return <Banner variant="error">Could not load warnings.</Banner>;
  if (!warnings || warnings.length === 0) return null;

  const withdraw = decision?.outcome === 'Withdrawn';
  return (
    <section className="card">
      <div className="card-head">
        <h2>Warnings</h2>
      </div>
      <div className="card-body stack">
        {warnings.map((w) => (
          <div key={w.id} className="stack">
            <div className="row">
              <StatusBadge status={warningStatus(w)} />
              <span className="t-meta muted">
                Issued {date(w.issuedAtUtc)} · dispute by {date(w.disputeDeadlineUtc)}
              </span>
            </div>
            <p>{w.reason}</p>
            {w.jobId != null && <JobLink id={w.jobId} title={w.jobTitle} />}
            {w.disputedAtUtc && (
              <Banner variant="info" title={`Disputed ${date(w.disputedAtUtc)}`}>
                {w.disputeText}
              </Banner>
            )}
            {w.attachmentUrls.map((url, i) => (
              <a key={url} href={safeHref(url)} target="_blank" rel="noopener noreferrer" className="cell-link">
                Attachment {i + 1}
              </a>
            ))}
            {w.outcome ? (
              <p className="t-meta muted">
                {w.outcome}: {w.decisionNote}
              </p>
            ) : (
              <div className="row">
                <Button kind="secondary" size="sm" onClick={() => setDecision({ id: w.id, outcome: 'Upheld' })}>
                  Uphold
                </Button>
                <Button kind="secondary" size="sm" onClick={() => setDecision({ id: w.id, outcome: 'Withdrawn' })}>
                  Withdraw
                </Button>
              </div>
            )}
          </div>
        ))}
      </div>
      <NoteDialog
        open={decision !== null}
        title={withdraw ? 'Withdraw this warning?' : 'Uphold this warning?'}
        message={
          withdraw
            ? 'The warning no longer counts towards the account flag.'
            : 'The warning stays on the account.'
        }
        confirmLabel={withdraw ? 'Withdraw warning' : 'Uphold warning'}
        label="Note"
        busy={decide.isPending}
        error={decide.isError}
        onConfirm={async (note) => {
          await decide.mutateAsync({ ...decision!, note });
        }}
        onClose={() => {
          decide.reset();
          setDecision(null);
        }}
      />
    </section>
  );
};
