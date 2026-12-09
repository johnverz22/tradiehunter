/// The service category tree, rebuilt from the ancestry that every
/// `GET /api/tradie/services` row carries (rows arrive in tree order).
library;

const String kCategoryPathSeparator = ' › ';

/// Full path such as `Plumber › Gas`, or [fallback] when the server sent none.
String categoryPathLabel(List<String> path, String fallback) =>
    path.isEmpty ? fallback : path.join(kCategoryPathSeparator);

/// A catalog row that knows where it sits in the tree.
abstract interface class CatalogItem {
  int get id;
  String get name;

  /// Top-level category code, e.g. `Plumber`.
  String get category;

  /// Names from the top level down; empty from a server without categories.
  List<String> get categoryPath;
  List<int> get categoryPathIds;
}

class CategoryNode<T extends CatalogItem> {
  CategoryNode(this.key, this.name);

  final String key;
  final String name;
  final List<CategoryNode<T>> children = [];
  final List<T> services = [];

  int get serviceCount =>
      services.length + children.fold(0, (sum, c) => sum + c.serviceCount);
}

/// Top-level nodes in the order the server listed them. A row without a path is
/// grouped one level deep under its category code.
List<CategoryNode<T>> buildCategoryTree<T extends CatalogItem>(
  Iterable<T> items,
) {
  final roots = <CategoryNode<T>>[];
  final byKey = <String, CategoryNode<T>>{};
  for (final item in items) {
    final code = item.category.trim().isEmpty ? 'Other' : item.category.trim();
    final hasPath =
        item.categoryPath.isNotEmpty &&
        item.categoryPath.length == item.categoryPathIds.length;
    final names = hasPath ? item.categoryPath : [code];
    var siblings = roots;
    CategoryNode<T>? node;
    for (var i = 0; i < names.length; i++) {
      final key = hasPath ? 'id:${item.categoryPathIds[i]}' : 'code:$code';
      node = byKey[key];
      if (node == null) {
        node = CategoryNode<T>(key, names[i]);
        byKey[key] = node;
        siblings.add(node);
      }
      siblings = node.children;
    }
    node!.services.add(item);
  }
  return roots;
}

/// Every node that directly holds services, depth first, with its path label.
List<({String label, String code, List<T> services})>
categoryGroups<T extends CatalogItem>(Iterable<T> items) {
  final groups = <({String label, String code, List<T> services})>[];
  void visit(CategoryNode<T> node, List<String> trail) {
    final path = [...trail, node.name];
    if (node.services.isNotEmpty) {
      groups.add((
        label: path.join(kCategoryPathSeparator),
        code: node.services.first.category,
        services: node.services,
      ));
    }
    for (final child in node.children) {
      visit(child, path);
    }
  }

  for (final root in buildCategoryTree(items)) {
    visit(root, const []);
  }
  return groups;
}
