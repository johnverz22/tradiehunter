import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/demo_helper.dart';

Future<void> homeownerOpenDispute(
  WidgetTester tester,
  int disputeJob, {
  String reasonKey = 'dispute_reason_Poor Quality',
  String details = 'Work was left unfinished and the area was not cleaned up.',
}) async {
  appRouter.push('/jobs/$disputeJob/detail');
  await Demo.beat(tester);
  appRouter.push('/jobs/$disputeJob/dispute');
  await Demo.beat(tester);
  final reason = find.byKey(Key(reasonKey));
  if (reason.evaluate().isNotEmpty) {
    await tester.ensureVisible(reason);
    await tester.tap(reason);
    await Demo.beat(tester, 0.5);
  }
  await Demo.type(
    tester,
    find.byKey(const Key('dispute_details_field')),
    details,
  );
  await Demo.tapKey(tester, 'open_dispute_button');
  await Demo.beat(tester, 2);
}

/// Absorbs dispute_test.dart (P7-04): verifies required fields, confirms empty
/// details cannot submit, then submits a valid dispute and leaves the screen.
Future<void> homeownerOpenDisputeWithValidation(
  WidgetTester tester,
  int disputeJob, {
  String reasonKey = 'dispute_reason_Poor Quality',
  String details = 'Work was left unfinished and the area was not cleaned up.',
}) async {
  appRouter.push('/jobs/$disputeJob/detail');
  await Demo.beat(tester);
  appRouter.push('/jobs/$disputeJob/dispute');
  await Demo.beat(tester);

  expect(find.byKey(const Key('dispute_screen')), findsOneWidget);
  expect(find.byKey(Key(reasonKey)), findsOneWidget);
  expect(find.byKey(const Key('dispute_details_field')), findsOneWidget);
  expect(find.byKey(const Key('open_dispute_button')), findsOneWidget);

  // Empty details must stay on the dispute screen.
  await Demo.tapKey(tester, 'open_dispute_button');
  await Demo.beat(tester, 0.75);
  expect(find.byKey(const Key('dispute_screen')), findsOneWidget);

  final reason = find.byKey(Key(reasonKey));
  await tester.ensureVisible(reason);
  await tester.tap(reason);
  await Demo.beat(tester, 0.5);

  await Demo.type(
    tester,
    find.byKey(const Key('dispute_details_field')),
    details,
  );
  await Demo.tapKey(tester, 'open_dispute_button');
  await Demo.beat(tester, 2);
  expect(find.byKey(const Key('dispute_screen')), findsNothing);
}
