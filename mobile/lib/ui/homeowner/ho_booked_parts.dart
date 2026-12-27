import 'package:flutter/material.dart';
import 'package:decimal/decimal.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../models/marketplace.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import 'ho_job_detail_providers.dart';

const bookedCancellationNotice =
    'Cancelling a booked job incurs a 10% platform fee.';

String bookedTimingLabel(String? preference) => switch (preference) {
  'Flexible' => 'Flexible',
  'Asap' => 'As soon as possible',
  'SpecificDate' || 'DateRange' => 'Date to be confirmed',
  _ => 'Date to be confirmed',
};

String bookedDurationLabel(Job job) {
  if (job.hours > 0) {
    return '${job.hours} ${job.hours == 1 ? 'hour' : 'hours'}';
  }
  if (job.estimatedHours case final hours?) {
    final amount = hours == hours.roundToDouble()
        ? hours.toInt().toString()
        : hours.toString();
    return '≈ $amount ${hours == 1 ? 'hour' : 'hours'}';
  }
  return 'To be confirmed';
}

Decimal? bookedEstimate(Job job) =>
    job.estimatedTotal ??
    (job.flowVersion < Job.flowVersionV2 ? job.totalAmount : null);

String bookedTradieName(Job job, UserProfile? profile) {
  final business = profile?.businessName?.trim();
  if (business?.isNotEmpty == true) return business!;
  if (profile?.fullName.isNotEmpty == true) return profile!.fullName;
  return job.matchedTradieName ?? '';
}

/// Initials for the avatar when no public profile loaded (never invented:
/// derived only from the name we already show).
String bookedInitials(String name) {
  final parts = name
      .trim()
      .split(RegExp(r'\s+'))
      .where((p) => p.isNotEmpty)
      .toList();
  if (parts.isEmpty) return '';
  if (parts.length == 1) return parts.first[0].toUpperCase();
  return (parts.first[0] + parts[1][0]).toUpperCase();
}

/// Matched-tradie card (mockup ho_job_booked): avatar, business name,
/// "rate incl. GST · locked" and a single chat icon button. The card opens the
/// tradie's public profile; chat is the only inline action.
class HoBookedTradieCard extends StatelessWidget {
  const HoBookedTradieCard({
    super.key,
    required this.name,
    required this.profile,
    required this.subtitle,
    required this.onViewProfile,
    required this.onChat,
  });
  final String name;
  final UserProfile? profile;
  final String? subtitle;
  final VoidCallback? onViewProfile;
  final VoidCallback onChat;

