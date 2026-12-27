import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:fixo/ui/homeowner/ho_matching_screen.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import '../helpers/test_config.dart';
import 'api_scenes.dart';

/// Rows of the service sheet's category browser (keys `category_*` /
/// `service_*`) — present only while the sheet is open.
Finder _serviceSheetRows() => find.byWidgetPredicate((w) {
  final key = w.key;
  if (key is! ValueKey<String>) return false;
  return key.value.startsWith('category_') || key.value.startsWith('service_');
});

/// Opens the post-job form's service sheet and selects the fabric's
/// canonical service ([ManifestData.serviceId]) through the real category
/// browser, so the submitted job stays eligible for the tradie persona.
Future<void> _selectManifestService(
  WidgetTester tester,
  ManifestData manifest,
) async {
  var sheetOpen = false;
  for (var attempt = 0; attempt < 3 && !sheetOpen; attempt++) {
    Demo.require(
      await Demo.tapKey(tester, 'service_dropdown'),
      'service_dropdown not found on /jobs/new',
    );
    await pumpFor(tester, const Duration(seconds: 1));
    sheetOpen = _serviceSheetRows().evaluate().isNotEmpty;
    if (!sheetOpen) {
      // Services may still be loading; give the catalog another beat.
      await pumpFor(tester, const Duration(seconds: 2));
      sheetOpen = _serviceSheetRows().evaluate().isNotEmpty;
    }
  }
  Demo.require(sheetOpen, 'service sheet did not open from service_dropdown');

  final serviceRow = find.byKey(Key('service_${manifest.serviceId}'));
  if (serviceRow.evaluate().isEmpty) {
    // Drill into the tradie's trade category; fall back to the first
    // category row when the trade row is absent.
    var category = find.byWidgetPredicate(
      (w) =>
          w is Semantics &&
          w.properties.label?.startsWith('Category ${manifest.tradeType}') ==
              true,
    );
    if (category.evaluate().isEmpty) {
      category = find.byWidgetPredicate(
        (w) =>
            w.key is ValueKey<String> &&
            (w.key as ValueKey<String>).value.startsWith('category_'),
      );
    }
    Demo.require(
      category.evaluate().isNotEmpty,
      'no category rows in the service sheet',
    );
    await tester.ensureVisible(category.first);
    await tester.tap(category.first);
    await pumpFor(tester, const Duration(milliseconds: 800));
  }
  Demo.require(
    serviceRow.evaluate().isNotEmpty,
    'service ${manifest.serviceId} row not found in the service sheet',
  );
  await tester.ensureVisible(serviceRow.first);
  await tester.tap(serviceRow.first);
  await pumpFor(tester, const Duration(seconds: 1));
}

/// Types the address query and taps a LINZ suggestion row. Returns whether a
/// suggestion was confirmed (false when suggestions never appeared, e.g.
/// `LINZ_API_KEY` missing).
Future<bool> _pickJobAddress(WidgetTester tester) async {
  final address = find.byKey(const Key('address_search_field'));
  if (address.evaluate().isEmpty) return false;
  await Demo.type(
    tester,
    address,
    '1 Queen Street, Auckland Central, Auckland',
  );

  // The app debounces the query and LINZ answers asynchronously — poll for
  // the suggestion rows instead of trusting a single fixed wait, and use the
  // in-app retry button if the search errored. Suggestion rows carry the
  // Semantics label 'Select <address>'; matching the typed street keeps the
  // finder away from other 'Select …' controls on the screen.
  final suggestion = find.byWidgetPredicate(
    (w) =>
        w is Semantics &&
        (w.properties.label?.startsWith('Select 1 Queen Street') ?? false),
  );
  for (var attempt = 0; attempt < 10; attempt++) {
    await pumpFor(tester, const Duration(seconds: 1));
    if (suggestion.evaluate().isNotEmpty) {
      await tester.ensureVisible(suggestion.first);
      await tester.tap(suggestion.first);
      await pumpFor(tester, const Duration(seconds: 1));
      return true;
    }
    if (find.text('Retry address search').evaluate().isNotEmpty) {
      await Demo.tapText(tester, 'Retry address search');
    }
  }
  return false;
}

