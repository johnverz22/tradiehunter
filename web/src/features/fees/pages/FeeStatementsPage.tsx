import React, { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { CheckCircle } from 'lucide-react';
import { Banner } from '../../../components/Banner';
import { DataTable, type ColumnDef, type RowAction } from '../../../components/DataTable';
import { EmptyState } from '../../../components/EmptyState';
import { FilterBar } from '../../../components/FilterBar';
import { PageHeader } from '../../../components/PageHeader';
import { StatusBadge } from '../../../components/StatusBadge';
import { Badge } from '../../../components/Badge';
import type { FeeStatementStatus, FeeStatementSummary } from '../../../services/adminApi';
import { formatDate, formatMoney } from '../../../utils/format';
import { useFeeStatements } from '../hooks/useFees';
import { DueBadge } from '../components/DueBadge';
import { dueBand } from '../lib/feeStatements';

const STATUSES: FeeStatementStatus[] = ['Overdue', 'Submitted', 'Issued', 'Settled'];

/** Receipts waiting come first, then the statements furthest past due. */
const needsAttention = (rows: FeeStatementSummary[]) =>
  [...rows].sort(
    (a, b) =>
      b.pendingReceiptCount - a.pendingReceiptCount ||
      new Date(a.dueAtUtc).getTime() - new Date(b.dueAtUtc).getTime(),
  );

export const FeeStatementsPage: React.FC = () => {
  const [status, setStatus] = useState<FeeStatementStatus | ''>('');
  const { data, isLoading, isError, refetch } = useFeeStatements(status || undefined);
  const rows = useMemo(() => needsAttention(data ?? []), [data]);

  const waiting = rows.reduce((n, s) => n + s.pendingReceiptCount, 0);
  const overdue = rows.filter((s) => dueBand(s) === 'overdue').length;

  const columns: ColumnDef<FeeStatementSummary>[] = [
    {
      key: 'tradie',
      header: 'Tradie',
      priority: 'primary',
      cell: (s) => (
        <div>
          <Link to={`/fee-statements/${s.id}`} className="cell-link">
            {s.tradieName || s.tradieId}
          </Link>
          <span className="block t-meta muted">
            Statement #{s.id} · {s.jobCount} job{s.jobCount === 1 ? '' : 's'}
          </span>
        </div>
      ),
    },
    {
      key: 'period',
      header: 'Period ending',
      priority: 'detail',
      cell: (s) => <span className="muted">{formatDate(s.periodEndUtc)}</span>,
    },
    {
      key: 'due',
      header: 'Due',
      priority: 'secondary',
      cell: (s) => <DueBadge status={s.status} dueAtUtc={s.dueAtUtc} balance={s.balance} />,
    },
    {
      key: 'netDue',
      header: 'To pay',
      priority: 'detail',
      align: 'right',
      cell: (s) => <span className="money">{formatMoney(s.netDue)}</span>,
    },
    {
      key: 'balance',
      header: 'Balance',
      priority: 'secondary',
      align: 'right',
      cell: (s) => <span className="money">{formatMoney(s.balance)}</span>,
    },
    {
      key: 'receipts',
      header: 'Receipts',
      priority: 'secondary',
      cell: (s) =>
        s.pendingReceiptCount > 0 ? (
          <Badge tone="warn" dot>
            {s.pendingReceiptCount} to check
          </Badge>
        ) : (
          <span className="muted">—</span>
        ),
    },
    {
      key: 'status',
      header: 'Status',
      priority: 'secondary',
      cell: (s) => <StatusBadge status={s.status} />,
    },
  ];

  const rowActions = (s: FeeStatementSummary): RowAction[] => [
    { label: s.pendingReceiptCount > 0 ? 'Review' : 'View', to: `/fee-statements/${s.id}`, variant: 'primary', primary: true },
  ];

  return (
    <>
      <PageHeader
        title="Fee statements"
        description="What tradies owe for platform fees on direct-payment jobs. Check each receipt against the bank account, enter the amount that actually arrived, then verify, or reject it with a reason."
        actions={
          <Link to="/fee-ledger" className="btn btn-secondary">
            Fee ledger
          </Link>
        }
        meta={
          rows.length > 0 ? (
            <>
              {waiting > 0 && (
                <Badge tone="warn" dot>
                  {waiting} receipt{waiting === 1 ? '' : 's'} to check
                </Badge>
              )}
              {overdue > 0 && (
                <Badge tone="danger" dot>
                  {overdue} overdue
                </Badge>
              )}
            </>
          ) : undefined
        }
      />

      {isError && (
        <Banner variant="error" action={{ label: 'Retry', onClick: () => refetch() }}>
          Could not load the fee statements.
        </Banner>
      )}

      <FilterBar activeFiltersCount={status ? 1 : 0} onClear={() => setStatus('')}>
        <select
          className="select"
          aria-label="Status"
          value={status}
          onChange={(e) => setStatus(e.target.value as FeeStatementStatus | '')}
        >
          <option value="">All statuses</option>
          {STATUSES.map((s) => (
            <option key={s} value={s}>
              {s}
            </option>
          ))}
        </select>
      </FilterBar>

      <DataTable
        columns={columns}
        rows={rows}
        getRowKey={(s) => s.id}
        isLoading={isLoading}
        rowActions={rowActions}
        empty={
          <EmptyState icon={<CheckCircle size={26} />} title="No fee statements.">
            Statements appear after the weekly period closes, once tradies have completed direct-payment jobs with fees to collect.
          </EmptyState>
        }
      />
    </>
  );
};
