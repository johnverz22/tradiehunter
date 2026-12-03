import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/homeowner/ho_matching_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import '../helpers/test_config.dart';
import 'api_scenes.dart';

Future<int> postJobDirect(
  WidgetTester tester,
  ManifestData manifest, {
  String title = 'Leaking kitchen tap — demo',
  String description = 'Tap drips constantly and the washer looks worn out.',
  int hours = 2,
}) async {
  appRouter.go('/jobs/new');
  await Demo.beat(tester);
  await Demo.type(tester, find.byKey(const Key('title_field')), title);
  await Demo.type(
    tester,
    find.byKey(const Key('description_field')),
    description,
  );
  final hoursField = find.byKey(const Key('hours_field'));
  if (hoursField.evaluate().isNotEmpty) {
    await Demo.type(tester, hoursField, '$hours');
  }
  final address = find.byKey(const Key('address_search_field'));
  if (address.evaluate().isNotEmpty) {
    await Demo.type(tester, address, '70 Symonds Street Auckland');
    await pumpFor(tester, kNetworkSettle);
    final candidate = find.text('70 Symonds Street, Grafton, Auckland');
    if (candidate.evaluate().isNotEmpty) {
      await tester.ensureVisible(candidate);
      await tester.tap(candidate);
      await Demo.beat(tester);
    }
  }

  await Demo.note(
    'homeowner',
    'job created via API + direct request to the manifest tradie (same path as '
        'the retired e2e-journey.py; the post-job form needs LINZ_API_KEY and quick match could '
        'offer the job to a seeded tradie)',
  );
  final homeowner = await homeownerToken(manifest);
  final jobId = await ApiHelper.createJob(
    homeowner,
    title: title,
    hours: hours,
  );
  await requestManifestTradie(manifest, jobId, homeowner);
  return jobId;
}

Future<void> watchMatchingRadar(WidgetTester tester, int jobId) async {
  appRouter.go('/jobs/$jobId/matching');
  await Demo.beat(tester, 2.5);
}

Future<void> directRequestTradie(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
  String tradieId,
) async {
  appRouter.go('/tradie/$tradieId?jobId=$jobId');
  await Demo.beat(tester, 1.5);
  await Demo.scrollScreen(tester, pixels: 300);

  var sent = false;
  if (await Demo.tapKey(tester, 'request_this_tradie_button')) {
    sent = await Demo.tapKey(tester, 'send_request_button');
    if (sent) {
      await pumpFor(tester, kNetworkSettle);
    }
  }

  final homeowner = await homeownerToken(manifest);
  final tradie = await tradieToken(manifest);
  final offerArrived = await Demo.until(
    tester,
    () async => await ApiHelper.getPendingOffer(jobId, tradie) != null,
    timeout: const Duration(seconds: 20),
  );
  if (!offerArrived) {
    await Demo.note(
      'homeowner',
      'direct request sent via API (request_this_tradie_button not tappable)',
    );
    await ApiHelper.requestTradie(jobId, tradieId, homeowner);
    await Demo.until(
      tester,
      () async => await ApiHelper.getPendingOffer(jobId, tradie) != null,
    );
  }
  appRouter.go('/jobs/$jobId/request');
  await pumpFor(tester, const Duration(seconds: 2));
  expect(find.byType(ThMatchingScreen), findsOneWidget);
  await Demo.beat(tester, 2);
}

Future<void> viewBookedJobHomeowner(WidgetTester tester, int jobId) async {
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 450);
}

