import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'api_scenes.dart';

// ── U5.1 / U5.2: Extra cost & price change ───────────────────────────────────

Future<void> tradieProposeAdjustmentUi(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  required String kind,
  required String amount,
  required String description,
}) async {
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);

  if (await Demo.tapKey(tester, 'request_extra_cost_button')) {
    await Demo.tapKey(tester, 'extra_cost_kind_$kind');
    await Demo.type(
      tester,
      find.byKey(const Key('extra_cost_amount_field')),
      amount,
    );
    await Demo.type(
      tester,
      find.byKey(const Key('extra_cost_description_field')),
      description,
    );
    await Demo.tapKey(tester, 'extra_cost_submit_button');
    await pumpFor(tester, const Duration(seconds: 2));
  } else {
    await ApiHelper.proposeAdjustment(
      jobId,
      await tradieToken(manifest),
      kind: kind,
      description: description,
      amount: double.parse(amount),
    );
  }
}

Future<void> homeownerRespondAdjustmentUi(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  required bool approve,
}) async {
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);

  final key = approve
      ? 'adjustment_approve_button'
      : 'adjustment_decline_button';
  if (await Demo.tapKey(tester, key)) {
    await Demo.beat(tester, 1);
    await Demo.tapKey(tester, 'adjustment_decision_confirm');
    await pumpFor(tester, const Duration(seconds: 2));
  } else {
    final ho = await homeownerToken(manifest);
    final list = await ApiHelper.getAdjustments(jobId, ho);
    final pending = list.where((a) => a['status'] == 'Pending').toList();
    if (pending.isNotEmpty) {
      await ApiHelper.respondAdjustment(
        jobId,
        pending.first['id'] as int,
        ho,
        approve: approve,
      );
    }
  }
}

Future<void> tradieWithdrawPendingAdjustmentUi(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);

  final tr = await tradieToken(manifest);
  final list = await ApiHelper.getAdjustments(jobId, tr);
  final pending = list.where((a) => a['status'] == 'Pending').toList();
  if (pending.isNotEmpty) {
    final adjId = pending.first['id'] as int;
    if (!await Demo.tapKey(tester, 'adjustment_withdraw_$adjId')) {
      await ApiHelper.withdrawAdjustment(jobId, adjId, tr);
    }
    await pumpFor(tester, const Duration(seconds: 2));
  }
}

// ── U5.2: Completed job pre-roll + blind review ──────────────────────────────

Future<int> completedHourlyJob(
  ManifestData manifest, {
  required String tag,
}) async {
  final jobId = await bookedJob(manifest, tag: tag);
  final ho = await homeownerToken(manifest);
  final tr = await tradieToken(manifest);
  final st = await ApiHelper.staffToken;

  await ApiHelper.checkIn(jobId, tr);
  await ApiHelper.checkOut(jobId, tr, finalHours: 2);
  await ApiHelper.approveJob(jobId, ho);
  await ApiHelper.uploadReceipt(jobId, ho);
  // /jobs/{id}/payment is participant-scoped — staff can't read it; fetch the
  // payment id as the homeowner, then verify as staff.
  final payment = await ApiHelper.getPayment(jobId, ho);
  await ApiHelper.verifyPayment(payment['paymentId'] as int, st);
  await pollUntil(
    () async => await ApiHelper.getJobStatus(jobId, ho) == 'Completed',
    timeout: const Duration(seconds: 30),
    interval: const Duration(seconds: 2),
  );
  return jobId;
}

// ── U5.3: Homeowner search & direct request ──────────────────────────────────