/// Submits `/jobs/new` via the native UI for either an hourly or project job.
/// Returns the created job id, or `null` if LINZ address suggestions are
/// unavailable (e.g. `LINZ_API_KEY` missing).
Future<int?> postJobViaForm(
  WidgetTester tester,
  ManifestData manifest, {
  required bool isProject,
  required String title,
  required String description,
  int hours = 2,
  String budgetMin = '1000',
  String budgetMax = '1500',
  String? urgency,
}) async {
  final homeowner = await homeownerToken(manifest);
  final beforeJobs = await ApiHelper.getMyJobs(homeowner);
  final beforeIds = beforeJobs.map((j) => j['id'] as int).toSet();

  appRouter.go('/jobs/new');
  await Demo.beat(tester);

  Demo.require(
    await Demo.tapKey(
      tester,
      isProject ? 'job_type_project' : 'job_type_hourly',
    ),
    'job type toggle not found on /jobs/new',
  );
  await Demo.type(tester, find.byKey(const Key('title_field')), title);
  await Demo.type(
    tester,
    find.byKey(const Key('description_field')),
    description,
  );

  if (isProject) {
    await Demo.type(
      tester,
      find.byKey(const Key('budget_min_field')),
      budgetMin,
    );
    await Demo.type(
      tester,
      find.byKey(const Key('budget_max_field')),
      budgetMax,
    );
  } else {
    final hoursField = find.byKey(const Key('hours_field'));
    if (hoursField.evaluate().isNotEmpty) {
      await Demo.type(tester, hoursField, '$hours');
    }
  }

  await _selectManifestService(tester, manifest);

  var addressPicked = await _pickJobAddress(tester);

  if (!addressPicked) {
    await Demo.gap(
      'homeowner',
      'LINZ_API_KEY missing or no address suggestions; skipped native post-job form',
    );
    return null;
  }
  Demo.require(
    find.text('Address selected').evaluate().isNotEmpty,
    'address suggestion tapped but the form did not confirm the address',
  );

  if (urgency != null) {
    Demo.require(
      await Demo.tapText(tester, urgency),
      'urgency pill "$urgency" not found on /jobs/new',
    );
  }

  // A disabled submit button silently swallows the tap, so assert it is
  // enabled before pressing — otherwise the job never posts and the poll
  // below fails with no clue why.
  final submitButton = tester.widget<THButton>(
    find.byKey(const Key('post_job_button')),
  );
  Demo.require(
    submitButton.onPressed != null && !submitButton.loading,
    'post_job_button is disabled — the form is still incomplete',
  );

  Demo.require(
    await Demo.tapKey(tester, 'post_job_button'),
    'post_job_button not tappable on /jobs/new',
  );

  int? createdId;
  Demo.require(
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
    }, timeout: const Duration(seconds: 20)),
    'posted job "$title" did not appear in /api/jobs',
  );
  return createdId;
}

Future<int> postJobDirect(
  WidgetTester tester,
  ManifestData manifest, {
  String title = 'Leaking kitchen tap — demo',
  String description = 'Tap drips constantly and the washer looks worn out.',
  int hours = 2,
}) async {
  final formJobId = await postJobViaForm(
    tester,
    manifest,
    isProject: false,
    title: title,
    description: description,
    hours: hours,
  );
  final homeowner = await homeownerToken(manifest);
  if (formJobId != null) {
    await requestManifestTradie(manifest, formJobId, homeowner);
    return formJobId;
  }

  await Demo.fallback(
    'homeowner',
    'job created via API + direct request to the manifest tradie (post-job form did not complete)',
  );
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
  // /offers/pending is caller-scoped: a tradie token only sees its own offer,
  // but the homeowner sees the job's current pending offer for any tradie.
  // Poll as the homeowner so requests to a non-manifest tradie (re-offer) work too.
  final offerArrived = await Demo.until(
    tester,
    () async => await ApiHelper.getPendingOffer(jobId, homeowner) != null,
    timeout: const Duration(seconds: 20),
  );
  if (!offerArrived) {
    await Demo.fallback(
      'homeowner',
      'direct request sent via API (request_this_tradie_button not tappable)',
    );
    await ApiHelper.requestTradie(jobId, tradieId, homeowner);
    Demo.require(
      await Demo.until(
        tester,
        () async => await ApiHelper.getPendingOffer(jobId, homeowner) != null,
      ),
      'pending offer did not arrive for job $jobId',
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
  Demo.require(
    await Demo.until(tester, () async {
      offer = await ApiHelper.getPendingOffer(jobId, tradie);
      return offer != null;
    }, timeout: const Duration(seconds: 120)),
    'pending offer did not arrive for tradie on job $jobId',
  );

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
    await Demo.fallback(
      'tradie',
      'offer accepted via API (Accept button not tappable)',
    );
    await ApiHelper.respondToOffer(
      jobId,
      offer!['id'] as int,
      'Accepted',
      tradie,
    );
    Demo.require(
      await Demo.until(
        tester,
        () async => await ApiHelper.getJobStatus(jobId, tradie) == 'Booked',
      ),
      'job $jobId did not reach Booked after accept',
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
    await Demo.fallback('tradie', 'checked in via API (button not found)');
    await ApiHelper.checkIn(jobId, tradie);
  }
  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, tradie) == 'InProgress',
    ),
    'job $jobId did not reach InProgress after check-in',
  );
  await Demo.beat(tester, 1.5);
}