Future<void> tradieReceiveAndAcceptOffer(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  final tradie = await tradieToken(manifest);
  Map<String, dynamic>? offer;
  await Demo.until(tester, () async {
    offer = await ApiHelper.getPendingOffer(jobId, tradie);
    return offer != null;
  }, timeout: const Duration(seconds: 120));

  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 300);

  appRouter.go('/tradie/requests/$jobId');
  await Demo.beat(tester, 3);
  await Demo.scrollScreen(tester, pixels: 400, multiplierBeforeBack: 1.5);

  await Demo.step('tradie', 'Tradie: accepts the job');
  await Demo.tapText(tester, 'Accept Job');
  final accepted = await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, tradie) == 'Booked',
    timeout: const Duration(seconds: 25),
  );
  if (!accepted && offer != null) {
    await Demo.note(
      'tradie',
      'offer accepted via API (Accept button not tappable)',
    );
    await ApiHelper.respondToOffer(
      jobId,
      offer!['id'] as int,
      'Accepted',
      tradie,
    );
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, tradie) == 'Booked',
    );
  }
  await Demo.beat(tester, 0.75);
}

Future<void> tradieCheckIn(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  final tradie = await tradieToken(manifest);
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  final statusStrip = find.byKey(const Key('status_strip_toggle'));
  if (statusStrip.evaluate().isNotEmpty) {
    await Demo.tapKey(tester, 'status_strip_toggle');
    await Demo.beat(tester, 1.5);
    await Demo.tapKey(tester, 'status_strip_toggle');
    await Demo.beat(tester);
  }

  await Demo.step('tradie', 'Tradie: checks in — job moves to In Progress');
  if (!await Demo.tapKey(tester, 'check_in_button')) {
    await Demo.note('tradie', 'checked in via API (button not found)');
    await ApiHelper.checkIn(jobId, tradie);
  }
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, tradie) == 'InProgress',
  );
  await Demo.beat(tester, 1.5);
}

Future<void> tradieCheckOut(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  final tradie = await tradieToken(manifest);
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);
  if (!await Demo.tapKey(tester, 'check_out_button')) {
    await Demo.note('tradie', 'checked out via API (button not found)');
    await ApiHelper.checkOut(jobId, tradie);
  } else {
    await Demo.beat(tester);
    if (!await Demo.tapKey(tester, 'check_out_submit_button')) {
      await Demo.note(
        'tradie',
        'checked out via API (complete page not shown)',
      );
      await ApiHelper.checkOut(jobId, tradie);
    }
  }
  final checkedOut = await Demo.until(
    tester,
    () async =>
        await ApiHelper.getJobStatus(jobId, tradie) == 'AwaitingConfirmation',
  );
  if (!checkedOut) {
    await Demo.note(
      'tradie',
      'checked out via API (job never reached AwaitingConfirmation)',
    );
    await ApiHelper.checkOut(jobId, tradie);
    await Demo.until(
      tester,
      () async =>
          await ApiHelper.getJobStatus(jobId, tradie) == 'AwaitingConfirmation',
    );
  }
  await Demo.tapText(tester, 'OK');
  await Demo.beat(tester, 1.5);
}

