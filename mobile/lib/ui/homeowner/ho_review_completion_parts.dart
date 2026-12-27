import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';

import '../../models/marketplace.dart';
import '../../utils/money.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

class HoPendingCompletionAdjustment extends StatelessWidget {
  const HoPendingCompletionAdjustment({
    super.key,
    required this.adjustment,
    required this.busy,
    required this.onApprove,
    required this.onDecline,
  });
  final JobAdjustment adjustment;
  final bool busy;
  final VoidCallback onApprove;
  final VoidCallback onDecline;

  @override
  Widget build(BuildContext context) => THCard(
    tone: THCardTone.accent,
    children: [
      const THBadge('Extra cost request', kind: THBadgeKind.accent),
      if (adjustment.expiresAtUtc != null) ...[
        const SizedBox(height: Space.s1),
        THText(
          'Expires ${MaterialLocalizations.of(context).formatShortDate(adjustment.expiresAtUtc!.toLocal())}',
          style: THTextStyle.meta,
          tone: THTone.soft,
        ),
      ],
      const SizedBox(height: Space.s2),
      THText(formatMoney(adjustment.amount), style: THTextStyle.money),
      THText(adjustment.kind, style: THTextStyle.meta, tone: THTone.soft),
      const SizedBox(height: Space.s2),
      THText(
        adjustment.description.isEmpty
            ? 'No description provided.'
            : adjustment.description,
        style: THTextStyle.body,
      ),
      if (adjustment.evidenceUrl?.isNotEmpty == true) ...[
        const SizedBox(height: Space.s2),
        const THText(
          'A receipt or photo is attached.',
          style: THTextStyle.meta,
        ),
      ],
      const SizedBox(height: Space.s3),
      Row(
        spacing: Space.s2,
        children: [
          Expanded(
            child: THButton(
              label: 'Decline',
              kind: THButtonKind.secondary,
              size: THButtonSize.sm,
              onPressed: busy ? null : onDecline,
            ),
          ),
          Expanded(
            child: THButton(
              label: 'Approve',
              size: THButtonSize.sm,
              onPressed: busy ? null : onApprove,
            ),
          ),
        ],
      ),
      const SizedBox(height: Space.s2),
      const THText(
        'This decision updates the final total. You will review the amount before payment.',
        style: THTextStyle.meta,
        tone: THTone.soft,
      ),
    ],
  );
}

class HoCompletionBreakdown extends StatelessWidget {
  const HoCompletionBreakdown({
    super.key,
    required this.job,
    required this.adjustments,
  });
  final Job job;
  final List<JobAdjustment> adjustments;

  @override
  Widget build(BuildContext context) {
    final approved = adjustments.where((adjustment) => adjustment.isApproved);
    final hasLines = job.labourAmount != null || approved.isNotEmpty;
    return THCard(
      children: [
        const THText('How it adds up', style: THTextStyle.title),
        const SizedBox(height: Space.s2),
        if (job.finalAmount == null)
          const THText(
            'The final amount hasn’t been calculated yet. Check back shortly.',
            style: THTextStyle.body,
          )
        else ...[
          THKeyValueGroup(
            children: [
              if (!hasLines)
                THKeyValue('Final amount', formatMoney(job.finalAmount!)),
              if (job.finalHours != null && job.labourAmount != null)
                if (job.agreedPricingModel == 'Fixed' ||
                    job.agreedPricingModel == 'EstimateRange' ||
                    job.hourlyRate == null ||
                    job.hourlyRate == Decimal.zero)
                  THKeyValue(
                    'Agreed quote (${job.finalHours} h)',
                    formatMoney(job.labourAmount!),
                  )
                else
                  THKeyValue(
                    'Labour · ${job.finalHours} h × ${formatMoneyOrDash(job.hourlyRate)}'
                    '${job.agreedPricingModel == 'HourlyWithCap' && job.estimatedTotal != null && job.labourAmount == job.estimatedTotal ? ' (capped)' : ''}',
                    formatMoney(job.labourAmount!),
                  )
              else if (job.labourAmount != null)
                THKeyValue('Labour', formatMoney(job.labourAmount!)),
              for (final adjustment in approved)
                THKeyValue(
                  adjustment.description.isEmpty
                      ? 'Approved extra cost'
                      : adjustment.description,
                  formatMoney(adjustment.amount),
                ),
              if (hasLines)
                THKeyValue(
                  'Total to approve',
                  formatMoney(job.finalAmount!),
                  strong: true,
                ),
            ],
          ),
        ],
      ],
    );
  }
}

/// Direct mode (P13): the homeowner's fee as its own line, never inside the
/// labour price. Hidden when the fee is waived. The amount is shown only when
/// the server has stated it; until then the card says it is added, without a
/// figure, so the app never states a fee that did not come from the server.
class HoDirectFeeNotice extends StatelessWidget {
  const HoDirectFeeNotice({super.key, required this.job});

  final Job job;

  @override
  Widget build(BuildContext context) {
    final fee = job.homeownerFee;
    return THCard(
      key: const Key('direct_fee_notice'),
      children: [
        if (job.hasHomeownerFee && job.finalAmount != null) ...[
          THKeyValue('Job total', formatMoney(job.finalAmount!), bold: true),
          THKeyValue(
            'TradieHunter fee',
            formatMoney(fee!),
            bold: true,
            divider: true,
          ),
          if (job.amountDue != null)
            THKeyValue(
              'Total to pay your tradie',
              formatMoney(job.amountDue!),
              bold: true,
              strong: true,
              divider: true,
            ),
        ] else ...[
          const THText('TradieHunter fee', style: THTextStyle.title),
          const SizedBox(height: Space.s1),
          const THText(
            'A TradieHunter fee is added to the job total. You will see the '
            'exact amount before you pay.',
            style: THTextStyle.body,
            tone: THTone.soft,
          ),
        ],
      ],
    );
  }
}
