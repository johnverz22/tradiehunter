import React, { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Receipt } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { DataTable, type ColumnDef } from '../../../components/DataTable';
import { EmptyState } from '../../../components/EmptyState';
import { FilterBar } from '../../../components/FilterBar';
import { PageHeader } from '../../../components/PageHeader';
import { Pagination } from '../../../components/Pagination';
import { StatCard } from '../../../components/StatCard';
import { StatGrid } from '../../../components/StatGrid';
import type { FeeLedgerRow } from '../../../services/adminApi';
import { formatDate, formatMoney } from '../../../utils/format';
import { useFeeLedger } from '../hooks/useFees';
import { monthRange } from '../lib/feeStatements';

const PAGE_SIZE = 50;

export const FeeLedgerPage: React.FC = () => {
  const [page, setPage] = useState(1);
  const [tradieId, setTradieId] = useState('');
  const [month, setMonth] = useState('');
  const [waived, setWaived] = useState<'' | 'waived' | 'charged'>('');

  const params = useMemo(
    () => ({
      tradieId: tradieId || undefined,
      ...monthRange(month),
      waived: waived === '' ? undefined : waived === 'waived',
      page,
      pageSize: PAGE_SIZE,
    }),
    [tradieId, month, waived, page],
  );
  const { data, isLoading, isError, refetch } = useFeeLedger(params);

  const filters = (tradieId ? 1 : 0) + (month ? 1 : 0) + (waived ? 1 : 0);
  const reset = () => {
    setTradieId('');
    setMonth('');
    setWaived('');
    setPage(1);
  };

  const columns: ColumnDef<FeeLedgerRow>[] = [
    {
      key: 'job',
      header: 'Job',
      priority: 'primary',
      cell: (r) => (
        <div>
          <Link to={`/jobs/${r.jobId}`} className="cell-link">
            {r.jobTitle}
          </Link>
          <span className="block t-meta muted">Completed {formatDate(r.completedAtUtc)}</span>
        </div>
      ),
    },
    {
      key: 'tradie',
      header: 'Tradie',
      priority: 'secondary',
      cell: (r) => (
        <button
          type="button"
          className="cell-link"
          onClick={() => {
            setTradieId(r.tradieId);
            setPage(1);
          }}
          title="Show only this tradie"
        >
          {r.tradieName || r.tradieId}
        </button>
      ),
    },
    {
      key: 'labour',
      header: 'Labour base',
      priority: 'detail',
      align: 'right',
      cell: (r) => <span className="money">{formatMoney(r.labourBase)}</span>,
    },
    {
      key: 'owed',
      header: 'Fee owed',
      priority: 'secondary',
      align: 'right',
      cell: (r) =>
        r.waived ? (
          <Badge tone="info">Waived (trial)</Badge>
        ) : (
          <span className="money">{formatMoney(r.platformOwed)}</span>
        ),
    },
    {
      key: 'statement',
      header: 'Statement',
      priority: 'detail',
      cell: (r) =>
        r.statementId ? (
          <Link to={`/fee-statements/${r.statementId}`} className="cell-link">
            #{r.statementId}
          </Link>
        ) : (
          <span className="muted">Not billed yet</span>
        ),
    },
  ];

  return (
    <>
      <PageHeader
        title="Fee ledger"
        description="One row per completed direct-payment job. Waived rows were completed during the free period and owe nothing."
        actions={
          <Link to="/fee-statements" className="btn btn-secondary">
            Fee statements
          </Link>
        }
      />

      {isError && (
        <Banner variant="error" action={{ label: 'Retry', onClick: () => refetch() }}>
          Could not load the fee ledger.
        </Banner>
      )}

      {data && (
        <StatGrid>
          <StatCard label="Jobs" value={String(data.totals.entryCount)} />
          <StatCard label="Waived" value={String(data.totals.waivedCount)} />
          <StatCard label="Labour base" value={formatMoney(data.totals.labourBase)} />
          <StatCard label="Fees owed" value={formatMoney(data.totals.platformOwed)} />
        </StatGrid>
      )}

      <FilterBar activeFiltersCount={filters} onClear={reset}>
        <input
          className="field"
          aria-label="Tradie ID"
          placeholder="Tradie ID"
          value={tradieId}
          onChange={(e) => {
            setTradieId(e.target.value.trim());
            setPage(1);
          }}
        />
        <input
          className="field"
          type="month"
          aria-label="Completed in month"
          value={month}
          onChange={(e) => {
            setMonth(e.target.value);
            setPage(1);
          }}
        />
        <select
          className="select"
          aria-label="Waived"
          value={waived}
          onChange={(e) => {
            setWaived(e.target.value as '' | 'waived' | 'charged');
            setPage(1);
          }}
        >
          <option value="">Waived and charged</option>
          <option value="waived">Waived only</option>
          <option value="charged">Charged only</option>
        </select>
      </FilterBar>

      <DataTable
        columns={columns}
        rows={data?.items ?? []}
        getRowKey={(r) => r.id}
        isLoading={isLoading}
        empty={
          <EmptyState icon={<Receipt size={26} />} title="No ledger entries.">
            Entries appear when a direct-payment job is completed.
          </EmptyState>
        }
        pagination={
          data ? (
            <Pagination
              page={data.page}
              totalPages={Math.max(1, Math.ceil(data.totalCount / data.pageSize))}
              pageSize={data.pageSize}
              totalCount={data.totalCount}
              itemLabel="entries"
              onPageChange={setPage}
            />
          ) : undefined
        }
      />
    </>
  );
};
