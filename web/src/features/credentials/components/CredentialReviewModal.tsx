import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { FileText } from 'lucide-react';
import { Modal } from '../../../components/Modal';
import { Button } from '../../../components/Button';
import { Badge } from '../../../components/Badge';
import { Banner } from '../../../components/Banner';
import { Field } from '../../../components/Field';
import {
  SERVICE_LINKABLE_TYPES,
  type PendingCredential,
  type ReviewCredentialRequest,
} from '../../../services/adminApi';
import { useAdminServices } from '../../settings/hooks/useServiceCatalog';
import { formatAge, formatDateTime } from '../../../utils/format';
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
import { safeHref } from '../../../utils/safeHref';

/** Mirrors `ReviewCredentialRequestValidator.RejectReason` (MaximumLength(500)). */
const REJECT_REASON_MAX = 500;

type ReviewMode = 'view' | 'approve' | 'reject';

interface CredentialReviewModalProps {
  credential: PendingCredential;
  busy: boolean;
  /** Builds and submits the review request; rejects on failure (the page shows the error). */
  onSubmit: (request: ReviewCredentialRequest) => Promise<void>;
  onClose: () => void;
}

/** Receipts/documents can be images or PDFs; other types (e.g. HEIC) get an open link. */
const docPath = (url: string) => url.split('?')[0].toLowerCase();
const isPdf = (url: string) => docPath(url).endsWith('.pdf');
const isImage = (url: string) => /\.(png|jpe?g|gif|webp|bmp|svg)$/.test(docPath(url));

/** What approving each document type does, shown before the reviewer commits. */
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

/**
 * Credential review dialog: the document itself plus the tradie's details, with
 * Approve / Reject in the footer. Choosing either swaps the footer for the
 * commit step — licence/insurance details and service link on approve, a
 * required reason on reject — while the document stays visible for reference.
 */
