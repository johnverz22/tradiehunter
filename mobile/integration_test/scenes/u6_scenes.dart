import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:fixo/ui/tradie/tr_home_parts.dart' show TrAvailabilityButton;
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import '../helpers/test_config.dart';
import 'api_scenes.dart';

// ── U6.1: tradie_daily ───────────────────────────────────────────────────────

/// Toggles the dashboard availability switch, confirming the "Go offline?"
/// sheet when the job list requires it. Falls back to the API when the switch
/// is not on screen.
Future<void> tradieSetAvailabilityUi(
  WidgetTester tester,
  ManifestData manifest, {
  required bool online,
}) async {
  final switchFinder = find.byKey(const Key('availability_button'));
  if (switchFinder.evaluate().isEmpty) {
    await Demo.fallback(
      'tradie',
      'Fallback: availability switch not on screen, toggled via the API.',
    );
    await ApiHelper.setAvailability(
      manifest.tradieEmail,
      manifest.tradiePassword,
      online,
    );
    appRouter.go('/tradie');
    await Demo.beat(tester, 2);
    return;
  }

  bool switchOn() {
    if (switchFinder.evaluate().isEmpty) return false;
    return tester.widget<TrAvailabilityButton>(switchFinder).online;
  }

  if (switchOn() == online) return;
  await tester.tap(switchFinder);
  await Demo.beat(tester, 1);
  if (!online && find.text('Go offline?').evaluate().isNotEmpty) {
    await Demo.tapText(tester, 'Go offline');
  }
  await pumpFor(tester, const Duration(seconds: 2));
  final flipped = await Demo.until(
    tester,
    () async => switchOn() == online,
    timeout: const Duration(seconds: 20),
  );
  expect(
    flipped,
    isTrue,
    reason: 'availability switch did not reach online=$online',
  );
}

/// Opens /tradie/earnings via the hero "Net this week" amount (falls back to
/// direct navigation when the hero amount is not on screen).
Future<void> tradieOpenEarningsUi(WidgetTester tester) async {
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);

  final money = find.byWidgetPredicate(
    (w) => w is THText && w.style == THTextStyle.moneyLg,
  );
  if (money.evaluate().isNotEmpty) {
    await tester.ensureVisible(money.first);
    await tester.tap(money.first);
  } else {
    appRouter.go('/tradie/earnings');
  }
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.text('Earnings'), findsWidgets);
}

/// Jobs tab: filter chips, "Browse" -> available-jobs board -> open the board
/// job detail -> back to jobs -> open the booked job detail.
Future<void> tradieJobsAndBoardUi(
  WidgetTester tester, {
  required int boardJobId,
  required int bookedJobId,
}) async {
  await Demo.step(
    'tradie',
    'Tradie: jobs tab — filters, open-projects board & booked job',
  );

  if (!await Demo.tapKey(tester, 'dock_jobs')) {
    appRouter.go('/jobs');
  }
  await pumpFor(tester, kNetworkSettle);
  if (find.text('My jobs').evaluate().isEmpty) {
    // Screens outside ThShell (e.g. /tradie/earnings) render THDock with onSelected: null.
    appRouter.go('/jobs');
    await pumpFor(tester, kNetworkSettle);
  }
  await Demo.beat(tester);
  expect(find.text('My jobs'), findsOneWidget);

  // Filter chips: Done shows the completed fixture job, All restores the list.
  expect(
    await Demo.tapText(tester, 'Done'),
    isTrue,
    reason: 'Done filter chip not found on the tradie jobs list',
  );
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.textContaining('E2E daily completed'), findsWidgets);
  expect(
    await Demo.tapText(tester, 'All'),
    isTrue,
    reason: 'All filter chip not found on the tradie jobs list',
  );
  await Demo.beat(tester);

  // Open-projects board.
  if (!await Demo.tapKey(tester, 'open_available_jobs_button')) {
    await Demo.fallback(
      'tradie',
      'Fallback: Browse button not tappable, opened the board by route.',
    );
    appRouter.go('/tradie/available-jobs');
  }
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.byKey(const Key('tr_available_jobs_screen')), findsOneWidget);

  final viewBtn = find.byKey(Key('view_board_job_$boardJobId'));
  if (viewBtn.evaluate().isNotEmpty) {
    await tester.ensureVisible(viewBtn.first);
    await tester.tap(viewBtn.first);
  } else {
    await Demo.fallback(
      'tradie',
      'Fallback: board card not on screen, opened its detail by route.',
    );
    appRouter.go('/tradie/available-jobs/$boardJobId');
  }
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);

  // Booked job detail from the Jobs list.
  appRouter.go('/jobs');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  final card = find.textContaining('E2E daily booked');
  if (card.evaluate().isNotEmpty) {
    await tester.ensureVisible(card.first);
    await tester.tap(card.first);
  } else {
    await Demo.fallback(
      'tradie',
      'Fallback: booked job card not on screen, opened its detail by route.',
    );
    appRouter.go('/tradie/jobs/$bookedJobId');
  }
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
}

/// The full-screen incoming-request alert (`/tradie/incoming`): a live direct
/// request raises it over the dashboard. Closes it, then declines through the
/// API so no offer is left waiting.
Future<void> tradieIncomingRequestUi(
  WidgetTester tester,
  ManifestData manifest, {
  required int serviceId,
}) async {
  await Demo.step(
    'tradie',
    'Tradie: a new request raises the full-screen alert',
  );
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);

  final homeowner = await homeownerToken(manifest);
  final jobId = await ApiHelper.createJob(
    homeowner,
    title: 'E2E daily incoming ${DateTime.now().millisecondsSinceEpoch}',
    serviceId: serviceId,
    hours: 2,
  );
  // Presence has a short grace period: stamp it right before the request.
  await ApiHelper.setAvailability(
    manifest.tradieEmail,
    manifest.tradiePassword,
    true,
  );
  final offer = await requestManifestTradie(manifest, jobId, homeowner);

  final close = find.byKey(const Key('incoming_close'));
  final raised = await Demo.until(
    tester,
    () async => close.evaluate().isNotEmpty,
    timeout: const Duration(seconds: 45),
  );
  expect(raised, isTrue, reason: 'incoming request alert never appeared');
  expect(find.text('1 request waiting'), findsOneWidget);
  await Demo.beat(tester, 2);

  await tester.tap(close);
  await pumpFor(tester, const Duration(seconds: 2));
  expect(close, findsNothing);

  await ApiHelper.respondToOffer(
    jobId,
    offer['id'] as int,
    'Declined',
    await tradieToken(manifest),
  );
  await Demo.beat(tester);
}
