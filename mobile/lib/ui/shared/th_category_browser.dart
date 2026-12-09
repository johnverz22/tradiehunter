import 'package:flutter/material.dart';

import '../../models/category_tree.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_state_view.dart';

/// Drill-down over the category tree: sub-categories first, then the services of
/// the current level. A non-empty [query] lists matching services instead.
class ThCategoryBrowser<T extends CatalogItem> extends StatefulWidget {
  const ThCategoryBrowser({
    super.key,
    required this.services,
    required this.onSelected,
    this.selectedId,
    this.query = '',
    this.padding = EdgeInsets.zero,
  });

  final List<T> services;
  final ValueChanged<T> onSelected;
  final int? selectedId;
  final String query;
  final EdgeInsetsGeometry padding;

  @override
  State<ThCategoryBrowser<T>> createState() => _ThCategoryBrowserState<T>();
}

class _ThCategoryBrowserState<T extends CatalogItem>
    extends State<ThCategoryBrowser<T>> {
  final List<String> _trail = [];

  void _up() => setState(_trail.removeLast);

  @override
  Widget build(BuildContext context) {
    var level = buildCategoryTree(widget.services);
    CategoryNode<T>? current;
    final names = <String>[];
    for (final key in _trail) {
      final next = level.where((n) => n.key == key).firstOrNull;
      if (next == null) break;
      current = next;
      names.add(next.name);
      level = next.children;
    }
    final query = widget.query.trim().toLowerCase();
    final rows = query.isEmpty
        ? [
            if (current != null) _backRow(names),
            for (final node in level) _categoryRow(node),
            for (final service in current?.services ?? <T>[])
              _serviceRow(service, null),
          ]
        : [
            for (final service in widget.services)
              if (_matches(service, query))
                _serviceRow(
                  service,
                  categoryPathLabel(service.categoryPath, service.category),
                ),
          ];

    return PopScope(
      canPop: current == null,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop && _trail.isNotEmpty) _up();
      },
      child: rows.isEmpty
          ? const ThStateView.empty(
              icon: Icons.search_off_rounded,
              title: 'No services match your search',
            )
          : ListView.separated(
              padding: widget.padding,
              itemCount: rows.length,
              separatorBuilder: (_, _) => const SizedBox(height: Space.s2),
              itemBuilder: (_, index) => rows[index],
            ),
    );
  }

  bool _matches(T service, String query) =>
      service.name.toLowerCase().contains(query) ||
      categoryPathLabel(
        service.categoryPath,
        service.category,
      ).toLowerCase().contains(query);

  Widget _tappable({
    required Key key,
    required String label,
    required VoidCallback onTap,
    required Widget child,
    bool? selected,
  }) => Semantics(
    key: key,
    button: true,
    selected: selected,
    label: label,
    excludeSemantics: true,
    onTap: onTap,
    child: InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(Radii.card),
      child: child,
    ),
  );

  Widget _backRow(List<String> names) => _tappable(
    key: const Key('category_back'),
    label: 'Back from ${names.last}',
    onTap: _up,
    child: THListRow(
      icon: Icons.arrow_back_rounded,
      title: 'Back',
      subtitle: names.join(kCategoryPathSeparator),
    ),
  );

  Widget _categoryRow(CategoryNode<T> node) {
    final count = node.serviceCount;
    final subtitle = count == 1 ? '1 active service' : '$count active services';
    return _tappable(
      key: Key('category_${node.key}'),
      label: 'Category ${node.name}, $subtitle',
      onTap: () => setState(() => _trail.add(node.key)),
      child: THListRow(
        icon: Icons.folder_outlined,
        title: node.name,
        subtitle: subtitle,
      ),
    );
  }

  Widget _serviceRow(T service, String? subtitle) {
    final selected = service.id == widget.selectedId;
    return _tappable(
      key: Key('service_${service.id}'),
      label: service.name,
      selected: selected,
      onTap: () => widget.onSelected(service),
      child: THListRow(
        icon: Icons.handyman_outlined,
        title: service.name,
        subtitle: subtitle,
        badge: selected ? 'Selected' : null,
      ),
    );
  }
}
