// ThHomeScreen: v2 homeowner home (migration plan 4.1 #1, id `ho_home`,
// route `/home`).
//
// Hand-owned port of views/homeowner/homeowner_dashboard_view.dart. Same data
// flow: jobsViewModelProvider.loadHomeownerJobs on entry and pull-to-refresh,
// SignalR job-status events applied through applyStatusUpdate, first name from
// profileViewModelProvider. Same grouping (attention / booked / active / past),
// same card navigation (see ho_job_navigation.dart) and the same Key
// `homeowner_dashboard`. Hosted inside ThShell, which supplies the dock.
//
// API gaps (plan §4.1, G-3 / G-5 / G-13): the navy home hero is derived
// client-side from job statuses and is always shown — attention job first, then
// the next booked/active job, then a browse prompt. The mockup's "Top rated
// near you" list is still omitted, not invented: `GET /api/services/search`
// (ServiceSearchResultDto) returns name, rate and distance but no rating or
// review count, needs a serviceId, and the home screen has no search location.
// The fix-plan default for D-7 assumed a rating in that DTO; see G-13.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:intl/intl.dart';

import '../../models/marketplace.dart';
import '../../repositories/job_hub_client.dart';
import '../../viewmodels/auth_viewmodel.dart' show resolveBaseUrl;
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/profile_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../shared/job_live_updates.dart' show liveJobIds;
import '../shared/notification_center.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_state_view.dart';
import 'ho_home_mapper.dart';
import 'ho_job_card.dart';
import 'ho_job_navigation.dart';
import 'ho_past_jobs.dart';

/// Quick categories shown as tiles. Labels double as the `/find-tradie` seed
/// (the browse screen matches categories case-insensitively).
const List<(IconData, String)> kThHomeCategories = [
  (Icons.water_drop_rounded, 'Plumbing'),
  (Icons.bolt_rounded, 'Electrical'),
  (Icons.hardware_rounded, 'Carpentry'),
  (Icons.format_paint_rounded, 'Painting'),
  (Icons.eco_rounded, 'Gardening'),
  (Icons.auto_awesome_rounded, 'Cleaning'),
  (Icons.roofing_rounded, 'Roofing'),
];

/// Active jobs shown on the home screen; the rest sit behind "See all jobs"
/// (fix plan §4.3.1: max 3 cards + See all).
const int kThHomeActiveJobsMax = 3;

class ThHomeScreen extends ConsumerStatefulWidget {
  const ThHomeScreen({super.key});

  @override
  ConsumerState<ThHomeScreen> createState() => _ThHomeScreenState();
}

class _ThHomeScreenState extends ConsumerState<ThHomeScreen> {
  StreamSubscription<JobStatusEvent>? _statusSubscription;
  late final JobHubClient _hub;

  @override
  void initState() {
    super.initState();
    Future.microtask(
      () => ref.read(jobsViewModelProvider.notifier).loadHomeownerJobs(),
    );
    _hub = ref.read(jobHubClientProvider);
    // JobStatusChanged only reaches clients that joined the job's group, so
    // keep the group joined for every job on this list while it is showing.
    ref.listenManual<JobsState>(
      jobsViewModelProvider,
      (_, next) => unawaited(_hub.setWatchedJobs(this, liveJobIds(next.jobs))),
      fireImmediately: true,
    );
    _initSignalR();
  }

  Future<void> _initSignalR() async {
    final hub = _hub;
    await hub.connect(baseUrl: resolveBaseUrl());
    if (!mounted) return;
    _statusSubscription = hub.onJobStatusChanged.listen((e) {
      ref
          .read(jobsViewModelProvider.notifier)
          .applyStatusUpdate(e.jobId, e.status);
    });
  }

  @override
  void dispose() {
    _statusSubscription?.cancel();
    unawaited(_hub.clearWatchedJobs(this));
    super.dispose();
  }

  Future<void> _reload() =>
      ref.read(jobsViewModelProvider.notifier).loadHomeownerJobs();

  @override
  Widget build(BuildContext context) {
    final jobsState = ref.watch(jobsViewModelProvider);
    final profile = ref.watch(profileViewModelProvider).profile;
    final firstName = (profile?['firstName'] as String? ?? '').trim();
    final groups = HoHomeGroups.from(jobsState.jobs);
    final hero = thHomeHero(groups);
    final unreadNotifications = ref.watch(
      notificationCenterProvider.select((c) => c.unreadCount),
    );

    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final c = context.th;

          Widget body;
          if (jobsState.isLoading && jobsState.jobs.isEmpty) {
            body = const ThStateView.loading(label: 'Loading your jobs...');
          } else if (jobsState.error != null && jobsState.jobs.isEmpty) {
            body = ThStateView.error(
              message: 'Could not load your jobs. Please try again.',
              onRetry: _reload,
            );
          } else {
            body = RefreshIndicator(
              onRefresh: _reload,
              child: SingleChildScrollView(
                physics: const AlwaysScrollableScrollPhysics(),
                padding: EdgeInsets.fromLTRB(
                  Sizes.gutter,
                  Space.s1_5,
                  Sizes.gutter,
                  thDockClearance(context),
                ),
                child: Center(
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 760),
                    child: _Content(
                      firstName: firstName,
                      hasUnread: unreadNotifications > 0,
                      hasRefreshError: jobsState.error != null,
                      onRetry: _reload,
                      hero: hero,
                      groups: groups,
                      isEmpty: jobsState.jobs.isEmpty,
                    ),
                  ),
                ),
              ),
            );
          }

          return Scaffold(
            key: const Key('homeowner_dashboard'),
            backgroundColor: c.paper,
            body: SafeArea(bottom: false, child: body),
          );
        },
      ),
    );
  }
}

