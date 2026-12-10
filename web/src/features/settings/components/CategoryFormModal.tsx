import React, { useState } from 'react';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { Modal } from '../../../components/Modal';
import type { ServiceCategory } from '../../../services/adminApi';
import { useSaveCategory } from '../hooks/useServiceCatalog';
import { describeError } from '../lib/describeError';

interface Props {
  /** Omit to create. */
  category?: ServiceCategory;
  onClose: () => void;
}

export const CategoryFormModal: React.FC<Props> = ({ category, onClose }) => {
  const save = useSaveCategory();
  const [name, setName] = useState(category?.name ?? '');
  const [description, setDescription] = useState(category?.description ?? '');

  const submit = () =>
    save.mutate(
      {
        id: category?.id,
        request: {
          name: name.trim(),
          description: description.trim() || null,
          parentId: null,
          isActive: category?.isActive ?? true,
        },
      },
      { onSuccess: onClose },
    );

  return (
    <Modal
      open
      onClose={onClose}
      title={category ? `Edit ${category.name}` : 'New category'}
      footer={
        <>
          <Button kind="secondary" onClick={onClose}>
            Cancel
          </Button>
          <Button kind="accent" disabled={!name.trim()} loading={save.isPending} onClick={submit}>
            {category ? 'Save category' : 'Create category'}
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
        <Field label="Description" optional>
          {(a11y) => (
            <input
              {...a11y}
              className="field"
              value={description}
              maxLength={500}
              onChange={(e) => setDescription(e.target.value)}
            />
          )}
        </Field>
      </div>
    </Modal>
  );
};
