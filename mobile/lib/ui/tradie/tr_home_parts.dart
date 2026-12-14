// Section widgets for the v2 tradie home (`tr_home`, plan 5.1). Pure
// presentation: every callback and value comes from `tr_home_screen.dart`.
import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';

import '../../models/marketplace.dart';
import '../../utils/money.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import 'tr_available_jobs_screen.dart'
    show thBoardBudgetLabel, thBoardCloseBadge, thBoardQuotesCountLabel;
import 'tr_home_mapper.dart';
import 'tr_job_card.dart';
import 'tr_lead_card.dart';

/// Top row, same shape as the homeowner home: greeting and first name on the
/// left, then the availability button and the notification bell.
class TrHomeHeader extends StatelessWidget {
  const TrHomeHeader({
    super.key,
    this.name,
    required this.online,
    required this.switchEnabled,
    required this.onToggle,
    required this.onOpenNotifications,
    this.unreadCount = 0,
  });

  /// Tradie first name. Omitted when unknown rather than replaced by a
  /// made-up name.
  final String? name;
  final bool online;
  final bool switchEnabled;
  final VoidCallback onToggle;
  final VoidCallback onOpenNotifications;

  /// Shows a dot on the bell while > 0.
  final int unreadCount;

  @override
  Widget build(BuildContext context) {
    final hasName = name != null && name!.isNotEmpty;
    return Row(
      key: const Key('tradie_header'),
      crossAxisAlignment: CrossAxisAlignment.center,
      spacing: Space.s3,
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (hasName) ...[
                const THText(
                  'Kia ora,',
                  style: THTextStyle.meta,
                  tone: THTone.soft,
                ),
                THText(name!, style: THTextStyle.h1),
              ] else
                const THText('Kia ora', style: THTextStyle.h1),
            ],
          ),
        ),
        TrAvailabilityButton(
          key: const Key('availability_button'),
          online: online,
          onPressed: switchEnabled ? onToggle : null,
        ),
        THIconButton(
          icon: Icons.notifications_rounded,
          kind: THButtonKind.secondary,
          dot: unreadCount > 0,
          semanticLabel: unreadCount > 0
              ? 'Notifications, $unreadCount unread'
              : 'Notifications',
          onPressed: onOpenNotifications,
        ),
      ],
    );
  }
}

