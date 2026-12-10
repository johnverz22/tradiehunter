// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import type { ServiceCategory } from '../../../services/adminApi';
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

it('keeps the less frequent category actions behind the row menu', async () => {
  const user = userEvent.setup();
  const actions = { moveCategory: vi.fn() } as unknown as CatalogActions;
  render(
    <ul>
      <CategoryNode
        category={category}
        depth={2}
        index={1}
        siblingCount={2}
        services={[]}
        busy={false}
        actions={actions}
      />
    </ul>,
  );
  const trigger = screen.getByRole('button', { name: 'More actions for Gas' });

  await user.click(trigger);
  // Last sibling: nowhere further down to go.
  expect(screen.queryByRole('button', { name: 'Move down' })).toBeNull();
  await user.keyboard('{Escape}');
  expect(screen.queryByRole('button', { name: 'Move up' })).toBeNull();
  expect(document.activeElement).toBe(trigger);

  await user.click(trigger);
  await user.click(screen.getByRole('button', { name: 'Move up' }));
  expect(actions.moveCategory).toHaveBeenCalledWith(category, 0);
});
