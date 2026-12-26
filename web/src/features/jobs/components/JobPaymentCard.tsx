import React from 'react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../components/Badge';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import type { AdminJobDetail } from '../../../services/adminApi';
import { formatDateTime, formatMoney } from '../../../utils/format';
import { safeHref } from '../../../utils/safeHref';

const tone = (s: string) => (s === 'Confirmed' ? 'ok' : s === 'Rejected' ? 'danger' : 'warn');

/**
 * W7.4: how a job is paid. Every job names its mode; a Direct job also shows the fees stamped at approval,
 * each receipt the homeowner uploaded, and a link to the dispute when one is open.
 */
export const JobPaymentCard: React.FC<{ job: AdminJobDetail }> = ({ job }) => {
  const mode = job.paymentMode ?? 'Platform';
  const direct = mode === 'Direct';
  const receipts = job.directReceipts ?? [];

  return (
    <section className="card">
      <div className="card-head">
        <h2>Payment</h2>
        <Badge tone={direct ? 'info' : 'neutral'}>{direct ? 'Direct to tradie' : 'Through the platform'}</Badge>
      </div>
      <div className="card-body stack">
        {direct && (
          <DescriptionList>
            <InfoRow label="Amount due" valueClassName="money">{formatMoney(job.amountDue)}</InfoRow>
            <InfoRow label="Homeowner fee" valueClassName="money">
              {job.feeWaived ? 'Waived (trial)' : formatMoney(job.homeownerFee)}
            </InfoRow>
            <InfoRow label="Tradie fee" valueClassName="money">
              {job.feeWaived ? 'Waived (trial)' : formatMoney(job.tradieFee)}
            </InfoRow>
          </DescriptionList>
        )}

        {direct && (
          <div className="stack">
            <h3 className="t-meta">Receipts ({receipts.length})</h3>
            {receipts.length === 0 ? (
              <p className="muted">No receipt uploaded yet.</p>
            ) : (
              receipts.map((r) => (
                <div key={r.id} className="evidence-item">
                  <div className="row between">
                    <Badge tone={tone(r.status)} dot>
                      {r.status}
                      {r.autoConfirmed ? ' · auto' : ''}
                    </Badge>
                    <span className="t-meta muted">{formatDateTime(r.submittedAtUtc)}</span>
                  </div>
                  <p className="money">{formatMoney(r.amount)}</p>
                  {r.rejectReason && <p className="t-meta muted">Rejected: {r.rejectReason}</p>}
                  {r.receiptUrl && (
                    <a href={safeHref(r.receiptUrl)} target="_blank" rel="noopener noreferrer" className="cell-link">
                      Open receipt
                    </a>
                  )}
                </div>
              ))
            )}
          </div>
        )}

        {job.hasDispute && (
          <Link to={`/disputes/${job.id}`} className="cell-link">
            Open the dispute →
          </Link>
        )}
        {!direct && !job.hasDispute && <p className="muted">Paid by bank transfer to the platform, then paid out to the tradie.</p>}
      </div>
    </section>
  );
};