/// One button that both shows and flips availability: filled green while
/// online, outlined while offline.
class TrAvailabilityButton extends StatelessWidget {
  const TrAvailabilityButton({super.key, required this.online, this.onPressed});
  final bool online;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final foreground = online ? c.onHero : c.textSoft;
    return thTestIdWrap(
      Semantics(
        button: true,
        enabled: onPressed != null,
        toggled: online,
        label: online
            ? 'Online, accepting new job offers'
            : 'Offline, not accepting new job offers',
        onTap: onPressed,
        excludeSemantics: true,
        child: Material(
          color: online ? c.success : c.surface,
          shape: StadiumBorder(
            side: BorderSide(color: online ? c.success : c.line),
          ),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            onTap: onPressed,
            child: ConstrainedBox(
              constraints: const BoxConstraints(minHeight: Sizes.tapMin),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: Space.s3),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  spacing: Space.s1_5,
                  children: [
                    Icon(
                      Icons.power_settings_new_rounded,
                      size: Sizes.icon,
                      color: foreground,
                    ),
                    Text(
                      online ? 'Online' : 'Offline',
                      key: const Key('availability_status'),
                      style: THType.meta.copyWith(
                        color: foreground,
                        fontWeight: FW.semibold,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
      key,
    );
  }
}

/// Smallest hero-stat tile width before the stat row stacks.
const double _kHeroStatMinWidth = 96.0;

/// Narrowest hero content that still fits the net figure and the stat column
/// side by side (a 320 px phone falls below it).
const double _kHeroSideBySideMinWidth = 260.0;

/// Blue hero: weekly net, then the week's stats (jobs this week, outstanding,
/// rating) and, while there is room, the services the tradie offers. Only
/// stats backed by a real value are drawn (plan G-13): no placeholders.
class TrHomeHero extends StatelessWidget {
  const TrHomeHero({
    super.key,
    required this.net,
    required this.onRetryEarnings,
    this.onOpenEarnings,
    required this.weekJobs,
    required this.pending,
    this.rating,
    this.services = const [],
    this.servicesMore = 0,
  });

  final TrHeroNet net;
  final VoidCallback onRetryEarnings;

  /// Opens the earnings page; null while `tr_earnings` is not enabled.
  final VoidCallback? onOpenEarnings;
  final int weekJobs;
  final Decimal? pending;
  final ({String score, int count})? rating;

  /// Offered service names to show; empty hides the block.
  final List<String> services;

  /// Services beyond [services], shown as a "+N" chip.
  final int servicesMore;

  @override
  Widget build(BuildContext context) {
    final netText = switch (net.kind) {
      TrNetKind.loading => '…',
      TrNetKind.error => 'Unavailable — tap to retry',
      TrNetKind.unavailable => 'Not available',
      TrNetKind.loaded => formatMoney(net.amount!),
    };
    final isMoney = net.kind == TrNetKind.loaded;
    final stats = <_HeroStat>[
      _HeroStat(
        value: '$weekJobs',
        label: 'Jobs',
        semanticLabel: 'Jobs this week',
      ),
      if (pending != null)
        _HeroStat(
          key: const Key('stat_tile_pending'),
          value: formatMoney(pending!),
          label: 'Outstanding',
        ),
      if (rating != null)
        _HeroStat(
          key: const Key('stat_tile_rating'),
          value: rating!.score,
          label: 'Rating',
        ),
    ];
    final netBlock = Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        const THText(
          'Net this week',
          style: THTextStyle.meta,
          tone: THTone.onHeroSoft,
        ),
        InkWell(
          onTap: net.kind == TrNetKind.error ? onRetryEarnings : onOpenEarnings,
          // A long amount shrinks to its half of the hero instead of
          // wrapping mid-number.
          child: isMoney
              ? FittedBox(
                  fit: BoxFit.scaleDown,
                  alignment: AlignmentDirectional.centerStart,
                  child: THText(
                    netText,
                    style: THTextStyle.moneyLg,
                    tone: THTone.onHero,
                  ),
                )
              : THText(netText, style: THTextStyle.title, tone: THTone.onHero),
        ),
      ],
    );
    return THHero(
      key: const Key('tradie_hero'),
      children: [
        LayoutBuilder(
          builder: (context, box) {
            // Net on the left, stat tiles stacked on the right. Narrow phones
            // and large text fall back to net above the tiles.
            final textScale =
                MediaQuery.textScalerOf(context).scale(14.0) / 14.0;
            if (box.maxWidth >= _kHeroSideBySideMinWidth && textScale <= 1.3) {
              return Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                spacing: Space.s3,
                children: [
                  Expanded(flex: 5, child: netBlock),
                  Expanded(
                    flex: 4,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      spacing: Space.s2,
                      children: stats,
                    ),
                  ),
                ],
              );
            }
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                netBlock,
                const SizedBox(height: Space.s4),
                _HeroStats(stats: stats),
              ],
            );
          },
        ),
        if (services.isNotEmpty) ...[
          const SizedBox(height: Space.s4),
          const THText(
            'Services offered',
            style: THTextStyle.meta,
            tone: THTone.onHeroSoft,
          ),
          const SizedBox(height: Space.s2),
          Wrap(
            key: const Key('hero_services'),
            spacing: Space.s1_5,
            runSpacing: Space.s1_5,
            children: [
              for (final name in services)
                THBadge(name, kind: THBadgeKind.glass),
              if (servicesMore > 0)
                THBadge('+$servicesMore', kind: THBadgeKind.glass),
            ],
          ),
        ],
      ],
    );
  }
}

/// Lays the stat tiles in one equal-width row, or stacks them when a row
/// would squeeze a tile below [_kHeroStatMinWidth] (narrow screens, big text).
class _HeroStats extends StatelessWidget {
  const _HeroStats({required this.stats});
  final List<_HeroStat> stats;

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (context, box) {
        const gap = Space.s2_5;
        final perRow = stats.length;
        final needed = perRow * _kHeroStatMinWidth + (perRow - 1) * gap;
        if (box.maxWidth >= needed) {
          // IntrinsicHeight: a stretch row inside the scrolling column would
          // force an infinite height (same fix as auth_common.dart).
          return IntrinsicHeight(
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: gap,
              children: [for (final s in stats) Expanded(child: s)],
            ),
          );
        }
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: gap,
          children: stats,
        );
      },
    );
  }
}

