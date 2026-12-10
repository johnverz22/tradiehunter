import React, { useState } from 'react';
import { ChevronDown, ChevronRight, Pencil, Plus, Trash2 } from 'lucide-react';
import { Badge } from '../../../components/Badge';
import { Button, IconButton } from '../../../components/Button';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { MAX_CATEGORY_DEPTH } from '../lib/categoryTree';
import { CategoryMenu, type MenuItem } from './CategoryMenu';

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

  const menu: MenuItem[] = [
    { label: 'Edit category', onSelect: () => actions.editCategory(category) },
    ...(depth < MAX_CATEGORY_DEPTH
      ? [{ label: 'Add sub-category', onSelect: () => actions.addCategory(category.id) }]
      : []),
    ...(index > 0
      ? [{ label: 'Move up', disabled: busy, onSelect: () => actions.moveCategory(category, index - 1) }]
      : []),
    ...(index < siblingCount - 1
      ? [{ label: 'Move down', disabled: busy, onSelect: () => actions.moveCategory(category, index + 1) }]
      : []),
    {
      label: category.isActive ? 'Deactivate' : 'Activate',
      disabled: busy,
      onSelect: () => actions.toggleCategory(category),
    },
    ...(empty && !category.isBuiltIn
      ? [{ label: 'Delete', danger: true, onSelect: () => actions.deleteCategory(category) }]
      : []),
  ];

  return (
    <li className={depth === 1 ? 'tree-root' : undefined}>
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
          <span className={depth === 1 ? 't-title' : 'tree-sub'}>{category.name}</span>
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
          <CategoryMenu label={`More actions for ${category.name}`} items={menu} />
        </div>
      </div>
      {open && (own.length > 0 || category.children.length > 0) && (
        <ul className="tree-children">
          {own.map((service) => (
            <li key={`service-${service.id}`} className="tree-row tree-service">
              <div className="tree-name tree-service-name">
                <span>{service.name}</span>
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
