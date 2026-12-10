import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { PageHeader } from '../../../components/PageHeader';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { DataTable, type ColumnDef, type RowAction } from '../../../components/DataTable';
import { Pagination } from '../../../components/Pagination';
import { CredentialReviewModal } from '../components/CredentialReviewModal';
import { useCredentialQueue, useReviewCredential } from '../hooks/useCredentials';
import {
  SERVICE_LINKABLE_TYPES,
  type PendingCredential,
  type ReviewCredentialRequest,
} from '../../../services/adminApi';
import { formatAge } from '../../../utils/format';
import { describeReviewError, reviewSummary } from '../lib/reviewMessages';

const PAGE_SIZE = 20;

export const CredentialQueue: React.FC = () => {
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<PendingCredential | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const {
    data,
    isLoading,
    isError,
    error: queryError,
    refetch,
  } = useCredentialQueue({ page, pageSize: PAGE_SIZE });
  const reviewMutation = useReviewCredential();

  const openReview = (credential: PendingCredential) => {
    setSuccessMessage(null);
    setActionError(null);
    setSelected(credential);
  };

  const handleSubmit = async (request: ReviewCredentialRequest) => {
    if (!selected) return;
    const { id, tradieName, type } = selected;
    const kind = request.status === 'Approved' ? 'approve' : 'reject';

    try {
      const reviewed = await reviewMutation.mutateAsync({ id, request });
      setSuccessMessage(reviewSummary(reviewed));
      // Reviewing the only row left on a page would leave it empty — step back.
      if (data && data.items.length === 1 && page > 1) setPage(page - 1);
      setSelected(null);
    } catch (err) {
      setActionError(
        `Could not ${kind} ${tradieName}'s ${type.toLowerCase()}: ${describeReviewError(err)}`,
      );
      setSelected(null);
    }
  };

  const busy = reviewMutation.isPending;

  const columns: ColumnDef<PendingCredential>[] = [
    {
      key: 'tradie',
      header: 'Tradie',
      priority: 'primary',
      cell: (credential) => (
        <div>
          <Link to={`/users/${credential.tradieUserId}`} className="cell-link">
            {credential.tradieName}
          </Link>
          <span className="block t-meta muted">{credential.tradieEmail}</span>
        </div>
      ),
    },
    {
      key: 'trade',
      header: 'Trade',
      priority: 'secondary',
      cell: (credential) => (
        <div>
          <span>{credential.tradeType ?? '—'}</span>
          {credential.businessName && (
            <span className="block t-meta muted">{credential.businessName}</span>
          )}
        </div>
      ),
    },
    {
      key: 'type',
      header: 'Credential',
      priority: 'secondary',
      cell: (credential) => (
        <Badge tone="info">{credential.type}</Badge>
      ),
    },
    {
      key: 'service',
      header: 'Service',
      priority: 'secondary',
      cell: (credential) => (
        <div>
          {SERVICE_LINKABLE_TYPES.includes(credential.type) ? (
            credential.serviceName ? (
              <span>{credential.serviceName}</span>
            ) : (
              <span className="muted">Not linked</span>
            )
          ) : (
            <span className="muted">—</span>
          )}
          {credential.eligibilityWarning && (
            <span className="block" style={{ marginBlockStart: 'var(--sp-1)' }}>
              <Badge tone="warn">Check services</Badge>
              <span className="block t-meta muted">{credential.eligibilityWarning}</span>
            </span>
          )}
        </div>
      ),
    },
    {
      key: 'submitted',
      header: 'Waiting',
      priority: 'secondary',
      cell: (credential) => <span>{formatAge(credential.submittedAtUtc)}</span>,
    },
  ];

  const rowActions = (credential: PendingCredential): RowAction[] => [
    {
      label: 'Review',
      onClick: () => openReview(credential),
    },
  ];

  return (
    <>
      {/* Header */}
      <PageHeader
        title="Credential queue"
        description="Review tradie documents, oldest first. An approved Identity document verifies the tradie. An approved licence unlocks only the services that need a licence from its board."
      />

      {successMessage && (
        <Banner variant="success">{successMessage}</Banner>
      )}

      {actionError && (
        <Banner variant="error">{actionError}</Banner>
      )}

      {isError && (
        <Banner
          variant="error"
          action={{ label: 'Retry', onClick: () => refetch() }}
        >
          Could not load the credential queue: {describeReviewError(queryError)}
        </Banner>
      )}

      {/* Queue table */}
      <DataTable
        columns={columns}
        rows={data?.items}
        getRowKey={(c) => c.id}
        isLoading={isLoading}
        onRowClick={openReview}
        rowActions={rowActions}
        empty="No credentials awaiting review."
        pagination={
          data ? (
            <Pagination
              page={data.page}
              totalPages={data.totalPages}
              pageSize={data.pageSize}
              totalCount={data.totalCount}
              itemLabel="credentials"
              onPageChange={setPage}
            />
          ) : undefined
        }
      />

      <p className="t-meta c-soft">
        Document links are private-bucket URLs that expire 15 minutes after the queue was loaded.
      </p>

      {/* Document review + approve / reject */}
      {selected && (
        <CredentialReviewModal
          key={selected.id}
          credential={selected}
          busy={busy}
          onSubmit={handleSubmit}
          onClose={() => setSelected(null)}
        />
      )}
    </>
  );
};
