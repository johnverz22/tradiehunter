import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'api_scenes.dart';

/// Mobile scenes for P13 Direct payment flows (plan 15 E4).
Future<void> directPaymentHomeownerHappy(
  WidgetTester tester,
  ManifestData manifest, {
  bool waived = false,
}) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final homeowner = await homeownerToken(manifest);

  await Demo.step(
    'homeowner',
    waived
        ? 'Homeowner: approves job during free period (no fee line)'
        : 'Homeowner: approves job and checks TradieHunter fee notice',
  );
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester);
  if (!await Demo.tapKey(tester, 'approve_pay_button')) {
    await Demo.fallback(
      'homeowner',
      'approve button not found; approved via API',
    );
    await ApiHelper.approveJob(jobId, homeowner);
  }
  Demo.require(
    await Demo.until(
      tester,
      () async =>
          await ApiHelper.getJobStatus(jobId, homeowner) == 'AwaitingPayment',
    ),
    'job $jobId did not reach AwaitingPayment after approve',
  );

  await Demo.step('homeowner', 'Homeowner: views Direct pay-to screen');
  appRouter.go('/jobs/$jobId/direct-payment');
  Demo.require(
    await Demo.until(
      tester,
      () async =>
          find.byKey(const Key('direct_payment_screen')).evaluate().isNotEmpty,
    ),
    'direct_payment_screen did not appear for job $jobId',
  );
  await Demo.beat(tester);

  final notice = find.byKey(const Key('direct_fee_notice'));
  if (!waived) {
    expect(notice, findsOneWidget);
  }
  expect(find.byKey(const Key('direct_pay_to_card')), findsOneWidget);
  await Demo.tapKey(tester, 'copy_account_button');
  await Demo.tapKey(tester, 'copy_reference_button');

  // Receipt sheet: drive amount field if opened, upload via API (native photo picker gap).
  final summary = await ApiHelper.getDirectSummary(jobId, homeowner);
  final amountDue = (summary['amountDue'] as num?) ?? 0;
  if (await Demo.tapKey(tester, 'direct_upload_button')) {
    final amountField = find.byKey(const Key('receipt_amount_field'));
    if (amountField.evaluate().isNotEmpty) {
      await Demo.type(tester, amountField, amountDue.toStringAsFixed(2));
    }
    await Demo.beat(tester, 0.5);
    // Dismiss sheet before API upload (native photo picker cannot be driven).
    Navigator.of(tester.element(find.byKey(const Key('direct_payment_screen'))))
        .pop();
    await Demo.beat(tester, 0.5);
  }
  await Demo.gap(
    'homeowner',
    'receipt uploaded via API (native photo picker cannot be driven)',
  );
  await ApiHelper.submitDirectReceipt(jobId, amountDue, homeowner);

  appRouter.go('/jobs/$jobId/direct-payment');
  await Demo.beat(tester, 1.5);
  expect(find.byKey(const Key('direct_receipts_card')), findsOneWidget);
  await Demo.signal('direct_receipt_uploaded');
  await Demo.waitSignal(tester, 'direct_receipt_confirmed');

  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Completed',
    ),
    'job $jobId did not reach Completed after direct receipt confirmation',
  );
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 1.5);
}

Future<void> directPaymentTradieConfirm(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tradie = await tradieToken(manifest);

  await Demo.waitSignal(tester, 'direct_receipt_uploaded');
  await Demo.step('tradie', 'Tradie: checks receipt and confirms payment');
  appRouter.go('/tradie/jobs/$jobId');

  final summary = await ApiHelper.getDirectSummary(jobId, tradie);
  final receipts = (summary['receipts'] as List?) ?? [];
  final pending = receipts.cast<Map<String, dynamic>>().firstWhere(
    (r) => r['status'] == 'Submitted',
    orElse: () => <String, dynamic>{},
  );
  final rid = pending['id'];
  if (rid != null) {
    await Demo.until(
      tester,
      () async => find.byKey(Key('direct_confirm_$rid')).evaluate().isNotEmpty,
    );
    if (await Demo.tapKey(tester, 'direct_confirm_$rid')) {
      await Demo.tapKey(tester, 'direct_confirm_yes');
    }
  }
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, tradie) == 'Completed',
  );
  await Demo.signal('direct_receipt_confirmed');
}

Future<void> directPaymentTradieRejectTwice(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tradie = await tradieToken(manifest);
  final homeowner = await homeownerToken(manifest);

  await Demo.step('tradie', 'Tradie: rejects receipt twice with a reason');
  for (var round = 1; round <= 2; round++) {
    appRouter.go('/tradie/jobs/$jobId');
    final summary = await ApiHelper.getDirectSummary(jobId, tradie);
    final receipts = (summary['receipts'] as List?) ?? [];
    final pending = receipts.cast<Map<String, dynamic>>().firstWhere(
      (r) => r['status'] == 'Submitted',
      orElse: () => <String, dynamic>{},
    );
    final rid = pending['id'];
    if (rid != null) {
      await Demo.until(
        tester,
        () async => find.byKey(Key('direct_reject_$rid')).evaluate().isNotEmpty,
      );
    }
    if (rid != null && await Demo.tapKey(tester, 'direct_reject_$rid')) {
      final reasonField = find.byKey(const Key('reason_field'));
      if (reasonField.evaluate().isNotEmpty) {
        await Demo.type(
          tester,
          reasonField,
          'Amount did not match bank line #$round',
        );
      }
      await Demo.tapKey(tester, 'reason_sheet_confirm');
      await Demo.beat(tester);
    }
    if (round == 1) {
      final rem = (summary['remainingToSubmit'] as num?) ?? 10;
      await ApiHelper.submitDirectReceipt(jobId, rem > 0 ? rem : 10, homeowner);
    }
  }
  await Demo.signal('direct_rejected_twice');
  await Demo.waitSignal(tester, 'direct_dispute_resolved');
}

