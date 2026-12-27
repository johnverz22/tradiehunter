import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'api_scenes.dart';

Future<void> homeownerApproveAndPay(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  final homeowner = await homeownerToken(manifest);
  await Demo.step('homeowner', 'Homeowner: approves the itemised amount');
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester);
  if (!await Demo.tapKey(tester, 'approve_pay_button')) {
    await Demo.fallback(
      'homeowner',
      'approve button not found; approved via API',
    );
    await ApiHelper.approveJob(jobId, homeowner);
  }
  await Demo.beat(tester, 0.75);
  Demo.require(
    await Demo.until(
      tester,
      () async =>
          await ApiHelper.getJobStatus(jobId, homeowner) == 'AwaitingPayment',
    ),
    'job $jobId did not reach AwaitingPayment after approve',
  );
  await pumpFor(tester, const Duration(seconds: 3));

  await Demo.step(
    'homeowner',
    'Homeowner: pays by bank transfer — payment instructions',
  );
  appRouter.go('/jobs/$jobId/payment');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);
  await Demo.gap(
    'homeowner',
    'receipt uploaded via API (native photo picker cannot be driven)',
  );
  await ApiHelper.getPayment(jobId, homeowner);
  await ApiHelper.uploadReceipt(jobId, homeowner);

  await Demo.step(
    'homeowner',
    'Homeowner: receipt submitted — awaiting admin verification',
  );
  appRouter.go('/jobs/$jobId/payment/status');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 300);
  await Demo.signal('receipt_uploaded');
  await Demo.waitSignal(tester, 'payment_verified');

  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Completed',
    ),
    'job $jobId did not reach Completed after payment verification',
  );
  await Demo.step(
    'homeowner',
    'Homeowner: payment verified — job completed, progress banner',
  );
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 450);
}

Future<void> homeownerLeaveReview(WidgetTester tester, String text) async {
  if (!await Demo.tapKey(tester, 'leave_review_button')) {
    await Demo.fallback('homeowner', 'review button not shown');
    return;
  }
  await Demo.tapStar(tester, 5);
  final comment = find.byType(TextField);
  if (comment.evaluate().isNotEmpty) {
    await Demo.type(tester, comment, text);
  }
  if (!await Demo.tapKey(tester, 'submit_review_button')) {
    await Demo.tapText(tester, 'Submit review');
  }
  await Demo.beat(tester, 1.5);
}

Future<void> tradieRateHomeowner(WidgetTester tester, int jobId) async {
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);
  if (await Demo.tapKey(tester, 'rate_homeowner_button')) {
    await Demo.tapStar(tester, 5);
    await Demo.tapText(tester, 'Submit Review');
    await Demo.beat(tester, 1.5);
  }
}
