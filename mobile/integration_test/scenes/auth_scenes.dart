import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/test_config.dart';

Future<void> homeownerFirstRun(WidgetTester tester) async {
  appRouter.go('/onboarding');
  await Demo.beat(tester, 1.5);
  appRouter.go('/signup');
  await Demo.beat(tester, 1.5);
  appRouter.go('/auth');
  await Demo.beat(tester);
}

Future<void> signInAs(
  WidgetTester tester,
  String email,
  String password,
) async {
  await Demo.type(tester, find.byKey(const Key('email_field')), email);
  await tester.enterText(find.byKey(const Key('password_field')), password);
  await Demo.beat(tester, 0.5);
  await tester.tap(find.byKey(const Key('login_button')));
  await pumpFor(tester, kNetworkSettle);
  await Demo.beat(tester);
}

Future<void> browseHomeownerShell(WidgetTester tester) async {
  for (final route in ['/home', '/jobs', '/messages', '/profile']) {
    appRouter.go(route);
    await Demo.beat(tester);
    await Demo.scrollScreen(tester);
  }
}

Future<void> browseTradieShell(WidgetTester tester) async {
  for (final route in [
    '/tradie',
    '/jobs',
    '/messages',
    '/profile',
    '/tradie/onboarding',
  ]) {
    appRouter.go(route);
    await Demo.beat(tester);
    await Demo.scrollScreen(tester);
  }
  appRouter.go('/tradie');
  await Demo.beat(tester);
}
