// TradieHomeScreen: v2 tradie home (migration plan 5.1, id `tr_home`, route
// `/tradie`).
//
// Hand-owned port of views/tradie/tradie_dashboard_view.dart. Same data flow:
// jobsViewModelProvider.loadTradieJobs, pending offers per Requested job,
// accept/decline through the shared OfferResponder (one POST per tap),
// availability through profileViewModelProvider.updateAvailability, SignalR
// (new match, offer lifecycle, status, reconnect) and an app-resume refresh.
// Same Keys: `tradie_dashboard`, `availability_button`, `stat_tile_*`,
// `today_card_cta`. Hosted inside ThShell, which supplies the dock.
//
// Layout mirrors the homeowner home: greeting + availability button + bell on
// top, then the blue hero (net, jobs this week, outstanding, rating, services
// offered), setup alerts, leads and booked work, the Today block only when
// something is due today, shortcuts when there is no work to show, latest
// messages and notifications, the last three completed jobs, related board
// postings, and any optional setup item.
//
// Gaps (plan G-13/G-14): no response-rate tile (no data); weekly net maps the
// server contract 1:1 and is never summed from jobs.
import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../models/marketplace.dart';
import '../../repositories/job_hub_client.dart';
import '../../viewmodels/auth_viewmodel.dart' show resolveBaseUrl;
import '../../viewmodels/direct_payment_viewmodel.dart';
import '../../viewmodels/incoming_offer_coordinator.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/offer_responder.dart';
import '../../viewmodels/payment_config_viewmodel.dart';
import '../../viewmodels/profile_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../../viewmodels/tradie_readiness_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../feedback/th_state_view.dart';
import '../shared/chat_unread_provider.dart';
import '../shared/job_live_updates.dart' show liveJobIds;
import '../shared/notification_center.dart';
import 'tr_home_feed.dart';
import 'tr_home_mapper.dart';
import 'tr_home_parts.dart';
import 'tr_fee_parts.dart' show TrFreezeBanner;
import 'tr_home_providers.dart';
import 'tr_profile_summary.dart' show trProfileRatesProvider;
import '../../utils/log.dart';

class TradieHomeScreen extends ConsumerStatefulWidget {
  const TradieHomeScreen({super.key});

  static const String route = '/tradie';

  @override
  ConsumerState<TradieHomeScreen> createState() => _TradieHomeScreenState();
}

