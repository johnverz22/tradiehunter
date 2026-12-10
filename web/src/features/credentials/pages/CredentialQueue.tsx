import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import axios from 'axios';
import { ExternalLink } from 'lucide-react';
import { PageHeader } from '../../../components/PageHeader';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { Field } from '../../../components/Field';
import { DataTable, type ColumnDef, type RowAction } from '../../../components/DataTable';
import { Pagination } from '../../../components/Pagination';
import { ConfirmModal } from '../../../components/ConfirmModal';
import { useCredentialQueue, useReviewCredential } from '../hooks/useCredentials';
import { useAdminServices } from '../../settings/hooks/useServiceCatalog';
import {
  SERVICE_LINKABLE_TYPES,
  type PendingCredential,
  type ReviewCredentialRequest,
  type ReviewedCredential,
} from '../../../services/adminApi';
import { formatAge, formatDate } from '../../../utils/format';
import {
  EMPTY_LICENCE_FORM,
  KNOWN_BOARDS,
  insuranceFormError,
  insuranceRequestFields,
  licenceFormError,
  licenceRequestFields,
  todayIso,
  type LicenceFormValues,
} from '../lib/licenceForm';

const PAGE_SIZE = 20;
/** Mirrors `ReviewCredentialRequestValidator.RejectReason` (MaximumLength(500)). */
const REJECT_REASON_MAX = 500;

type ReviewKind = 'approve' | 'reject';

interface PendingAction {
  kind: ReviewKind;
  credential: PendingCredential;
}

/**
 * The backend answers 400/404 with `{ message }` and validation failures with a
 * FluentValidation error array — surface whichever one it sent.
 */
function describeReviewError(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status;

    if (!error.response) {
      return `Cannot reach the API at ${error.config?.baseURL ?? 'the configured URL'}. Check the backend is running and VITE_API_URL is correct.`;
    }

    const data: unknown = error.response.data;
    if (Array.isArray(data)) {
      const firstError = data.find(
        (entry) => typeof entry === 'object' && entry !== null && 'errorMessage' in entry,
      ) as { errorMessage?: unknown } | undefined;
      if (firstError?.errorMessage) return String(firstError.errorMessage);
    }
    if (typeof data === 'object' && data !== null && 'message' in data) {
      return String((data as { message: unknown }).message);
    }

    if (status === 401 || status === 403)
      return 'Your session is not authorized to review credentials (401/403). Try logging in again.';
    if (status === 404) return 'That credential no longer exists (404). Reload the queue.';
    return `Request failed with status ${status}.`;
  }
  return error instanceof Error ? error.message : 'Unknown error.';
}

/** Confirmation line shown after a successful review — verification state comes from the backend. */
function reviewSummary(reviewed: ReviewedCredential): string {
  const name = reviewed.tradieName;
  const what = `${name}'s ${reviewed.type.toLowerCase()}`;
  if (reviewed.status === 'Approved') {
    if (reviewed.type === 'Identity') return `Approved ${what}. ${name} is verified.`;
    if (reviewed.type === 'License') {
      return `Approved ${what}. It unlocks ${reviewed.licenceBoard ?? ''} services until ${formatDate(reviewed.licenceExpiresUtc)}. ${name} ${reviewed.tradieIsVerified ? 'is verified' : 'is not verified until their identity is approved'}.`;
    }
    if (reviewed.type === 'Insurance') {
      return `Approved ${what}. The insurance badge shows until ${formatDate(reviewed.licenceExpiresUtc)}. This does not change whether ${name} is verified.`;
    }
    return `Approved ${what}. This does not change whether ${name} is verified.`;
  }
  if (reviewed.type !== 'Identity') return `Rejected ${what}. ${name}'s verification is unchanged.`;
  return reviewed.tradieIsVerified
    ? `Rejected ${what}. ${name} still has another approved identity document.`
    : `Rejected ${what}. ${name} is no longer verified.`;
}

