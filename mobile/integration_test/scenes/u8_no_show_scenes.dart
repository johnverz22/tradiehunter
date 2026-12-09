import 'package:fixo/router/app_router.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'api_scenes.dart';
import 'auth_scenes.dart';

// ── U4.7 / U6.7 T8.4: booking_no_show (slow, opt-in) ─────────────────────────
//
// The homeowner app offers "Report no-show" only once now > scheduledStart + 15 min
// (ho_booked_screen.dart, evaluated in build()). The flow's pre-roll books a job that
// starts ~2 minutes after creation and publishes `no_show_open_at_utc` (start + 15 min
// + a margin), so these scenes really wait.

const _menuKey = 'job_overflow_menu';
const _noShowItem = 'Report no-show';
const _cancelAndRefund = 'Cancel & refund';

Future<void> _openBookedJob(WidgetTester tester, int jobId) async {
  // Leave the screen first so the next open is a fresh build() (the gate is read there).
  appRouter.go('/home');
  await Demo.beat(tester);
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
}

Future<void> _expectNoShowOffered(
  WidgetTester tester, {
  required bool offered,
}) async {
  expect(
    await Demo.tapKey(tester, _menuKey),
    isTrue,
    reason: 'overflow menu missing',
  );
  await Demo.beat(tester, 0.5);
  // "Open dispute" is always there, so the menu really opened.
  expect(find.text('Open dispute'), findsOneWidget);
  expect(
    find.text(_noShowItem),
    offered ? findsOneWidget : findsNothing,
    reason: offered
        ? '"$_noShowItem" should be offered after start + 15 min'
        : '"$_noShowItem" must not be offered before start + 15 min',
  );
}

Future<void> _dismissMenu(WidgetTester tester) async {
  await tester.tapAt(const Offset(4, 4));
  await Demo.beat(tester, 0.5);
}

/// Keeps the UI live until [openAt], saying how long is left every two minutes.
Future<void> _waitUntil(WidgetTester tester, DateTime openAt) async {
  var lastNote = DateTime.fromMillisecondsSinceEpoch(0);
  while (DateTime.now().toUtc().isBefore(openAt)) {
    final left = openAt.difference(DateTime.now().toUtc());
    if (DateTime.now().difference(lastNote) >= const Duration(minutes: 2)) {
      lastNote = DateTime.now();
      await Demo.note(
        'homeowner',
        'Waiting for the no-show window: ${left.inMinutes}m ${left.inSeconds % 60}s left',
      );
    }
    await tester.pump(const Duration(milliseconds: 500));
    await Future<void>.delayed(const Duration(seconds: 1));
  }
}

Future<void> noShowHomeowner(WidgetTester tester, ManifestData manifest) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final openAt = DateTime.parse(
    await Demo.waitData(tester, 'no_show_open_at_utc'),
  ).toUtc();
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.step(
    'homeowner',
    'Homeowner: the tradie has not arrived yet — no-show is not offered',
  );
  await _openBookedJob(tester, jobId);
  await _expectNoShowOffered(tester, offered: false);
  await _dismissMenu(tester);

  await Demo.step(
    'homeowner',
    'Homeowner: waits for 15 minutes after the scheduled start',
  );
  await _waitUntil(tester, openAt);

  await Demo.step(
    'homeowner',
    'Homeowner: reopens the job — no-show is offered',
  );
  await _openBookedJob(tester, jobId);
  await _expectNoShowOffered(tester, offered: true);
  expect(await Demo.tapText(tester, _noShowItem), isTrue);
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: reports the no-show and cancels');
  expect(
    find.text(_cancelAndRefund),
    findsOneWidget,
    reason: 'no-show dialog did not open',
  );
  expect(await Demo.tapText(tester, _cancelAndRefund), isTrue);
  await Demo.beat(tester, 2);

  final token = await homeownerToken(manifest);
  final cancelled = await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, token) == 'Cancelled',
  );
  expect(cancelled, isTrue, reason: 'job did not become Cancelled');
  await Demo.signal('no_show_reported');
  appRouter.go('/home');
  await Demo.beat(tester);
}

Future<void> noShowTradie(WidgetTester tester, ManifestData manifest) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in and opens the booked job');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester);

  await Demo.waitSignal(
    tester,
    'no_show_reported',
    timeout: const Duration(minutes: 30),
  );
  await Demo.step('tradie', 'Tradie: the homeowner reported a no-show');
  final token = await tradieToken(manifest);
  final cancelled = await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, token) == 'Cancelled',
  );
  expect(cancelled, isTrue, reason: 'tradie does not see the job Cancelled');
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  appRouter.go('/tradie');
  await Demo.beat(tester);
}
