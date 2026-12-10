import React, { useState } from 'react';
import { ArrowDown, ArrowUp, ChevronDown, ChevronRight, Pencil, Plus, Power, Trash2 } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Button, IconButton } from '../../../components/Button';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { flattenTree } from '../lib/categoryTree';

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

export const CategoryNode: React.FC<Props> = (props) => {
  const { category, index, siblingCount, services, busy, actions } = props;
  const [open, setOpen] = useState(true);
  // Two levels only: anything still filed under a sub-category is listed under its top category.
  const own = flattenTree([category]).flatMap(({ category: c }) =>
    services
      .filter((s) => s.categoryId === c.id)
      .map((service) => ({ service, inactive: category.isActive && !c.isActive })),
  );
  const empty = category.children.length === 0 && category.serviceCount === 0;

  return (
    <li className="tree-root">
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
            icon={<Plus size={16} />}
            aria-label={`Add service to ${category.name}`}
            onClick={() => actions.addService(category.id)}
          >
            <span className="tree-label">Add service</span>
          </Button>
          <Button
            size="sm"
            kind="ghost"
            icon={<Pencil size={16} />}
            aria-label={`Edit category ${category.name}`}
            onClick={() => actions.editCategory(category)}
          >
            <span className="tree-label">Edit category</span>
          </Button>
          <Button
            size="sm"
            kind="ghost"
            icon={<ArrowUp size={16} />}
            aria-label={`Move up ${category.name}`}
            disabled={busy || index === 0}
            onClick={() => actions.moveCategory(category, index - 1)}
          >
            <span className="tree-label">Move up</span>
          </Button>
          <Button
            size="sm"
            kind="ghost"
            icon={<ArrowDown size={16} />}
            aria-label={`Move down ${category.name}`}
            disabled={busy || index === siblingCount - 1}
            onClick={() => actions.moveCategory(category, index + 1)}
          >
            <span className="tree-label">Move down</span>
          </Button>
          <Button
            size="sm"
            kind="ghost"
            icon={<Power size={16} />}
            aria-label={`${category.isActive ? 'Deactivate' : 'Activate'} ${category.name}`}
            disabled={busy}
            onClick={() => actions.toggleCategory(category)}
          >
            <span className="tree-label">{category.isActive ? 'Deactivate' : 'Activate'}</span>
          </Button>
          {empty && !category.isBuiltIn && (
            <Button
              size="sm"
              kind="ghost"
              className="tree-delete"
              icon={<Trash2 size={16} />}
              aria-label={`Delete ${category.name}`}
              onClick={() => actions.deleteCategory(category)}
            >
              <span className="tree-label">Delete</span>
            </Button>
          )}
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
                <Button
                  size="sm"
                  kind="ghost"
                  icon={<Pencil size={16} />}
                  aria-label={`Edit ${service.name}`}
                  onClick={() => actions.editService(service)}
                >
                  <span className="tree-label">Edit</span>
                </Button>
                <Button
                  size="sm"
                  kind="ghost"
                  className="tree-delete"
                  icon={<Trash2 size={16} />}
                  aria-label={`Delete ${service.name}`}
                  onClick={() => actions.deleteService(service)}
                >
                  <span className="tree-label">Delete</span>
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}
    </li>
  );
};