class _Content extends StatelessWidget {
  const _Content({
    required this.firstName,
    required this.hasUnread,
    required this.hasRefreshError,
    required this.onRetry,
    required this.hero,
    required this.groups,
    required this.isEmpty,
  });

  final String firstName;
  final bool hasUnread;
  final bool hasRefreshError;
  final Future<void> Function() onRetry;
  final HoHomeHero hero;
  final HoHomeGroups groups;
  final bool isEmpty;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        _Greeting(firstName: firstName, hasUnread: hasUnread),
        if (hasRefreshError) _RefreshNotice(onRetry: onRetry),
        _HomeHero(hero: hero),
        Semantics(
          identifier: 'home_search',
          child: InkWell(
            key: const Key('home_search'),
            borderRadius: BorderRadius.circular(Radii.control),
            onTap: () => context.push('/find-tradie'),
            child: Semantics(
              button: true,
              label: 'Search for a tradie',
              excludeSemantics: true,
              child: const THField(
                value: 'What needs doing?',
                icon: Icons.search_rounded,
                placeholder: true,
              ),
            ),
          ),
        ),
        const _CategoryGrid(),
        if (isEmpty) ...[
          const _EmptyPost(),
        ] else ...[
          if (groups.attention.length > 1)
            _Section(
              title: 'Needs your attention',
              jobs: groups.attention.skip(1).toList(),
            ),
          if (groups.booked.isNotEmpty)
            _Section(title: 'Booked', jobs: groups.booked),
          if (groups.active.isNotEmpty)
            _Section(
              title: 'Active jobs',
              jobs: groups.active.take(kThHomeActiveJobsMax).toList(),
            ),
          // Past jobs: the last few as compact rows with one "See all".
          // With no past jobs the same entry point stays as a plain button.
          if (groups.past.isNotEmpty)
            HoPastJobsSection(
              recent: thRecentPastJobs(groups.past),
              total: groups.past.length,
              onSeeAll: () => context.go('/jobs'),
            )
          else
            THButton(
              key: const Key('home_see_all'),
              label: 'See all jobs',
              kind: THButtonKind.ghost,
              size: THButtonSize.sm,
              onPressed: () => context.go('/jobs'),
            ),
        ],
        const _TrustNote(),
      ],
    );
  }
}

List<Widget> _jobCards(List<Job> jobs) => [
  for (final j in jobs) HoJobCard(key: ValueKey(j.id), job: j),
];

class _Greeting extends StatelessWidget {
  const _Greeting({required this.firstName, required this.hasUnread});
  final String firstName;

  /// The bell shows its dot only while the notification centre holds unread
  /// items (fix plan §4.3.1); it used to be drawn unconditionally.
  final bool hasUnread;

  @override
  Widget build(BuildContext context) {
    final hasName = firstName.isNotEmpty;
    return Row(
      key: const Key('homeowner_hero'),
      crossAxisAlignment: CrossAxisAlignment.center,
      spacing: Space.s3,
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (hasName) ...[
                THText('Kia ora,', style: THTextStyle.meta, tone: THTone.soft),
                THText(firstName, style: THTextStyle.h1),
              ] else
                THText('Kia ora', style: THTextStyle.h1),
            ],
          ),
        ),
        THIconButton(
          icon: Icons.notifications_rounded,
          kind: THButtonKind.secondary,
          dot: hasUnread,
          semanticLabel: 'Notifications',
          onPressed: () => context.push('/notifications'),
        ),
      ],
    );
  }
}

class _RefreshNotice extends StatelessWidget {
  const _RefreshNotice({required this.onRetry});
  final Future<void> Function() onRetry;

  @override
  Widget build(BuildContext context) {
    return THCard(
      tone: THCardTone.danger,
      padding: Space.s3_5,
      children: [
        Row(
          spacing: Space.s2_5,
          children: [
            const THIcon(
              Icons.wifi_off_rounded,
              size: 18.0,
              tone: THTone.danger,
            ),
            const Expanded(
              child: THText(
                "Couldn't refresh your jobs.",
                style: THTextStyle.meta,
              ),
            ),
            THButton(
              key: const Key('home_retry'),
              label: 'Retry',
              kind: THButtonKind.ghost,
              size: THButtonSize.sm,
              fullWidth: false,
              onPressed: onRetry,
            ),
          ],
        ),
      ],
    );
  }
}