Future<int> homeownerSearchAndRequest(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await Demo.step(
    'homeowner',
    'Homeowner: browses categories and searches for a tradie',
  );
  appRouter.go('/categories');
  await Demo.beat(tester, 1.5);

  appRouter.go('/find-tradie');
  await Demo.beat(tester, 2);

  final ho = await homeownerToken(manifest);
  final jobId = await ApiHelper.createJob(
    ho,
    title: 'Demo — search ${DateTime.now().millisecondsSinceEpoch}',
    hours: 2,
  );
  await Demo.setData('job', '$jobId');

  final tradieId =
      (await ApiHelper.getMyProfile(await tradieToken(manifest)))['id']
          as String;
  appRouter.go('/tradie/$tradieId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 250);

  if (await Demo.tapKey(tester, 'request_this_tradie_button') ||
      await Demo.tapKey(tester, 'request_tradie_button')) {
    await Demo.beat(tester, 1.5);
  } else {
    await requestManifestTradie(manifest, jobId, ho);
    await Demo.fallback(
      'homeowner',
      'direct request sent via API fallback (tradie profile request button not shown)',
    );
  }
  await Demo.signal('job_requested');
  return jobId;
}

// ── U5.4: Change schedule ────────────────────────────────────────────────────

Future<void> proposeScheduleFromChat(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester, 2);

  final schedBtn = find.byTooltip('Schedule');
  if (schedBtn.evaluate().isNotEmpty) {
    await tester.tap(schedBtn.first);
    await Demo.beat(tester, 1.5);

    if (await Demo.tapText(tester, 'Pick a date…')) {
      await Demo.beat(tester, 1);
      await Demo.tapText(tester, 'OK');
      await Demo.beat(tester, 1);
    }
    await Demo.tapText(tester, 'Afternoon');
    await Demo.beat(tester, 0.5);
    await Demo.tapText(tester, 'Propose Schedule');
    await pumpFor(tester, const Duration(seconds: 2));
  } else {
    final tomorrow = DateTime.now().toUtc().add(const Duration(days: 1));
    final dateStr = tomorrow.toIso8601String().split('T').first;
    await ApiHelper.proposeSchedule(
      jobId,
      await homeownerToken(manifest),
      proposedDateUtc: dateStr,
      timeSlot: 'Afternoon',
    );
  }
}

Future<void> confirmScheduleFromChat(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester, 2);

  final schedBtn = find.byTooltip('Schedule');
  if (schedBtn.evaluate().isNotEmpty) {
    await tester.tap(schedBtn.first);
    await Demo.beat(tester, 1.5);
    await Demo.tapText(tester, 'Confirm Schedule');
    await pumpFor(tester, const Duration(seconds: 2));
  } else {
    final tomorrow = DateTime.now().toUtc().add(const Duration(days: 1));
    final dateStr = tomorrow.toIso8601String().split('T').first;
    await ApiHelper.proposeSchedule(
      jobId,
      await tradieToken(manifest),
      proposedDateUtc: dateStr,
      timeSlot: 'Afternoon',
    );
  }

  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
}

// ── U5.5: Live chat + messages list + reconnect ──────────────────────────────

Future<void> sendChatMessageUi(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
  String text, {
  required String actor,
}) async {
  final composer = find.byType(TextField);
  if (composer.evaluate().isNotEmpty) {
    await Demo.type(tester, composer.last, text);
    final send = find.byKey(const Key('send_message_button'));
    if (send.evaluate().isNotEmpty) {
      await tester.tap(send.first);
    } else {
      await tester.testTextInput.receiveAction(TextInputAction.send);
    }
    await Demo.beat(tester, 2);
  } else {
    final token = actor == 'homeowner'
        ? await homeownerToken(manifest)
        : await tradieToken(manifest);
    await ApiHelper.sendMessage(jobId, token, text);
  }
}

Future<void> waitForChatText(
  WidgetTester tester,
  String text, {
  Duration timeout = const Duration(seconds: 30),
}) async {
  final deadline = DateTime.now().add(timeout);
  while (DateTime.now().isBefore(deadline)) {
    await tester.pump(const Duration(milliseconds: 300));
    if (find.textContaining(text).evaluate().isNotEmpty) return;
  }
  fail('expected chat text "$text" within ${timeout.inSeconds}s');
}

// ── U5.6: Signup + real MailHog OTP ──────────────────────────────────────────

Future<void> signUpWithMailhogOtp(
  WidgetTester tester, {
  required String roleKey, // 'role_homeowner' | 'role_tradie'
  required String fullName,
  required String email,
  required String password,
}) async {
  await Demo.setData('signup_email', email);
  await Demo.setData('signup_password', password);

  appRouter.go('/signup');
  await Demo.beat(tester, 1.5);

  await Demo.tapKey(tester, roleKey);
  await Demo.type(tester, find.byKey(const Key('full_name_field')), fullName);
  await Demo.type(tester, find.byKey(const Key('signup_email_field')), email);
  await tester.enterText(
    find.byKey(const Key('signup_password_field')),
    password,
  );
  await Demo.beat(tester, 0.5);
  await Demo.tapKey(tester, 'signup_button');
  await pumpFor(tester, const Duration(seconds: 3));

  expect(find.byKey(const Key('otp_screen')), findsOneWidget);
  final otp = await ApiHelper.fetchMailhogOtp(email);
  await Demo.type(tester, find.byKey(const Key('otp_code_field')), otp);
  await Demo.tapKey(tester, 'verify_button');
  await pumpFor(tester, const Duration(seconds: 4));
}