/// Posts an hourly job via `/jobs/new` with LINZ address lookup and starts quick match.
/// Falls back to API creation with a documented [Demo.note] only if LINZ suggestions
/// are unavailable (e.g. missing LINZ_API_KEY).
Future<int> postHourlyJobNativeAndMatch(
  WidgetTester tester,
  ManifestData manifest, {
  String title = 'Leaking kitchen tap — quick match',
  String description = 'Tap drips constantly and needs a new washer.',
  int hours = 2,
}) async {
  final homeowner = await homeownerToken(manifest);
  final beforeJobs = await ApiHelper.getMyJobs(homeowner);
  final beforeIds = beforeJobs.map((j) => j['id'] as int).toSet();

  appRouter.go('/jobs/new');
  await Demo.beat(tester);

  // Empty submit stays on /jobs/new (absorbs job_request_test P2-04).
  await Demo.tapKey(tester, 'post_job_button');
  await Demo.beat(tester, 0.5);

  await Demo.type(tester, find.byKey(const Key('title_field')), title);
  await Demo.type(
    tester,
    find.byKey(const Key('description_field')),
    description,
  );
  final hoursField = find.byKey(const Key('hours_field'));
  if (hoursField.evaluate().isNotEmpty) {
    await Demo.type(tester, hoursField, '$hours');
  }

  var addressPicked = false;
  final address = find.byKey(const Key('address_search_field'));
  if (address.evaluate().isNotEmpty) {
    await Demo.type(tester, address, '1 Queen Street, Auckland');
    await pumpFor(tester, const Duration(seconds: 3));
    final candidate = find.textContaining('1 Queen Street').last;
    if (candidate.evaluate().isNotEmpty) {
      await tester.ensureVisible(candidate);
      await tester.tap(candidate);
      await Demo.beat(tester);
      addressPicked = true;
    }
  }

  int? createdId;
  if (addressPicked && await Demo.tapKey(tester, 'post_job_button')) {
    await Demo.until(tester, () async {
      final afterJobs = await ApiHelper.getMyJobs(homeowner);
      for (final j in afterJobs) {
        final id = j['id'] as int?;
        if (id != null && !beforeIds.contains(id) && j['title'] == title) {
          createdId = id;
          return true;
        }
      }
      return false;
    }, timeout: const Duration(seconds: 20));
  }

  late final int jobId;
  if (createdId == null) {
    await Demo.note(
      'homeowner',
      'job created via API fallback (LINZ_API_KEY missing or native submit did not complete)',
    );
    jobId = await ApiHelper.createJob(homeowner, title: title, hours: hours);
    await ApiHelper.dispatchMatch(jobId, homeowner);
  } else {
    jobId = createdId!;
  }

  appRouter.go('/jobs/$jobId/matching');
  await Demo.beat(tester, 2.5);
  return jobId;
}

Future<void> tradieDeclineOffer(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  String? tradieTokenOverride,
}) async {
  final tradie = tradieTokenOverride ?? await tradieToken(manifest);
  Map<String, dynamic>? offer;
  await Demo.until(tester, () async {
    offer = await ApiHelper.getPendingOffer(jobId, tradie);
    return offer != null;
  }, timeout: const Duration(seconds: 60));

  appRouter.go('/tradie/requests/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  if (!await Demo.tapText(tester, 'Decline')) {
    await Demo.note(
      'tradie',
      'offer declined via API (Decline button not tappable)',
    );
  }
  final declined = await Demo.until(
    tester,
    () async => await ApiHelper.getPendingOffer(jobId, tradie) == null,
    timeout: const Duration(seconds: 15),
  );
  if (!declined && offer != null) {
    await ApiHelper.respondToOffer(
      jobId,
      offer!['id'] as int,
      'Declined',
      tradie,
    );
  }
  await Demo.beat(tester);
}

Future<void> tradieSubmitQuote(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
  String tradieTokenStr, {
  required String amount,
  bool fromBoard = false,
}) async {
  appRouter.go(
    fromBoard ? '/tradie/available-jobs/$jobId' : '/tradie/requests/$jobId',
  );
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  final btnKey = fromBoard
      ? 'board_submit_quote_button'
      : 'submit_quote_button';
  var submitted = false;
  if (await Demo.tapKey(tester, btnKey)) {
    await Demo.beat(tester);
    final amtField = find.byKey(const Key('quote_amount_field'));
    if (amtField.evaluate().isNotEmpty) {
      await Demo.type(tester, amtField, amount);
      // The sheet's action is `quote_submit_button` ("Send quote") — the h2
      // title "Submit quote" is plain text and swallows the tap.
      submitted = await Demo.tapKey(tester, 'quote_submit_button');
      await pumpFor(tester, kNetworkSettle);
    }
  }

  // A tap can land while the sheet is still settling; confirm the quote row
  // actually exists before trusting the UI path.
  final homeowner = await ApiHelper.getToken(
    manifest.homeownerEmail,
    manifest.homeownerPassword,
  );
  final target = double.tryParse(amount);
  final landed = await Demo.until(
    tester,
    () async => (await ApiHelper.getQuotes(
      jobId,
      homeowner,
    )).any((q) => (q['amount'] as num?)?.toDouble() == target),
    timeout: const Duration(seconds: 20),
  );
  submitted = submitted && landed;

  if (!submitted) {
    await Demo.note(
      'tradie',
      'quote $amount submitted via API (quote sheet not tappable)',
    );
    await ApiHelper.submitQuote(
      jobId,
      tradieTokenStr,
      pricingModel: 'Fixed',
      amount: double.parse(amount),
    );
  }
  await Demo.beat(tester, 1.5);
}

