// Phase 4.1 #1: v2 homeowner home (`ho_home`).
//
// Pure rules (grouping, hero, progress, navigation paths) are tested without
// widgets; the screen is tested with faked repositories + SignalR in light and
// dark, keeping the preserved `homeowner_dashboard` Key.
import 'package:decimal/decimal.dart';
import 'package:dio/dio.dart';
import 'package:fixo/models/marketplace.dart';
import 'package:fixo/repositories/chat_reviews_repository.dart';
import 'package:fixo/repositories/job_hub_client.dart';
import 'package:fixo/repositories/jobs_repository.dart';
import 'package:fixo/repositories/profile_repository.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:fixo/ui/homeowner/ho_home_mapper.dart';
import 'package:fixo/ui/homeowner/ho_home_screen.dart';
import 'package:fixo/ui/homeowner/ho_job_navigation.dart';
import 'package:fixo/ui/shared/job_progress.dart';
import 'package:fixo/viewmodels/jobs_viewmodel.dart';
import 'package:fixo/viewmodels/profile_viewmodel.dart';
import 'package:fixo/ui/shared/notification_center.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'phase3_test_setup.dart';

Job _job(
  String id,
  String status, {
  int? stage,
  int flowVersion = Job.flowVersionV2,
  String title = 'Fix tap',
  String? tradie,
  String? tradieId,
  DateTime? created,
  DateTime? scheduled,
  Decimal? total,
}) => Job(
  id: id,
  title: title,
  category: 'Plumbing',
  suburb: 'Ponsonby',
  status: status,
  stage: stage ?? Job.stageForStatus(status, flowVersion: flowVersion),
  flowVersion: flowVersion,
  matchedTradieName: tradie,
  matchedTradieId: tradieId,
  createdAtUtc: created,
  scheduledStartUtc: scheduled,
  finalAmount: total,
);

class _JobsRepo extends JobsRepository {
  _JobsRepo(this.jobs, {this.fail = false})
    : super(Dio(), const FlutterSecureStorage());
  final List<Job> jobs;
  final bool fail;
  int loads = 0;

  @override
  Future<List<Job>> getMyJobs({String? status}) async {
    loads++;
    if (fail) throw Exception('offline');
    return jobs;
  }
}

class _ProfileRepo extends ProfileRepository {
  _ProfileRepo() : super(Dio(), const FlutterSecureStorage());
  @override
  Future<Map<String, dynamic>> getCurrentProfile() async => {
    'firstName': 'Mere',
    'role': 0,
  };
}

class _ChatRepo extends ChatRepository {
  _ChatRepo() : super(Dio(), const FlutterSecureStorage());
  @override
  Future<List<ConversationSummary>> getConversations() async => const [];
}

class _Hub extends JobHubClient {
  _Hub() : super(const FlutterSecureStorage());
  @override
  Future<void> connect({required String baseUrl}) async {}
}

