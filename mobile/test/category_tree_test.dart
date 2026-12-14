import 'package:fixo/models/category_tree.dart';
import 'package:fixo/models/marketplace.dart';
import 'package:fixo/models/tradie_onboarding.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/shared/th_category_browser.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

const _catalog = [
  ServiceOption(
    id: 1,
    name: 'LPG hob install',
    category: 'Plumber',
    categoryPath: ['Plumber', 'Gas', 'Appliances'],
    categoryPathIds: [1, 8, 20],
  ),
  ServiceOption(
    id: 2,
    name: 'Plumbing',
    category: 'Plumber',
    categoryPath: ['Plumber'],
    categoryPathIds: [1],
  ),
];

void main() {
  test('groups services under their top-level category', () {
    final root = buildCategoryTree(_catalog).single;

    expect(root.serviceCount, 2);
    expect(root.services.map((s) => s.id), [1, 2]);
    expect(root.children, isEmpty);
    final groups = categoryGroups(_catalog);
    expect(groups, hasLength(1));
    expect(groups.single.label, 'Plumber');
    expect(groups.single.services, hasLength(2));
  });

  test('a row without a path groups under its code', () {
    final roots = buildCategoryTree(const [
      ServiceOption(id: 1, name: 'Tap repair', category: 'Plumber'),
    ]);

    expect(roots.single.name, 'Plumber');
  });

  test('trade options add custom roots and show renames', () {
    final options = tradeOptionsFor(const [
      TradieService(
        id: 1,
        name: 'Rekey',
        category: 'Locksmith',
        categoryPath: ['Locksmith'],
      ),
      TradieService(
        id: 2,
        name: 'Taps',
        category: 'Plumber',
        categoryPath: ['Plumbing & gas'],
      ),
    ]);

    expect(options.first.label, 'Plumbing & gas');
    expect(options.last.wireName, 'Locksmith');
  });

  testWidgets('browser fits 320px at text scale 2 down to a service', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(320, 640);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    int? picked;
    for (final brightness in Brightness.values) {
      await tester.pumpWidget(
        MaterialApp(
          key: ValueKey(brightness),
          home: MediaQuery(
            data: const MediaQueryData(
              size: Size(320, 640),
              textScaler: TextScaler.linear(2),
            ),
            child: ThScope(
              themeMode: brightness == Brightness.dark
                  ? ThemeMode.dark
                  : ThemeMode.light,
              child: Scaffold(
                body: ThCategoryBrowser<ServiceOption>(
                  services: _catalog,
                  onSelected: (s) => picked = s.id,
                ),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.text('Plumber'));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('LPG hob install'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('LPG hob install'));
      expect(picked, 1);
      expect(tester.takeException(), isNull);
    }
  });
}
