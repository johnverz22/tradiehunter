import React, { useState } from 'react';
import { Banner } from '../../../components/Banner';
import { Button } from '../../../components/Button';
import { ConfirmModal } from '../../../components/ConfirmModal';
import { PageHeader } from '../../../components/PageHeader';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { CategoryFormModal } from '../components/CategoryFormModal';
import { CategoryNode, type CatalogActions } from '../components/CategoryNode';
import { ServiceFormModal } from '../components/ServiceFormModal';
import {
  useAdminServices,
  useDeleteCategory,
  useDeleteService,
  useSaveCategory,
  useServiceCategories,
} from '../hooks/useServiceCatalog';
import { flattenTree } from '../lib/categoryTree';
import { describeError } from '../lib/describeError';

type Dialog =
  | { kind: 'category'; category?: ServiceCategory }
  | { kind: 'service'; service?: AdminService; categoryId: number | null }
  | { kind: 'delete-category'; category: ServiceCategory }
  | { kind: 'delete-service'; service: AdminService };

export const ServicesPage: React.FC = () => {
  const categories = useServiceCategories();
  const services = useAdminServices();
  const saveCategory = useSaveCategory();
  const deleteCategory = useDeleteCategory();
  const deleteService = useDeleteService();
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [error, setError] = useState<string | null>(null);
  const close = () => setDialog(null);

  const onError = (e: unknown) => setError(describeError(e));
  const update = (c: ServiceCategory, patch: { sortOrder?: number; isActive?: boolean }) => {
    setError(null);
    saveCategory.mutate(
      {
        id: c.id,
        request: {
          name: c.name,
          description: c.description,
          parentId: c.parentId,
          isActive: c.isActive,
          ...patch,
        },
      },
      { onError },
    );
  };

  const actions: CatalogActions = {
    editCategory: (category) => setDialog({ kind: 'category', category }),
    moveCategory: (category, sortOrder) => update(category, { sortOrder }),
    toggleCategory: (category) => update(category, { isActive: !category.isActive }),
    deleteCategory: (category) => setDialog({ kind: 'delete-category', category }),
    addService: (categoryId) => setDialog({ kind: 'service', categoryId }),
    editService: (service) =>
      setDialog({ kind: 'service', service, categoryId: service.categoryId }),
    deleteService: (service) => setDialog({ kind: 'delete-service', service }),
  };

  const confirmDelete = () => {
    setError(null);
    if (dialog?.kind === 'delete-category') deleteCategory.mutate(dialog.category.id, { onError });
    if (dialog?.kind === 'delete-service') deleteService.mutate(dialog.service.id, { onError });
    close();
  };

  const tree = categories.data ?? [];
  // The dialogs only offer top-level categories.
  const roots = tree.map((c) => ({ ...c, children: [] }));
  const rootId = (id: number | null) =>
    tree.find((r) => flattenTree([r]).some((f) => f.category.id === id))?.id ?? id;
  const deleting =
    dialog?.kind === 'delete-category'
      ? dialog.category.name
      : dialog?.kind === 'delete-service'
        ? dialog.service.name
        : null;

  return (
    <>
      <PageHeader
        title="Services"
        description="Service categories, services and what a tradie needs to be offered each one."
        actions={
          <>
            <Button kind="secondary" onClick={() => setDialog({ kind: 'category' })}>
              New category
            </Button>
            <Button kind="accent" onClick={() => setDialog({ kind: 'service', categoryId: null })}>
              New service
            </Button>
          </>
        }
      />

      <p className="t-meta c-soft">
        Requirement changes apply to new matches straight away. Defaults follow NZ rules for
        restricted work and are not legal advice; have a qualified adviser confirm them. Deactivating
        a category hides its services from new jobs; existing jobs are unaffected.
      </p>

      {error && <Banner variant="error">{error}</Banner>}
      {(categories.isError || services.isError) && (
        <Banner variant="error">Could not load the service catalog.</Banner>
      )}
      {(categories.isLoading || services.isLoading) && (
        <p className="muted" role="status" aria-busy="true">
          Loading services…
        </p>
      )}

      {categories.data && services.data && (
        <section className="card" aria-label="Service catalog">
          <ul className="card-body tree">
            {tree.map((category, index) => (
              <CategoryNode
                key={category.id}
                category={category}
                index={index}
                siblingCount={tree.length}
                services={services.data}
                busy={saveCategory.isPending}
                actions={actions}
              />
            ))}
          </ul>
        </section>
      )}

      {dialog?.kind === 'category' && (
        <CategoryFormModal
          category={dialog.category}
          onClose={close}
        />
      )}
      {dialog?.kind === 'service' && (
        <ServiceFormModal
          tree={roots}
          service={dialog.service && { ...dialog.service, categoryId: rootId(dialog.service.categoryId)! }}
          categoryId={rootId(dialog.categoryId)}
          onClose={close}
        />
      )}
      <ConfirmModal
        open={deleting !== null}
        title={`Delete ${deleting ?? ''}?`}
        message="This cannot be undone. Anything still in use is kept and you will be told why."
        confirmLabel="Delete"
        destructive
        onConfirm={confirmDelete}
        onCancel={close}
      />
    </>
  );
};
