import React, { useId } from 'react';
import { Field } from '../../../components/Field';
import { KNOWN_BOARDS } from '../../credentials/lib/licenceForm';
import { REQUIRABLE_CREDENTIAL_TYPES, type CredentialType } from '../../../services/adminApi';

export interface Requirements {
  requiresLicence: boolean;
  licenceBoard: string;
  requiresInsurance: boolean;
  requiredCredentialTypes: CredentialType[];
}

const TYPE_HELP: Record<string, string> = {
  Certification: 'Trade certificate or qualification, approved for this service',
  Other: 'Any other approved document (not tied to a service)',
};

interface Props {
  value: Requirements;
  onChange: (next: Requirements) => void;
}

/** Licence, insurance and credential requirements of one service (13b D1/D2). */
export const RequirementFields: React.FC<Props> = ({ value, onChange }) => {
  const boardsId = useId();
  const set = (patch: Partial<Requirements>) => onChange({ ...value, ...patch });
  const toggleType = (type: CredentialType, on: boolean) =>
    set({
      requiredCredentialTypes: on
        ? [...value.requiredCredentialTypes, type]
        : value.requiredCredentialTypes.filter((t) => t !== type),
    });

  return (
    <div className="stack">
      <label className="choice">
        <input
          type="checkbox"
          className="check"
          checked={value.requiresLicence}
          onChange={(e) => set({ requiresLicence: e.target.checked })}
        />
        Needs a licence
      </label>
      {value.requiresLicence && (
        <Field
          label="Licence board"
          help="Only a licence from this board unlocks the service."
          error={value.licenceBoard.trim() === '' ? 'Enter a board.' : undefined}
        >
          {(a11y) => (
            <>
              <input
                {...a11y}
                className="field"
                list={boardsId}
                value={value.licenceBoard}
                maxLength={20}
                onChange={(e) => set({ licenceBoard: e.target.value })}
              />
              <datalist id={boardsId}>
                {KNOWN_BOARDS.map((b) => (
                  <option key={b} value={b} />
                ))}
              </datalist>
            </>
          )}
        </Field>
      )}
      <label className="choice">
        <input
          type="checkbox"
          className="check"
          checked={value.requiresInsurance}
          onChange={(e) => set({ requiresInsurance: e.target.checked })}
        />
        Needs insurance (hidden from tradies without a current certificate)
      </label>
      <fieldset className="stack" style={{ border: 0, padding: 0, margin: 0 }}>
        <legend className="label">Also needs an approved</legend>
        {REQUIRABLE_CREDENTIAL_TYPES.map((type) => (
          <label key={type} className="choice">
            <input
              type="checkbox"
              className="check"
              checked={value.requiredCredentialTypes.includes(type)}
              onChange={(e) => toggleType(type, e.target.checked)}
            />
            {type === 'Certification' ? 'Certification' : 'Other document'}
            <span className="block t-meta muted">{TYPE_HELP[type]}</span>
          </label>
        ))}
      </fieldset>
    </div>
  );
};