Future<void> tradieCheckOut(
  WidgetTester tester,
  ManifestData manifest,
  int jobId,
) async {
  final tradie = await tradieToken(manifest);
  // Leave and re-enter the job: `go` to the route we are already on is a
  // no-op, and a stale detail (e.g. the disputed screen) would hide
  // check_out_button. autoDispose refetches on re-entry.
  appRouter.go('/tradie');
  await Demo.beat(tester);
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);
  if (!await Demo.tapKey(tester, 'check_out_button')) {
    await Demo.fallback('tradie', 'checked out via API (button not found)');
    await ApiHelper.checkOut(jobId, tradie);
  } else {
    await Demo.beat(tester);
    if (!await Demo.tapKey(tester, 'check_out_submit_button')) {
      await Demo.fallback(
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
    await Demo.fallback(
      'tradie',
      'checked out via API (job never reached AwaitingConfirmation)',
    );
    await ApiHelper.checkOut(jobId, tradie);
    Demo.require(
      await Demo.until(
        tester,
        () async =>
            await ApiHelper.getJobStatus(jobId, tradie) ==
            'AwaitingConfirmation',
      ),
      'job $jobId did not reach AwaitingConfirmation after check-out',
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

  await _selectManifestService(tester, manifest);
  await pumpFor(tester, const Duration(seconds: 1));

  final addressPicked = await _pickJobAddress(tester);
  Demo.require(
    addressPicked || find.text('Address selected').evaluate().isNotEmpty,
    'address suggestion tapped but the form did not confirm the address',
  );

  final submitButton = tester.widget<THButton>(
    find.byKey(const Key('post_job_button')),
  );
  Demo.require(
    submitButton.onPressed != null && !submitButton.loading,
    'post_job_button is disabled — the form is still incomplete',
  );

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
    await Demo.fallback(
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
  Demo.require(
    await Demo.until(tester, () async {
      offer = await ApiHelper.getPendingOffer(jobId, tradie);
      return offer != null;
    }, timeout: const Duration(seconds: 60)),
    'pending offer did not arrive for tradie on job $jobId',
  );

  appRouter.go('/tradie/requests/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350);

  if (!await Demo.tapText(tester, 'Decline')) {
    await Demo.fallback(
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
    await Demo.fallback(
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
  Demo.require(
    await Demo.until(tester, () async {
      quotes = await ApiHelper.getQuotes(jobId, homeowner);
      return quotes.isNotEmpty;
    }, timeout: const Duration(seconds: 30)),
    'quotes did not arrive for job $jobId',
  );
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
    await Demo.fallback('homeowner', 'quote accepted via API');
    await ApiHelper.acceptQuote(jobId, winning['id'] as int, homeowner);
    Demo.require(
      await Demo.until(
        tester,
        () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Booked',
      ),
      'job $jobId did not reach Booked after accepting quote',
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

  // Cancel lives in the app-bar overflow; the sheet's reason defaults to
  // "I'm no longer available" and 'Cancel job' confirms.
  var cancelled = false;
  if (await Demo.tapKey(tester, 'job_overflow_menu')) {
    await Demo.beat(tester);
    if (await Demo.tapText(tester, 'Cancel Job')) {
      await Demo.beat(tester);
      cancelled =
          await Demo.tapKey(tester, 'cancel_confirm_button') ||
          await Demo.tapText(tester, 'Cancel job');
      await pumpFor(tester, kNetworkSettle);
    }
  }
  if (!cancelled) {
    await Demo.fallback('tradie', 'booked job cancelled via API');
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

  // Booked screen: 'cancel_job_button' in the sticky bar. InProgress screen:
  // 'Cancel job' in the app-bar overflow. Both open HoCancelJobSheet, which
  // needs a reason picked before 'Confirm cancellation' enables.
  Future<bool> openCancelSheet() async {
    if (await Demo.tapKey(tester, 'cancel_job_button')) return true;
    if (await Demo.tapKey(tester, 'job_overflow_menu')) {
      await Demo.beat(tester);
      return await Demo.tapText(tester, 'Cancel job');
    }
    return false;
  }

  const reasonLabels = {
    'homeowner_changed_mind': 'Changed my mind',
    'emergency': 'Emergency situation',
    'scope_change_declined': 'Scope changed — tradie declined',
    'homeowner_issue': 'Personal / scheduling issue',
  };
  final reasonLabel = reasonLabels[reasonCode] ?? 'Changed my mind';

  if (dismissFirst && await openCancelSheet()) {
    await Demo.beat(tester);
    await Demo.tapKey(tester, 'cancel_dismiss_button') ||
        await Demo.tapText(tester, 'Keep job');
    await Demo.beat(tester);
  }

  var cancelled = false;
  if (await openCancelSheet()) {
    await Demo.beat(tester);
    await Demo.tapText(tester, reasonLabel);
    await Demo.beat(tester, 2); // cancellation-fee quote resolves async
    cancelled =
        await Demo.tapKey(tester, 'cancel_confirm_button') ||
        await Demo.tapText(tester, 'Yes, cancel');
    await pumpFor(tester, kNetworkSettle);
  }
  if (!cancelled ||
      await ApiHelper.getJobStatus(jobId, homeowner) != 'Cancelled') {
    await Demo.fallback('homeowner', 'job cancelled via API');
    await ApiHelper.cancelJobWithReason(
      jobId,
      homeowner,
      reasonCode: reasonCode,
      notes: 'Cancelled in E2E flow',
    );
  }
  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Cancelled',
    ),
    'job $jobId did not reach Cancelled',
  );
  await Demo.beat(tester);
}
