// Scenes for `signin_session` and `profile_settings` (plan 12 U6.5).

import 'dart:convert';
import 'dart:io';

import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:fixo/ui/homeowner/ho_jobs_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import '../helpers/test_config.dart';
import 'auth_scenes.dart';

const _theme = String.fromEnvironment('DEMO_THEME', defaultValue: 'light');

// ── signin_session ───────────────────────────────────────────────────────────

Future<void> signinSessionHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final unverified = await Demo.waitData(tester, 'unverified_email');
  final password = await Demo.waitData(tester, 'session_password');
  final wrongPassword = await Demo.waitData(tester, 'wrong_password');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: splash with no session -> sign in');
  await const FlutterSecureStorage().deleteAll();
  await _relaunch(tester, find.byKey(const Key('email_field')));

  await Demo.step('homeowner', 'Homeowner: unverified account -> code screen');
  await signInAs(tester, unverified, password);
  await _expectSoon(tester, find.byKey(const Key('otp_screen')));
  expect(find.byKey(const Key('otp_code_field')), findsOneWidget);
  expect(find.byKey(const Key('resend_button')), findsOneWidget);
  expect(find.byKey(const Key('homeowner_dashboard')), findsNothing);
  await Demo.beat(tester);
  appRouter.go('/auth');
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: wrong password shows an error');
  await signInAs(tester, manifest.homeownerEmail, wrongPassword);
  await _expectSoon(tester, find.text('Incorrect email or password.'));
  expect(find.byKey(const Key('login_screen')), findsOneWidget);
  expect(find.byKey(const Key('homeowner_dashboard')), findsNothing);
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: signs in, then reopens the app');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await _expectSoon(tester, find.byKey(const Key('homeowner_dashboard')));
  await _relaunch(tester, find.byKey(const Key('homeowner_dashboard')));

  await Demo.step('homeowner', 'Homeowner: signs out; the session is gone');
  await _signOutAndCheckRevoked(tester);
  await _relaunch(tester, find.byKey(const Key('email_field')));
  await Demo.signal('homeowner_session_done');
}

Future<void> signinSessionTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final newTradie = await Demo.waitData(tester, 'new_tradie_email');
  final password = await Demo.waitData(tester, 'session_password');

  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await Demo.waitSignal(tester, 'homeowner_session_done');

  await Demo.step('tradie', 'Tradie: unfinished account lands on setup');
  await signInAs(tester, newTradie, password);
  await _expectSoon(tester, find.byKey(const Key('setup_state_card')));
  await Demo.beat(tester);
  await _signOutAndCheckRevoked(tester);

  await Demo.step('tradie', 'Tradie: live account lands on the dashboard');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await _expectSoon(tester, find.byKey(const Key('tradie_dashboard')));

  await Demo.step('tradie', 'Tradie: reopens the app, still signed in');
  await _relaunch(tester, find.byKey(const Key('tradie_dashboard')));

  await Demo.step('tradie', 'Tradie: signs out');
  await _signOutAndCheckRevoked(tester);
}

// ── profile_settings ─────────────────────────────────────────────────────────

Future<void> profileSettingsHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final phone = await Demo.waitData(tester, 'homeowner_phone');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await _expectSoon(tester, find.byKey(const Key('homeowner_dashboard')));

  await Demo.step('homeowner', 'Homeowner: edits personal details');
  await _editPhone(tester, phone);

  await Demo.step('homeowner', 'Homeowner: dark theme and region in Settings');
  appRouter.go('/settings');
  await _expectSoon(tester, find.byKey(const Key('sign_out_button')));
  await _tap(tester, find.text('Theme'));
  await Demo.beat(tester, 0.5);
  await _tap(tester, find.widgetWithText(ListTile, 'Dark').last);
  await _expectTheme(tester, Brightness.dark);
  await _tap(tester, find.text('Region'));
  await _expectSoon(tester, find.text('Phone code'));
  await Demo.beat(tester);
  await tester.tapAt(const Offset(20, 80)); // scrim closes the sheet
  await pumpFor(tester, const Duration(seconds: 1));

  await Demo.step('homeowner', 'Homeowner: switches dark mode off on Profile');
  appRouter.go('/profile');
  await pumpFor(tester, kNetworkSettle);
  await _tap(tester, find.widgetWithText(SwitchListTile, 'Dark mode'));
  await _expectTheme(tester, Brightness.light);
  if (_theme == 'dark') {
    await _tap(tester, find.widgetWithText(SwitchListTile, 'Dark mode'));
    await _expectTheme(tester, Brightness.dark);
  }

  await Demo.step(
    'homeowner',
    'Homeowner: jobs list from Payments and receipts',
  );
  appRouter.go('/profile');
  await pumpFor(tester, const Duration(seconds: 2));
  await _tap(tester, find.text('Payments and receipts'));
  await _expectSoon(tester, find.byType(ThJobsScreen));
  await Demo.beat(tester);

  await Demo.step('homeowner', 'Homeowner: own public profile');
  await Demo.note(
    'homeowner',
    'Gap: no in-app link to a homeowner own public profile; opened by route.',
  );
  final token = await ApiHelper.getToken(
    manifest.homeownerEmail,
    manifest.homeownerPassword,
  );
  final me = await ApiHelper.getMyProfile(token);
  appRouter.go('/users/${me['id']}');
  await _expectSoon(tester, find.byKey(const Key('ho_public_profile')));
  await pumpFor(tester, const Duration(seconds: 2));
  expect(find.text(manifest.homeownerEmail), findsNothing);
  expect(find.text(phone), findsNothing);
  await Demo.beat(tester);
  await Demo.signal('homeowner_profile_done');
}