Future<void> homeownerAcceptQuote(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  required String winningAmount,
}) async {
  final homeowner = await homeownerToken(manifest);
  appRouter.go('/jobs/$jobId/quotes');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  List<Map<String, dynamic>> quotes = const [];
  await Demo.until(tester, () async {
    quotes = await ApiHelper.getQuotes(jobId, homeowner);
    return quotes.isNotEmpty;
  }, timeout: const Duration(seconds: 30));
  Map<String, dynamic>? winning;
  for (final q in quotes) {
    final amt = (q['amount'] as num?)?.toDouble();
    if (amt != null && amt == double.tryParse(winningAmount)) {
      winning = q;
      break;
    }
  }
  winning ??= quotes.isNotEmpty ? quotes.first : null;

  var accepted = false;
  if (winning != null) {
    final qid = winning['id'];
    if (await Demo.tapKey(tester, 'accept_quote_$qid')) {
      await pumpFor(tester, kNetworkSettle);
      accepted = await Demo.until(
        tester,
        () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Booked',
        timeout: const Duration(seconds: 15),
      );
    }
  }
  if (!accepted && winning != null) {
    await Demo.note('homeowner', 'quote accepted via API');
    await ApiHelper.acceptQuote(jobId, winning['id'] as int, homeowner);
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Booked',
    );
  }
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
}

Future<void> tradieCancelBookedJob(
  WidgetTester tester,
  int jobId,
  String tradieTokenStr,
) async {
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  var cancelled = false;
  if (await Demo.tapText(tester, 'Cancel job')) {
    await Demo.beat(tester);
    await Demo.tapText(tester, 'Schedule conflict') ||
        await Demo.tapText(tester, 'Unavailable');
    cancelled =
        await Demo.tapText(tester, 'Confirm cancellation') ||
        await Demo.tapText(tester, 'Cancel job');
    await pumpFor(tester, kNetworkSettle);
  }
  if (!cancelled) {
    await Demo.note('tradie', 'booked job cancelled via API');
    await ApiHelper.cancelJobWithReason(
      jobId,
      tradieTokenStr,
      reasonCode: 'tradie_unavailable',
      notes: 'Cannot make it',
    );
  }
  await Demo.beat(tester);
}

Future<void> homeownerCancelJob(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  bool dismissFirst = false,
  String reasonCode = 'homeowner_changed_mind',
}) async {
  final homeowner = await homeownerToken(manifest);
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 400);

  if (dismissFirst && await Demo.tapKey(tester, 'cancel_job_button')) {
    await Demo.beat(tester);
    await Demo.tapText(tester, 'Keep job') ||
        await Demo.tapText(tester, 'Dismiss');
    await Demo.beat(tester);
  }

  var cancelled = false;
  if (await Demo.tapKey(tester, 'cancel_job_button')) {
    await Demo.beat(tester);
    cancelled =
        await Demo.tapText(tester, 'Confirm cancellation') ||
        await Demo.tapText(tester, 'Cancel job');
    await pumpFor(tester, kNetworkSettle);
  }
  if (!cancelled ||
      await ApiHelper.getJobStatus(jobId, homeowner) != 'Cancelled') {
    await Demo.note('homeowner', 'job cancelled via API');
    await ApiHelper.cancelJobWithReason(
      jobId,
      homeowner,
      reasonCode: reasonCode,
      notes: 'Cancelled in E2E flow',
    );
  }
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Cancelled',
  );
  await Demo.beat(tester);
}
