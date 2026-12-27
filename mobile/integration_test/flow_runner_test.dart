// Dispatcher for unified E2E flows (plan 12 U2.4).
//
// Driven by scripts/e2e/run.py with:
//   --dart-define=FLOW=<flow_id>
//   --dart-define=FIXO_PERSONA=homeowner|tradie
//   --dart-define=E2E_MANIFEST=<path>
//   --dart-define=DEMO_CTL=http://127.0.0.1:<port>
//   --dart-define=DEMO_PACE=<seconds>
//   --dart-define=DEMO_THEME=light|dark
//
// ignore_for_file: avoid_print

import 'package:fixo/main.dart' as app;
import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'helpers/api_helper.dart';
import 'helpers/auth_helper.dart';
import 'helpers/demo_helper.dart';
import 'helpers/manifest_helper.dart';
import 'scenes/api_scenes.dart';
import 'scenes/auth_scenes.dart';
import 'scenes/chat_scenes.dart';
import 'scenes/direct_payment_scenes.dart';
import 'scenes/dispute_scenes.dart';
import 'scenes/job_scenes.dart';
import 'scenes/community_scenes.dart';
import 'scenes/payment_scenes.dart';
import 'scenes/tradie_setup_scenes.dart';
import 'scenes/u5_scenes.dart';
import 'scenes/u6_notification_scenes.dart';
import 'scenes/u6_safety_scenes.dart';
import 'scenes/u6_scenes.dart';
import 'scenes/u6_session_scenes.dart';
import 'scenes/u8_no_show_scenes.dart';

const _flowId = String.fromEnvironment('FLOW', defaultValue: '');
const _persona = String.fromEnvironment(
  'FIXO_PERSONA',
  defaultValue: 'homeowner',
);
const _theme = String.fromEnvironment('DEMO_THEME', defaultValue: 'light');

typedef FlowSceneFn = Future<void> Function(
  WidgetTester tester,
  ManifestData manifest,
);

final Map<String, Map<String, FlowSceneFn>> _flows = {
  'demo_tour': {'homeowner': _demoTourHomeowner, 'tradie': _demoTourTradie},
  'booking_hourly_direct': {
    'homeowner': _bookingHourlyDirectHomeowner,
    'tradie': _bookingHourlyDirectTradie,
  },
  'booking_urgent_direct': {
    'homeowner': _bookingUrgentDirectHomeowner,
    'tradie': _bookingUrgentDirectTradie,
  },
  'booking_dispute': {
    'homeowner': _bookingDisputeHomeowner,
    'tradie': _bookingDisputeTradie,
  },
  'tradie_profile_setup': {'tradie': _tradieProfileSetupTradie},
  'tradie_verification': {'tradie': _tradieVerificationTradie},
  'booking_hourly': {
    'homeowner': _bookingHourlyHomeowner,
    'tradie': _bookingHourlyTradie,
  },
  'booking_hourly_reoffer': {
    'homeowner': _bookingHourlyReofferHomeowner,
    'tradie': _bookingHourlyReofferTradie,
  },
  'booking_hourly_no_match_hold': {
    'homeowner': _bookingHourlyNoMatchHoldHomeowner,
  },
  'booking_project': {
    'homeowner': _bookingProjectHomeowner,
    'tradie': _bookingProjectTradie,
  },
  'booking_project_complete': {
    'homeowner': _bookingProjectCompleteHomeowner,
    'tradie': _bookingProjectCompleteTradie,
  },
  'booking_project_board': {
    'homeowner': _bookingProjectBoardHomeowner,
    'tradie': _bookingProjectBoardTradie,
  },
  'booking_no_show': {'homeowner': noShowHomeowner, 'tradie': noShowTradie},
  'booking_cancel': {
    'homeowner': _bookingCancelHomeowner,
    'tradie': _bookingCancelTradie,
  },
  'payment_receipt_resubmit': {'homeowner': _paymentReceiptResubmitHomeowner},
  'booking_extra_cost': {
    'homeowner': _bookingExtraCostHomeowner,
    'tradie': _bookingExtraCostTradie,
  },
  'booking_price_change': {
    'homeowner': _bookingPriceChangeHomeowner,
    'tradie': _bookingPriceChangeTradie,
  },
  'booking_review': {
    'homeowner': _bookingReviewHomeowner,
    'tradie': _bookingReviewTradie,
  },
  'homeowner_search': {
    'homeowner': _homeownerSearchHomeowner,
    'tradie': _homeownerSearchTradie,
  },
  'change_schedule': {
    'homeowner': _changeScheduleHomeowner,
    'tradie': _changeScheduleTradie,
  },
  'chat': {'homeowner': _chatHomeowner, 'tradie': _chatTradie},
  'signup_homeowner': {'homeowner': _signupHomeownerHomeowner},
  'signup_tradie': {'tradie': _signupTradieTradie},
  'signin_session': {
    'homeowner': signinSessionHomeowner,
    'tradie': signinSessionTradie,
  },
  'profile_settings': {
    'homeowner': profileSettingsHomeowner,
    'tradie': profileSettingsTradie,
  },
  'eligibility_gates': {
    'homeowner': _eligibilityGatesHomeowner,
    'tradie': _eligibilityGatesTradie,
  },
  'tradie_daily': {'tradie': _tradieDailyTradie},
  'notifications': {
    'homeowner': _notificationsHomeowner,
    'tradie': _notificationsTradie,
  },
  'safety_blocks_reports': {
    'homeowner': _safetyHomeowner,
    'tradie': _safetyTradie,
  },
  'direct_payment_happy': {
    'homeowner': _directPaymentHappyHomeowner,
    'tradie': _directPaymentHappyTradie,
  },
  'direct_payment_part_and_reject': {
    'homeowner': _directPaymentPartHomeowner,
    'tradie': _directPaymentPartTradie,
  },
  'direct_payment_waived': {
    'homeowner': _directPaymentWaivedHomeowner,
    'tradie': _directPaymentHappyTradie,
  },
  'direct_payment_auto_confirm': {
    'homeowner': _directAutoConfirmHomeowner,
    'tradie': _directAutoConfirmTradie,
  },
  'direct_fee_statement': {'tradie': _directFeeStatementTradie},
  'direct_fee_freeze': {'tradie': _directFeeFreezeTradie},
  'direct_mode_stamping': {'homeowner': _directModeStampingHomeowner},
  'credential_confirm': {
    'homeowner': credentialConfirmHomeowner,
    'tradie': credentialConfirmTradie,
  },
  'credential_reject': {'homeowner': credentialRejectHomeowner},
  'warning_dispute': {'tradie': warningDisputeTradie},
};

