// Past jobs block of the v2 homeowner home (`ho_home`): the last few finished
// jobs as compact rows in one card, with a single "See all" entry point. It
// replaces the old "Past jobs (n)" toggle that expanded full job cards, and
// the separate floating "See all jobs" button.
import 'package:flutter/material.dart';

import '../../models/marketplace.dart';
import '../../utils/money.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import 'ho_home_mapper.dart';
import 'ho_job_navigation.dart';

/// Header (title, count, "See all") plus up to [kThHomePastJobsMax] rows.
class HoPastJobsSection extends StatelessWidget {
  const HoPastJobsSection({
    super.key,
    required this.recent,
    required this.total,
    required this.onSeeAll,
  });

  /// Newest-first slice from [thRecentPastJobs].
  final List<Job> recent;

  /// All past jobs, for the count badge.
  final int total;
  final VoidCallback onSeeAll;

  @override
  Widget build(BuildContext context) {
    return Column(
      key: const Key('home_past_jobs'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.center,
          spacing: Space.s2,
          children: [
            Expanded(
              child: Row(
                spacing: Space.s2,
                children: [
                  Flexible(
                    child: Semantics(
                      header: true,
                      child: const THText(
                        'Past jobs',
                        style: THTextStyle.title,
                      ),
                    ),
                  ),
                  THBadge('$total'),
                ],
              ),
            ),
            THButton(
              key: const Key('home_see_all'),
              label: 'See all',
              kind: THButtonKind.ghost,
              size: THButtonSize.sm,
              fullWidth: false,
              onPressed: onSeeAll,
            ),
          ],
        ),
        THCard(
          padding: Space.s1,
          children: [
            for (var i = 0; i < recent.length; i++) ...[
              if (i > 0)
                const Padding(
                  padding: EdgeInsets.symmetric(horizontal: Space.s3),
                  child: THDivider(),
                ),
              _PastJobRow(job: recent[i]),
            ],
          ],
        ),
      ],
    );
  }
}

class _PastJobRow extends StatelessWidget {
  const _PastJobRow({required this.job});
  final Job job;

  @override
  Widget build(BuildContext context) {
    final badge = thHomeStatusBadge(job.status);
    final subtitle = thPastJobSubtitle(job);
    final amount = thPastJobAmount(job);
    return Semantics(
      button: true,
      label:
          '${job.title}, $subtitle, ${badge.label}'
          '${amount == null ? '' : ', ${formatMoney(amount)}'}',
      excludeSemantics: true,
      child: InkWell(
        key: Key('home_past_job_${job.id}'),
        borderRadius: BorderRadius.circular(Radii.control),
        onTap: () => thOpenHomeownerJob(context, job),
        child: ConstrainedBox(
          constraints: const BoxConstraints(minHeight: Sizes.tapMin),
          child: Padding(
            padding: const EdgeInsets.all(Space.s3),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.center,
              spacing: Space.s3,
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: 2.0,
                    children: [
                      THText(job.title, style: THTextStyle.title, size: 15.0),
                      THText(
                        subtitle,
                        style: THTextStyle.meta,
                        tone: THTone.soft,
                      ),
                    ],
                  ),
                ),
                Column(
                  crossAxisAlignment: CrossAxisAlignment.end,
                  spacing: Space.s1,
                  children: [
                    THBadge(badge.label, kind: badge.kind),
                    if (amount != null)
                      THText(
                        formatMoney(amount),
                        style: THTextStyle.meta,
                        bold: true,
                      ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
