import type { ServiceCategory } from '../../../services/adminApi';

export interface FlatCategory {
  category: ServiceCategory;
  /** 1 for a top-level category. */
  depth: number;
  /** Names from the top level down to this category. */
  path: string[];
}

/** Depth-first, in display order. Kept for older payloads that still carry children. */
export function flattenTree(nodes: ServiceCategory[], parentPath: string[] = []): FlatCategory[] {
  return nodes.flatMap((category) => {
    const path = [...parentPath, category.name];
    return [{ category, depth: path.length, path }, ...flattenTree(category.children, path)];
  });
}