Future<void> profileSettingsTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final phone = await Demo.waitData(tester, 'tradie_phone');
  final business = await Demo.waitData(tester, 'business_name');

  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await Demo.waitSignal(tester, 'homeowner_profile_done');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await _expectSoon(tester, find.byKey(const Key('tradie_dashboard')));

  await Demo.step('tradie', 'Tradie: edits personal details');
  await _editPhone(tester, phone);

  await Demo.step('tradie', 'Tradie: own public profile from the Rating row');
  await _openProfile(tester);
  await _tap(tester, find.byKey(const Key('profile_rating_row')));
  await _expectSoon(tester, find.byKey(const Key('ho_tradie_profile')));
  await Demo.beat(tester);

  await Demo.step('tradie', 'Tradie: profile rows open one step each');
  await _openProfile(tester);
  await _tap(tester, find.byKey(const Key('profile_rates_row')));
  await _expectSoon(tester, find.byKey(const Key('rate_gst_hint')));
  await Demo.beat(tester);
  await _openProfile(tester);
  await _tap(tester, find.byKey(const Key('profile_credentials_row')));
  await _expectSoon(tester, find.byKey(const Key('upload_document_button')));
  await Demo.beat(tester);

  await Demo.step('tradie', 'Tradie: changes Monday start time to 9:00');
  await _openStep(tester, 0, find.byKey(const Key('day_1_start')));
  await _tap(tester, find.byKey(const Key('day_1_start')));
  await _tap(tester, find.byIcon(Icons.keyboard_outlined));
  final hourField = find.descendant(
    of: find.byType(Dialog),
    matching: find.byType(TextField),
  );
  await tester.enterText(hourField.first, '9');
  await _tap(tester, find.text('OK'));
  expect(
    find.descendant(
      of: find.byKey(const Key('day_1_start')),
      matching: find.text('09:00'),
    ),
    findsOneWidget,
  );
  await Demo.beat(tester);
  await _saveStep(tester, 'Continue', find.byKey(const Key('day_1_start')));

  await Demo.step('tradie', 'Tradie: saves a business name');
  final businessField = find.descendant(
    of: find.byWidgetPredicate(
      (w) => w is THTextField && w.label == 'Business name (optional)',
    ),
    matching: find.byType(TextField),
  );
  await _openStep(tester, 3, businessField);
  await tester.ensureVisible(businessField);
  await Demo.type(tester, businessField, business);
  await _saveStep(tester, 'Finish setup', businessField);

  await Demo.step('tradie', 'Tradie: saving an empty box keeps the name');
  await _openStep(tester, 3, businessField);
  await tester.ensureVisible(businessField);
  await tester.enterText(businessField, '');
  await Demo.beat(tester);
  await _saveStep(tester, 'Finish setup', businessField);
  await _openStep(tester, 3, businessField);
  expect(tester.widget<TextField>(businessField).controller?.text, business);
  await tester.ensureVisible(businessField);
  await Demo.beat(tester);
}

// ── Shared steps ─────────────────────────────────────────────────────────────

/// Re-runs the splash boot over whatever session is stored, then waits for
/// [landing].
Future<void> _relaunch(WidgetTester tester, Finder landing) async {
  // Model reopening an already-onboarded install (splash -> /auth or dashboard).
  final prefs = await SharedPreferences.getInstance();
  await prefs.setBool('is_first_launch', false);
  appRouter.go('/');
  // Wait past THDurations.splashIntro (2000ms) so we don't match the outgoing route.
  await pumpFor(tester, const Duration(milliseconds: 2500));
  await _expectSoon(tester, landing);
  await Demo.beat(tester);
}

