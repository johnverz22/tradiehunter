import { describe, expect, it } from 'vitest';
import type { ServiceCategory } from '../../../services/adminApi';
import { flattenTree } from './categoryTree';

const node = (id: number, children: ServiceCategory[] = []): ServiceCategory => ({
  id,
  name: `c${id}`,
  description: null,
  parentId: null,
  sortOrder: 0,
  isActive: true,
  isBuiltIn: false,
  serviceCount: 0,
  children,
});

describe('categoryTree', () => {
  const tree = [node(1, [node(2, [node(3)])]), node(4)];

  it('flattens depth first with paths', () => {
    expect(flattenTree(tree).map((f) => [f.category.id, f.depth])).toEqual([
      [1, 1],
      [2, 2],
      [3, 3],
      [4, 1],
    ]);
    expect(flattenTree(tree)[2].path).toEqual(['c1', 'c2', 'c3']);
  });
});