export const CredentialReviewModal: React.FC<CredentialReviewModalProps> = ({
  credential,
  busy,
  onSubmit,
  onClose,
}) => {
  const [mode, setMode] = useState<ReviewMode>('view');
  const [rejectReason, setRejectReason] = useState('');
  const [licence, setLicence] = useState<LicenceFormValues>(EMPTY_LICENCE_FORM);
  /** Service chosen in the approve step; '' means leave the link as it is. */
  const [linkServiceId, setLinkServiceId] = useState(
    credential.serviceId ? String(credential.serviceId) : '',
  );
  const { data: services } = useAdminServices();

  const isApprove = mode === 'approve';
  const isReject = mode === 'reject';
  const needsLicenceDetails = isApprove && credential.type === 'License';
  const needsInsuranceDetails = isApprove && credential.type === 'Insurance';
  const canLinkService =
    isApprove && SERVICE_LINKABLE_TYPES.includes(credential.type);
  const licenceError = needsLicenceDetails
    ? licenceFormError(licence, todayIso())
    : needsInsuranceDetails
      ? insuranceFormError(licence, todayIso())
      : null;
  const confirmDisabled =
    busy || (isReject && rejectReason.trim().length === 0) || licenceError !== null;

  const setLicenceField = (field: keyof LicenceFormValues, value: string) =>
    setLicence((prev) => ({ ...prev, [field]: value }));

  const handleConfirm = () => {
    // Only send a link when staff picked a different service than the one on file.
    const link: Pick<ReviewCredentialRequest, 'serviceId'> =
      canLinkService &&
      linkServiceId !== '' &&
      Number(linkServiceId) !== credential.serviceId
        ? { serviceId: Number(linkServiceId) }
        : {};
    const request: ReviewCredentialRequest = isReject
      ? { status: 'Rejected', rejectReason: rejectReason.trim() }
      : credential.type === 'License'
        ? { status: 'Approved', ...licenceRequestFields(licence), ...link }
        : credential.type === 'Insurance'
          ? { status: 'Approved', ...insuranceRequestFields(licence), ...link }
          : { status: 'Approved', ...link };
    void onSubmit(request);
  };

  const title =
    mode === 'view'
      ? `Review ${credential.type.toLowerCase()}`
      : `${isApprove ? 'Approve' : 'Reject'} ${credential.type.toLowerCase()}?`;

  return (
    <Modal
      open
      onClose={onClose}
      size="lg"
      title={title}
      footer={
        mode === 'view' ? (
          <>
            <Button kind="secondary" onClick={onClose}>
              Close
            </Button>
            <Button kind="danger-outline" onClick={() => setMode('reject')} disabled={busy}>
              Reject
            </Button>
            <Button kind="accent" onClick={() => setMode('approve')} disabled={busy}>
              Approve
            </Button>
          </>
        ) : (
          <>
            <Button kind="secondary" onClick={() => setMode('view')} disabled={busy}>
              Back
            </Button>
            <Button
              kind={isApprove ? 'accent' : 'danger'}
              onClick={handleConfirm}
              disabled={confirmDisabled}
              loading={busy}
            >
              {isApprove ? 'Approve' : 'Reject'}
            </Button>
          </>
        )
      }
    >
      <div className="stack">
        {credential.eligibilityWarning && (
          <Banner variant="warn" title="Check before approving">
            {credential.eligibilityWarning}
          </Banner>
        )}
        {mode !== 'view' && (
          <p>
            {isApprove
              ? approveMessage(credential)
              : `Reject ${credential.tradieName}'s ${credential.type.toLowerCase()}? They can upload a replacement document.`}
          </p>
        )}

        {/* Who and what is being reviewed */}
        <dl className="dl">
          <div>
            <dt>Tradie</dt>
            <dd>
              <Link to={`/users/${credential.tradieUserId}`} className="cell-link">
                {credential.tradieName}
              </Link>
              <span className="block t-meta muted">{credential.tradieEmail}</span>
            </dd>
          </div>
          <div>
            <dt>Trade</dt>
            <dd>
              {credential.tradeType ?? '—'}
              {credential.businessName && (
                <span className="block t-meta muted">{credential.businessName}</span>
              )}
            </dd>
          </div>
          <div>
            <dt>Credential</dt>
            <dd>
              <Badge tone="info">{credential.type}</Badge>
            </dd>
          </div>
          {SERVICE_LINKABLE_TYPES.includes(credential.type) && (
            <div>
              <dt>Service</dt>
              <dd>{credential.serviceName ?? 'Not linked'}</dd>
            </div>
          )}
          <div>
            <dt>File</dt>
            <dd>{credential.originalFileName || '—'}</dd>
          </div>
          <div>
            <dt>Submitted</dt>
            <dd>
              {formatAge(credential.submittedAtUtc)}
              <span className="block t-meta muted">
                {formatDateTime(credential.submittedAtUtc)}
              </span>
            </dd>
          </div>
        </dl>

        {/* The document itself */}
        {!credential.downloadUrl ? (
          <Banner variant="error">The file could not be loaded.</Banner>
        ) : isImage(credential.downloadUrl) ? (
          <div>
            <a href={safeHref(credential.downloadUrl)} target="_blank" rel="noopener noreferrer" className="block">
              <img
                src={credential.downloadUrl}
                alt={`${credential.type} document from ${credential.tradieName}`}
                className="receipt-img"
              />
            </a>
            <p className="t-meta c-soft">Tap the image to open it full size.</p>
          </div>
        ) : (
          <a
            href={safeHref(credential.downloadUrl)}
            target="_blank"
            rel="noopener noreferrer"
            className="btn btn-secondary btn-block"
          >
            <FileText size={20} aria-hidden="true" />
            {isPdf(credential.downloadUrl) ? 'Open document PDF' : 'Open document'}
          </a>
        )}

        {canLinkService && (
          <Field
            label="Service this covers"
            optional
            help="Links the document to one service, so a licence only unlocks the trade it was issued for. Leave unlinked for older uploads you cannot place."
          >
            {(a11y) => (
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
        {isReject && (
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
      </div>
    </Modal>
  );
};
