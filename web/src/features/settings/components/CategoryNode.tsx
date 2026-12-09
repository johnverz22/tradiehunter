import React, { useState } from 'react';
import { ArrowDown, ArrowUp, ChevronDown, ChevronRight } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Button, IconButton } from '../../../components/Button';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { MAX_CATEGORY_DEPTH } from '../lib/categoryTree';

export interface CatalogActions {
  addCategory: (parentId: number) => void;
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
  depth: number;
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
  const { category, depth, index, siblingCount, services, busy, actions } = props;
  const [open, setOpen] = useState(true);
  const own = services.filter((s) => s.categoryId === category.id);
  const empty = category.children.length === 0 && category.serviceCount === 0;

  return (
    <li className="stack" style={{ gap: 'var(--sp-2)' }}>
      <div className="row between">
        <div className="row">
          <IconButton
            label={`${open ? 'Collapse' : 'Expand'} ${category.name}`}
            size="sm"
            kind="ghost"
            aria-expanded={open}
            onClick={() => setOpen((o) => !o)}
          >
            {open ? <ChevronDown size={18} /> : <ChevronRight size={18} />}
          </IconButton>
          <span className="t-title">{category.name}</span>
          {!category.isActive && <Badge tone="warn">Inactive</Badge>}
          {category.isBuiltIn && <Badge>Built-in</Badge>}
        </div>
        <div className="row">
          <IconButton
            label={`Move ${category.name} up`}
            size="sm"
            kind="ghost"
            disabled={busy || index === 0}
            onClick={() => actions.moveCategory(category, index - 1)}
          >
            <ArrowUp size={16} />
          </IconButton>
          <IconButton
            label={`Move ${category.name} down`}
            size="sm"
            kind="ghost"
            disabled={busy || index === siblingCount - 1}
            onClick={() => actions.moveCategory(category, index + 1)}
          >
            <ArrowDown size={16} />
          </IconButton>
          {depth < MAX_CATEGORY_DEPTH && (
            <Button size="sm" kind="ghost" onClick={() => actions.addCategory(category.id)}>
              Add sub-category
            </Button>
          )}
          <Button size="sm" kind="ghost" onClick={() => actions.addService(category.id)}>
            Add service
          </Button>
          <Button size="sm" kind="ghost" onClick={() => actions.editCategory(category)}>
            Edit
          </Button>
          <Button size="sm" kind="ghost" disabled={busy} onClick={() => actions.toggleCategory(category)}>
            {category.isActive ? 'Deactivate' : 'Activate'}
          </Button>
          {empty && !category.isBuiltIn && (
            <Button size="sm" kind="danger-outline" onClick={() => actions.deleteCategory(category)}>
              Delete
            </Button>
          )}
        </div>
      </div>
      {open && (
        <ul
          className="stack"
          style={{ gap: 'var(--sp-2)', listStyle: 'none', margin: 0, paddingInlineStart: 'var(--sp-6)' }}
        >
          {own.map((service) => (
            <li key={`service-${service.id}`} className="row between">
              <div>
                <span>{service.name}</span>
                <span className="block t-meta muted">{requirementSummary(service)}</span>
              </div>
              <div className="row">
                <Button size="sm" kind="secondary" onClick={() => actions.editService(service)}>
                  Edit {service.name}
                </Button>
                <Button size="sm" kind="danger-outline" onClick={() => actions.deleteService(service)}>
                  Delete {service.name}
                </Button>
              </div>
            </li>
          ))}
          {category.children.map((child, i) => (
            <CategoryNode
              key={child.id}
              {...props}
              category={child}
              depth={depth + 1}
              index={i}
              siblingCount={category.children.length}
            />
          ))}
        </ul>
      )}
    </li>
  );
};