void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();
  final manifest = ManifestData.require();

  testWidgets('flow $_flowId — $_persona', (tester) async {
    if (_flowId.isEmpty) {
      fail('FLOW dart-define is required (pass --dart-define=FLOW=<id>)');
    }
    final actors = _flows[_flowId];
    if (actors == null) {
      fail('Unknown FLOW "$_flowId" (registered: ${_flows.keys.join(", ")})');
    }
    final run = actors[_persona];
    if (run == null) {
      fail(
        'FLOW "$_flowId" has no handler for FIXO_PERSONA="$_persona" '
        '(supported: ${actors.keys.join(", ")})',
      );
    }

    SharedPreferences.setMockInitialValues({});
    final prefs = await SharedPreferences.getInstance();
    await prefs.setInt('theme_mode', _theme == 'dark' ? 2 : 1);
    app.main();
    await pumpFor(tester, const Duration(seconds: 2));

    await run(tester, manifest);
    await Demo.signal('${_persona}_done');
    print('__DEMO_DONE__ $_persona');
  }, timeout: const Timeout(Duration(minutes: 45)));
}

Future<void> _demoTourHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final disputeJob = await bookedJob(manifest, tag: 'demo-dispute');
  await Demo.setData('dispute_job', '$disputeJob');
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'tradie_intro_done');

  await Demo.step('homeowner', 'Homeowner: onboarding, sign-up form and login');
  await homeownerFirstRun(tester);
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.step('homeowner', 'Homeowner: dashboard, jobs, messages, profile');
  await browseHomeownerShell(tester);

  await Demo.step('homeowner', 'Homeowner: posts a new job');
  final jobId = await postJobDirect(tester, manifest);
  await Demo.setData('job', '$jobId');
  await Demo.signal('job_posted');

  await Demo.step(
    'homeowner',
    'Homeowner: matching — radar animation, contacting nearest tradie',
  );
  await watchMatchingRadar(tester, jobId);
  await Demo.waitSignal(tester, 'offer_accepted');

  await Demo.step(
    'homeowner',
    'Homeowner: tradie matched — reviews the booked job',
  );
  await viewBookedJobHomeowner(tester, jobId);
  await Demo.waitSignal(tester, 'checked_out');

  await Demo.step('homeowner', 'Homeowner: tradie checked out — reviews chat');
  await homeownerViewChat(tester, jobId);
  await homeownerApproveAndPay(tester, manifest, jobId);

  await Demo.step('homeowner', 'Homeowner: leaves a review for the tradie');
  await homeownerLeaveReview(
    tester,
    'Fast, tidy and friendly. Highly recommend!',
  );
  await Demo.signal('completed');
  await Demo.waitSignal(tester, 'tradie_done');

  await Demo.step('homeowner', 'Homeowner: opens a dispute on a booked job');
  await homeownerOpenDispute(tester, disputeJob);
  await Demo.signal('dispute_opened');
  await Demo.waitSignal(tester, 'admin_done');
  appRouter.go('/home');
  await Demo.beat(tester);
}

Future<void> _demoTourTradie(WidgetTester tester, ManifestData manifest) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'admin_creds_done');

  await Demo.step(
    'tradie',
    'Tradie: login, dashboard, profile and onboarding wizard',
  );
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await browseTradieShell(tester);
  await Demo.signal('tradie_intro_done');

  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await Demo.step(
    'tradie',
    'Tradie: receives a job offer — request detail with live countdown',
  );
  await tradieReceiveAndAcceptOffer(tester, manifest, jobId);
  await Demo.signal('offer_accepted');

  await Demo.step('tradie', 'Tradie: booked — active job and status timeline');
  await tradieCheckIn(tester, manifest, jobId);

  await Demo.step('tradie', 'Tradie: chats with the homeowner');
  await tradieChatReply(tester, manifest, jobId);

  await Demo.step(
    'tradie',
    'Tradie: checks out — work complete, awaiting homeowner confirmation',
  );
  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('checked_out');
  await Demo.waitSignal(tester, 'completed');

  await Demo.step('tradie', 'Tradie: job completed — rates the homeowner');
  await tradieRateHomeowner(tester, jobId);
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
  await Demo.signal('tradie_done');
  await Demo.waitSignal(tester, 'admin_done');
}