class _HeroStat extends StatelessWidget {
  const _HeroStat({
    super.key,
    required this.value,
    required this.label,
    this.semanticLabel,
  });
  final String value;
  final String label;

  /// Spoken label when [label] is shortened for space.
  final String? semanticLabel;

  @override
  Widget build(BuildContext context) => Semantics(
    container: true,
    label: '${semanticLabel ?? label}: $value',
    excludeSemantics: true,
    child: DecoratedBox(
      decoration: BoxDecoration(
        color: context.th.onHero.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular(Radii.control),
      ),
      child: Padding(
        padding: const EdgeInsets.all(Space.s3),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            FittedBox(
              fit: BoxFit.scaleDown,
              alignment: AlignmentDirectional.centerStart,
              child: THText(
                value,
                style: THTextStyle.money,
                tone: THTone.onHero,
              ),
            ),
            THText(
              label,
              style: THTextStyle.meta,
              tone: THTone.onHeroSoft,
              size: 12.0,
            ),
          ],
        ),
      ),
    ),
  );
}

/// "You're currently paused" banner (copy from v1).
class TrPausedBanner extends StatelessWidget {
  const TrPausedBanner({super.key});

  @override
  Widget build(BuildContext context) => const THCard(
    tone: THCardTone.accent,
    padding: Space.s3,
    children: [
      Row(
        crossAxisAlignment: CrossAxisAlignment.center,
        spacing: Space.s2,
        children: [
          THIcon(Icons.pause_circle_outline_rounded, tone: THTone.accent),
          Expanded(
            child: THText(
              'You’re currently paused. Toggle back on to receive new job '
              'offers.',
              style: THTextStyle.meta,
            ),
          ),
        ],
      ),
    ],
  );
}

/// "Not verified yet" banner with a link into the setup wizard.
class TrVerificationBanner extends StatelessWidget {
  const TrVerificationBanner({super.key, required this.onReview});
  final VoidCallback onReview;

  @override
  Widget build(BuildContext context) => THCard(
    tone: THCardTone.accent,
    padding: Space.s4,
    children: [
      const THText('Not verified yet', style: THTextStyle.title),
      const SizedBox(height: Space.s1),
      const THText(
        'Upload a licence or insurance so an admin can approve you. '
        'Unverified tradies are never matched to jobs.',
        style: THTextStyle.meta,
        tone: THTone.soft,
      ),
      const SizedBox(height: Space.s3),
      THButton(
        label: 'Review my setup',
        kind: THButtonKind.accent,
        size: THButtonSize.sm,
        onPressed: onReview,
      ),
    ],
  );
}

/// Section heading with an optional count badge.
class TrSectionLabel extends StatelessWidget {
  const TrSectionLabel(
    this.title, {
    super.key,
    this.count,
    this.accent = false,
  });
  final String title;
  final int? count;
  final bool accent;

  @override
  Widget build(BuildContext context) => Row(
    crossAxisAlignment: CrossAxisAlignment.center,
    children: [
      Expanded(child: THText(title, style: THTextStyle.title)),
      if (count != null && count! > 0)
        THBadge(
          '$count',
          kind: accent ? THBadgeKind.accent : THBadgeKind.brand,
        ),
    ],
  );
}

/// New leads: hidden when loaded, empty and error-free; checking row on first
/// load; error row with retry; otherwise one animated lead card per lead.
class TrLeadsSection extends StatelessWidget {
  const TrLeadsSection({
    super.key,
    required this.leads,
    required this.pendingOffers,
    required this.offersLoaded,
    required this.hasError,
    required this.isFirstLoad,
    required this.responding,
    required this.onAccept,
    required this.onDecline,
    required this.onOpen,
    required this.onExpired,
    required this.onRetry,
  });

