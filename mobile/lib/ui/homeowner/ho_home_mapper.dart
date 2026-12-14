// Pure mapping for the v2 homeowner home (`ho_home`, migration plan 4.1 #1).
//
// Ports the grouping / sorting rules of views/homeowner/homeowner_dashboard_view.dart
// and the status copy of views/widgets/job_status_presentation.dart without
// importing them (lib/ui/** must not import v1). No Flutter widgets here, so
// every rule is unit-testable.
import 'package:decimal/decimal.dart';
import 'package:intl/intl.dart';

import '../../models/marketplace.dart';
import '../../utils/money.dart';
import '../design/th_widgets.dart' show THBadgeKind;

bool thIsPastHomeownerJob(String status) =>
    const {'Completed', 'Cancelled', 'Expired'}.contains(status);

bool thNeedsHomeownerAttention(String status) => const {
  'AwaitingPayment',
  'PaymentReview',
  'AwaitingConfirmation',
  'Disputed',
}.contains(status);

/// Job-aware attention rule: the status-only rule plus a project job that has at
/// least one quote waiting for the homeowner (plan 10 Q2.5).
bool thJobNeedsHomeownerAttention(Job job) =>
    thNeedsHomeownerAttention(job.status) ||
    (job.hasQuoteActivity && (job.quotesReceived ?? 0) > 0);

bool thIsBookedJob(String status) =>
    status == 'Booked' || status == 'InProgress';

int _attentionPriority(String status) => switch (status) {
  'AwaitingPayment' => 0,
  'AwaitingConfirmation' => 1,
  'Disputed' => 2,
  'PaymentReview' => 3,
  _ => 4,
};

/// Jobs grouped exactly like the v1 dashboard.
class HoHomeGroups {
  const HoHomeGroups({
    required this.attention,
    required this.booked,
    required this.active,
    required this.past,
  });

  /// Needs the homeowner now, most urgent first (payment, confirmation,
  /// dispute, payment review), then earliest scheduled/created first.
  final List<Job> attention;
  final List<Job> booked;
  final List<Job> active;
  final List<Job> past;

  factory HoHomeGroups.from(List<Job> jobs) {
    final attention = jobs.where(thJobNeedsHomeownerAttention).toList();
    attention.sort((a, b) {
      final pA = _attentionPriority(a.status);
      final pB = _attentionPriority(b.status);
      if (pA != pB) return pA.compareTo(pB);
      final dateA = a.scheduledStartUtc ?? a.createdAtUtc;
      final dateB = b.scheduledStartUtc ?? b.createdAtUtc;
      if (dateA != null && dateB != null) return dateA.compareTo(dateB);
      if (dateA != null) return -1;
      if (dateB != null) return 1;
      return 0;
    });
    return HoHomeGroups(
      attention: attention,
      booked: jobs.where((j) => thIsBookedJob(j.status)).toList(),
      active: jobs
          .where(
            (j) =>
                !thIsPastHomeownerJob(j.status) &&
                !thJobNeedsHomeownerAttention(j) &&
                !thIsBookedJob(j.status),
          )
          .toList(),
      past: jobs.where((j) => thIsPastHomeownerJob(j.status)).toList(),
    );
  }
}

/// Status chip copy + tone (mirrors `JobStatusPresentation.forStatus`).
class HoStatusBadge {
  const HoStatusBadge(this.label, this.kind);
  final String label;
  final THBadgeKind kind;
}

HoStatusBadge thHomeStatusBadge(String status) => switch (status) {
  'Requested' => const HoStatusBadge('Requested', THBadgeKind.accent),
  'Matching' => const HoStatusBadge('Matching', THBadgeKind.accent),
  'AwaitingPayment' => const HoStatusBadge('Payment due', THBadgeKind.accent),
  'PaymentReview' => const HoStatusBadge('Under review', THBadgeKind.brand),
  'Booked' => const HoStatusBadge('Booked', THBadgeKind.brand),
  'InProgress' => const HoStatusBadge('In progress', THBadgeKind.brand),
  'AwaitingConfirmation' => const HoStatusBadge(
    'Action needed',
    THBadgeKind.accent,
  ),
  'Completed' => const HoStatusBadge('Completed', THBadgeKind.ok),
  'Cancelled' => const HoStatusBadge('Cancelled', THBadgeKind.brand),
  'Expired' => const HoStatusBadge('Expired', THBadgeKind.brand),
  'Disputed' => const HoStatusBadge('Disputed', THBadgeKind.danger),
  _ => const HoStatusBadge('Status unavailable', THBadgeKind.brand),
};

