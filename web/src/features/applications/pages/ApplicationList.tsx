import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { PageHeader } from '../../../components/PageHeader';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { DataTable, type ColumnDef, type RowAction } from '../../../components/DataTable';
import { Pagination } from '../../../components/Pagination';
import type { ApplicationListItem } from '../../../services/adminApi';
import { useApplications } from '../hooks/useApplications';
import {
  SLA_LABEL,
  SLA_TONE,
  STATE_LABEL,
  describeApplicationError,
  formatWaiting,
} from '../lib/applicationUi';

const PAGE_SIZE = 20;

export const ApplicationList: React.FC = () => {
  const navigate = useNavigate();
  const [page, setPage] = useState(1);
  const { data, isLoading, isError, error, refetch } = useApplications({
    page,
    pageSize: PAGE_SIZE,
  });

  const columns: ColumnDef<ApplicationListItem>[] = [
    {
      key: 'tradie',
      header: 'Tradie',
      priority: 'primary',
      cell: (a) => (
        <div>
          <span>{a.tradieName}</span>
          <span className="block t-meta muted">{a.tradieEmail}</span>
        </div>
      ),
    },
    {
      key: 'trade',
      header: 'Trade',
      priority: 'secondary',
      cell: (a) => (
        <div>
          <span>{a.tradeType || '—'}</span>
          {a.businessName && <span className="block t-meta muted">{a.businessName}</span>}
        </div>
      ),
    },
    {
      key: 'waiting',
      header: 'Waiting',
      priority: 'secondary',
      cell: (a) => (
        <Badge tone={SLA_TONE[a.sla]} dot>
          {formatWaiting(a.waitingMinutes)} · {SLA_LABEL[a.sla]}
        </Badge>
      ),
    },
    {
      key: 'documents',
      header: 'Documents',
      priority: 'secondary',
      cell: (a) => `${a.pendingCount} to review`,
    },
    {
      key: 'state',
      header: 'Setup',
      priority: 'detail',
      cell: (a) => STATE_LABEL[a.state],
    },
    {
      key: 'claim',
      header: 'Reviewer',
      priority: 'secondary',
      cell: (a) =>
        a.claim ? (
          <Badge tone={a.claim.isMine ? 'info' : 'neutral'}>
            {a.claim.isMine ? 'You' : a.claim.claimedByName}
          </Badge>
        ) : (
          <span className="muted">Unclaimed</span>
        ),
    },
  ];

  const rowActions = (a: ApplicationListItem): RowAction[] => [
    {
      label: 'Review',
      onClick: () => navigate(`/applications/${a.tradieUserId}`),
      variant: 'primary',
      primary: true,
    },
  ];

  return (
    <>
      <PageHeader
        title="Applications"
        description="Tradies with documents waiting for review, oldest first. Claim an application so nobody else works on it at the same time."
      />

      {isError && (
        <Banner variant="error" action={{ label: 'Retry', onClick: () => refetch() }}>
          Could not load applications: {describeApplicationError(error)}
        </Banner>
      )}

      <DataTable
        columns={columns}
        rows={data?.items}
        getRowKey={(a) => a.tradieUserId}
        isLoading={isLoading}
        rowActions={rowActions}
        onRowClick={(a) => navigate(`/applications/${a.tradieUserId}`)}
        empty="No applications awaiting review."
        pagination={
          data ? (
            <Pagination
              page={data.page}
              totalPages={data.totalPages}
              pageSize={data.pageSize}
              totalCount={data.totalCount}
              itemLabel="applications"
              onPageChange={setPage}
            />
          ) : undefined
        }
      />

      <p className="t-meta c-soft">
        Waiting time counts from the oldest document not yet reviewed: under 24 hours is on time,
        24 to 48 is due soon, 48 or more is overdue. A claim lapses after an hour.
      </p>
    </>
  );
};