  @override
  Widget build(BuildContext context) => THCard(
    children: [
      Row(
        spacing: Space.s3,
        children: [
          Expanded(
            child: Semantics(
              button: onViewProfile != null,
              label: onViewProfile != null ? 'View tradie profile' : null,
              child: InkWell(
                key: const Key('tradie_card_profile_button'),
                onTap: onViewProfile,
                borderRadius: BorderRadius.circular(Radii.control),
                child: Row(
                  spacing: Space.s3,
                  children: [
                    THAvatar(
                      profile?.initials.isNotEmpty == true
                          ? profile!.initials
                          : bookedInitials(name),
                      size: THAvatarSize.md,
                    ),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 2,
                        children: [
                          THText(name, style: THTextStyle.title),
                          if (subtitle != null)
                            THText(
                              subtitle!,
                              style: THTextStyle.meta,
                              tone: THTone.soft,
                            ),
                        ],
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
          THIconButton(
            key: const Key('tradie_card_chat_button'),
            icon: Icons.chat_bubble_rounded,
            kind: THButtonKind.secondary,
            semanticLabel: 'chat',
            onPressed: onChat,
          ),
        ],
      ),
    ],
  );
}

class HoCancelJobSheet extends StatefulWidget {
  const HoCancelJobSheet({
    super.key,
    this.flowVersion = Job.flowVersionV2,
    this.initialQuote,
    this.fetchQuote,
  });

  final int flowVersion;
  final CancellationQuote? initialQuote;
  final Future<CancellationQuote?> Function(String? reasonCode)? fetchQuote;

  @override
  State<HoCancelJobSheet> createState() => _HoCancelJobSheetState();
}

class _HoCancelJobSheetState extends State<HoCancelJobSheet> {
  static const _reasons = [
    ('homeowner_changed_mind', 'Changed my mind'),
    ('emergency', 'Emergency situation'),
    ('scope_change_declined', 'Scope changed — tradie declined'),
    ('homeowner_issue', 'Personal / scheduling issue'),
  ];
  String? _reason;
  final _notes = TextEditingController();
  CancellationQuote? _quote;
  bool _loadingQuote = false;

  @override
  void initState() {
    super.initState();
    _quote = widget.initialQuote;
    if (widget.flowVersion >= Job.flowVersionV2 &&
        _quote == null &&
        widget.fetchQuote != null) {
      _loadQuote(null);
    }
  }

  Future<void> _loadQuote(String? reasonCode) async {
    final fetcher = widget.fetchQuote;
    if (fetcher == null || widget.flowVersion < Job.flowVersionV2) return;
    setState(() => _loadingQuote = true);
    try {
      final q = await fetcher(reasonCode);
      if (mounted && q != null) {
        setState(() => _quote = q);
      }
    } finally {
      if (mounted) setState(() => _loadingQuote = false);
    }
  }

  @override
  void dispose() {
    _notes.dispose();
    super.dispose();
  }

  Widget _buildFeeNotice() {
    if (widget.flowVersion < Job.flowVersionV2) {
      return const THCard(
        tone: THCardTone.danger,
        children: [THText(bookedCancellationNotice, style: THTextStyle.body)],
      );
    }
    if (_loadingQuote && _quote == null) {
      return const THCard(
        children: [
          Row(
            spacing: Space.s2,
            children: [
              SizedBox(
                width: Sizes.iconSm,
                height: Sizes.iconSm,
                child: CircularProgressIndicator(strokeWidth: 2),
              ),
              THText('Calculating cancellation fee…', style: THTextStyle.body),
            ],
          ),
        ],
      );
    }
    final quote = _quote;
    if (quote == null) {
      return const THCard(
        children: [
          THText(
            'Cancellation terms apply based on your booking policy.',
            style: THTextStyle.body,
          ),
        ],
      );
    }
    if (quote.waived || quote.fee <= 0) {
      return THCard(
        children: [
          const THText('No cancellation fee', style: THTextStyle.title),
          if (quote.waiverReason != null && quote.waiverReason!.isNotEmpty)
            THText(
              quote.waiverReason!,
              style: THTextStyle.meta,
              tone: THTone.soft,
            ),
        ],
      );
    }
    return THCard(
      tone: THCardTone.danger,
      children: [
        THText(
          'Cancellation fee: \$${quote.fee.toStringAsFixed(2)}',
          style: THTextStyle.title,
        ),
        for (final line in quote.breakdown)
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Expanded(
                child: THText(
                  line.label,
                  style: THTextStyle.meta,
                  tone: THTone.soft,
                ),
              ),
              THText(
                '\$${line.amount.toStringAsFixed(2)}',
                style: THTextStyle.meta,
              ),
            ],
          ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) => Padding(
    padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(context).bottom),
    child: SafeArea(
      child: SingleChildScrollView(
        child: Padding(
          padding: const EdgeInsets.all(Space.s4),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            spacing: Space.s2,
            children: [
              const THText('Cancel this job', style: THTextStyle.title),
              _buildFeeNotice(),
              const THText('Reason', style: THTextStyle.label),
              RadioGroup<String>(
                groupValue: _reason,
                onChanged: (value) {
                  setState(() => _reason = value);
                  _loadQuote(value);
                },
                child: Column(
                  children: [
                    for (final (code, label) in _reasons)
                      RadioListTile<String>(
                        value: code,
                        dense: true,
                        contentPadding: EdgeInsets.zero,
                        horizontalTitleGap: Space.s2,
                        minTileHeight: Sizes.buttonSm,
                        minVerticalPadding: 0,
                        visualDensity: VisualDensity.compact,
                        materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                        title: THText(label, style: THTextStyle.body),
                      ),
                  ],
                ),
              ),
              const THText(
                'Additional notes (optional)',
                style: THTextStyle.label,
              ),
              THTextField(controller: _notes, maxLines: 3),
              const SizedBox(height: Space.s1),
              Row(
                spacing: Space.s2,
                children: [
                  Expanded(
                    child: THButton(
                      key: const Key('cancel_dismiss_button'),
                      label: 'Keep job',
                      kind: THButtonKind.secondary,
                      onPressed: () => Navigator.pop(context, null),
                    ),
                  ),
                  Expanded(
                    child: THButton(
                      key: const Key('cancel_confirm_button'),
                      label: 'Yes, cancel',
                      kind: THButtonKind.danger,
                      onPressed: _reason == null || _loadingQuote
                          ? null
                          : () => Navigator.pop(context, (
                              reason: _reason!,
                              notes: _notes.text.trim().isEmpty
                                  ? null
                                  : _notes.text.trim(),
                              acknowledgedFee:
                                  widget.flowVersion >= Job.flowVersionV2
                                  ? _quote?.fee
                                  : null,
                            )),
                    ),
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

/// Shared homeowner cancellation flow: opens [HoCancelJobSheet], submits with
/// the chosen reason, retries once when the fee quote changed, then updates
/// job state and notifies. Returns true when the job was cancelled.
Future<bool> hoCancelJobFlow(
  BuildContext context,
  WidgetRef ref,
  Job job, {
  CancellationQuote? initialQuote,
}) async {
  final repo = ref.read(jobsRepositoryProvider);
  // Read before the sheet opens: the builder can outlive this State (the
  // screen may be swapped while the sheet is up), and `ref` throws once
  // the element is disposed.
  final themeMode = ref.read(themeModeProvider);
  final result =
      await showModalBottomSheet<
        ({String reason, String? notes, double? acknowledgedFee})
      >(
        context: context,
        isScrollControlled: true,
        builder: (sheetContext) => ThScope(
          themeMode: themeMode,
          child: HoCancelJobSheet(
            flowVersion: job.flowVersion,
            initialQuote: initialQuote,
            fetchQuote: (reasonCode) =>
                repo.getCancellationQuote(job.id, reasonCode: reasonCode),
          ),
        ),
      );
  if (result == null || !context.mounted) return false;
  try {
    final ok = await repo.cancelJobWithReason(
      job.id,
      reasonCode: result.reason,
      notes: result.notes,
      acknowledgedFee: result.acknowledgedFee,
    );
    if (!context.mounted) return false;
    if (ok) {
      ref
          .read(jobsViewModelProvider.notifier)
          .applyStatusUpdate(job.id, 'Cancelled');
      ref.invalidate(hoJobDetailProvider(job.id));
      THNotice.success(context, NoticeCopy.jobCancelled);
      return true;
    }
    THNotice.error(context, NoticeCopy.cancelFailed);
    return false;
  } on CancellationFeeChangedException catch (e) {
    if (!context.mounted) return false;
    THNotice.info(context, NoticeCopy.cancellationFeeChanged);
    return hoCancelJobFlow(context, ref, job, initialQuote: e.updatedQuote);
  } catch (_) {
    if (context.mounted) {
      THNotice.error(context, NoticeCopy.cancelFailed);
    }
    return false;
  }
}