Future<void> directPaymentHomeownerEscalate(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await Demo.waitSignal(tester, 'direct_rejected_twice');

  await Demo.step(
    'homeowner',
    'Homeowner: sees rejection reason and escalates to staff',
  );
  appRouter.go('/jobs/$jobId/direct-payment');
  await Demo.until(
    tester,
    () async =>
        find.byKey(const Key('direct_escalate_button')).evaluate().isNotEmpty,
  );
  await Demo.tapKey(tester, 'direct_escalate_button');
  await Demo.beat(tester);
  final reasonField = find.byKey(const Key('reason_field'));
  if (reasonField.evaluate().isNotEmpty) {
    await Demo.type(
      tester,
      reasonField,
      'Paid in full, tradie rejected twice.',
    );
    await Demo.tapKey(tester, 'reason_sheet_confirm');
  }
  await Demo.signal('direct_escalated');
  await Demo.waitSignal(tester, 'direct_dispute_resolved');
}

Future<void> directAutoConfirmWaiting(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await Demo.step(
    'homeowner',
    'Homeowner: sees auto-confirm notice on Direct receipt',
  );
  appRouter.go('/jobs/$jobId/direct-payment');
  await Demo.until(
    tester,
    () async =>
        find.byKey(const Key('direct_payment_screen')).evaluate().isNotEmpty,
  );
  expect(find.byKey(const Key('need_help_card')), findsOneWidget);
  await Demo.beat(tester, 1.5);
}

Future<void> tradieFeesAndStatement(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final tradie = await tradieToken(manifest);
  await Demo.step(
    'tradie',
    'Tradie: Profile shows Fees row & Fees screen shows accrued balance',
  );
  appRouter.go('/profile');
  await Demo.beat(tester);
  expect(find.byKey(const Key('profile_fees_row')), findsOneWidget);
  // P13 (M8.5): Earnings stays reachable in Direct mode only while a Platform
  // payout is still outstanding, so earlier Platform-pinned tour flows can
  // legitimately leave the row visible.
  final earnings = await ApiHelper.getTradieEarnings(tradie);
  final pendingNet = num.tryParse('${earnings['pendingNet']}') ?? 0;
  if (pendingNet > 0) {
    await Demo.until(
      tester,
      () async =>
          find.byKey(const Key('profile_earnings_row')).evaluate().isNotEmpty,
      timeout: const Duration(seconds: 20),
    );
  }
  expect(
    find.byKey(const Key('profile_earnings_row')),
    pendingNet > 0 ? findsOneWidget : findsNothing,
  );

  appRouter.go('/tradie/fees');
  await Demo.until(
    tester,
    () async =>
        find.byKey(const Key('tradie_fees_screen')).evaluate().isNotEmpty,
  );
  expect(find.byKey(const Key('fees_accrued_hero')), findsOneWidget);
  expect(find.text('Statements'), findsWidgets);

  final fees = await ApiHelper.getTradieFees(tradie);
  final statements = (fees['statements'] as List?) ?? [];
  if (statements.isNotEmpty) {
    final stmtId = statements.first['id'];
    if (await Demo.tapKey(tester, 'fee_statement_$stmtId')) {
      await Demo.until(
        tester,
        () async =>
            find.byKey(const Key('fee_statement_screen')).evaluate().isNotEmpty,
      );
      expect(find.byKey(const Key('fee_pay_to_card')), findsOneWidget);
    }
  }
  await Demo.signal('tradie_fees_checked');
}

Future<void> tradieFreezeBannerScene(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await Demo.step('tradie', 'Tradie: checks overdue freeze banner on Fees');
  appRouter.go('/tradie/fees');
  await Demo.until(
    tester,
    () async =>
        find.byKey(const Key('tradie_fees_screen')).evaluate().isNotEmpty,
  );
  await Demo.beat(tester, 1.5);
  await Demo.signal('tradie_freeze_checked');
}

Future<void> homeownerModeStampingCheck(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final platformJobId = int.parse(await Demo.waitData(tester, 'platform_job'));
  final homeowner = await homeownerToken(manifest);
  await Demo.waitSignal(tester, 'admin_switched_direct');

  await Demo.step('homeowner', 'Homeowner: posts a new job under Direct mode');
  final directJobId = await ApiHelper.createJob(
    homeowner,
    title: 'StampedDirect — ${DateTime.now().millisecondsSinceEpoch}',
    hours: 2,
  );
  await Demo.setData('direct_job', '$directJobId');

  // Platform job still opens Platform payment screen.
  appRouter.go('/jobs/$platformJobId/payment');
  await Demo.beat(tester, 1.5);

  // Direct job opens Direct payment screen.
  appRouter.go('/jobs/$directJobId/direct-payment');
  await Demo.beat(tester, 1.5);
  await Demo.signal('direct_job_posted');
}