Future<void> _bookingHourlyDirectHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tradieId = await Demo.waitData(tester, 'tradie_id');
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'tradie_signed_in');

  await Demo.step(
    'homeowner',
    'Homeowner: opens tradie profile and sends direct request',
  );
  await directRequestTradie(tester, manifest, jobId, tradieId);
  await Demo.signal('offer_sent');

  await Demo.waitSignal(tester, 'offer_accepted');
  await Demo.step(
    'homeowner',
    'Homeowner: tradie accepted — reviews the booked job',
  );
  await viewBookedJobHomeowner(tester, jobId);
}

Future<void> _bookingUrgentDirectHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final tradieId = await Demo.waitData(tester, 'tradie_id');
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.step(
    'homeowner',
    'Homeowner: posts urgent (High) hourly job via real form',
  );
  final jobId = await postJobViaForm(
    tester,
    manifest,
    isProject: false,
    title: 'Burst pipe under sink — urgent',
    description: 'Water leaking fast; need a plumber urgently.',
    hours: 2,
    urgency: 'High',
  );
  if (jobId == null) {
    await Demo.setData('skipped_linz', 'true');
    await Demo.signal('urgent_skipped');
    return;
  }
  await Demo.setData('job', '$jobId');

  await Demo.step('homeowner', 'Homeowner: sends direct request to tradie');
  await directRequestTradie(tester, manifest, jobId, tradieId);
  await Demo.signal('urgent_requested');

  await Demo.waitSignal(tester, 'urgent_accepted');
  await Demo.step('homeowner', 'Homeowner: posts project job via real form');
  final projectId = await postJobViaForm(
    tester,
    manifest,
    isProject: true,
    title: 'Bathroom vanity replacement — project',
    description: 'Full vanity removal and plumbing hook-up.',
    budgetMin: '1000',
    budgetMax: '1500',
  );
  Demo.require(projectId != null, 'project form submit failed');
  await Demo.setData('project_job', '$projectId');
}

Future<void> _bookingUrgentDirectTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  final urgentSignal = await Demo.waitSignalAny(tester, const [
    'urgent_requested',
    'urgent_skipped',
  ]);
  if (urgentSignal == 'urgent_skipped') {
    await Demo.gap(
      'tradie',
      'urgent offer not played — homeowner post-job form skipped '
          '(LINZ_API_KEY missing or no address suggestions)',
    );
    return;
  }
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await Demo.step('tradie', 'Tradie: receives urgent offer and accepts');
  await tradieReceiveAndAcceptOffer(tester, manifest, jobId);
  await Demo.signal('urgent_accepted');
}

Future<void> _bookingHourlyDirectTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.signal('tradie_signed_in');

  await Demo.waitSignal(tester, 'offer_sent');
  await Demo.step('tradie', 'Tradie: receives direct request — live countdown');
  await tradieReceiveAndAcceptOffer(tester, manifest, jobId);
  await Demo.signal('offer_accepted');

  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester, 2);
}

Future<void> _bookingDisputeHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.step('homeowner', 'Homeowner: opens a dispute on the active job');
  await homeownerOpenDisputeWithValidation(tester, jobId);
  await Demo.signal('dispute_opened');

  await Demo.waitSignal(tester, 'dispute_resolved');
  await Demo.waitSignal(tester, 'checked_out');

  await homeownerApproveAndPay(tester, manifest, jobId);

  await Demo.step(
    'homeowner',
    'Homeowner: leaves a review (blind until tradie submits)',
  );
  await homeownerLeaveReview(tester, 'Great work after resolving the issue.');

  final tradie = await tradieToken(manifest);
  List<dynamic> blindItems = const [];
  await Demo.until(tester, () async {
    final blind = await ApiHelper.getJobReviews(jobId, tradie);
    blindItems = (blind['items'] as List?) ?? const [];
    return blindItems.length == 1;
  });
  expect(blindItems.length, 1);
  expect((blindItems.first as Map)['rating'], 0);

  await Demo.signal('ho_reviewed');
  await Demo.waitSignal(tester, 'tradie_reviewed');
  appRouter.go('/home');
  await Demo.beat(tester);
}

Future<void> _bookingDisputeTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  appRouter.go('/tradie/jobs/$jobId');
  await Demo.beat(tester);

  await Demo.waitSignal(tester, 'dispute_resolved');
  await Demo.step('tradie', 'Tradie: dispute resolved — checks out');
  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('checked_out');

  await Demo.waitSignal(tester, 'payment_verified');
  await Demo.waitSignal(tester, 'ho_reviewed');

  await Demo.step('tradie', 'Tradie: rates homeowner to reveal both reviews');
  await tradieRateHomeowner(tester, jobId);
  final tradie = await tradieToken(manifest);
  await Demo.until(tester, () async {
    final revs = await ApiHelper.getJobReviews(jobId, tradie);
    final items = (revs['items'] as List?) ?? const [];
    return items.length == 2;
  });
  await Demo.signal('tradie_reviewed');

  appRouter.go('/tradie');
  await Demo.beat(tester);
}

