import React, { useState } from 'react';
import { ChevronDown, ChevronRight, Eye, MoreHorizontal } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Button, IconButton } from '../../../components/Button';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { flattenTree } from '../lib/categoryTree';
import { ServiceDetailModal } from './ServiceDetailModal';

export interface CatalogActions {
  editCategory: (category: ServiceCategory) => void;
  moveCategory: (category: ServiceCategory, position: number) => void;
  toggleCategory: (category: ServiceCategory) => void;
  deleteCategory: (category: ServiceCategory) => void;
  addService: (categoryId: number) => void;
  editService: (service: AdminService) => void;
  deleteService: (service: AdminService) => void;
}

interface Props {
  category: ServiceCategory;
  index: number;
  siblingCount: number;
  services: AdminService[];
  busy: boolean;
  actions: CatalogActions;
}

const requirementSummary = (s: AdminService): string =>
  [
    s.requiresLicence ? `Licence: ${s.licenceBoard}` : null,
    s.requiresInsurance ? 'Insurance' : null,
    ...s.requiredCredentialTypes.map((t) => (t === 'Other' ? 'Other document' : t)),
  ]
    .filter(Boolean)
    .join(' · ') || 'No requirements';

const closeTreeMenu = (e: React.MouseEvent<HTMLElement>) =>
  e.currentTarget.closest('details')?.removeAttribute('open');

export const CategoryNode: React.FC<Props> = (props) => {
  const { category, index, siblingCount, services, busy, actions } = props;
  const [open, setOpen] = useState(true);
  const [viewing, setViewing] = useState<AdminService | null>(null);
  // Two levels only: anything still filed under a sub-category is listed under its top category.
  const own = flattenTree([category]).flatMap(({ category: c }) =>
    services
      .filter((s) => s.categoryId === c.id)
      .map((service) => ({ service, inactive: category.isActive && !c.isActive })),
  );
  const empty = category.children.length === 0 && category.serviceCount === 0;

  return (
    <li className={open ? 'tree-root' : 'tree-root tree-collapsed'}>
      <div className="tree-row">
        <IconButton
          label={`${open ? 'Collapse' : 'Expand'} ${category.name}`}
          size="sm"
          kind="ghost"
          aria-expanded={open}
          onClick={() => setOpen((o) => !o)}
        >
          {open ? <ChevronDown size={18} /> : <ChevronRight size={18} />}
        </IconButton>
        <div className="tree-name">
          <span className="t-title">{category.name}</span>
          {!category.isActive && <Badge tone="warn">Inactive</Badge>}
          {category.isBuiltIn && <Badge>Built-in</Badge>}
        </div>
        <div className="tree-actions">
          <Button
            size="sm"
            kind="ghost"
            aria-label={`Add service to ${category.name}`}
            onClick={() => actions.addService(category.id)}
          >
            <span className="tree-label">Add service</span>
          </Button>
          <details className="tree-menu">
            <summary
              className="btn btn-ghost btn-icon btn-sm"
              aria-label={`More actions for ${category.name}`}
            >
              <MoreHorizontal size={16} aria-hidden="true" />
            </summary>
            <div className="more-menu-list">
              <button
                type="button"
                aria-label={`Edit category ${category.name}`}
                onClick={(e) => {
                  closeTreeMenu(e);
                  actions.editCategory(category);
                }}
              >
                Edit category
              </button>
              <button
                type="button"
                aria-label={`Move up ${category.name}`}
                disabled={busy || index === 0}
                onClick={(e) => {
                  closeTreeMenu(e);
                  actions.moveCategory(category, index - 1);
                }}
              >
                Move up
              </button>
              <button
                type="button"
                aria-label={`Move down ${category.name}`}
                disabled={busy || index === siblingCount - 1}
                onClick={(e) => {
                  closeTreeMenu(e);
                  actions.moveCategory(category, index + 1);
                }}
              >
                Move down
              </button>
              <button
                type="button"
                aria-label={`${category.isActive ? 'Deactivate' : 'Activate'} ${category.name}`}
                disabled={busy}
                onClick={(e) => {
                  closeTreeMenu(e);
                  actions.toggleCategory(category);
                }}
              >
                {category.isActive ? 'Deactivate' : 'Activate'}
              </button>
              {empty && !category.isBuiltIn && (
                <button
                  type="button"
                  className="danger"
                  aria-label={`Delete ${category.name}`}
                  onClick={(e) => {
                    closeTreeMenu(e);
                    actions.deleteCategory(category);
                  }}
                >
                  Delete
                </button>
              )}
            </div>
          </details>
        </div>
      </div>
      {open && own.length > 0 && (
        <ul className="tree-children">
          {own.map(({ service, inactive }) => (
            <li key={`service-${service.id}`} className="tree-row tree-service">
              <div className="tree-name tree-service-name">
                <span>{service.name}</span>
                {inactive && <Badge tone="warn">Inactive</Badge>}
                <span className="block t-meta muted">{requirementSummary(service)}</span>
              </div>
              <div className="tree-actions">
                <IconButton
                  label={`View ${service.name}`}
                  size="sm"
                  kind="ghost"
                  onClick={() => setViewing(service)}
                >
                  <Eye size={16} />
                </IconButton>
              </div>
            </li>
          ))}
        </ul>
      )}
      {viewing && (
        <ServiceDetailModal
          service={viewing}
          onClose={() => setViewing(null)}
          onEdit={() => {
            const service = viewing;
            setViewing(null);
            actions.editService(service);
          }}
          onDelete={() => {
            const service = viewing;
            setViewing(null);
            actions.deleteService(service);
          }}
        />
      )}
    </li>
  );
};