class _TradieHomeScreenState extends ConsumerState<TradieHomeScreen>
    with WidgetsBindingObserver {
  StreamSubscription<NewJobMatchEvent>? _matchSub;
  StreamSubscription<JobStatusEvent>? _statusSub;
  StreamSubscription<OfferLifecycleEvent>? _offerSub;
  StreamSubscription<void>? _reconnectSub;

  /// Pending offers by job id. A fetched `null` means the offer lapsed; a job
  /// missing from the map is still loading.
  final Map<String, JobOffer?> _pendingOffers = {};
  bool _offersLoaded = false;

  /// Job ids with a busy accept/decline control (the OfferResponder owns the
  /// real one-command-per-job guard).
  final Set<String> _responding = {};

  bool _availabilityLoading = false;
  int? _lastUnreadMessages;
  late final JobHubClient _hub;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _hub = ref.read(jobHubClientProvider);
    // JobStatusChanged only reaches clients that joined the job's group, so
    // keep the group joined for every job on this dashboard while it shows.
    ref.listenManual<JobsState>(
      jobsViewModelProvider,
      (_, next) => unawaited(_hub.setWatchedJobs(this, liveJobIds(next.jobs))),
      fireImmediately: true,
    );
    Future.microtask(() {
      if (!mounted) return;
      unawaited(_refreshAll());
      unawaited(_initSignalR());
      unawaited(ref.read(incomingOfferCoordinatorProvider.notifier).start());
    });
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) {
      _hub.setHeartbeatEnabled(true);
      _refreshJobsAndOffers();
      ref
        ..invalidate(trHomeMessagesProvider)
        ..invalidate(tradieReadinessProvider);
    } else if (state == AppLifecycleState.paused ||
        state == AppLifecycleState.detached) {
      _hub.setHeartbeatEnabled(false);
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _hub.setHeartbeatEnabled(false);
    _matchSub?.cancel();
    _offerSub?.cancel();
    _statusSub?.cancel();
    _reconnectSub?.cancel();
    unawaited(_hub.clearWatchedJobs(this));
    super.dispose();
  }

  /// Secondary blocks (recent jobs, related postings, services) reload with
  /// the page; they fail quietly into hidden blocks.
  void _refreshExtras() {
    ref
      ..invalidate(trHomeRecentJobsProvider)
      ..invalidate(trHomeRelatedJobsProvider)
      ..invalidate(trHomeMessagesProvider)
      ..invalidate(tradieReadinessProvider)
      ..invalidate(trProfileRatesProvider);
  }

  Future<void> _refreshAll() async {
    _refreshExtras();
    await ref.read(jobsViewModelProvider.notifier).loadTradieJobs();
    if (!mounted) return;
    unawaited(ref.read(tradieEarningsProvider.notifier).load());
    await _loadPendingOffers();
  }

  Future<void> _loadPendingOffers() async {
    if (!mounted) return;
    setState(() => _offersLoaded = false);
    final repo = ref.read(jobsRepositoryProvider);
    final leads = ref
        .read(jobsViewModelProvider)
        .jobs
        .where((j) => j.status == 'Requested')
        .toList();
    final entries = await Future.wait(
      leads.map((j) async => MapEntry(j.id, await repo.getPendingOffer(j.id))),
    );
    if (!mounted) return;
    setState(() {
      _pendingOffers
        ..clear()
        ..addEntries(entries);
      _offersLoaded = true;
    });
  }

  void _refreshJobsAndOffers() {
    unawaited(
      ref
          .read(jobsViewModelProvider.notifier)
          .loadTradieJobs()
          .then((_) => _loadPendingOffers())
          .catchError((Object e, StackTrace s) {
            // The view model reports its own errors into state.
            logDebug('tr_home refresh failed: $e');
          }),
    );
  }

  Future<void> _initSignalR() async {
    final hub = ref.read(jobHubClientProvider);
    await hub.connect(baseUrl: resolveBaseUrl());
    if (!mounted) return;
    hub.setHeartbeatEnabled(true);

    _matchSub = hub.onNewJobMatch.listen((event) {
      if (!mounted) return;
      _refreshJobsAndOffers();
      THNotice.push(
        context,
        title: NoticeCopy.newJobRequest(event.title),
        body: event.title,
      );
    });

    _offerSub = hub.onOfferLifecycle.listen((event) {
      if (!mounted) return;
      switch (event.eventType) {
        case OfferEventType.created:
          // The full-screen alert (IncomingOfferHost) announces the offer;
          // this screen only refreshes its lead cards.
          _refreshJobsAndOffers();
        case OfferEventType.expired ||
            OfferEventType.declined ||
            OfferEventType.accepted ||
            OfferEventType.withdrawn ||
            OfferEventType.superseded ||
            OfferEventType.closed:
          _pendingOffers.remove(event.jobId);
          _refreshJobsAndOffers();
        case OfferEventType.exhausted || OfferEventType.unknown:
          break;
      }
    });

    _statusSub = hub.onJobStatusChanged.listen((e) {
      ref
          .read(jobsViewModelProvider.notifier)
          .applyStatusUpdate(e.jobId, e.status);
      // A completion creates a payout row: refresh the weekly summary.
      if (e.status == 'Completed' || e.status == 'AwaitingConfirmation') {
        unawaited(ref.read(tradieEarningsProvider.notifier).load());
        ref.invalidate(trHomeRecentJobsProvider);
      }
    });

    _reconnectSub = hub.onReconnected.listen((_) {
      if (!mounted) return;
      _refreshJobsAndOffers();
      unawaited(ref.read(tradieEarningsProvider.notifier).load());
    });
  }

  Future<void> _respondToLead(Job job, {required bool accept}) async {
    final offer = _pendingOffers[job.id];
    if (offer == null || _responding.contains(job.id)) return;
    setState(() => _responding.add(job.id));
    final outcome = await ref
        .read(offerResponderProvider)
        .respond(jobId: job.id, offer: offer, accept: accept);
    if (!mounted) return;
    setState(() => _responding.remove(job.id));
    switch (outcome) {
      case OfferResponseOutcome.success:
        _refreshJobsAndOffers();
      case OfferResponseOutcome.rejected:
        final code = ref.read(offerResponderProvider).lastErrorCode;
        THNotice.error(context, NoticeCopy.forOfferError(code, accept: accept));
        _refreshJobsAndOffers();
      case OfferResponseOutcome.alreadyInFlight:
        break;
    }
  }

  /// Opens a route, then re-reads what the visit may have changed.
  Future<void> _pushAndRefresh(String location) async {
    await context.push(location);
    if (!mounted) return;
    ref
      ..invalidate(trHomeMessagesProvider)
      ..invalidate(tradieReadinessProvider)
      ..invalidate(trProfileRatesProvider);
  }

  /// Optimistic availability toggle with an in-flight guard. Going offline
  /// with leads or booked work asks first.
  Future<void> _toggleAvailability(bool currentlyOnline) async {
    if (_availabilityLoading) return;
    if (currentlyOnline &&
        trNeedsOfflineConfirm(ref.read(jobsViewModelProvider).jobs)) {
      final confirmed = await showTrGoOfflineSheet(
        context,
        themeMode: ref.read(themeModeProvider),
      );
      if (!confirmed || !mounted) return;
    }
    setState(() => _availabilityLoading = true);
    var failed = false;
    try {
      final notifier = ref.read(profileViewModelProvider.notifier);
      final errorBefore = ref.read(profileViewModelProvider).error;
      await notifier.updateAvailability(!currentlyOnline);
      if (!mounted) return;
      // The view model swallows exceptions into state.error: compare.
      final errorAfter = ref.read(profileViewModelProvider).error;
      failed = errorAfter != null && errorAfter != errorBefore;
    } catch (e) {
      logDebug('tr_home availability failed: $e');
      failed = true;
    }
    if (!mounted) return;
    setState(() => _availabilityLoading = false);
    if (failed) {
      THNotice.error(
        context,
        NoticeCopy.statusUpdateFailed,
        onRetry: () => unawaited(_toggleAvailability(currentlyOnline)),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final jobsState = ref.watch(jobsViewModelProvider);
    final profileState = ref.watch(profileViewModelProvider);
    final earningsState = ref.watch(tradieEarningsProvider);
    final profile = profileState.profile;
    final online = profile?['online'] as bool? ?? false;
    final groups = TrHomeGroups.from(jobsState.jobs, DateTime.now());
    final unreadNotifications = ref.watch(
      notificationCenterProvider.select((c) => c.unreadCount),
    );

    // The shell re-counts unread chat on navigation and new messages.
    ref.listen(chatUnreadProvider, (_, next) {
      final unread = next.valueOrNull;
      if (unread == null || unread == _lastUnreadMessages) return;
      _lastUnreadMessages = unread;
      ref.invalidate(trHomeMessagesProvider);
    });

    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final body = (jobsState.isLoading && jobsState.jobs.isEmpty)
              ? const ThStateView.loading(label: 'Loading your jobs...')
              : (jobsState.error != null && jobsState.jobs.isEmpty)
              ? ThStateView.error(
                  message: 'Could not load your jobs. Please try again.',
                  onRetry: () => unawaited(_refreshAll()),
                )
              : RefreshIndicator(
                  onRefresh: _refreshAll,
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
                        child: _content(
                          jobsState: jobsState,
                          profile: profile,
                          profileLoading: profileState.isLoading,
                          earningsState: earningsState,
                          groups: groups,
                          online: online,
                          unreadNotifications: unreadNotifications,
                        ),
                      ),
                    ),
                  ),
                );
          // Status-bar icon colour comes from the app-wide, theme-aware
          // default (see THTheme.systemOverlayStyle); no per-screen override.
          return Scaffold(
            key: const Key('tradie_dashboard'),
            backgroundColor: context.th.paper,
            body: SafeArea(bottom: false, child: body),
          );
        },
      ),
    );
  }

  Widget _content({
    required JobsState jobsState,
    required Map<String, dynamic>? profile,
    required bool profileLoading,
    required TradieEarningsState earningsState,
    required TrHomeGroups groups,
    required bool online,
    required int unreadNotifications,
  }) {
    void openJob(Job j) => context.push('/tradie/jobs/${j.id}');
    final firstName = (profile?['firstName'] as String?)?.trim();
    final rating = trRating(profile);
    final textScale = MediaQuery.textScalerOf(context).scale(14.0) / 14.0;
    final services = trShowHeroServices(textScale)
        ? trServiceChips(
            ref.watch(trProfileRatesProvider).valueOrNull ?? const [],
          )
        : (names: const <String>[], more: 0);
    final recentJobs = ref.watch(trHomeRecentJobsProvider).valueOrNull;
    final relatedJobs = ref.watch(trHomeRelatedJobsProvider).valueOrNull;
    final readiness = ref.watch(tradieReadinessProvider).valueOrNull;
    final showSetupAlert = readiness != null && trShowSetupAlert(readiness);
    final messages = ref.watch(trHomeMessagesProvider).valueOrNull;
    final notices = ref.watch(notificationCenterProvider).items;
    final rates = ref.watch(trProfileRatesProvider).valueOrNull;
    // P13 (M8.5): Direct mode shows fees owed, not payouts.
    final direct =
        ref.watch(paymentConfigProvider).valueOrNull?.isDirect ?? false;
    final fees = direct ? ref.watch(tradieFeesProvider) : null;
    final feesData = fees?.valueOrNull;
    final optional = readiness == null
        ? null
        : trOptionalSetupItems(readiness).firstOrNull;
    // Shortcuts only when there is no work to show.
    final showNextStep =
        jobsState.error == null &&
        !jobsState.isLoading &&
        profile?['isVerified'] == true &&
        groups.leads.isEmpty &&
        groups.overdue.isEmpty &&
        groups.today.isEmpty &&
        groups.upcoming.isEmpty &&
        groups.awaitingPayment.isEmpty &&
        groups.disputed.isEmpty;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        TrHomeHeader(
          name: firstName,
          online: online,
          switchEnabled: !_availabilityLoading,
          onToggle: () => unawaited(_toggleAvailability(online)),
          unreadCount: unreadNotifications,
          onOpenNotifications: () => context.push('/notifications'),
        ),
        if (!online) const TrPausedBanner(),
        if (direct && feesData != null && feesData.frozen)
          TrFreezeBanner(
            overdueCount: feesData.overdueStatementCount == 0
                ? 1
                : feesData.overdueStatementCount,
            onTap: () => context.push('/tradie/fees'),
          ),
        TrHomeHero(
          net: direct ? trFeesNet(fees!) : trHeroNet(earningsState),
          netLabel: direct ? 'Fees to pay' : 'Net this week',
          onRetryEarnings: () {
            if (direct) {
              ref.invalidate(tradieFeesProvider);
            } else {
              unawaited(ref.read(tradieEarningsProvider.notifier).load());
            }
          },
          onOpenEarnings: () =>
              context.push(direct ? '/tradie/fees' : '/tradie/earnings'),
          weekJobs: trWeekJobCount(jobsState.jobs, DateTime.now()),
          pending: direct ? null : trPendingNet(earningsState),
          rating: rating,
          services: services.names,
          servicesMore: services.more,
        ),
        // The checklist alert names what is missing; the generic banner
        // covers the case where readiness could not be loaded.
        if (showSetupAlert)
          TrSetupAlert(
            readiness: readiness,
            onReview: () => unawaited(_pushAndRefresh('/tradie/setup')),
          )
        else if (trShowVerificationBanner(
          profileLoading: profileLoading,
          isVerified: profile?['isVerified'] as bool?,
        ))
          TrVerificationBanner(
            // 13b S4: the checklist shows which item is missing and opens the
            // one step that fixes it, instead of dropping the tradie at step 0.
            onReview: () => context.push('/tradie/setup'),
          ),
        TrLeadsSection(
          leads: groups.leads,
          pendingOffers: _pendingOffers,
          offersLoaded: _offersLoaded,
          hasError: jobsState.error != null,
          isFirstLoad: jobsState.isLoading && jobsState.jobs.isEmpty,
          responding: _responding,
          onAccept: (j) => unawaited(_respondToLead(j, accept: true)),
          onDecline: (j) => unawaited(_respondToLead(j, accept: false)),
          onOpen: (j) => context.push('/tradie/requests/${j.id}'),
          onExpired: _refreshJobsAndOffers,
          onRetry: () => unawaited(_refreshAll()),
        ),
        if (groups.overdue.isNotEmpty) ...[
          TrSectionLabel('Overdue', count: groups.overdue.length, accent: true),
          TrJobCards(jobs: groups.overdue, overdue: true, onTap: openJob),
        ],
        if (trShowToday(groups)) ...[
          TrSectionLabel('Today', count: groups.today.length),
          TrJobCards(jobs: groups.today, onTap: openJob),
        ],
        if (groups.upcoming.isNotEmpty)
          TrCollapsedSection(
            title: 'Upcoming',
            jobs: groups.upcoming,
            onTap: openJob,
          ),
        if (groups.awaitingPayment.isNotEmpty)
          TrCollapsedSection(
            title: 'Awaiting homeowner payment',
            jobs: groups.awaitingPayment,
            onTap: openJob,
          ),
        if (groups.disputed.isNotEmpty)
          TrCollapsedSection(
            title: 'Needs attention',
            jobs: groups.disputed,
            initiallyExpanded: true,
            onTap: openJob,
          ),
        if (showNextStep)
          TrShortcuts(
            needsServices: rates != null && rates.isEmpty,
            onBrowseJobs: () => context.push('/tradie/available-jobs'),
            onEditArea: () =>
                unawaited(_pushAndRefresh('/tradie/onboarding?step=0')),
            onEditRates: () =>
                unawaited(_pushAndRefresh('/tradie/onboarding?step=1')),
          ),
        TrInbox(
          conversations: messages,
          notifications: notices.take(kTrHomePreviewCount).toList(),
          isUnread: ref.read(notificationCenterProvider).isUnread,
          onOpenChat: (m) => unawaited(_pushAndRefresh('/chat/${m.jobId}')),
          onOpenMessages: () => context.go('/messages'),
          onOpenNotifications: () => context.push('/notifications'),
        ),
        if (recentJobs != null)
          TrRecentJobsSection(
            jobs: recentJobs,
            onTap: openJob,
            onSeeAll: () => context.go('/jobs'),
          ),
        if (relatedJobs != null)
          TrRelatedJobsSection(
            jobs: relatedJobs,
            onOpen: (j) =>
                context.push('/tradie/available-jobs/${j.id}', extra: j),
            onSeeAll: () => context.push('/tradie/available-jobs'),
          ),
        if (optional != null)
          TrOptionalSetupRow(
            item: optional,
            onTap: () => unawaited(_pushAndRefresh('/tradie/setup')),
          ),
      ],
    );
  }
}