  final List<Job> leads;
  final Map<String, JobOffer?> pendingOffers;
  final bool offersLoaded;
  final bool hasError;
  final bool isFirstLoad;
  final Set<String> responding;
  final void Function(Job) onAccept;
  final void Function(Job) onDecline;
  final void Function(Job) onOpen;
  final VoidCallback onExpired;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    if (isFirstLoad) {
      return const THCard(
        children: [THText('Checking for new leads…', style: THTextStyle.meta)],
      );
    }
    if (hasError && leads.isEmpty) {
      return THCard(
        children: [
          const THText(
            'Could not load new leads.',
            style: THTextStyle.meta,
            tone: THTone.danger,
          ),
          const SizedBox(height: Space.s2),
          THButton(
            label: 'Try again',
            kind: THButtonKind.secondary,
            size: THButtonSize.sm,
            onPressed: onRetry,
          ),
        ],
      );
    }
    if (leads.isEmpty) return const SizedBox.shrink();
    final duration = THMotion.duration(context, THDurations.base);
    return AnimatedSize(
      duration: duration,
      alignment: Alignment.topCenter,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: Space.s2_5,
        children: [
          TrSectionLabel('New leads', count: leads.length, accent: true),
          for (final job in leads)
            AnimatedSwitcher(
              key: ValueKey<String>('lead_${job.id}'),
              duration: duration,
              child: TrLeadCard(
                key: ValueKey<String>('lead_card_${job.id}'),
                job: job,
                offer: pendingOffers[job.id],
                offerChecked: offersLoaded && pendingOffers.containsKey(job.id),
                busy: responding.contains(job.id),
                onAccept: () => onAccept(job),
                onDecline: () => onDecline(job),
                onOpen: () => onOpen(job),
                onExpired: onExpired,
              ),
            ),
        ],
      ),
    );
  }
}

/// A heading plus one [TrJobCard] per job.
class TrJobCards extends StatelessWidget {
  const TrJobCards({
    super.key,
    required this.jobs,
    required this.onTap,
    this.overdue = false,
  });
  final List<Job> jobs;
  final void Function(Job) onTap;
  final bool overdue;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    spacing: Space.s2_5,
    children: [
      for (final job in jobs)
        TrJobCard(
          key: ValueKey<String>('job_card_${job.id}'),
          job: job,
          isOverdueOverride: overdue ? true : null,
          onTap: () => onTap(job),
        ),
    ],
  );
}

/// Collapsible group (Upcoming / Awaiting payment / Needs attention).
class TrCollapsedSection extends StatefulWidget {
  const TrCollapsedSection({
    super.key,
    required this.title,
    required this.jobs,
    required this.onTap,
    this.initiallyExpanded = false,
  });
  final String title;
  final List<Job> jobs;
  final void Function(Job) onTap;
  final bool initiallyExpanded;

  @override
  State<TrCollapsedSection> createState() => _TrCollapsedSectionState();
}

class _TrCollapsedSectionState extends State<TrCollapsedSection> {
  late bool _open = widget.initiallyExpanded;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    spacing: Space.s2_5,
    children: [
      Semantics(
        button: true,
        expanded: _open,
        label: '${widget.title}, ${widget.jobs.length}',
        excludeSemantics: true,
        child: InkWell(
          onTap: () => setState(() => _open = !_open),
          child: ConstrainedBox(
            constraints: const BoxConstraints(minHeight: Sizes.tapMin),
            child: Row(
              children: [
                Expanded(
                  child: TrSectionLabel(
                    widget.title,
                    count: widget.jobs.length,
                  ),
                ),
                const SizedBox(width: Space.s2),
                THIcon(
                  _open ? Icons.expand_less_rounded : Icons.expand_more_rounded,
                  tone: THTone.soft,
                ),
              ],
            ),
          ),
        ),
      ),
      if (_open) TrJobCards(jobs: widget.jobs, onTap: widget.onTap),
    ],
  );
}

/// Last completed jobs, newest first, with a link to the full list. Hidden
/// when the tradie has none (nothing is invented).
class TrRecentJobsSection extends StatelessWidget {
  const TrRecentJobsSection({
    super.key,
    required this.jobs,
    required this.onTap,
    required this.onSeeAll,
  });
  final List<Job> jobs;
  final void Function(Job) onTap;
  final VoidCallback onSeeAll;

  @override
  Widget build(BuildContext context) {
    if (jobs.isEmpty) return const SizedBox.shrink();
    return Column(
      key: const Key('recent_jobs_section'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        const TrSectionLabel('Recent jobs'),
        TrJobCards(jobs: jobs, onTap: onTap),
        THButton(
          key: const Key('home_see_all_jobs'),
          label: 'See all jobs',
          kind: THButtonKind.ghost,
          size: THButtonSize.sm,
          onPressed: onSeeAll,
        ),
      ],
    );
  }
}

