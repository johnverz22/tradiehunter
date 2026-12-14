// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import type { AdminService, ServiceCategory } from '../../../services/adminApi';
import { CategoryNode, type CatalogActions } from './CategoryNode';

afterEach(cleanup);

const category: ServiceCategory = {
  id: 7,
  name: 'Gas',
  description: null,
  parentId: 1,
  sortOrder: 1,
  isActive: true,
  isBuiltIn: false,
  serviceCount: 0,
  children: [],
};

it('offers the category actions in its row menu', async () => {
  const user = userEvent.setup();
  const actions = { moveCategory: vi.fn() } as unknown as CatalogActions;
  render(
    <ul>
      <CategoryNode
        category={category}
        index={1}
        siblingCount={2}
        services={[]}
        busy={false}
        actions={actions}
      />
    </ul>,
  );
  await user.click(screen.getByLabelText('More actions for Gas'));
  // Last sibling: nowhere further down to go.
  expect(screen.getByRole('button', { name: 'Move down Gas' })).toHaveProperty('disabled', true);
  await user.click(screen.getByRole('button', { name: 'Move up Gas' }));
  expect(actions.moveCategory).toHaveBeenCalledWith(category, 0);
});

it('lists sub-category services directly under the top category', async () => {
  const user = userEvent.setup();
  const actions = { editService: vi.fn(), deleteService: vi.fn() } as unknown as CatalogActions;
  const root = { ...category, id: 1, name: 'Plumber', children: [category] };
  const service = {
    id: 2,
    name: 'Gasfitting',
    categoryId: 7,
    category: 'Gas',
    categoryPath: ['Plumber', 'Gas'],
    requiresLicence: false,
    requiresInsurance: false,
    requiredCredentialTypes: [],
  };
  render(
    <ul>
      <CategoryNode
        category={root}
        index={0}
        siblingCount={1}
        services={[service as unknown as AdminService]}
        busy={false}
        actions={actions}
      />
    </ul>,
  );

  expect(screen.queryByText('Gas')).toBeNull();
  await user.click(screen.getByRole('button', { name: 'View Gasfitting' }));
  expect(screen.getByRole('dialog')).toBeTruthy();
  await user.click(screen.getByRole('button', { name: 'Edit' }));
  expect(actions.editService).toHaveBeenCalledWith(service);
});