Future<void> _tradieProfileSetupTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final email = await Demo.waitData(tester, 'tradie_email');
  final password = await Demo.waitData(tester, 'tradie_password');
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in -> routes to /tradie/setup');
  await signInAs(tester, email, password);
  await completeTradieSetupChecklist(tester, email, password);
}

Future<void> _tradieVerificationTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final email = await Demo.waitData(tester, 'tradie_email');
  final password = await Demo.waitData(tester, 'tradie_password');
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in -> waits for application review');
  await signInAs(tester, email, password);
  await runTradieVerificationMobile(tester, email, password);
}

Future<void> _bookingHourlyHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.step(
    'homeowner',
    'Homeowner: posts hourly job and starts quick match',
  );
  final jobId = await postHourlyJobNativeAndMatch(tester, manifest);
  await Demo.setData('job', '$jobId');
  await Demo.signal('job_posted');

  await Demo.waitSignal(tester, 'checked_out');
  await homeownerApproveAndPay(tester, manifest, jobId);

  await Demo.step('homeowner', 'Homeowner: leaves review');
  await homeownerLeaveReview(tester, 'Great work, prompt and tidy.');
  await Demo.signal('completed');
  await Demo.waitSignal(tester, 'admin_done');
  appRouter.go('/home');
  await Demo.beat(tester);
}

Future<void> _bookingHourlyTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);

  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await Demo.waitSignal(tester, 'job_posted');

  await Demo.step('tradie', 'Tradie: receives quick-match offer and accepts');
  await tradieReceiveAndAcceptOffer(tester, manifest, jobId);
  await tradieCheckIn(tester, manifest, jobId);
  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('checked_out');

  await Demo.waitSignal(tester, 'payment_verified');
  await Demo.waitSignal(tester, 'admin_done');
  appRouter.go('/tradie');
  await Demo.beat(tester);
}

Future<void> _bookingHourlyReofferHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tradie2Id = await Demo.waitData(tester, 'tradie2_id');
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'offer_declined');
  await Demo.waitSignal(tester, 'tradie2_ready');

  await Demo.step(
    'homeowner',
    'Homeowner: job stays Requested — re-offers to tradie 2',
  );
  await directRequestTradie(tester, manifest, jobId, tradie2Id);
  await Demo.signal('reoffer_sent');

  await Demo.waitSignal(tester, 'offer_accepted');
  await viewBookedJobHomeowner(tester, jobId);
}

Future<void> _bookingHourlyReofferTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tr2Email = await Demo.waitData(tester, 'tradie2_email');
  final tr2Password = await Demo.waitData(tester, 'tradie2_password');
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie 1: signs in and declines the offer');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await tradieDeclineOffer(tester, manifest, jobId);
  await Demo.signal('offer_declined');

  await Demo.step('tradie', 'Tradie 2: signs in to receive re-offer');
  await gotoLogin(tester);
  await signInAs(tester, tr2Email, tr2Password);
  final tr2Token = await ApiHelper.getToken(tr2Email, tr2Password);
  await ApiHelper.setAvailability(tr2Email, tr2Password, true);
  await Demo.signal('tradie2_ready');
  await Demo.waitSignal(tester, 'reoffer_sent');

  await Demo.until(tester, () async {
    return await ApiHelper.getPendingOffer(jobId, tr2Token) != null;
  });
  appRouter.go('/tradie/requests/$jobId');
  await Demo.beat(tester, 2);
  if (!await Demo.tapText(tester, 'Accept Job')) {
    final offer = await ApiHelper.getPendingOffer(jobId, tr2Token);
    if (offer != null) {
      await ApiHelper.respondToOffer(
        jobId,
        offer['id'] as int,
        'Accepted',
        tr2Token,
      );
    }
  }
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, tr2Token) == 'Booked',
  );
  await Demo.signal('offer_accepted');
}

Future<void> _bookingHourlyNoMatchHoldHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  final homeowner = await homeownerToken(manifest);

  await Demo.step(
    'homeowner',
    'Homeowner: starts matching on remote job -> held open',
  );
  await ApiHelper.dispatchMatch(jobId, homeowner);
  appRouter.go('/jobs/$jobId/matching');
  await Demo.beat(tester, 4);
  await Demo.signal('hold_observed');
  await Demo.waitSignal(tester, 'admin_done');
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
}

Future<void> _bookingProjectHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'quotes_ready');

  await Demo.step(
    'homeowner',
    'Homeowner: compares quotes and accepts winning Fixed quote',
  );
  await homeownerAcceptQuote(tester, manifest, jobId, winningAmount: '1700');
}

Future<void> _bookingProjectCompleteHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'tradie_checked_out');
  await homeownerApproveAndPay(tester, manifest, jobId);
}

Future<void> _bookingProjectCompleteTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.step('tradie', 'Tradie: checks in on project job');
  await tradieCheckIn(tester, manifest, jobId);
  await Demo.step('tradie', 'Tradie: checks out on project job');
  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('tradie_checked_out');
}

Future<void> _bookingProjectTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  final tr2Email = await Demo.waitData(tester, 'tradie2_email');
  final tr2Password = await Demo.waitData(tester, 'tradie2_password');
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie 1: submits Fixed quote 1500');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  final tr1Token = await tradieToken(manifest);
  await tradieSubmitQuote(tester, manifest, jobId, tr1Token, amount: '1500');

  await Demo.step('tradie', 'Tradie 2: signs in and submits Fixed quote 1700');
  await gotoLogin(tester);
  await signInAs(tester, tr2Email, tr2Password);
  final tr2Token = await ApiHelper.getToken(tr2Email, tr2Password);
  await tradieSubmitQuote(tester, manifest, jobId, tr2Token, amount: '1700');

  await Demo.signal('quotes_ready');
}

