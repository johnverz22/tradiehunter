import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/test_config.dart';

/// Walks the tradie setup checklist (`/tradie/setup`) and each single-step edit
/// screen (`?step=0..3`) for `tradie_profile_setup` (plan 12 U3.3 / 13b S1-S7).
Future<void> completeTradieSetupChecklist(
  WidgetTester tester,
  String tradieEmail,
  String tradiePassword,
) async {
  // 1. Checklist lands in `incomplete` state with "Skip for now".
  await Demo.step('tradie', 'Tradie: setup checklist (/tradie/setup)');
  await pumpFor(tester, const Duration(seconds: 2));
  expect(find.byKey(const Key('setup_state_card')), findsOneWidget);
  expect(find.text('Finish setting up'), findsOneWidget);
  expect(find.text('Skip for now'), findsOneWidget);
  await Demo.beat(tester);

  // 2. Step 0 — Work area & hours (+ negative unplaceable address check).
  await Demo.step(
    'tradie',
    'Tradie: Step 0 — work area, negative address & hours',
  );
  await _tapKey(tester, const Key('setup_row_work_area'));
  await pumpFor(tester, kNetworkSettle);

  final addrField = find.byKey(const Key('tradie_address_search_field'));
  await tester.ensureVisible(addrField);
  await Demo.type(tester, addrField, 'zzzzznonexistentplace999');
  await pumpFor(tester, const Duration(seconds: 1));
  await _tapText(tester, 'Continue');
  await pumpFor(tester, const Duration(seconds: 1));
  expect(
    find.text('Select your base address from the suggestions.'),
    findsOneWidget,
  );
  await Demo.beat(tester);

  // Valid LINZ address lookup + selection.
  await tester.enterText(addrField, '');
  await Demo.type(
    tester,
    addrField,
    '1 Queen Street, Auckland Central, Auckland',
  );
  await pumpFor(tester, const Duration(seconds: 3));
  final suggestion = find.byWidgetPredicate(
    (w) =>
        w is Semantics && (w.properties.label?.startsWith('Select ') ?? false),
  );
  if (suggestion.evaluate().isNotEmpty) {
    await tester.ensureVisible(suggestion.first);
    await tester.tap(suggestion.first);
    await pumpFor(tester, const Duration(seconds: 1));
  }

  // Enable Monday hours — a fresh tradie starts with every day off, so a
  // blind double-tap would leave the schedule empty (readiness needs >=1 day).
  final monSwitch = find.byKey(const Key('day_1'));
  await tester.ensureVisible(monSwitch);
  if (tester.widget<Switch>(monSwitch).value == false) {
    await tester.tap(monSwitch);
    await pumpFor(tester, const Duration(milliseconds: 400));
  }
  expect(find.byKey(const Key('day_1_start')), findsOneWidget);

  await _tapText(tester, 'Continue');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);

  // 3. Step 1 — Trades & rates: GST hint + tick/untick/re-tick clears rate box.
  await Demo.step('tradie', 'Tradie: Step 1 — trades, rates & GST hint');
  await _tapKey(tester, const Key('setup_row_trades_rates'));
  await pumpFor(tester, kNetworkSettle);

  expect(find.byKey(const Key('rate_gst_hint')), findsOneWidget);
  final tradeChips = find.byType(ChoiceChip);
  if (tradeChips.evaluate().isNotEmpty) {
    await tester.ensureVisible(tradeChips.first);
    await tester.tap(tradeChips.first);
    await pumpFor(tester, const Duration(milliseconds: 600));
  }

  final checkboxes = find.byType(Checkbox);
  expect(checkboxes, findsWidgets);
  await tester.ensureVisible(checkboxes.first);
  await tester.tap(checkboxes.first);
  await pumpFor(tester, const Duration(milliseconds: 500));

  var rateField = _fieldByLabel('Hourly rate (\$)');
  if (rateField.evaluate().isEmpty) {
    rateField = find.byType(TextField).last;
  }
  await tester.ensureVisible(rateField.first);
  await Demo.type(tester, rateField.first, '95');
  await pumpFor(tester, const Duration(milliseconds: 400));

  // Untick -> re-tick must clear the rate box (13b S3). The keyboard is open
  // after typing, so re-scroll the checkbox into view before each tap.
  await tester.ensureVisible(checkboxes.first);
  await tester.tap(checkboxes.first);
  await pumpFor(tester, const Duration(milliseconds: 400));
  await tester.ensureVisible(checkboxes.first);
  await tester.tap(checkboxes.first);
  await pumpFor(tester, const Duration(milliseconds: 400));
  final clearedText =
      tester.widget<TextField>(rateField.first).controller?.text ?? '';
  expect(clearedText.trim(), isEmpty);

  await Demo.type(tester, rateField.first, '95');
  await _tapText(tester, 'Continue');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);

  // 4. Step 2 — Credentials (native file picker gap -> API upload).
  await Demo.step('tradie', 'Tradie: Step 2 — credentials (API upload)');
  await _tapKey(tester, const Key('setup_row_credentials'));
  await pumpFor(tester, kNetworkSettle);
  expect(find.byKey(const Key('upload_document_button')), findsOneWidget);
  await Demo.note(
    'tradie',
    'Native file picker cannot be driven by integration_test; Identity credential uploaded via API',
  );
  final token = await ApiHelper.getToken(tradieEmail, tradiePassword);
  await ApiHelper.uploadCredential(
    token,
    type: 'Identity',
    filename: 'identity.png',
  );
  await Demo.beat(tester);
  appRouter.go('/tradie/setup');
  await pumpFor(tester, kNetworkSettle);

  // 5. Step 3 — Payout, business name & GST switch.
  await Demo.step('tradie', 'Tradie: Step 3 — payout, business & GST');
  await _tapKey(tester, const Key('setup_row_payout'));
  await pumpFor(tester, kNetworkSettle);

  await _enterLabelledField(tester, 'Account holder name', 'Setup Tradie');
  await _enterLabelledField(
    tester,
    'NZ bank account number',
    '01-0123-0123456-00',
  );
  await _enterLabelledField(
    tester,
    'Business name (optional)',
    'Setup Plumbing Ltd',
  );

  final gstSwitch = find.byKey(const Key('gst_registered_switch'));
  await tester.ensureVisible(gstSwitch);
  await tester.tap(gstSwitch);
  await pumpFor(tester, const Duration(milliseconds: 400));

  await _tapText(tester, 'Finish setup');
  await pumpFor(tester, kNetworkSettle);

  // 6. Checklist now shows "Waiting for review" and "Go to home".
  await Demo.step('tradie', 'Tradie: checklist ready -> Go to home & banner');
  appRouter.go('/tradie/setup');
  await pumpFor(tester, kNetworkSettle);
  expect(find.text('Waiting for review'), findsOneWidget);
  expect(find.text('Go to home'), findsOneWidget);
  await Demo.beat(tester);

  await _tapKey(tester, const Key('setup_continue_button'));
  await pumpFor(tester, kNetworkSettle);
  expect(find.byKey(const Key('tradie_dashboard')), findsOneWidget);
  await Demo.beat(tester);

  // "Not verified yet" banner opens /tradie/setup.
  final reviewBtn = find.text('Review my setup');
  if (reviewBtn.evaluate().isNotEmpty) {
    await tester.ensureVisible(reviewBtn);
    await tester.tap(reviewBtn);
    await pumpFor(tester, kNetworkSettle);
    expect(find.byKey(const Key('setup_state_card')), findsOneWidget);
    await Demo.beat(tester);
  }
}

