import React, { useState } from 'react';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { Field } from '../../../components/Field';
import { Modal } from '../../../components/Modal';
import type { ServiceCategory } from '../../../services/adminApi';
import { useSaveCategory } from '../hooks/useServiceCatalog';
import { parentOptions } from '../lib/categoryTree';
import { describeError } from '../lib/describeError';
import { CategorySelect } from './CategorySelect';

interface Props {
  tree: ServiceCategory[];
  /** Omit to create. */
  category?: ServiceCategory;
  /** Preselected parent when creating. */
  parentId: number | null;
  onClose: () => void;
}

export const CategoryFormModal: React.FC<Props> = ({ tree, category, parentId, onClose }) => {
  const save = useSaveCategory();
  const [name, setName] = useState(category?.name ?? '');
  const [description, setDescription] = useState(category?.description ?? '');
  const [parent, setParent] = useState(category ? category.parentId : parentId);

  const submit = () =>
    save.mutate(
      {
        id: category?.id,
        request: {
          name: name.trim(),
          description: description.trim() || null,
          parentId: parent,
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
        <Field
          label="Parent category"
          help={
            category?.isBuiltIn
              ? 'Built-in trades stay at the top level.'
              : 'Sub-categories and services move with the category.'
          }
        >
          {(a11y) => (
            <CategorySelect
              {...a11y}
              options={parentOptions(tree, category)}
              value={parent}
              emptyLabel="Top level"
              disabled={category?.isBuiltIn}
              onChange={setParent}
            />
          )}
        </Field>
      </div>
    </Modal>
  );
};
