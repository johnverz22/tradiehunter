import React, { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { FileText } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { DescriptionList, InfoRow } from '../../../components/DescriptionList';
import { PageHeader } from '../../../components/PageHeader';
import { StatusBadge } from '../../../components/StatusBadge';
import { describeError } from '../../settings/lib/describeError';
import type { FeeStatementReceipt } from '../../../services/adminApi';
import { formatDate, formatDateTime, formatMoney } from '../../../utils/format';
import { useFeeStatement, useReviewFeeReceipt } from '../hooks/useFees';
import { FeeReceiptDialog, type FeeReceiptDialogKind } from '../components/FeeReceiptDialog';
import { DueBadge } from '../components/DueBadge';
import { safeHref } from '../../../utils/safeHref';

const isPdf = (url: string) => url.split('?')[0].toLowerCase().endsWith('.pdf');

const receiptTone = (s: FeeStatementReceipt['status']) =>
  s === 'Verified' ? 'ok' : s === 'Rejected' ? 'danger' : 'warn';

export const FeeStatementDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const statementId = Number(id);
  const { data: s, isLoading } = useFeeStatement(statementId);
  const { verify, reject } = useReviewFeeReceipt(statementId);
  const [dialog, setDialog] = useState<{ kind: FeeReceiptDialogKind; receipt: FeeStatementReceipt } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);

  if (isLoading)
    return (
      <p className="muted" role="status" aria-busy="true">
        Loading statement…
      </p>
    );
  if (!s)
    return (
      <Banner variant="error" title="Statement not found">
        This statement does not exist or is no longer available.
      </Banner>
    );

  const busy = verify.isPending || reject.isPending;
  const close = () => {
    setDialog(null);
    setError(null);
  };

  const onVerify = async (amount: number) => {
    if (!dialog) return;
    setError(null);
    try {
      const updated = await verify.mutateAsync({ receiptId: dialog.receipt.id, amount });
      setDone(
        updated.status === 'Settled'
          ? `Verified ${formatMoney(amount)}. The statement is paid in full.`
          : `Verified ${formatMoney(amount)}. ${formatMoney(updated.balance)} is still owing.`,
      );
      setDialog(null);
    } catch (err) {
      setError(describeError(err));
    }
  };

  const onReject = async (reason: string) => {
    if (!dialog) return;
    setError(null);
    try {
      await reject.mutateAsync({ receiptId: dialog.receipt.id, reason });
      setDone('Receipt rejected. The tradie has been told why.');
      setDialog(null);
    } catch (err) {
      setError(describeError(err));
    }
  };

  return (
    <div className="stack">
      <PageHeader
        title={`Fee statement #${s.id}`}
        description={`${s.tradieName || s.tradieId} · period ending ${formatDate(s.periodEndUtc)}`}
        backLink={{ to: '/fee-statements', label: 'Fee statements' }}
        badge={<StatusBadge status={s.status} size="lg" />}
      />

      {done && <Banner variant="success">{done}</Banner>}
      {s.status === 'Overdue' && (
        <Banner variant="warn" title="This tradie is paused from new work">
          The statement is past due with {formatMoney(s.balance)} owing. Verifying the rest lifts the pause
          by itself.
        </Banner>
      )}

      <div className="grid side">
        <div className="stack">
          <section className="card">
            <div className="card-head">
              <h2>Receipts ({s.receipts.length})</h2>
              <FileText size={16} className="c-soft" aria-hidden="true" />
            </div>
            <div className="card-body">
              {s.receipts.length === 0 ? (
                <p className="muted">No receipt uploaded yet.</p>
              ) : (
                <div className="stack">
                  {s.receipts.map((r) => (
                    <div key={r.id} className="evidence-item">
                      <div className="row between">
                        <Badge tone={receiptTone(r.status)} dot>
                          {r.status}
                        </Badge>
                        <span className="t-meta muted">{formatDateTime(r.submittedAtUtc)}</span>
                      </div>
                      <DescriptionList>
                        <InfoRow label="Declared" valueClassName="money">
                          {formatMoney(r.declaredAmount)}
                        </InfoRow>
                        {r.verifiedAmount != null && (
                          <InfoRow label="Received" valueClassName="money">
                            {formatMoney(r.verifiedAmount)}
                          </InfoRow>
                        )}
                        {r.rejectReason && <InfoRow label="Rejected because">{r.rejectReason}</InfoRow>}
                      </DescriptionList>
                      {r.receiptUrl ? (
                        isPdf(r.receiptUrl) ? (
                          <a href={safeHref(r.receiptUrl)} target="_blank" rel="noopener noreferrer" className="btn btn-secondary">
                            Open receipt PDF
                          </a>
                        ) : (
                          <a href={safeHref(r.receiptUrl)} target="_blank" rel="noopener noreferrer" className="block">
                            <img
                              src={r.receiptUrl}
                              alt={`Fee receipt for ${formatMoney(r.declaredAmount)}`}
                              className="receipt-img"
                            />
                          </a>
                        )
                      ) : (
                        <Banner variant="error">The receipt file could not be loaded. Check the bank account instead.</Banner>
                      )}
                      {r.status === 'Submitted' && (
                        <div className="row">
                          <Button kind="danger" onClick={() => setDialog({ kind: 'reject', receipt: r })}>
                            Reject
                          </Button>
                          <Button kind="accent" onClick={() => setDialog({ kind: 'verify', receipt: r })}>
                            Verify
                          </Button>
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              )}
            </div>
          </section>

          <section className="card">
            <div className="card-head">
              <h2>Jobs on this statement ({s.entries.length})</h2>
            </div>
            <div className="card-body">
              <div className="table-wrap">
                <table className="table">
                  <thead>
                    <tr>
                      <th scope="col">Job</th>
                      <th scope="col">Completed</th>
                      <th scope="col" className="num">Labour</th>
                      <th scope="col" className="num">Owed</th>
                    </tr>
                  </thead>
                  <tbody>
                    {s.entries.map((e) => (
                      <tr key={e.jobId}>
                        <td>
                          <Link to={`/jobs/${e.jobId}`} className="cell-link">
                            {e.jobTitle}
                          </Link>
                        </td>
                        <td>{formatDate(e.completedAtUtc)}</td>
                        <td className="num">{formatMoney(e.labourBase)}</td>
                        <td className="num">{formatMoney(e.platformOwed)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </section>
        </div>

        <div className="stack">
          <section className="card">
            <div className="card-head">
              <h2>Amounts</h2>
            </div>
            <div className="card-body">
              <DescriptionList>
                <InfoRow label="Tradie">
                  <Link to={`/users/${s.tradieId}`} className="cell-link">
                    {s.tradieName || s.tradieId}
                  </Link>
                </InfoRow>
                <InfoRow label="Due">
                  <DueBadge status={s.status} dueAtUtc={s.dueAtUtc} balance={s.balance} />
                </InfoRow>
                <InfoRow label="Fees" valueClassName="money">{formatMoney(s.totalDue)}</InfoRow>
                {s.creditApplied > 0 && (
                  <InfoRow label="Credit applied" valueClassName="money">{formatMoney(s.creditApplied)}</InfoRow>
                )}
                <InfoRow label="To pay" valueClassName="money">{formatMoney(s.netDue)}</InfoRow>
                <InfoRow label="Verified" valueClassName="money">{formatMoney(s.amountVerified)}</InfoRow>
                <InfoRow label="Balance" valueClassName="money">{formatMoney(s.balance)}</InfoRow>
              </DescriptionList>
            </div>
          </section>

          <section className="card">
            <div className="card-head">
              <h2>Where the tradie pays</h2>
            </div>
            <div className="card-body">
              {s.payTo ? (
                <DescriptionList>
                  <InfoRow label="Account name">{s.payTo.accountName}</InfoRow>
                  <InfoRow label="Account number" valueClassName="mono">{s.payTo.accountNumber}</InfoRow>
                  <InfoRow label="Reference to match" valueClassName="mono">{s.payTo.reference}</InfoRow>
                </DescriptionList>
              ) : (
                <p className="muted">
                  No fee account is set, so the tradie sees a contact-support message. Add one under{' '}
                  <Link to="/settings" className="cell-link">
                    Settings
                  </Link>
                  .
                </p>
              )}
            </div>
          </section>
        </div>
      </div>

      {dialog && (
        <FeeReceiptDialog
          kind={dialog.kind}
          declaredAmount={dialog.receipt.declaredAmount}
          balance={s.balance}
          busy={busy}
          error={error}
          onVerify={onVerify}
          onReject={onReject}
          onCancel={close}
        />
      )}
    </div>
  );
};