Future<void> _bookingProjectBoardHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'board_quote_submitted');

  await Demo.step('homeowner', 'Homeowner: accepts open-board quote');
  await homeownerAcceptQuote(tester, manifest, jobId, winningAmount: '1500');
}

Future<void> _bookingProjectBoardTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  appRouter.go('/tradie/available-jobs');
  await Demo.beat(tester, 2);

  await Demo.step(
    'tradie',
    'Tradie: opens open-board job and submits Fixed quote',
  );
  final trToken = await tradieToken(manifest);
  await tradieSubmitQuote(
    tester,
    manifest,
    jobId,
    trToken,
    amount: '1500',
    fromBoard: true,
  );
  await Demo.signal('board_quote_submitted');
}

Future<void> _bookingCancelHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobHoBooked = int.parse(await Demo.waitData(tester, 'job_ho_booked'));
  final jobInProgress = int.parse(
    await Demo.waitData(tester, 'job_in_progress'),
  );
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'tradie_cancelled');

  await Demo.step(
    'homeowner',
    'Homeowner: dismisses cancel once, then cancels Booked job',
  );
  await homeownerCancelJob(tester, manifest, jobHoBooked, dismissFirst: true);

  await Demo.step('homeowner', 'Homeowner: cancels InProgress job');
  await homeownerCancelJob(
    tester,
    manifest,
    jobInProgress,
    reasonCode: 'homeowner_issue',
  );
}

Future<void> _bookingCancelTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobTrBooked = int.parse(await Demo.waitData(tester, 'job_tr_booked'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  final trToken = await tradieToken(manifest);
  await Demo.step('tradie', 'Tradie: cancels Booked job (with flag warning)');
  await tradieCancelBookedJob(tester, jobTrBooked, trToken);
  await Demo.signal('tradie_cancelled');
}

Future<void> _paymentReceiptResubmitHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  final homeowner = await homeownerToken(manifest);

  await Demo.waitSignal(tester, 'receipt_rejected');
  await Demo.step(
    'homeowner',
    'Homeowner: sees rejected receipt and resubmits',
  );
  appRouter.go('/jobs/$jobId/payment/status');
  await Demo.beat(tester, 2);
  appRouter.go('/jobs/$jobId/payment');
  await Demo.beat(tester, 2);
  await ApiHelper.uploadReceipt(jobId, homeowner);
  appRouter.go('/jobs/$jobId/payment/status');
  await Demo.beat(tester, 2);
  await Demo.signal('receipt_resubmitted');

  await Demo.waitSignal(tester, 'payment_verified');
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Completed',
  );
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
}

// ── U5 flows ──────────────────────────────────────────────────────────────────

Future<void> _bookingExtraCostHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = await bookedJob(manifest, tag: 'extra-cost');
  await ApiHelper.checkIn(jobId, await tradieToken(manifest));
  await Demo.setData('job', '$jobId');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.waitSignal(tester, 'adj1_proposed');
  await Demo.step('homeowner', 'Homeowner: approves extra cost (Materials)');
  await homeownerRespondAdjustmentUi(tester, manifest, jobId, approve: true);
  await Demo.signal('adj1_responded');

  await Demo.waitSignal(tester, 'adj2_proposed');
  await Demo.step('homeowner', 'Homeowner: declines extra cost (Travel)');
  await homeownerRespondAdjustmentUi(tester, manifest, jobId, approve: false);
  await Demo.signal('adj2_responded');

  await Demo.waitSignal(tester, 'checked_out');
  await Demo.step('homeowner', 'Homeowner: approves itemised completion');
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  if (!await Demo.tapKey(tester, 'approve_pay_button')) {
    await ApiHelper.approveJob(jobId, await homeownerToken(manifest));
  }
  await Demo.beat(tester, 2);
}

Future<void> _bookingExtraCostTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);

  await Demo.step('tradie', 'Tradie: proposes Materials extra cost (\$45.50)');
  await tradieProposeAdjustmentUi(
    tester,
    manifest,
    jobId,
    kind: 'Materials',
    amount: '45.50',
    description: 'Copper pipe & fittings',
  );
  await Demo.signal('adj1_proposed');
  await Demo.waitSignal(tester, 'adj1_responded');

  await Demo.step('tradie', 'Tradie: proposes Travel extra cost (\$25.00)');
  await tradieProposeAdjustmentUi(
    tester,
    manifest,
    jobId,
    kind: 'Travel',
    amount: '25.00',
    description: 'Parking & bridge toll',
  );
  await Demo.signal('adj2_proposed');
  await Demo.waitSignal(tester, 'adj2_responded');

  await Demo.step('tradie', 'Tradie: proposes Other extra cost & withdraws it');
  await tradieProposeAdjustmentUi(
    tester,
    manifest,
    jobId,
    kind: 'Other',
    amount: '15.00',
    description: 'Temporary seal',
  );
  await tradieWithdrawPendingAdjustmentUi(tester, manifest, jobId);

  await Demo.step('tradie', 'Tradie: checks out');
  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('checked_out');
}

