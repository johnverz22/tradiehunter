import React, { useState } from 'react';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { Modal } from '../../../components/Modal';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { useSaveService } from '../hooks/useServiceCatalog';
import { flattenTree } from '../lib/categoryTree';
import { describeError } from '../lib/describeError';
import { CategorySelect } from './CategorySelect';
import { RequirementFields, type Requirements } from './RequirementFields';

interface Props {
  tree: ServiceCategory[];
  /** Omit to create. */
  service?: AdminService;
  /** Preselected category when creating. */
  categoryId: number | null;
  onClose: () => void;
}

export const ServiceFormModal: React.FC<Props> = ({ tree, service, categoryId, onClose }) => {
  const save = useSaveService();
  const [name, setName] = useState(service?.name ?? '');
  const [category, setCategory] = useState(service?.categoryId ?? categoryId);
  const [requirements, setRequirements] = useState<Requirements>({
    requiresLicence: service?.requiresLicence ?? false,
    licenceBoard: service?.licenceBoard ?? '',
    requiresInsurance: service?.requiresInsurance ?? false,
    requiredCredentialTypes: service?.requiredCredentialTypes ?? [],
  });

  const incomplete =
    !name.trim() ||
    category === null ||
    (requirements.requiresLicence && !requirements.licenceBoard.trim());

  const submit = () => {
    if (category === null) return;
    save.mutate(
      {
        id: service?.id,
        request: {
          name: name.trim(),
          categoryId: category,
          ...requirements,
          licenceBoard: requirements.requiresLicence
            ? requirements.licenceBoard.trim().toUpperCase()
            : null,
        },
      },
      { onSuccess: onClose },
    );
  };

  return (
    <Modal
      open
      size="lg"
      onClose={onClose}
      title={service ? `Edit ${service.name}` : 'New service'}
      footer={
        <>
          <Button kind="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="accent" disabled={incomplete} loading={save.isPending} onClick={submit}>
            {service ? 'Save service' : 'Create service'}
          </Button>
        </>
      }
    >
      <div className="stack">
        {save.isError && <Banner variant="error">{describeError(save.error)}</Banner>}
        <Field label="Name">
          {(a11y) => (
            <input
              {...a11y}
              className="field"
              value={name}
              maxLength={100}
              onChange={(e) => setName(e.target.value)}
            />
          )}
        </Field>
        <Field label="Category">
          {(a11y) => (
            <CategorySelect
              {...a11y}
              options={flattenTree(tree)}
              value={category}
              emptyLabel="Choose a category"
              onChange={setCategory}
            />
          )}
        </Field>
        <RequirementFields value={requirements} onChange={setRequirements} />
      </div>
    </Modal>
  );
};
