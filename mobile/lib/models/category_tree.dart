/// The two-level service catalogue (category > service), grouped from the
/// ancestry that every `GET /api/tradie/services` row carries.
library;

const String kCategoryPathSeparator = ' › ';

/// Path label such as `Plumber › Gas`, or [fallback] when the server sent none.
String categoryPathLabel(List<String> path, String fallback) =>
    path.isEmpty ? fallback : path.join(kCategoryPathSeparator);

/// A catalog row that knows which category it belongs to.
abstract interface class CatalogItem {
  int get id;
  String get name;

  /// Top-level category code, e.g. `Plumber`.
  String get category;

  /// Category names; one entry under the two-level catalogue.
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

/// Top-level categories in the order the server listed them. The catalogue is
/// category > service, so every service attaches to its root category; deeper
/// ancestry from an older server is ignored after the first entry.
List<CategoryNode<T>> buildCategoryTree<T extends CatalogItem>(
  Iterable<T> items,
) {
  final roots = <CategoryNode<T>>[];
  final byKey = <String, CategoryNode<T>>{};
  for (final item in items) {
    final code = item.category.trim().isEmpty ? 'Other' : item.category.trim();
    final hasPath =
        item.categoryPath.isNotEmpty && item.categoryPathIds.isNotEmpty;
    final key = hasPath ? 'id:${item.categoryPathIds.first}' : 'code:$code';
    final name = hasPath ? item.categoryPath.first : code;
    var node = byKey[key];
    if (node == null) {
      node = CategoryNode<T>(key, name);
      byKey[key] = node;
      roots.add(node);
    }
    node.services.add(item);
  }
  return roots;
}

/// Every top-level category that directly holds services, in order, with its label.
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