/// Open board projects that match the tradie's services (the server filters by
/// service, radius and licence). Hidden when there are none or the load failed.
class TrRelatedJobsSection extends StatelessWidget {
  const TrRelatedJobsSection({
    super.key,
    required this.jobs,
    required this.onOpen,
    required this.onSeeAll,
  });
  final List<AvailableJob> jobs;
  final void Function(AvailableJob) onOpen;
  final VoidCallback onSeeAll;

  @override
  Widget build(BuildContext context) {
    if (jobs.isEmpty) return const SizedBox.shrink();
    return Column(
      key: const Key('related_jobs_section'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        const TrSectionLabel('Jobs matching your services'),
        for (final job in jobs)
          _RelatedJobCard(job: job, onTap: () => onOpen(job)),
        THButton(
          key: const Key('home_see_all_open_jobs'),
          label: 'See all open jobs',
          kind: THButtonKind.ghost,
          size: THButtonSize.sm,
          onPressed: onSeeAll,
        ),
      ],
    );
  }
}

class _RelatedJobCard extends StatelessWidget {
  const _RelatedJobCard({required this.job, required this.onTap});
  final AvailableJob job;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final suburb = job.suburb?.trim().isNotEmpty == true
        ? job.suburb!.trim()
        : 'Nearby';
    final meta = [
      suburb,
      if (job.distanceKm != null) '${job.distanceKm!.toStringAsFixed(1)} km',
      thBoardQuotesCountLabel(job.quotesReceived),
    ].join(' · ');
    final budget = thBoardBudgetLabel(job.budgetMin, job.budgetMax);
    final closes = thBoardCloseBadge(job.quotesCloseAtUtc);
    return Semantics(
      button: true,
      label: '${job.title}, $meta, budget $budget',
      excludeSemantics: true,
      child: InkWell(
        key: Key('related_job_${job.id}'),
        borderRadius: BorderRadius.circular(Radii.card),
        onTap: onTap,
        child: THCard(
          padding: Space.s3_5,
          children: [
            Wrap(
              spacing: Space.s1_5,
              runSpacing: Space.s1_5,
              children: [
                THBadge(job.categoryShortLabel, kind: THBadgeKind.brand),
                if (closes.isNotEmpty)
                  THBadge(
                    closes,
                    kind: THBadgeKind.accent,
                    icon: Icons.schedule_rounded,
                  ),
              ],
            ),
            const SizedBox(height: Space.s2),
            THText(job.title, style: THTextStyle.title),
            const SizedBox(height: Space.s1),
            THText(meta, style: THTextStyle.meta, tone: THTone.soft),
            if (job.budgetMin != null || job.budgetMax != null) ...[
              const SizedBox(height: Space.s1),
              THText(budget, style: THTextStyle.meta, bold: true),
            ],
          ],
        ),
      ),
    );
  }
}

/// Confirm sheet shown when going offline with leads or booked work.
/// Resolves true only on "Go offline". The sheet route sits above the
/// screen's [ThScope], so it re-applies the scope itself.
Future<bool> showTrGoOfflineSheet(
  BuildContext context, {
  required ThemeMode themeMode,
}) async {
  final result = await showModalBottomSheet<bool>(
    context: context,
    useRootNavigator: true,
    isScrollControlled: true,
    backgroundColor: Colors.transparent,
    builder: (sheetContext) =>
        ThScope(themeMode: themeMode, child: const _TrGoOfflineSheet()),
  );
  return result ?? false;
}

class _TrGoOfflineSheet extends StatelessWidget {
  const _TrGoOfflineSheet();

  @override
  Widget build(BuildContext context) => DecoratedBox(
    decoration: BoxDecoration(
      color: context.th.surface,
      borderRadius: const BorderRadius.vertical(
        top: Radius.circular(Radii.sheet),
      ),
    ),
    child: SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(Space.s5),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const THText('Go offline?', style: THTextStyle.h2),
            const SizedBox(height: Space.s2),
            const THText(
              'You have active or booked jobs. Going offline means no new '
              'leads, but your current jobs are unaffected.',
              style: THTextStyle.body,
              tone: THTone.soft,
            ),
            const SizedBox(height: Space.s5),
            Row(
              spacing: Space.s3,
              children: [
                Expanded(
                  child: THButton(
                    label: 'Cancel',
                    kind: THButtonKind.secondary,
                    onPressed: () => Navigator.of(context).pop(false),
                  ),
                ),
                Expanded(
                  child: THButton(
                    label: 'Go offline',
                    onPressed: () => Navigator.of(context).pop(true),
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
    ),
  );
}
