import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:fixo/models/warning.dart';
import 'package:fixo/router/notification_route.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/tradie/tr_warnings_screen.dart';

/// 320 px wide at text scale 2.0; an overflow fails the test.
Future<void> _pump(WidgetTester tester, ThemeMode mode, Widget child) async {
  tester.view.physicalSize = const Size(320, 800);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    ProviderScope(
      child: MaterialApp(
        builder: (context, app) => MediaQuery(
          data: MediaQuery.of(context)
              .copyWith(textScaler: const TextScaler.linear(2)),
          child: app!,
        ),
        home: ThScope(
          themeMode: mode,
          child: Scaffold(body: SingleChildScrollView(child: child)),
        ),
      ),
    ),
  );
  await tester.pumpAndSettle();
}

UserWarning _warning({bool canDispute = true, String? outcome}) => UserWarning(
  id: 1,
  reason: 'No licence card was shown on site when the homeowner asked.',
  deadline: DateTime.utc(2027, 1, 5),
  canDispute: canDispute,
  jobTitle: 'Replace a leaking kitchen mixer tap',
  reportText: 'No card.',
  outcome: outcome,
);

void main() {
  test('warning pushes open the warnings screen', () {
    expect(
      routeForMessage({'type': 'user_warning_issued'}),
      '/tradie/warnings',
    );
    expect(
      routeForMessage({'type': 'user_warning_decided'}),
      '/tradie/warnings',
    );
    expect(routeForMessage({'type': 'user_warning_notice'}), '/notifications');
  });

  for (final mode in [ThemeMode.light, ThemeMode.dark]) {
    testWidgets('open warning offers a dispute, ${mode.name}', (tester) async {
      await _pump(
        tester,
        mode,
        TrWarningCard(warning: _warning(), onDispute: () {}),
      );
      expect(find.byKey(const Key('warning_dispute_1')), findsOneWidget);
    });

    testWidgets('decided warning has no dispute, ${mode.name}', (tester) async {
      await _pump(
        tester,
        mode,
        TrWarningCard(
          warning: _warning(canDispute: false, outcome: 'Withdrawn'),
          onDispute: () {},
        ),
      );
      expect(find.byKey(const Key('warning_dispute_1')), findsNothing);
    });

    testWidgets('dispute needs an explanation, ${mode.name}', (tester) async {
      await _pump(tester, mode, const TrDisputeSheet(warningId: 1));
      await tester.ensureVisible(find.byKey(const Key('dispute_send')));
      await tester.tap(find.byKey(const Key('dispute_send')));
      await tester.pumpAndSettle();
      expect(
        find.text('Explain why you dispute this warning.'),
        findsOneWidget,
      );
    });
  }
}