void main() {
  setUpAll(() async {
    await loadPhase3Fixtures();
    FlutterSecureStorage.setMockInitialValues({});
  });

  group('HoHomeGroups', () {
    test('groups like the v1 dashboard and sorts attention by urgency', () {
      final jobs = [
        _job('review', 'PaymentReview'),
        _job('pay', 'AwaitingPayment'),
        _job('confirm', 'AwaitingConfirmation'),
        _job('dispute', 'Disputed'),
        _job('booked', 'Booked'),
        _job('prog', 'InProgress'),
        _job('req', 'Requested'),
        _job('done', 'Completed'),
        _job('gone', 'Cancelled'),
      ];
      final g = HoHomeGroups.from(jobs);
      expect(g.attention.map((j) => j.id), [
        'pay',
        'confirm',
        'dispute',
        'review',
      ]);
      expect(g.booked.map((j) => j.id), ['booked', 'prog']);
      expect(g.active.map((j) => j.id), ['req']);
      expect(g.past.map((j) => j.id), ['done', 'gone']);
    });

    test('same-priority attention jobs go oldest first', () {
      final g = HoHomeGroups.from([
        _job('b', 'AwaitingPayment', created: DateTime.utc(2026, 2, 1)),
        _job('a', 'AwaitingPayment', created: DateTime.utc(2026, 1, 1)),
      ]);
      expect(g.attention.map((j) => j.id), ['a', 'b']);
    });
  });

  group('past jobs block', () {
    test('recent past jobs are newest first, capped, undated last', () {
      final past = [
        _job('old', 'Completed', created: DateTime.utc(2026, 1, 1)),
        _job('none', 'Cancelled'),
        _job('new', 'Completed', created: DateTime.utc(2026, 6, 1)),
        _job(
          'sched',
          'Completed',
          created: DateTime.utc(2026, 1, 2),
          scheduled: DateTime.utc(2026, 9, 1),
        ),
        _job('mid', 'Expired', created: DateTime.utc(2026, 3, 1)),
      ];
      expect(thRecentPastJobs(past).map((j) => j.id), ['sched', 'new', 'mid']);
      expect(thRecentPastJobs(past, max: 5).map((j) => j.id).last, 'none');
    });

    test('subtitle drops unknown parts instead of inventing them', () {
      final full = _job(
        'a',
        'Completed',
        tradie: 'Aroha',
        created: DateTime(2026, 11, 12, 12).toUtc(),
      );
      expect(thPastJobSubtitle(full), 'Aroha · Plumbing · 12 Nov 2026');
      expect(thPastJobSubtitle(_job('b', 'Cancelled')), 'Plumbing');
    });

    test('amount only for completed jobs with a positive final amount', () {
      expect(
        thPastJobAmount(_job('a', 'Completed', total: Decimal.parse('120'))),
        Decimal.parse('120'),
      );
      expect(
        thPastJobAmount(_job('b', 'Completed', total: Decimal.zero)),
        isNull,
      );
      expect(thPastJobAmount(_job('c', 'Completed')), isNull);
      expect(
        thPastJobAmount(_job('d', 'Cancelled', total: Decimal.parse('50'))),
        isNull,
      );
    });
  });

  group('attention hero', () {
    test('is null when nothing needs attention', () {
      expect(thAttentionHero(const []), isNull);
    });

    test('approve-final-amount copy with priced amount', () {
      final hero = thAttentionHero([
        _job(
          'j1',
          'AwaitingConfirmation',
          title: 'Leaking tap',
          tradie: 'Aroha Plumbing',
          total: Decimal.parse('261'),
        ),
      ])!;
      expect(hero.headline, 'Approve final amount');
      expect(hero.subtitle, 'Leaking tap · Aroha Plumbing');
      expect(hero.actionLabel, 'Review');
      expect(hero.amountLabel, r'$261.00');
    });

    test('unpriced job never shows a zero amount', () {
      final hero = thAttentionHero([_job('j1', 'AwaitingPayment')])!;
      expect(hero.amountLabel, isNull);
      expect(hero.headline, 'Payment due');
    });
  });

  group('always-on home hero', () {
    test('attention job wins over booked and active jobs', () {
      final hero = thHomeHero(
        HoHomeGroups.from([
          _job('pay', 'AwaitingPayment', title: 'Invoice'),
          _job(
            'booked',
            'Booked',
            title: 'Hallway',
            scheduled: DateTime.utc(2026, 12, 2, 9),
          ),
          _job('req', 'Requested', title: 'Fence'),
        ]),
      );
      expect(hero.kind, HoHomeHeroKind.attention);
      expect(hero.eyebrow, 'NEEDS YOUR ATTENTION');
      expect(hero.job?.id, 'pay');
    });

    test('booked job surfaces the next appointment', () {
      final hero = thHomeHero(
        HoHomeGroups.from([
          _job(
            'booked',
            'Booked',
            title: 'Hallway',
            tradie: 'Kiri',
            scheduled: DateTime.utc(2026, 12, 2, 9),
          ),
        ]),
      );
      expect(hero.kind, HoHomeHeroKind.booked);
      expect(hero.eyebrow, 'UP NEXT');
      expect(hero.headline, 'Hallway');
      expect(hero.subtitle, 'Kiri · Ponsonby');
      expect(hero.actionLabel, 'View job');
      expect(hero.scheduledStartUtc, DateTime.utc(2026, 12, 2, 9));
    });

    test('in-progress job beats an upcoming booking', () {
      final hero = thHomeHero(
        HoHomeGroups.from([
          _job('later', 'Booked', scheduled: DateTime.utc(2026, 12, 2, 9)),
          _job('now', 'InProgress'),
        ]),
      );
      expect(hero.kind, HoHomeHeroKind.booked);
      expect(hero.eyebrow, 'IN PROGRESS');
      expect(hero.job?.id, 'now');
    });

    test('active job describes the matching stage', () {
      final hero = thHomeHero(
        HoHomeGroups.from([_job('req', 'Requested', title: 'Fence')]),
      );
      expect(hero.kind, HoHomeHeroKind.active);
      expect(hero.eyebrow, 'YOUR JOB');
      expect(hero.headline, 'Finding a tradie');
      expect(hero.subtitle, 'Fence · Ponsonby');
      expect(hero.actionLabel, 'View job');
    });

    test('welcome hero when nothing is in flight', () {
      final hero = thHomeHero(HoHomeGroups.from(const []));
      expect(hero.kind, HoHomeHeroKind.welcome);
      expect(hero.job, isNull);
      expect(hero.eyebrow, 'WELCOME');
      expect(hero.actionLabel, 'Find a tradie');
    });

    test('past-only account gets the next-job prompt', () {
      final hero = thHomeHero(HoHomeGroups.from([_job('done', 'Completed')]));
      expect(hero.kind, HoHomeHeroKind.welcome);
      expect(hero.eyebrow, 'READY FOR THE NEXT ONE?');
      expect(hero.job, isNull);
    });
  });

  group('progress and badges', () {
    test('v2 has 6 steps and highlights the current one', () {
      const expected = {
        'Requested': 0,
        'Booked': 1,
        'InProgress': 2,
        'AwaitingConfirmation': 3,
        'AwaitingPayment': 4,
        'PaymentReview': 4,
      };
      for (final MapEntry(key: status, value: done) in expected.entries) {
        final p = thJobProgress(_job('a', status))!;
        expect((p.steps, p.done, p.current), (6, done, true), reason: status);
      }
      final done = thJobProgress(_job('b', 'Completed'))!;
      expect((done.steps, done.done, done.current), (6, 6, false));
    });

    test('legacy flow keeps the 4-step order', () {
      final p = thJobProgress(
        _job('a', 'InProgress', flowVersion: Job.flowVersionLegacy),
      )!;
      expect((p.steps, p.done, p.current), (4, 2, true));
    });

    test('terminal states show no progress', () {
      for (final s in ['Cancelled', 'Expired', 'Disputed']) {
        expect(thJobProgress(_job('a', s)), isNull, reason: s);
      }
    });

    test('unknown status degrades to a neutral badge', () {
      expect(thHomeStatusBadge('Weird').label, 'Status unavailable');
      expect(thHomeStatusBadge('Disputed').kind, THBadgeKind.danger);
    });
  });

  group('thHomeownerJobPath (routes unchanged, plan 4.4)', () {
    test('v1.7 stages', () {
      expect(thHomeownerJobPath(_job('1', 'Requested')), '/jobs/1/matching');
      expect(thHomeownerJobPath(_job('1', 'Booked')), '/jobs/1/detail');
      expect(
        thHomeownerJobPath(_job('1', 'AwaitingConfirmation')),
        '/jobs/1/detail',
      );
      expect(
        thHomeownerJobPath(_job('1', 'AwaitingPayment')),
        '/jobs/1/payment',
      );
      expect(
        thHomeownerJobPath(_job('1', 'PaymentReview')),
        '/jobs/1/payment/status',
      );
      expect(thHomeownerJobPath(_job('1', 'Completed')), '/jobs/1/detail');
    });

    test('terminal and disputed always go to the detail', () {
      for (final s in ['Cancelled', 'Expired', 'Disputed']) {
        expect(thHomeownerJobPath(_job('1', s)), '/jobs/1/detail');
      }
    });

    test('legacy pay-first and unknown fall back as in v1', () {
      expect(
        thHomeownerJobPath(
          _job('1', 'AwaitingPayment', flowVersion: Job.flowVersionLegacy),
        ),
        '/jobs/1/payment',
      );
      expect(thHomeownerJobPath(_job('1', 'Matched')), '/chat/1');
    });
  });

  group('ThHomeScreen', () {
    // NotificationCenter persists to SharedPreferences; keep tests isolated.
    setUp(() => SharedPreferences.setMockInitialValues({}));

    Future<(GoRouter, _JobsRepo)> pump(
      WidgetTester tester,
      List<Job> jobs, {
      bool dark = false,
      bool fail = false,
    }) async {
      tester.view.physicalSize = const Size(390, 1600);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      final repo = _JobsRepo(jobs, fail: fail);
      final router = GoRouter(
        routes: [
          GoRoute(path: '/', builder: (_, _) => const ThHomeScreen()),
          for (final p in [
            '/jobs/:id/payment',
            '/jobs/:id/detail',
            '/jobs/:id/matching',
            '/jobs/:id/quotes',
            '/chat/:id',
            '/jobs/new',
            '/jobs',
            '/notifications',
            '/find-tradie',
            '/categories',
          ])
            GoRoute(
              path: p,
              builder: (_, s) => Scaffold(body: Text('At ${s.uri.path}')),
            ),
        ],
      );
      addTearDown(router.dispose);
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            jobsRepositoryProvider.overrideWithValue(repo),
            profileRepositoryProvider.overrideWithValue(_ProfileRepo()),
            chatRepositoryProvider.overrideWithValue(_ChatRepo()),
            jobHubClientProvider.overrideWithValue(_Hub()),
          ],
          child: MediaQuery(
            data: MediaQueryData(
              platformBrightness: dark ? Brightness.dark : Brightness.light,
            ),
            child: MaterialApp.router(routerConfig: router),
          ),
        ),
      );
      await tester.pumpAndSettle();
      return (router, repo);
    }

    for (final dark in [false, true]) {
      testWidgets('renders greeting, hero and sections (dark=$dark)', (
        tester,
      ) async {
        await pump(tester, [
          _job(
            'c',
            'AwaitingConfirmation',
            title: 'Leaking tap',
            tradie: 'Aroha Plumbing',
            total: Decimal.parse('261'),
          ),
          _job('b', 'Booked', title: 'Hallway', tradie: 'Kiri', tradieId: 't'),
          _job('r', 'Requested', title: 'Fence'),
        ], dark: dark);

        expect(find.byKey(const Key('homeowner_dashboard')), findsOneWidget);
        expect(find.byKey(const Key('homeowner_hero')), findsOneWidget);
        expect(find.text('Mere'), findsOneWidget);
        expect(find.text('NEEDS YOUR ATTENTION'), findsOneWidget);
        expect(find.text('Approve final amount'), findsOneWidget);
        expect(find.text(r'$261.00'), findsOneWidget);
        expect(find.text('Booked'), findsWidgets);
        expect(find.text('Active jobs'), findsOneWidget);
        expect(find.text('Open chat'), findsOneWidget);
        expect(tester.takeException(), isNull);
      });
    }

    testWidgets('hero action and cards navigate like v1', (tester) async {
      final (router, _) = await pump(tester, [
        _job('c', 'AwaitingConfirmation', title: 'Leaking tap'),
      ]);
      await tester.tap(find.byKey(const Key('home_hero_action')));
      await tester.pumpAndSettle();
      expect(find.text('At /jobs/c/detail'), findsOneWidget);
      router.pop();
      await tester.pumpAndSettle();
      // A job awaiting confirmation is not chat-bookable from the card.
      expect(find.byKey(const Key('home_chat_c')), findsNothing);
    });

    testWidgets('quote waiting shows "Review quotes" hero that opens quotes', (
      tester,
    ) async {
      final (router, _) = await pump(tester, [
        const Job(
          id: 'q',
          title: 'Kitchen',
          category: 'Building',
          suburb: 'Grey Lynn',
          status: 'Requested',
          stage: 0,
          flowVersion: Job.flowVersionV2,
          jobType: Job.jobTypeProject,
          quotesRequested: 3,
          quotesReceived: 1,
        ),
      ]);
      expect(find.text('NEEDS YOUR ATTENTION'), findsOneWidget);
      expect(find.text('Review quotes'), findsOneWidget);
      expect(find.text('Compare'), findsOneWidget);
      await tester.tap(find.byKey(const Key('home_hero_action')));
      await tester.pumpAndSettle();
      expect(find.text('At /jobs/q/quotes'), findsOneWidget);
      router.pop();
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
    });

    testWidgets('booked job card opens chat', (tester) async {
      await pump(tester, [
        _job('b', 'Booked', title: 'Hallway', tradie: 'Kiri', tradieId: 't'),
      ]);
      await tester.tap(find.byKey(const Key('home_chat_b')));
      await tester.pumpAndSettle();
      expect(find.text('At /chat/b'), findsOneWidget);
    });

    testWidgets('empty state offers Post a job', (tester) async {
      await pump(tester, const []);
      expect(find.text('Find a tradie you can trust'), findsOneWidget);
      await tester.tap(find.byKey(const Key('home_post_job')));
      await tester.pumpAndSettle();
      expect(find.text('At /jobs/new'), findsOneWidget);
    });

    testWidgets('load error with no data shows retry', (tester) async {
      final (_, repo) = await pump(tester, const [], fail: true);
      expect(
        find.text('Could not load your jobs. Please try again.'),
        findsOneWidget,
      );
      final before = repo.loads;
      await tester.tap(find.text('Try again'));
      await tester.pumpAndSettle();
      expect(repo.loads, greaterThan(before));
    });

    testWidgets('search, category tile and More navigate', (tester) async {
      final (router, _) = await pump(tester, const []);
      await tester.tap(find.byKey(const Key('home_search')));
      await tester.pumpAndSettle();
      expect(find.text('At /find-tradie'), findsOneWidget);
      router.pop();
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('home_category_Plumbing')));
      await tester.pumpAndSettle();
      expect(find.text('At /find-tradie'), findsOneWidget);
      router.pop();
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('home_category_More')));
      await tester.pumpAndSettle();
      expect(find.text('At /categories'), findsOneWidget);
    });

    testWidgets('bell dot follows the unread notification count', (
      tester,
    ) async {
      await pump(tester, const []);
      bool dot() => tester.widget<THIconButton>(find.byType(THIconButton)).dot;
      expect(dot(), isFalse);

      final container = ProviderScope.containerOf(
        tester.element(find.byKey(const Key('homeowner_dashboard'))),
      );
      final center = container.read(notificationCenterProvider.notifier);
      await center.add(
        ThNotification(
          id: 'n1',
          title: 'Quote received',
          category: 'jobs',
          receivedAt: DateTime(2026, 11, 3, 9),
        ),
      );
      await tester.pumpAndSettle();
      expect(dot(), isTrue);

      await center.markAllRead();
      await tester.pumpAndSettle();
      expect(dot(), isFalse);
    });

    for (final empty in [true, false]) {
      testWidgets('trust note shows (empty account=$empty)', (tester) async {
        await pump(tester, [
          if (!empty) _job('r', 'Requested', title: 'Fence'),
        ]);
        expect(find.byKey(const Key('home_trust_note')), findsOneWidget);
        expect(
          find.text(
            'Pay only after you approve the final amount. '
            'Rates always include GST.',
          ),
          findsOneWidget,
        );
      });
    }

    testWidgets('past jobs show as rows with one See all', (tester) async {
      await pump(tester, [
        for (var i = 1; i <= 5; i++)
          _job(
            'p$i',
            'Completed',
            title: 'Done $i',
            created: DateTime.utc(2026, 1, i),
            total: Decimal.parse('100'),
          ),
      ]);
      expect(find.byKey(const Key('home_past_jobs')), findsOneWidget);
      expect(find.text('Past jobs'), findsOneWidget);
      // Newest three only, no expand toggle.
      for (final shown in ['Done 5', 'Done 4', 'Done 3']) {
        expect(find.text(shown), findsOneWidget);
      }
      expect(find.text('Done 2'), findsNothing);
      expect(find.byKey(const Key('home_toggle_past')), findsNothing);
      expect(find.byKey(const Key('home_see_all')), findsOneWidget);

      await tester.tap(find.byKey(const Key('home_past_job_p5')));
      await tester.pumpAndSettle();
      expect(find.text('At /jobs/p5/detail'), findsOneWidget);
    });

    testWidgets('active jobs are capped at three; See all jobs stays', (
      tester,
    ) async {
      await pump(tester, [
        for (var i = 1; i <= 5; i++) _job('a$i', 'Requested', title: 'Job $i'),
      ]);
      expect(kThHomeActiveJobsMax, 3);
      for (final shown in ['Job 1', 'Job 2', 'Job 3']) {
        expect(find.text(shown), findsOneWidget);
      }
      expect(find.text('Job 4'), findsNothing);
      expect(find.text('Job 5'), findsNothing);

      await tester.tap(find.byKey(const Key('home_see_all')));
      await tester.pumpAndSettle();
      // `context.go('/jobs')` replaces the stack, so there is nothing to pop.
      expect(find.text('At /jobs'), findsOneWidget);
    });
  });
}