Future<void> _bookingPriceChangeHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final ho = await homeownerToken(manifest);
  final tr = await tradieToken(manifest);
  final jobId = await ApiHelper.createJob(
    ho,
    title: 'Demo — price-change ${DateTime.now().millisecondsSinceEpoch}',
    jobType: 'Project',
  );
  // Project quotes need a pending QuoteRequest offer — direct-request the
  // manifest tradie first (same as bookedJob, minus the auto-accept).
  await requestManifestTradie(manifest, jobId, ho);
  final quote = await ApiHelper.submitQuote(
    jobId,
    tr,
    pricingModel: 'Fixed',
    amount: 1200.00,
    inclusions: 'Base project quote',
  );
  await ApiHelper.acceptQuote(jobId, quote['id'] as int, ho);
  await pollUntil(
    () async => await ApiHelper.getJobStatus(jobId, ho) == 'Booked',
    timeout: const Duration(seconds: 30),
    interval: const Duration(seconds: 2),
  );
  await ApiHelper.checkIn(jobId, tr);
  await Demo.setData('job', '$jobId');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);

  await Demo.waitSignal(tester, 'pc1_proposed');
  await Demo.step('homeowner', 'Homeowner: approves project price change');
  await homeownerRespondAdjustmentUi(tester, manifest, jobId, approve: true);
  await Demo.signal('pc1_responded');

  await Demo.waitSignal(tester, 'pc2_proposed');
  await Demo.step('homeowner', 'Homeowner: declines second price change');
  await homeownerRespondAdjustmentUi(tester, manifest, jobId, approve: false);
  await Demo.signal('pc2_responded');

  await Demo.waitSignal(tester, 'checked_out');
  // No admin actor in this flow — approve the itemised amount and stop at
  // AwaitingPayment (post-asserts accept that state; payment verify is
  // optional there).
  await Demo.step('homeowner', 'Homeowner: approves itemised amount');
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  if (!await Demo.tapKey(tester, 'approve_pay_button')) {
    await ApiHelper.approveJob(jobId, ho);
  }
  await Demo.until(
    tester,
    () async => await ApiHelper.getJobStatus(jobId, ho) == 'AwaitingPayment',
    timeout: const Duration(seconds: 30),
  );
}

Future<void> _bookingPriceChangeTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);

  await Demo.step(
    'tradie',
    'Tradie: proposes ExtraLabour price change (\$150)',
  );
  await tradieProposeAdjustmentUi(
    tester,
    manifest,
    jobId,
    kind: 'ExtraLabour',
    amount: '150.00',
    description: 'Additional wall framing',
  );
  await Demo.signal('pc1_proposed');
  await Demo.waitSignal(tester, 'pc1_responded');

  await Demo.step('tradie', 'Tradie: proposes Other price change (\$80)');
  await tradieProposeAdjustmentUi(
    tester,
    manifest,
    jobId,
    kind: 'Other',
    amount: '80.00',
    description: 'Optional trim upgrade',
  );
  await Demo.signal('pc2_proposed');
  await Demo.waitSignal(tester, 'pc2_responded');

  await tradieCheckOut(tester, manifest, jobId);
  await Demo.signal('checked_out');
}

Future<void> _bookingReviewHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = await completedHourlyJob(manifest, tag: 'review');
  await Demo.setData('job', '$jobId');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.step('homeowner', 'Homeowner: submits 5-star review (blind)');
  appRouter.go('/jobs/$jobId/detail');
  await Demo.beat(tester, 2);
  await homeownerLeaveReview(tester, 'Great communication and tidy work!');
  await Demo.signal('ho_reviewed');

  await Demo.waitSignal(tester, 'tr_reviewed');
  final tradieId =
      (await ApiHelper.getMyProfile(await tradieToken(manifest)))['id']
          as String;
  await Demo.step(
    'homeowner',
    'Homeowner: views tradie public profile with revealed review',
  );
  appRouter.go('/tradie/$tradieId');
  await Demo.beat(tester, 2.5);
  await Demo.scrollScreen(tester, pixels: 350);
}

Future<void> _bookingReviewTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.waitSignal(tester, 'ho_reviewed');

  await Demo.step(
    'tradie',
    'Tradie: rates homeowner 5 stars (reveals blind reviews)',
  );
  await tradieRateHomeowner(tester, jobId);
  await Demo.signal('tr_reviewed');
}

Future<void> _homeownerSearchHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await homeownerSearchAndRequest(tester, manifest);
  await Demo.waitSignal(tester, 'offer_accepted');
}

Future<void> _homeownerSearchTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.waitSignal(tester, 'job_requested');
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await tradieReceiveAndAcceptOffer(tester, manifest, jobId);
  await Demo.signal('offer_accepted');
}

Future<void> _changeScheduleHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = await bookedJob(manifest, tag: 'schedule');
  await Demo.setData('job', '$jobId');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.step('homeowner', 'Homeowner: proposes schedule from chat');
  await proposeScheduleFromChat(tester, manifest, jobId);
  await Demo.signal('schedule_proposed');
  await Demo.waitSignal(tester, 'schedule_confirmed');
}

Future<void> _changeScheduleTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.waitSignal(tester, 'schedule_proposed');

  await Demo.step(
    'tradie',
    'Tradie: confirms schedule and opens the booked job',
  );
  await confirmScheduleFromChat(tester, manifest, jobId);
  await Demo.signal('schedule_confirmed');
}

