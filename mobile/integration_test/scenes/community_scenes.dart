// P14 (X8.2): homeowner licence check and warning dispute actors.
import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'auth_scenes.dart';
import 'job_scenes.dart';

Future<void> _start(
  WidgetTester tester,
  String actor,
  String email,
  String password,
) async {
  await gotoLogin(tester);
  await Demo.signal('${actor}_ready');
  await Demo.waitSignal(tester, 'go');
  await Demo.step(actor, 'Signs in');
  await signInAs(tester, email, password);
}

/// Waits for [key] to be on screen, then taps it.
Future<void> _tapWhenShown(WidgetTester tester, String key) async {
  final finder = find.byKey(Key(key));
  await Demo.until(tester, () async => finder.evaluate().isNotEmpty);
  expect(finder, findsWidgets, reason: 'missing $key');
  await Demo.tapKey(tester, key);
}

Future<void> _openCheck(WidgetTester tester, int jobId) async {
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester);
  await _tapWhenShown(tester, 'credential_check_open');
}

Future<void> credentialConfirmHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await _start(
    tester,
    'homeowner',
    manifest.homeownerEmail,
    manifest.homeownerPassword,
  );
  await Demo.waitSignal(tester, 'tradie_saw_waiting');

  await Demo.step('homeowner', 'Homeowner: checks the licence and confirms');
  await _openCheck(tester, jobId);
  await _tapWhenShown(tester, 'credential_confirm');
  await Demo.until(
    tester,
    () async => find.byKey(const Key('credential_confirm')).evaluate().isEmpty,
  );
  expect(find.byKey(const Key('credential_confirm')), findsNothing);
  await Demo.signal('check_confirmed');
}

Future<void> credentialConfirmTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await _start(tester, 'tradie', manifest.tradieEmail, manifest.tradiePassword);

  await Demo.step('tradie', 'Tradie: cannot check in yet');
  appRouter.go('/tradie/jobs/$jobId');
  final waiting = find.byKey(const Key('credential_waiting_card'));
  await Demo.until(tester, () async => waiting.evaluate().isNotEmpty);
  expect(waiting, findsOneWidget);
  await Demo.signal('tradie_saw_waiting');

  await Demo.waitSignal(tester, 'check_confirmed');
  // The screen may already have refreshed itself; if not, ask again.
  await Demo.tapText(tester, 'Check again');
  await Demo.until(tester, () async => waiting.evaluate().isEmpty);
  expect(waiting, findsNothing);
  await tradieCheckIn(tester, manifest, jobId);
}

Future<void> credentialRejectHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final reason = await Demo.waitData(tester, 'reason');
  await _start(
    tester,
    'homeowner',
    manifest.homeownerEmail,
    manifest.homeownerPassword,
  );

  await Demo.step('homeowner', 'Homeowner: rejects, which cancels the job');
  await _openCheck(tester, jobId);
  await _tapWhenShown(tester, 'credential_reject_start');
  await Demo.type(tester, find.byKey(const Key('credential_reason')), reason);
  await _tapWhenShown(tester, 'credential_reject_submit');
  await Demo.until(
    tester,
    () async =>
        find.byKey(const Key('credential_reject_submit')).evaluate().isEmpty,
  );
  expect(find.byKey(const Key('credential_reject_submit')), findsNothing);
  await Demo.signal('check_rejected');
}

Future<void> warningDisputeTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final warningId = await Demo.waitData(tester, 'warning_id');
  await _start(tester, 'tradie', manifest.tradieEmail, manifest.tradiePassword);

  await Demo.step('tradie', 'Tradie: opens the warning and disputes it');
  appRouter.go('/tradie/warnings');
  await _tapWhenShown(tester, 'warning_dispute_$warningId');
  await Demo.type(
    tester,
    find.byKey(const Key('dispute_text')),
    'I showed my licence card when I arrived.',
  );
  await _tapWhenShown(tester, 'dispute_send');
  final button = find.byKey(Key('warning_dispute_$warningId'));
  await Demo.until(tester, () async => button.evaluate().isEmpty);
  expect(button, findsNothing);
  await Demo.signal('warning_disputed');

  await Demo.waitSignal(tester, 'warning_decided');
  await Demo.step('tradie', 'Tradie: sees the warning was withdrawn');
  appRouter.go('/tradie');
  await Demo.beat(tester);
  appRouter.go('/tradie/warnings');
  final withdrawn = find.text('Withdrawn');
  await Demo.until(tester, () async => withdrawn.evaluate().isNotEmpty);
  expect(withdrawn, findsWidgets);
}