/// Badge for a job card: `Quotes` for a project collecting quotes, else the
/// status badge (plan 10 Q2.3).
HoStatusBadge thHomeStatusBadgeForJob(Job job) => job.hasQuoteActivity
    ? const HoStatusBadge('Quotes', THBadgeKind.ok)
    : thHomeStatusBadge(job.status);

/// Segmented progress for a job card, or null when the status has no
/// progress (cancelled / expired / disputed / unknown).
class HoProgress {
  const HoProgress({
    required this.steps,
    required this.done,
    required this.current,
  });
  final int steps;
  final int done;
  final bool current;
}

HoProgress? thHomeProgress(Job job) {
  const noProgress = {'Cancelled', 'Expired', 'Disputed'};
  if (noProgress.contains(job.status)) return null;
  if (job.usesV2Flow) {
    // v1.7: Requested → Booked → In progress → Review & approve → Pay → Completed
    const steps = 6;
    final stage = job.stage.clamp(0, steps - 1);
    return HoProgress(
      steps: steps,
      done: stage + 1,
      current: stage + 1 < steps,
    );
  }
  // Legacy flow: Requested → Booked → In progress → Done.
  const steps = 4;
  final stage = switch (job.status) {
    'Requested' || 'Matching' || 'AwaitingPayment' || 'PaymentReview' => 0,
    'Booked' => 1,
    'InProgress' || 'AwaitingConfirmation' => 2,
    'Completed' => 3,
    _ => null,
  };
  if (stage == null) return null;
  return HoProgress(steps: steps, done: stage + 1, current: stage + 1 < steps);
}

/// One-line subtitle under a job title, never inventing data.
String thHomeJobSubtitle(Job job) {
  final tradie = job.matchedTradieName?.trim();
  if (tradie != null && tradie.isNotEmpty) return tradie;
  final received = job.quotesReceived;
  if (job.hasQuoteActivity && received != null) {
    final requested = job.quotesRequested;
    if (requested == null) {
      if (received <= 0) return 'Waiting for quotes';
      return received == 1 ? '1 quote in' : '$received quotes in';
    }
    // Never print a denominator smaller than the numerator.
    return received > 0
        ? '$received of ${received > requested ? received : requested} quotes in'
        : 'Waiting for quotes';
  }
  return switch (job.status) {
    'Requested' || 'Matching' => 'Finding a tradie',
    _ => job.suburb,
  };
}

/// Content of the navy "needs your attention" hero for the most urgent job.
class HoAttentionHero {
  const HoAttentionHero({
    required this.job,
    required this.headline,
    required this.subtitle,
    required this.actionLabel,
    this.amountLabel,
  });
  final Job job;
  final String headline;
  final String subtitle;
  final String actionLabel;

  /// Null when the API has not priced the job yet (never shown as $0.00).
  final String? amountLabel;
}

HoAttentionHero? thAttentionHero(List<Job> attention) {
  if (attention.isEmpty) return null;
  final job = attention.first;
  if (job.hasQuoteActivity && !thNeedsHomeownerAttention(job.status)) {
    return HoAttentionHero(
      job: job,
      headline: 'Review quotes',
      subtitle: '${job.title} · ${thHomeJobSubtitle(job)}',
      actionLabel: 'Compare',
    );
  }
  final (headline, action) = switch (job.status) {
    'AwaitingPayment' => ('Payment due', 'Pay now'),
    'PaymentReview' => ('Payment under review', 'View status'),
    'AwaitingConfirmation' => ('Approve final amount', 'Review'),
    'Disputed' => ('Dispute in progress', 'View'),
    _ => ('Needs your attention', 'Open'),
  };
  final tradie = job.matchedTradieName?.trim();
  final amount = job.finalAmount ?? job.totalAmount ?? job.estimatedTotal;
  return HoAttentionHero(
    job: job,
    headline: headline,
    subtitle: (tradie == null || tradie.isEmpty)
        ? job.title
        : '${job.title} · $tradie',
    actionLabel: action,
    amountLabel: amount == null ? null : formatMoney(amount),
  );
}

/// Why the always-on home hero is showing. Presentation uses it only to pick
/// the eyebrow; the copy itself is already in [HoHomeHero].
enum HoHomeHeroKind { attention, booked, active, welcome }

/// Content of the navy home hero. Unlike [HoAttentionHero] this always exists:
/// when nothing needs attention it surfaces the next job, the job being
/// matched, or a browse/post prompt instead of hiding the card.
class HoHomeHero {
  const HoHomeHero({
    required this.kind,
    required this.eyebrow,
    required this.headline,
    required this.subtitle,
    required this.actionLabel,
    this.job,
    this.amountLabel,
    this.scheduledStartUtc,
  });