Future<void> _chatHomeowner(WidgetTester tester, ManifestData manifest) async {
  final jobId = await bookedJob(manifest, tag: 'chat');
  await Demo.setData('job', '$jobId');

  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  final ho = await homeownerToken(manifest);
  await Demo.step('homeowner', 'Homeowner: opens messages list and chat');
  appRouter.go('/messages');
  await Demo.beat(tester, 1.5);
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester, 2);

  await Demo.waitSignal(tester, 'tradie_in_chat');
  await sendChatMessageUi(
    tester,
    manifest,
    jobId,
    'LIVE-MARKER-ONE: tap is under the sink',
    actor: 'homeowner',
  );
  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.hasChatMessage(jobId, ho, 'LIVE-MARKER-ONE'),
      timeout: const Duration(seconds: 60),
    ),
    'LIVE-MARKER-ONE did not persist',
  );
  await Demo.signal('msg1_sent');

  await Demo.waitSignal(tester, 'tr_reply_1');
  await waitForChatText(tester, 'TR-REPLY-1');

  await sendChatMessageUi(
    tester,
    manifest,
    jobId,
    'HO-MSG-2: gate code is 1234',
    actor: 'homeowner',
  );
  await Demo.signal('ho_msg_2');

  await Demo.waitSignal(tester, 'tr_reply_2');
  await waitForChatText(tester, 'TR-REPLY-2');

  // Burst of 5 from homeowner.
  for (final msg in [
    'BURST-1: front door is unlocked',
    'BURST-2: dog is inside',
    'BURST-3: water main is by the garage',
    'BURST-4: towels are on the bench',
    'BURST-5: call if you need anything',
  ]) {
    await sendChatMessageUi(tester, manifest, jobId, msg, actor: 'homeowner');
  }
  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.hasChatMessage(jobId, ho, 'BURST-5'),
      timeout: const Duration(seconds: 60),
    ),
    'BURST-5 did not persist',
  );
  await Demo.signal('burst_sent');

  await Demo.waitSignal(tester, 'tradie_on_messages');
  await sendChatMessageUi(
    tester,
    manifest,
    jobId,
    'LIVE-MARKER-TWO: spare key with neighbour',
    actor: 'homeowner',
  );
  Demo.require(
    await Demo.until(
      tester,
      () async => await ApiHelper.hasChatMessage(jobId, ho, 'LIVE-MARKER-TWO'),
      timeout: const Duration(seconds: 60),
    ),
    'LIVE-MARKER-TWO did not persist',
  );
  await Demo.signal('msg2_sent');
  await Demo.waitSignal(tester, 'tradie_reconnected');
}

Future<void> _chatTradie(WidgetTester tester, ManifestData manifest) async {
  final jobId = int.parse(await Demo.waitData(tester, 'job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.step('tradie', 'Tradie: opens messages list and chat');
  appRouter.go('/messages');
  await Demo.beat(tester, 1.5);
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester, 2);
  await Demo.signal('tradie_in_chat');

  await Demo.waitSignal(tester, 'msg1_sent');
  await waitForChatText(tester, 'LIVE-MARKER-ONE');
  await sendChatMessageUi(
    tester,
    manifest,
    jobId,
    'TR-REPLY-1: Thanks, on my way!',
    actor: 'tradie',
  );
  await Demo.signal('tr_reply_1');

  await Demo.waitSignal(tester, 'ho_msg_2');
  await waitForChatText(tester, 'HO-MSG-2');
  await sendChatMessageUi(
    tester,
    manifest,
    jobId,
    'TR-REPLY-2: Got it, 10 mins away',
    actor: 'tradie',
  );
  await Demo.signal('tr_reply_2');

  await Demo.waitSignal(tester, 'burst_sent');
  await waitForChatText(tester, 'BURST-5');

  await Demo.step(
    'tradie',
    'Tradie: navigates to /messages for unread & reconnect',
  );
  appRouter.go('/messages');
  await Demo.beat(tester, 1.5);
  await Demo.signal('tradie_on_messages');

  await Demo.waitSignal(tester, 'msg2_sent');
  await Demo.beat(tester, 1.5);
  appRouter.go('/chat/$jobId');
  var seen = await Demo.until(
    tester,
    () async => find.textContaining('LIVE-MARKER-TWO').evaluate().isNotEmpty,
    timeout: const Duration(seconds: 25),
  );
  if (!seen) {
    appRouter.go('/messages');
    await Demo.beat(tester, 1);
    appRouter.go('/chat/$jobId');
    await Demo.beat(tester, 2);
    seen = await Demo.until(
      tester,
      () async => find.textContaining('LIVE-MARKER-TWO').evaluate().isNotEmpty,
      timeout: const Duration(seconds: 25),
    );
  }
  Demo.require(seen, 'expected chat text "LIVE-MARKER-TWO" after reconnect');
  expect(find.textContaining('LIVE-MARKER-TWO'), findsOneWidget);
  await Demo.signal('tradie_reconnected');
}

Future<void> _signupHomeownerHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  final ts = DateTime.now().millisecondsSinceEpoch;
  final email = 'e2e.signup.ho.$ts@fixo.test';
  await Demo.step('homeowner', 'Homeowner: onboarding, signup & MailHog OTP');
  appRouter.go('/onboarding');
  await Demo.beat(tester, 1.5);

  await signUpWithMailhogOtp(
    tester,
    roleKey: 'role_homeowner',
    fullName: 'E2E Signup Homeowner',
    email: email,
    password: manifest.homeownerPassword.isNotEmpty
        ? manifest.homeownerPassword
        : 'Demo1!TH',
  );
  await Demo.beat(tester, 2);
}

