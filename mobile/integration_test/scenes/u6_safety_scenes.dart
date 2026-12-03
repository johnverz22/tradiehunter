import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/feedback/notice_copy.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/test_config.dart';

// ── U6.3: safety_blocks_reports ──────────────────────────────────────────────

/// Reason typed into the report dialog. The flow's post-asserts look for this
/// exact text in the Abuse flag note on the backend.
const kSafetyReportReason = 'E2E report from the safety flow';

Future<void> _openProfileMenu(WidgetTester tester, String item) async {
  final menu = find.byTooltip('More actions');
  expect(menu, findsOneWidget, reason: 'profile "More actions" menu missing');
  await tester.tap(menu);
  await pumpFor(tester, const Duration(seconds: 1));
  expect(
    await Demo.tapText(tester, item),
    isTrue,
    reason: '"$item" not in the profile menu',
  );
  await pumpFor(tester, const Duration(seconds: 1));
}

/// Homeowner: tradie list -> public profile -> Report user -> Block user, then
/// the same list no longer shows the tradie.
Future<void> safetyHomeownerUi(
  WidgetTester tester, {
  required int listJobId,
  required String tradieId,
}) async {
  final card = find.byKey(ValueKey(tradieId));

  await Demo.step('homeowner', 'Homeowner: opens the tradie list for a job');
  appRouter.go('/jobs/$listJobId/tradies');
  await pumpFor(tester, kNetworkSettle);
  expect(
    await Demo.until(tester, () async => card.evaluate().isNotEmpty),
    isTrue,
    reason: 'tradie not in the list before the block',
  );
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: opens the tradie\'s public profile');
  await tester.ensureVisible(card.first);
  await tester.tap(card.first);
  await pumpFor(tester, kNetworkSettle);
  expect(find.byKey(const Key('ho_tradie_profile')), findsOneWidget);
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: reports the tradie for abuse');
  await _openProfileMenu(tester, 'Report user');
  expect(find.text('Report abuse'), findsOneWidget);
  final reason = find.descendant(
    of: find.byType(AlertDialog),
    matching: find.byType(TextField),
  );
  await Demo.type(tester, reason, kSafetyReportReason);
  // Tap without Demo.tapText's post-tap beat: the success notice lives only
  // ~3s, so the poll must start before it auto-dismisses.
  final reportBtn = find.text('Report');
  expect(reportBtn, findsOneWidget);
  await tester.tap(reportBtn.first);
  await tester.pump(const Duration(milliseconds: 200));
  expect(
    await Demo.until(
      tester,
      () async => find.text(NoticeCopy.reportSent).evaluate().isNotEmpty,
      timeout: const Duration(seconds: 15),
    ),
    isTrue,
    reason: 'reportSent notice did not appear',
  );
  await Demo.beat(tester);
  await Demo.signal('reported');
  // Wait for the top THNoticeBanner to auto-dismiss so it doesn't cover the AppBar menu.
  await Demo.until(
    tester,
    () async => find.text(NoticeCopy.reportSent).evaluate().isEmpty,
    timeout: const Duration(seconds: 10),
  );

  await Demo.step('homeowner', 'Homeowner: blocks the tradie');
  await _openProfileMenu(tester, 'Block user');
  expect(find.text('Block user?'), findsOneWidget);
  final blockBtn = find.text('Block');
  expect(blockBtn, findsOneWidget);
  await tester.tap(blockBtn.first);
  await tester.pump(const Duration(milliseconds: 200));
  expect(
    await Demo.until(
      tester,
      () async => find.text(NoticeCopy.userBlocked).evaluate().isNotEmpty,
      timeout: const Duration(seconds: 15),
    ),
    isTrue,
    reason: 'userBlocked notice did not appear',
  );
  await Demo.beat(tester);
  await Demo.signal('blocked');

  await Demo.step(
    'homeowner',
    'Homeowner: the blocked tradie is gone from the list',
  );
  // Leave the route first so HoChooseTradieScreen remounts and reloads from API.
  appRouter.go('/home');
  await Demo.beat(tester);
  appRouter.go('/jobs/$listJobId/tradies');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester, 2);
  expect(
    card,
    findsNothing,
    reason: 'blocked tradie is still listed for the homeowner',
  );
}

/// Tradie: the homeowner's open-board project is visible before the block and
/// gone after it (blocks apply in both directions).
Future<void> safetyTradieUi(
  WidgetTester tester, {
  required int boardJobId,
}) async {
  final boardCard = find.byKey(Key('view_board_job_$boardJobId'));

  await Demo.step('tradie', 'Tradie: the open-projects board lists a project');
  appRouter.go('/tradie/available-jobs');
  await pumpFor(tester, kNetworkSettle);
  expect(
    await Demo.until(tester, () async => boardCard.evaluate().isNotEmpty),
    isTrue,
    reason: 'board job not listed before the block',
  );
  await Demo.beat(tester, 2);
  await Demo.signal('board_seen');

  await Demo.waitSignal(tester, 'blocked');

  await Demo.step(
    'tradie',
    'Tradie: the project is gone once the homeowner blocks them',
  );
  appRouter.go('/tradie');
  await pumpFor(tester, kNetworkSettle);
  appRouter.go('/tradie/available-jobs');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester, 2);
  expect(
    boardCard,
    findsNothing,
    reason: 'blocked homeowner\'s job is still on the tradie board',
  );
  // The tradie is never told about the block: no notice, no error state.
  expect(find.textContaining('block'), findsNothing);
}