  final HoHomeHeroKind kind;
  final String eyebrow;
  final String headline;
  final String subtitle;
  final String actionLabel;

  /// Null only for the welcome variant, whose action opens tradie browse.
  final Job? job;

  /// Attention amount, when the API has priced the job.
  final String? amountLabel;

  /// Next appointment for the booked variant; formatted at the client.
  final DateTime? scheduledStartUtc;
}

/// Picks the most useful thing to show in the home hero, always returning one.
HoHomeHero thHomeHero(HoHomeGroups groups) {
  final attention = thAttentionHero(groups.attention);
  if (attention != null) {
    return HoHomeHero(
      kind: HoHomeHeroKind.attention,
      eyebrow: 'NEEDS YOUR ATTENTION',
      headline: attention.headline,
      subtitle: attention.subtitle,
      actionLabel: attention.actionLabel,
      job: attention.job,
      amountLabel: attention.amountLabel,
    );
  }

  final inProgress = groups.booked.where((j) => j.status == 'InProgress');
  final upcoming = groups.booked.where((j) => j.status == 'Booked').toList()
    ..sort((a, b) {
      final aT = a.scheduledStartUtc;
      final bT = b.scheduledStartUtc;
      if (aT != null && bT != null) return aT.compareTo(bT);
      if (aT != null) return -1;
      if (bT != null) return 1;
      return 0;
    });
  final booked = inProgress.isNotEmpty
      ? inProgress.first
      : (upcoming.isNotEmpty ? upcoming.first : null);
  if (booked != null) {
    final tradie = booked.matchedTradieName?.trim();
    return HoHomeHero(
      kind: HoHomeHeroKind.booked,
      eyebrow: booked.status == 'InProgress' ? 'IN PROGRESS' : 'UP NEXT',
      headline: booked.title,
      subtitle: (tradie == null || tradie.isEmpty)
          ? booked.suburb
          : '$tradie · ${booked.suburb}',
      actionLabel: 'View job',
      job: booked,
      scheduledStartUtc: booked.scheduledStartUtc,
    );
  }

  if (groups.active.isNotEmpty) {
    final job = groups.active.first;
    return HoHomeHero(
      kind: HoHomeHeroKind.active,
      eyebrow: 'YOUR JOB',
      headline: thHomeJobSubtitle(job),
      subtitle: '${job.title} · ${job.suburb}',
      actionLabel: 'View job',
      job: job,
    );
  }

  if (groups.past.isNotEmpty) {
    return const HoHomeHero(
      kind: HoHomeHeroKind.welcome,
      eyebrow: 'READY FOR THE NEXT ONE?',
      headline: 'Book your next tradie',
      subtitle: 'Browse verified locals or post a new job.',
      actionLabel: 'Find a tradie',
    );
  }

  return const HoHomeHero(
    kind: HoHomeHeroKind.welcome,
    eyebrow: 'WELCOME',
    headline: 'Your home, sorted',
    subtitle: 'Browse verified local tradies or post a job to get matched.',
    actionLabel: 'Find a tradie',
  );
}

/// Past jobs shown on the home itself; the rest sit behind "See all".
const int kThHomePastJobsMax = 3;

/// The most recent past jobs, newest first. The date is the scheduled start,
/// else the creation date; jobs with neither sort last (never invented).
List<Job> thRecentPastJobs(List<Job> past, {int max = kThHomePastJobsMax}) {
  DateTime? when(Job j) => j.scheduledStartUtc ?? j.createdAtUtc;
  final sorted = [...past]
    ..sort((a, b) {
      final x = when(a);
      final y = when(b);
      if (x == null && y == null) return 0;
      if (x == null) return 1;
      if (y == null) return -1;
      return y.compareTo(x);
    });
  return sorted.take(max).toList();
}

/// "Aroha · Plumbing · 12 Nov 2026" for a past-job row. Real fields only: the
/// tradie, the service and the date are each dropped when unknown.
String thPastJobSubtitle(Job job) {
  final tradie = job.matchedTradieName?.trim();
  final when = (job.scheduledStartUtc ?? job.createdAtUtc)?.toLocal();
  final parts = <String>[
    if (tradie != null && tradie.isNotEmpty) tradie,
    if (job.category.isNotEmpty) job.categoryShortLabel,
    if (when != null) DateFormat('d MMM y').format(when),
  ];
  return parts.isEmpty ? job.suburb : parts.join(' · ');
}

/// What a completed job cost: the final amount only, and only when positive.
/// Cancelled and expired jobs never show an amount.
Decimal? thPastJobAmount(Job job) {
  if (job.status != 'Completed') return null;
  final amount = job.finalAmount;
  return (amount != null && amount > Decimal.zero) ? amount : null;
}