Future<void> _signupTradieTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  final ts = DateTime.now().millisecondsSinceEpoch;
  final email = 'e2e.signup.tr.$ts@fixo.test';
  await Demo.step(
    'tradie',
    'Tradie: signup, MailHog OTP & /tradie/setup routing',
  );
  await signUpWithMailhogOtp(
    tester,
    roleKey: 'role_tradie',
    fullName: 'E2E Signup Tradie',
    email: email,
    password: manifest.tradiePassword.isNotEmpty
        ? manifest.tradiePassword
        : 'Demo1!TH',
  );
  await Demo.beat(tester, 2);
}

Future<void> _eligibilityGatesHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await Demo.waitSignal(tester, 'requirements_saved');

  await Demo.step(
    'homeowner',
    'Homeowner: searches tradies under 13b eligibility gates',
  );
  appRouter.go('/find-tradie');
  await Demo.beat(tester, 2);
  await Demo.waitSignal(tester, 'eligibility_checked');
}

Future<void> _eligibilityGatesTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await Demo.waitSignal(tester, 'eligibility_checked');
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
}

Future<void> _tradieDailyTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final bookedJob = int.parse(await Demo.waitData(tester, 'booked_job'));
  final boardJob = int.parse(await Demo.waitData(tester, 'board_job'));

  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in -> /tradie dashboard');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  final dashboardUp = await Demo.until(
    tester,
    () async => find.byKey(const Key('tradie_dashboard')).evaluate().isNotEmpty,
    timeout: const Duration(seconds: 30),
  );
  expect(dashboardUp, isTrue, reason: 'tradie dashboard never appeared');
  expect(find.byKey(const Key('availability_button')), findsOneWidget);
  await Demo.beat(tester, 2);

  await Demo.step(
    'tradie',
    'Tradie: goes offline (confirm sheet) -> paused -> back online',
  );
  await tradieSetAvailabilityUi(tester, manifest, online: false);
  expect(find.textContaining('paused'), findsWidgets);
  await tradieSetAvailabilityUi(tester, manifest, online: true);

  await tradieOpenEarningsUi(tester);

  await tradieJobsAndBoardUi(
    tester,
    boardJobId: boardJob,
    bookedJobId: bookedJob,
  );
  await tradieIncomingRequestUi(
    tester,
    manifest,
    serviceId: int.parse(await Demo.waitData(tester, 'service_id')),
  );

  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
}

Future<void> _notificationsHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final quoteJob = int.parse(await Demo.waitData(tester, 'quote_job'));
  final holdJob = int.parse(await Demo.waitData(tester, 'hold_job'));
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 3));
  await notificationsHomeownerUi(
    tester,
    quoteJobId: quoteJob,
    holdJobId: holdJob,
  );
  appRouter.go('/home');
  await Demo.beat(tester, 2);
}

Future<void> _notificationsTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 3));
  await notificationsTradieUi(tester);
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
}

Future<void> _safetyHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  final listJob = int.parse(await Demo.waitData(tester, 'list_job'));
  final tradieId = await Demo.waitData(tester, 'tradie_id');
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('homeowner', 'Homeowner: signs in');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 3));
  await safetyHomeownerUi(tester, listJobId: listJob, tradieId: tradieId);
  appRouter.go('/home');
  await Demo.beat(tester, 2);
}

Future<void> _safetyTradie(WidgetTester tester, ManifestData manifest) async {
  final boardJob = int.parse(await Demo.waitData(tester, 'board_job'));
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');

  await Demo.step('tradie', 'Tradie: signs in');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 3));
  await safetyTradieUi(tester, boardJobId: boardJob);
  appRouter.go('/tradie');
  await Demo.beat(tester, 2);
}

Future<void> _directPaymentHappyHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directPaymentHomeownerHappy(tester, manifest, waived: false);
}

Future<void> _directPaymentWaivedHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directPaymentHomeownerHappy(tester, manifest, waived: true);
}

Future<void> _directPaymentHappyTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directPaymentTradieConfirm(tester, manifest);
}

Future<void> _directPaymentPartHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directPaymentHomeownerEscalate(tester, manifest);
}

Future<void> _directPaymentPartTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directPaymentTradieRejectTwice(tester, manifest);
}

Future<void> _directAutoConfirmHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await directAutoConfirmWaiting(tester, manifest);
}

Future<void> _directAutoConfirmTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 2));
}

Future<void> _directFeeStatementTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await tradieFeesAndStatement(tester, manifest);
}

Future<void> _directFeeFreezeTradie(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('tradie_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.tradieEmail, manifest.tradiePassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await tradieFreezeBannerScene(tester, manifest);
}

Future<void> _directModeStampingHomeowner(
  WidgetTester tester,
  ManifestData manifest,
) async {
  await gotoLogin(tester);
  await Demo.signal('homeowner_ready');
  await Demo.waitSignal(tester, 'go');
  await signInAs(tester, manifest.homeownerEmail, manifest.homeownerPassword);
  await pumpFor(tester, const Duration(seconds: 2));
  await homeownerModeStampingCheck(tester, manifest);
}