/** What approving each document type does, shown in the confirmation dialog. */
function approveMessage(c: PendingCredential): string {
  const what = `${c.tradieName}'s ${c.type.toLowerCase()}`;
  switch (c.type) {
    case 'Identity':
      return `Approve ${what}? The tradie becomes verified. Check the name matches their profile and payout account name.`;
    case 'License':
      return `Approve ${what}? It unlocks only the services that need a licence from the board you enter. Check the licence on the public register first.`;
    case 'Insurance':
      return `Approve ${what}? The insurance badge shows until the expiry date you enter. This does not change whether the tradie is verified.`;
    default:
      return `Approve ${what}? This does not change whether the tradie is verified.`;
  }
}

export const CredentialQueue: React.FC = () => {
  const [page, setPage] = useState(1);
  const [pendingAction, setPendingAction] = useState<PendingAction | null>(null);
  const [rejectReason, setRejectReason] = useState('');
  const [licence, setLicence] = useState<LicenceFormValues>(EMPTY_LICENCE_FORM);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  /** Service chosen in the approve dialog; '' means leave the link as it is. */
  const [linkServiceId, setLinkServiceId] = useState('');
  const { data: services } = useAdminServices();

  const {
    data,
    isLoading,
    isError,
    error: queryError,
    refetch,
  } = useCredentialQueue({ page, pageSize: PAGE_SIZE });
  const reviewMutation = useReviewCredential();

  const openAction = (kind: ReviewKind, credential: PendingCredential) => {
    setSuccessMessage(null);
    setActionError(null);
    setRejectReason('');
    setLicence(EMPTY_LICENCE_FORM);
    setLinkServiceId(credential.serviceId ? String(credential.serviceId) : '');
    setPendingAction({ kind, credential });
  };

  const closeAction = () => {
    setPendingAction(null);
    setRejectReason('');
  };

  const handleConfirm = async () => {
    if (!pendingAction) return;
    const { kind, credential } = pendingAction;
    setActionError(null);

    try {
      // Only send a link when staff picked a different service than the one on file.
      const link: Pick<ReviewCredentialRequest, 'serviceId'> =
        kind === 'approve' &&
        SERVICE_LINKABLE_TYPES.includes(credential.type) &&
        linkServiceId !== '' &&
        Number(linkServiceId) !== credential.serviceId
          ? { serviceId: Number(linkServiceId) }
          : {};
      const reviewed = await reviewMutation.mutateAsync({
        id: credential.id,
        request:
          kind === 'reject'
            ? { status: 'Rejected', rejectReason: rejectReason.trim() }
            : credential.type === 'License'
              ? { status: 'Approved', ...licenceRequestFields(licence), ...link }
              : credential.type === 'Insurance'
                ? { status: 'Approved', ...insuranceRequestFields(licence), ...link }
                : { status: 'Approved', ...link },
      });
      setSuccessMessage(reviewSummary(reviewed));
      // Reviewing the only row left on a page would leave it empty — step back.
      if (data && data.items.length === 1 && page > 1) setPage(page - 1);
    } catch (err) {
      setActionError(
        `Could not ${kind} ${credential.tradieName}'s ${credential.type.toLowerCase()}: ${describeReviewError(err)}`,
      );
    } finally {
      closeAction();
    }
  };

  const needsLicenceDetails =
    pendingAction?.kind === 'approve' && pendingAction.credential.type === 'License';
  const needsInsuranceDetails =
    pendingAction?.kind === 'approve' && pendingAction.credential.type === 'Insurance';
  const licenceError = needsLicenceDetails
    ? licenceFormError(licence, todayIso())
    : needsInsuranceDetails
      ? insuranceFormError(licence, todayIso())
      : null;
  const setLicenceField = (field: keyof LicenceFormValues, value: string) =>
    setLicence((prev) => ({ ...prev, [field]: value }));

  const busyId = reviewMutation.isPending ? reviewMutation.variables?.id : undefined;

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
    {
      key: 'document',
      header: 'Document',
      priority: 'secondary',
      cell: (credential) => (
        <a
          href={credential.downloadUrl}
          target="_blank"
          rel="noopener noreferrer"
          className="cell-link inline-flex items-center gap-1.5"
        >
          <ExternalLink size={16} aria-hidden="true" />
          <span className="truncate max-w-[200px]">
            {credential.originalFileName || 'View document'}
          </span>
        </a>
      ),
    },
  ];

  const rowActions = (credential: PendingCredential): RowAction[] => [
    {
      label: 'Approve',
      onClick: () => openAction('approve', credential),
      variant: 'primary',
      disabled: busyId === credential.id,
      primary: true,
    },
    {
      label: 'Reject',
      onClick: () => openAction('reject', credential),
      variant: 'danger',
      disabled: busyId === credential.id,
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

      {/* Approve / reject confirmation */}
      {pendingAction && (
        <ConfirmModal
          open
          destructive={pendingAction.kind === 'reject'}
          title={
            pendingAction.kind === 'approve'
              ? `Approve ${pendingAction.credential.type.toLowerCase()}?`
              : `Reject ${pendingAction.credential.type.toLowerCase()}?`
          }
          message={
            pendingAction.kind === 'approve'
              ? approveMessage(pendingAction.credential)
              : `Reject ${pendingAction.credential.tradieName}'s ${pendingAction.credential.type.toLowerCase()}? They can upload a replacement document.`
          }
          confirmLabel={pendingAction.kind === 'approve' ? 'Approve' : 'Reject'}
          confirmDisabled={
            (pendingAction.kind === 'reject' && rejectReason.trim().length === 0) ||
            licenceError !== null
          }
          onConfirm={handleConfirm}
          onCancel={closeAction}
        >
          {pendingAction.credential.eligibilityWarning && (
            <Banner variant="warn" title="Check before approving">
              {pendingAction.credential.eligibilityWarning}
            </Banner>
          )}
          {pendingAction.kind === 'approve' &&
            SERVICE_LINKABLE_TYPES.includes(pendingAction.credential.type) && (
              <Field
                label="Service this covers"
                optional
                help="Links the document to one service, so a licence only unlocks the trade it was issued for. Leave unlinked for older uploads you cannot place."
              >
                {(a11y) => (
                  <span className="select-wrap">
                    <select
                      {...a11y}
                      className="select"
                      value={linkServiceId}
                      onChange={(e) => setLinkServiceId(e.target.value)}
                    >
                      <option value="">Not linked</option>
                      {services?.map((s) => (
                        <option key={s.id} value={s.id}>
                          {s.name}
                        </option>
                      ))}
                    </select>
                  </span>
                )}
              </Field>
            )}
          {needsLicenceDetails && (
            <div className="stack">
              <div className="grid c2">
                <Field label="Board" help="The register you checked, e.g. EWRB or PGDB.">
                  {(a11y) => (
                    <>
                      <input
                        {...a11y}
                        className="field"
                        list="licence-boards"
                        value={licence.board}
                        maxLength={20}
                        autoFocus
                        data-autofocus
                        onChange={(e) => setLicenceField('board', e.target.value)}
                      />
                      <datalist id="licence-boards">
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
                <Field label="Expiry date" error={licence.expiresOn ? (licenceError?.includes('expired') ? licenceError : undefined) : undefined}>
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
            </div>
          )}
          {needsInsuranceDetails && (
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
          {pendingAction.kind === 'reject' && (
            <Field
              label="Reason for rejection"
              help={`Required. Stored on the credential so the tradie can see what to fix. ${rejectReason.length}/${REJECT_REASON_MAX} characters.`}
            >
              {(a11y) => (
                <textarea
                  {...a11y}
                  value={rejectReason}
                  onChange={(e) => setRejectReason(e.target.value)}
                  rows={3}
                  maxLength={REJECT_REASON_MAX}
                  autoFocus
                  data-autofocus
                  placeholder="e.g. Licence expired — please upload the current one."
                  className="textarea"
                />
              )}
            </Field>
          )}
        </ConfirmModal>
      )}
    </>
  );
};
