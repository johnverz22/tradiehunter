import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:fixo/models/credential_check.dart';
import 'package:fixo/models/tradie_onboarding.dart';
import 'package:fixo/models/trust_labels.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/homeowner/ho_completion_feedback.dart';
import 'package:fixo/ui/tradie/tr_declare_sheet.dart';

/// 320 px wide at text scale 2.0; an overflow fails the test.
Future<void> _pump(WidgetTester tester, ThemeMode mode, Widget child) async {
  tester.view.physicalSize = const Size(320, 800);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        hoCompletionFeedbackProvider('1').overrideWith(
          (ref) => const CompletionFeedback(canSubmit: true, sent: false),
        ),
      ],
      child: MaterialApp(
        builder: (context, app) => MediaQuery(
          data: MediaQuery.of(context)
              .copyWith(textScaler: const TextScaler.linear(2)),
          child: app!,
        ),
        home: ThScope(
          themeMode: mode,
          child: Scaffold(body: child),
        ),
      ),
    ),
  );
  await tester.pumpAndSettle();
}

void main() {
  test('labels say how an item was checked', () {
    expect(identityLabel(notYetChecked: true), 'Not yet checked');
    expect(identityLabel(notYetChecked: false), 'Verified');
    expect(insuranceLabel(selfDeclared: true), 'Insurance (self-declared)');
  });

  for (final mode in [ThemeMode.light, ThemeMode.dark]) {
    testWidgets('feedback card fits, ${mode.name}', (tester) async {
      await _pump(
        tester,
        mode,
        const SingleChildScrollView(
          child: HoCompletionFeedbackCard(jobId: '1'),
        ),
      );
      expect(find.byKey(const Key('feedback_send')), findsOneWidget);
    });

    testWidgets('licence sheet needs its details, ${mode.name}', (
      tester,
    ) async {
      await _pump(
        tester,
        mode,
        const TrDeclareSheet(kind: CredentialKind.license),
      );
      await tester.ensureVisible(find.byKey(const Key('declare_save')));
      await tester.tap(find.byKey(const Key('declare_save')));
      await tester.pumpAndSettle();
      expect(
        find.text('Choose the board and enter the licence number.'),
        findsOneWidget,
      );
    });
  }
}
