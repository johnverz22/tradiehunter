import React, { useState } from 'react';
import axios from 'axios';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { KNOWN_BOARDS } from '../../credentials/lib/licenceForm';
import { useAdminServices, useUpdateServiceRequirements } from '../hooks/useServiceRequirements';
import {
  REQUIRABLE_CREDENTIAL_TYPES,
  type AdminService,
  type CredentialType,
} from '../../../services/adminApi';

function describeError(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const data: unknown = error.response?.data;
    if (typeof data === 'object' && data !== null && 'message' in data) {
      return String((data as { message: unknown }).message);
    }
  }
  return 'Please try again.';
}

type ServiceDraft = Pick<
  AdminService,
  'requiresLicence' | 'licenceBoard' | 'requiresInsurance' | 'requiredCredentialTypes'
>;

const TYPE_HELP: Record<string, string> = {
  Certification: 'Trade certificate or qualification, approved for this service',
  Other: 'Any other approved document (not tied to a service)',
};

interface RowProps {
  service: AdminService;
  saving: boolean;
  onSave: (service: AdminService, next: ServiceDraft) => void;
}

const ServiceRow: React.FC<RowProps> = ({ service, saving, onSave }) => {
  const [requiresLicence, setRequiresLicence] = useState(service.requiresLicence);
  const [board, setBoard] = useState(service.licenceBoard ?? '');
  const [requiresInsurance, setRequiresInsurance] = useState(service.requiresInsurance);
  const [requiredTypes, setRequiredTypes] = useState<CredentialType[]>(service.requiredCredentialTypes ?? []);

  const toggleType = (type: CredentialType, on: boolean) =>
    setRequiredTypes((prev) => (on ? [...prev, type] : prev.filter((t) => t !== type)));
  const sameTypes =
    requiredTypes.length === (service.requiredCredentialTypes ?? []).length &&
    requiredTypes.every((t) => (service.requiredCredentialTypes ?? []).includes(t));

  const dirty =
    requiresLicence !== service.requiresLicence ||
    requiresInsurance !== service.requiresInsurance ||
    !sameTypes ||
    (requiresLicence && board.trim().toUpperCase() !== (service.licenceBoard ?? ''));
  const boardMissing = requiresLicence && board.trim() === '';

  return (
    <div className="stack" style={{ paddingBlock: 'var(--sp-3)' }}>
      <div>
        <span className="t-title">{service.name}</span>
        <span className="block t-meta muted">{service.category}</span>
      </div>
      <div className="grid c2">
        <label className="choice">
          <input
            type="checkbox"
            className="check"
            checked={requiresLicence}
            onChange={(e) => setRequiresLicence(e.target.checked)}
          />
          Needs a licence
        </label>
        <label className="choice">
          <input
            type="checkbox"
            className="check"
            checked={requiresInsurance}
            onChange={(e) => setRequiresInsurance(e.target.checked)}
          />
          Needs insurance (hidden from tradies without a current certificate)
        </label>
      </div>
      <fieldset className="stack" style={{ border: 0, padding: 0, margin: 0 }}>
        <legend className="label">Also needs an approved</legend>
        <div className="grid c2">
          {REQUIRABLE_CREDENTIAL_TYPES.map((type) => (
            <label key={type} className="choice">
              <input
                type="checkbox"
                className="check"
                checked={requiredTypes.includes(type)}
                onChange={(e) => toggleType(type, e.target.checked)}
              />
              {type === 'Certification' ? 'Certification' : 'Other document'}
              <span className="block t-meta muted">{TYPE_HELP[type]}</span>
            </label>
          ))}
        </div>
      </fieldset>
      {requiresLicence && (
        <Field
          label="Licence board"
          help="Only a licence from this board unlocks the service."
          error={boardMissing ? 'Enter a board.' : undefined}
        >
          {(a11y) => (
            <>
              <input
                {...a11y}
                className="field"
                list={`boards-${service.id}`}
                value={board}
                maxLength={20}
                onChange={(e) => setBoard(e.target.value)}
              />
              <datalist id={`boards-${service.id}`}>
                {KNOWN_BOARDS.map((b) => (
                  <option key={b} value={b} />
                ))}
              </datalist>
            </>
          )}
        </Field>
      )}
      <div>
        <Button
          kind="secondary"
          size="sm"
          disabled={!dirty || boardMissing}
          loading={saving}
          onClick={() =>
            onSave(service, {
              requiresLicence,
              licenceBoard: requiresLicence ? board.trim().toUpperCase() : null,
              requiresInsurance,
              requiredCredentialTypes: requiredTypes,
            })
          }
        >
          Save {service.name}
        </Button>
      </div>
    </div>
  );
};

/** 13b D1/D2: which services need a licence (and from which board) or insurance. */
export const ServiceRequirementsCard: React.FC = () => {
  const { data, isLoading, isError } = useAdminServices();
  const update = useUpdateServiceRequirements();
  const [savedName, setSavedName] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const save = async (
    service: AdminService,
    next: ServiceDraft,
  ) => {
    setSavedName(null);
    setError(null);
    try {
      await update.mutateAsync({
        id: service.id,
        request: {
          requiresLicence: next.requiresLicence,
          licenceBoard: next.licenceBoard ?? undefined,
          requiresInsurance: next.requiresInsurance,
          requiredCredentialTypes: next.requiredCredentialTypes,
        },
      });
      setSavedName(service.name);
    } catch (err) {
      setError(`Could not save ${service.name}: ${describeError(err)}`);
    }
  };

  return (
    <section className="card" aria-labelledby="service-requirements-title">
      <div className="card-head">
        <h2 id="service-requirements-title">Service requirements</h2>
      </div>
      <div className="card-body stack">
        <p className="t-meta c-soft">
          Changes apply to new matches straight away. Defaults follow NZ rules for restricted work
          and are not legal advice; have a qualified adviser confirm them.
        </p>
        {isLoading && (
          <p className="muted" role="status" aria-busy="true">
            Loading services…
          </p>
        )}
        {isError && <Banner variant="error">Could not load services.</Banner>}
        {savedName && <Banner variant="success">Saved {savedName}.</Banner>}
        {error && <Banner variant="error">{error}</Banner>}
        {data?.map((service) => (
          <ServiceRow
            // Remount when the saved values change so the row's draft resets to them.
            key={`${service.id}-${service.requiresLicence}-${service.licenceBoard ?? ''}-${service.requiresInsurance}-${(service.requiredCredentialTypes ?? []).join('+')}`}
            service={service}
            saving={update.isPending && update.variables?.id === service.id}
            onSave={save}
          />
        ))}
      </div>
    </section>
  );
};