/// Tradie side of `tradie_verification` (plan 12 U3.3 / 13b A1, A3, A5, A9, A13).
Future<void> runTradieVerificationMobile(
  WidgetTester tester,
  String tradieEmail,
  String tradiePassword,
) async {
  await Demo.step('tradie', 'Tradie: waiting for admin review of credentials');
  appRouter.go('/tradie/setup');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);

  await Demo.waitSignal(tester, 'admin_reviewed');

  await Demo.step(
    'tradie',
    'Tradie: sees rejected Insurance reason & re-submits',
  );
  appRouter.go('/tradie/onboarding?step=2');
  final rejected = await Demo.until(
    tester,
    () async => find.text('Rejected').evaluate().isNotEmpty,
  );
  expect(rejected, isTrue, reason: 'rejected Insurance status never appeared');
  await Demo.beat(tester, 1.5);

  await Demo.note(
    'tradie',
    'Replacement Insurance document uploaded via API (native file picker gap)',
  );
  final token = await ApiHelper.getToken(tradieEmail, tradiePassword);
  await ApiHelper.uploadCredential(
    token,
    type: 'Insurance',
    filename: 'insurance_resubmit.png',
  );
  await Demo.signal('tradie_resubmitted');

  await Demo.waitSignal(tester, 'admin_done');

  await Demo.step('tradie', 'Tradie: verified and live on checklist');
  appRouter.go('/tradie/setup');
  // Readiness is a real network fetch; pumpFor alone can outrun it.
  final live = await Demo.until(
    tester,
    () async => find.text('You are live').evaluate().isNotEmpty,
  );
  expect(live, isTrue, reason: 'checklist never reached the live state');
  await Demo.beat(tester);
  await _tapKey(tester, const Key('setup_continue_button'));
  await pumpFor(tester, kNetworkSettle);
  expect(find.byKey(const Key('tradie_dashboard')), findsOneWidget);
  await Demo.beat(tester);
}

Future<void> _tapKey(WidgetTester tester, Key key) async {
  final finder = find.byKey(key);
  expect(finder, findsOneWidget);
  await tester.ensureVisible(finder);
  await tester.tap(finder);
}

Future<void> _tapText(WidgetTester tester, String label) async {
  final finder = find.text(label);
  expect(finder, findsWidgets);
  await tester.ensureVisible(finder.first);
  await tester.tap(finder.first);
}

Future<void> _enterLabelledField(
  WidgetTester tester,
  String label,
  String value,
) async {
  final finder = _fieldByLabel(label);
  if (finder.evaluate().isEmpty) return;
  await tester.ensureVisible(finder.first);
  await Demo.type(tester, finder.first, value);
  await pumpFor(tester, const Duration(milliseconds: 300));
}

/// The editable [TextField] inside the [THTextField] carrying [label].
Finder _fieldByLabel(String label) => find.descendant(
  of: find.byWidgetPredicate((w) => w is THTextField && w.label == label),
  matching: find.byType(TextField),
);