class _HomeHero extends StatelessWidget {
  const _HomeHero({required this.hero});
  final HoHomeHero hero;

  @override
  Widget build(BuildContext context) {
    final scheduled = hero.scheduledStartUtc?.toLocal();
    final value =
        hero.amountLabel ??
        (scheduled == null ? null : DateFormat.MMMEd().format(scheduled));
    final note = hero.amountLabel != null
        ? 'Incl. GST'
        : (scheduled == null ? null : DateFormat.jm().format(scheduled));

    final action = THButton(
      key: const Key('home_hero_action'),
      label: hero.actionLabel,
      kind: THButtonKind.inverse,
      size: THButtonSize.sm,
      fullWidth: false,
      onPressed: () {
        final job = hero.job;
        if (job == null) {
          context.push('/find-tradie');
        } else {
          thOpenHomeownerJob(context, job);
        }
      },
    );
    final title = [
      THText(hero.headline, style: THTextStyle.h2, tone: THTone.onHero),
      THText(hero.subtitle, style: THTextStyle.meta, tone: THTone.onHeroSoft),
    ];
    // With no amount or date, the button sits beside the title instead of on
    // an empty row. Large text keeps the stacked layout.
    final compact =
        value == null && MediaQuery.textScalerOf(context).scale(10) < 13;

    return THHero(
      children: [
        THText(hero.eyebrow, style: THTextStyle.label, tone: THTone.gold),
        const SizedBox(height: Space.s2),
        if (compact)
          Row(
            crossAxisAlignment: CrossAxisAlignment.end,
            spacing: Space.s3,
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: title,
                ),
              ),
              action,
            ],
          )
        else ...[
          ...title,
          const SizedBox(height: Space.s4),
          Row(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Expanded(
                child: value == null
                    ? const SizedBox.shrink()
                    : Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          THText(
                            value,
                            style: THTextStyle.moneyLg,
                            tone: THTone.onHero,
                          ),
                          if (note != null)
                            THText(
                              note,
                              style: THTextStyle.meta,
                              tone: THTone.onHeroSoft,
                              size: 11.5,
                            ),
                        ],
                      ),
              ),
              action,
            ],
          ),
        ],
      ],
    );
  }
}

class _CategoryGrid extends StatelessWidget {
  const _CategoryGrid();

  @override
  Widget build(BuildContext context) {
    Widget tile(IconData icon, String label, VoidCallback onTap) => Semantics(
      button: true,
      label: label,
      excludeSemantics: true,
      child: InkWell(
        key: Key('home_category_$label'),
        borderRadius: BorderRadius.circular(Radii.tile),
        onTap: onTap,
        child: THTile(
          icon,
          label: label,
          outlined: icon == Icons.more_horiz_rounded,
        ),
      ),
    );

    return THGrid(
      columns: 4,
      spacing: Space.s2_5,
      children: [
        for (final (icon, label) in kThHomeCategories)
          tile(icon, label, () => context.push('/find-tradie', extra: label)),
        tile(
          Icons.more_horiz_rounded,
          'More',
          () => context.push('/categories'),
        ),
      ],
    );
  }
}

class _Section extends StatelessWidget {
  const _Section({required this.title, required this.jobs});
  final String title;
  final List<Job> jobs;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        const SizedBox(height: Space.s1),
        Semantics(header: true, child: THText(title, style: THTextStyle.title)),
        ..._jobCards(jobs),
      ],
    );
  }
}

/// Static reassurance from the mockup (fix plan §4.3.1). Copy mirrors
/// `docs/design/mobile/ast/screens.mjs` `ho_home`; no figure or claim beyond what
/// SPECS/MVP state (pay after approval, rates incl. GST).
class _TrustNote extends StatelessWidget {
  const _TrustNote();

  @override
  Widget build(BuildContext context) {
    return THCard(
      key: const Key('home_trust_note'),
      padding: Space.s3_5,
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          spacing: Space.s2_5,
          children: [
            const THIcon(
              Icons.info_outline_rounded,
              size: 18.0,
              tone: THTone.brand,
            ),
            const Expanded(
              child: THText(
                'Pay only after you approve the final amount. '
                'Rates always include GST.',
                style: THTextStyle.meta,
              ),
            ),
          ],
        ),
      ],
    );
  }
}

class _EmptyPost extends StatelessWidget {
  const _EmptyPost();

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        const SizedBox(height: Space.s2),
        const THText(
          'Find a tradie you can trust',
          style: THTextStyle.h2,
          align: TextAlign.center,
        ),
        const THText(
          'Describe your job and get matched with a local tradie in minutes.',
          style: THTextStyle.body,
          tone: THTone.soft,
          align: TextAlign.center,
        ),
        THButton(
          key: const Key('home_post_job'),
          label: 'Post a job',
          kind: THButtonKind.accent,
          onPressed: () => context.push('/jobs/new'),
        ),
      ],
    );
  }
}
