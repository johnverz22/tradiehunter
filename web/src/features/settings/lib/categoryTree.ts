import type { ServiceCategory } from '../../../services/adminApi';

/** Mirrors `ServiceCategory.MaxDepth` on the server, which is the authority. */
export const MAX_CATEGORY_DEPTH = 5;

export interface FlatCategory {
  category: ServiceCategory;
  /** 1 for a top-level category. */
  depth: number;
  /** Names from the top level down to this category. */
  path: string[];
}

/** Depth-first, in display order. */
export function flattenTree(nodes: ServiceCategory[], parentPath: string[] = []): FlatCategory[] {
  return nodes.flatMap((category) => {
    const path = [...parentPath, category.name];
    return [{ category, depth: path.length, path }, ...flattenTree(category.children, path)];
  });
}

const height = (c: ServiceCategory): number => 1 + Math.max(0, ...c.children.map(height));

/** Where `moving` may go: not itself, not below itself, and not past the depth limit. */
export function parentOptions(tree: ServiceCategory[], moving?: ServiceCategory): FlatCategory[] {
  const blocked = new Set(moving ? flattenTree([moving]).map((f) => f.category.id) : []);
  const needed = moving ? height(moving) : 1;
  return flattenTree(tree).filter(
    (f) => !blocked.has(f.category.id) && f.depth + needed <= MAX_CATEGORY_DEPTH,
  );
}