Future<void> _expectSoon(WidgetTester tester, Finder finder) async {
  final found = await Demo.until(
    tester,
    () async => finder.evaluate().isNotEmpty,
    timeout: const Duration(seconds: 30),
  );
  expect(found, isTrue, reason: 'never appeared: $finder');
}

Future<void> _tap(WidgetTester tester, Finder finder) async {
  await _expectSoon(tester, finder);
  await tester.ensureVisible(finder);
  await tester.pump(const Duration(milliseconds: 300));
  await tester.tap(finder);
  await pumpFor(tester, const Duration(seconds: 1));
}

/// Signs out through the Settings button and proves the server revoked the
/// refresh token the app was holding.
Future<void> _signOutAndCheckRevoked(WidgetTester tester) async {
  const storage = FlutterSecureStorage();
  final refresh = await storage.read(key: 'refresh_token');
  expect(refresh, isNotNull, reason: 'signed in without a refresh token');

  appRouter.go('/settings');
  await _tap(tester, find.byKey(const Key('sign_out_button')));
  await _expectSoon(tester, find.byKey(const Key('email_field')));
  expect(await storage.read(key: 'jwt_token'), isNull);
  expect(await storage.read(key: 'refresh_token'), isNull);
  expect(await _refreshStatus(refresh!), 401);
  await Demo.beat(tester);
}

Future<int> _refreshStatus(String refreshToken) async {
  final client = HttpClient();
  try {
    final req = await client.postUrl(
      Uri.parse('$kApiBaseUrl/api/auth/refresh'),
    );
    req.headers.contentType = ContentType.json;
    req.write(jsonEncode({'refreshToken': refreshToken}));
    final resp = await req.close().timeout(const Duration(seconds: 15));
    await resp.drain<void>();
    return resp.statusCode;
  } finally {
    client.close(force: true);
  }
}

Future<void> _openProfile(WidgetTester tester) async {
  appRouter.go('/profile');
  await pumpFor(tester, const Duration(seconds: 2));
}

Future<void> _editPhone(WidgetTester tester, String phone) async {
  await _openProfile(tester);
  await _tap(tester, find.text('Personal details'));
  await _tap(tester, find.byKey(const Key('toggle_edit_mode_button')));
  final field = find.descendant(
    of: find.byWidgetPredicate(
      (w) => w is THTextField && w.label == 'Phone Number',
    ),
    matching: find.byType(EditableText),
  );
  await tester.ensureVisible(field);
  await Demo.type(tester, field, phone);
  await _tap(tester, find.text('Save Changes'));
  final saved = await Demo.until(
    tester,
    () async => find.text('Save Changes').evaluate().isEmpty,
  );
  expect(saved, isTrue, reason: 'profile edit form never closed');
  expect(find.text(phone), findsWidgets);
  await Demo.beat(tester);
  // Top THNoticeBanner can cover the AppBar back button briefly after saving;
  // retry tapping back until the details view closes.
  final closed = await Demo.until(tester, () async {
    final back = find.byIcon(Icons.arrow_back_rounded);
    if (back.evaluate().isNotEmpty) {
      await tester.tap(back.first);
      await tester.pump(const Duration(milliseconds: 400));
    }
    return find.byKey(const Key('toggle_edit_mode_button')).evaluate().isEmpty;
  }, timeout: const Duration(seconds: 15));
  expect(closed, isTrue, reason: 'personal details view did not close');
}

Future<void> _expectTheme(WidgetTester tester, Brightness expected) async {
  await pumpFor(tester, const Duration(seconds: 1));
  // The screen's list sits inside its ThScope, so it reads the applied theme.
  final anchor = find.byType(Scrollable);
  expect(anchor, findsWidgets);
  expect(Theme.of(tester.element(anchor.first)).brightness, expected);
  await Demo.beat(tester);
}

/// Pushes one wizard step on top of Profile, as the profile rows do.
Future<void> _openStep(WidgetTester tester, int step, Finder marker) async {
  await _openProfile(tester);
  appRouter.push('/tradie/onboarding?step=$step');
  await _expectSoon(tester, marker);
  await Demo.beat(tester, 0.5);
}

/// A good single-step save closes the screen.
Future<void> _saveStep(WidgetTester tester, String cta, Finder marker) async {
  await _tap(tester, find.text(cta));
  final closed = await Demo.until(
    tester,
    () async => marker.evaluate().isEmpty,
  );
  expect(closed, isTrue, reason: 'step did not close after "$cta"');
}
