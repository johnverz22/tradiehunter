import 'package:fixo/router/app_router.dart';
import 'package:fixo/router/notification_route.dart';
import 'package:fixo/ui/shared/notification_center.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/test_config.dart';

// ── U6.2: notifications ──────────────────────────────────────────────────────
//
// FCM is disabled on the simulators (FIXO_DISABLE_PUSH) and the inbox is
// client-side only, so these scenes feed the inbox through the same code the
// foreground FCM handler uses (ThNotification.fromRemote) and resolve taps
// with the production router (routeForMessage). Payloads match the backend's
// and carry real job ids made in the flow's pre-roll.

Future<NotificationCenter> _freshCenter(WidgetTester tester) async {
  final center = ProviderScope.containerOf(
    tester.element(find.byType(MaterialApp).first),
    listen: false,
  ).read(notificationCenterProvider);
  await center.ensureLoaded();
  await center.clear();
  return center;
}

Future<void> _feed(
  NotificationCenter center, {
  required String id,
  required String title,
  required String body,
  required Map<String, dynamic> data,
}) => center.add(
  ThNotification.fromRemote(
    title: title,
    body: body,
    data: {...data, 'messageId': id},
  ),
);

/// Homeowner: inbox rows, filter chips, mark read, then the quote and
/// no-tradie deep links resolved by the production router.
Future<void> notificationsHomeownerUi(
  WidgetTester tester, {
  required int quoteJobId,
  required int holdJobId,
}) async {
  final center = await _freshCenter(tester);
  await Demo.step(
    'homeowner',
    'Homeowner: inbox receives the quote and no-tradie notices',
  );
  // add() puts the newest first, so feed oldest to newest.
  await _feed(
    center,
    id: 'e2e-hold-$holdJobId',
    title: 'No tradie is free yet',
    body:
        'We couldn\'t find an available tradie for "Notifications hold — '
        'Invercargill" yet. You can also choose a tradie yourself from the list.',
    data: {'jobId': '$holdJobId', 'type': 'no_tradie_available'},
  );
  await _feed(
    center,
    id: 'e2e-quote-$quoteJobId',
    title: 'New quote received',
    body: 'A tradie submitted a quote. Compare it with the others in the app.',
    data: {
      'jobId': '$quoteJobId',
      'quoteId': '0',
      'type': 'quote_submitted',
    },
  );

  appRouter.go('/notifications');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.text('New quote received'), findsOneWidget);
  expect(find.text('No tradie is free yet'), findsOneWidget);
  expect(center.unreadCount, 2);

  await Demo.step('homeowner', 'Homeowner: filters the inbox');
  expect(await Demo.tapText(tester, 'Payments'), isTrue);
  await Demo.beat(tester);
  expect(find.text('No Payments notifications'), findsOneWidget);
  expect(await Demo.tapText(tester, 'All'), isTrue);
  await Demo.beat(tester);
  expect(find.text('New quote received'), findsOneWidget);

  await Demo.step('homeowner', 'Homeowner: opens a notice and it is marked read');
  expect(await Demo.tapText(tester, 'New quote received'), isTrue);
  await pumpFor(tester, kNetworkSettle);
  expect(center.unreadCount, 1);
  // An inbox row only marks itself read; the push tap is what routes.

  // Push-tap routing (plan 10 F5 fix): quote_submitted lands on the quotes list.
  await Demo.step('homeowner', 'Homeowner: quote push tap opens the quotes list');
  final quoteRoute = routeForMessage({
    'type': 'quote_submitted',
    'jobId': '$quoteJobId',
  });
  expect(quoteRoute, '/jobs/$quoteJobId/quotes');
  appRouter.go(quoteRoute);
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(appRouter.state.uri.path, quoteRoute);

  // 13b R3: no_tradie_available lands on the hand-pick list.
  await Demo.step(
    'homeowner',
    'Homeowner: no-tradie push tap opens the tradie list',
  );
  final holdRoute = routeForMessage({
    'type': 'no_tradie_available',
    'jobId': '$holdJobId',
  });
  expect(holdRoute, '/jobs/$holdJobId/tradies');
  appRouter.go(holdRoute);
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(appRouter.state.uri.path, holdRoute);

  await center.clear();
}

/// Tradie: credential decision and licence-expiry notices; the expiry tap
/// opens the documents step. Reminder delivery itself is time-gated (R6).
Future<void> notificationsTradieUi(WidgetTester tester) async {
  final center = await _freshCenter(tester);
  await Demo.step('tradie', 'Tradie: inbox receives account notices');
  await _feed(
    center,
    id: 'e2e-licence-expiring',
    title: 'Your licence expires soon',
    body: 'Upload the renewal now so your licensed work is not paused.',
    data: {'type': 'licence_expiring'},
  );
  await _feed(
    center,
    id: 'e2e-credential-decision',
    title: 'Insurance credential approved',
    body: 'Our team reviewed and approved your Insurance credential.',
    data: {'type': 'credential_decision', 'status': 'Approved'},
  );

  appRouter.go('/notifications');
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.text('Insurance credential approved'), findsOneWidget);
  expect(find.text('Your licence expires soon'), findsOneWidget);
  // Known app gap (recorded, not fixed here): the 'account' category has no
  // filter chip and renders under the Jobs label.
  await Demo.note(
    'tradie',
    'Gap: account notices (credential/licence) show under the "Jobs" label; '
        'the inbox has no Account filter chip.',
  );

  expect(
    routeForMessage({'type': 'credential_decision'}),
    '/notifications',
  );
  final expiringRoute = routeForMessage({'type': 'licence_expiring'});
  expect(expiringRoute, '/tradie/onboarding?step=2');
  expect(routeForMessage({'type': 'licence_expired'}), expiringRoute);

  await Demo.step('tradie', 'Tradie: expiry push tap opens the documents step');
  expect(await Demo.tapText(tester, 'Your licence expires soon'), isTrue);
  // An inbox row only marks itself read; the push tap is what routes.
  appRouter.go(expiringRoute);
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
  expect(find.byKey(const Key('upload_document_button')), findsOneWidget);

  await center.clear();
}
