import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../../models/direct_payment.dart';
import '../../utils/money.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// Badge label and tone for a Direct receipt, from the homeowner's side.
(String, THBadgeKind) thDirectReceiptBadge(DirectReceipt receipt) =>
    switch (receipt.stage) {
      DirectReceiptStage.submitted => (
        'Waiting for tradie',
        THBadgeKind.accent,
      ),
      DirectReceiptStage.confirmed => (
        receipt.autoConfirmed ? 'Confirmed automatically' : 'Confirmed',
        THBadgeKind.ok,
      ),
      DirectReceiptStage.rejected => ('Not accepted', THBadgeKind.danger),
      DirectReceiptStage.unknown => ('Status unavailable', THBadgeKind.glass),
    };

/// One receipt as a row: amount, date, status and the tradie's reason when it
/// was not accepted. Pure presentation, so it is golden-testable.
class ThDirectReceiptTile extends StatelessWidget {
  const ThDirectReceiptTile({
    super.key,
    required this.receipt,
    this.footer,
    this.actions = const [],
  });

  final DirectReceipt receipt;

  /// Extra line under the status, such as an auto-confirm countdown.
  final String? footer;

  /// Buttons shown under the row (confirm, reject, view).
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final (label, kind) = thDirectReceiptBadge(receipt);
    final submitted = receipt.submittedAtUtc;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2,
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  THText(formatMoney(receipt.amount), style: THTextStyle.title),
                  if (submitted != null)
                    THText(
                      DateFormat.MMMEd().add_jm().format(submitted.toLocal()),
                      style: THTextStyle.meta,
                      tone: THTone.soft,
                    ),
                ],
              ),
            ),
            const SizedBox(width: Space.s2),
            Flexible(child: THBadge(label, kind: kind)),
          ],
        ),
        if (receipt.isRejected && receipt.rejectReason?.isNotEmpty == true)
          THText(
            'Reason: ${receipt.rejectReason}',
            style: THTextStyle.meta,
            tone: THTone.danger,
          ),
        if (footer != null)
          THText(footer!, style: THTextStyle.meta, tone: THTone.soft),
        ...actions,
      ],
    );
  }
}

/// "Confirms on Tue 4:00 pm" for a Submitted receipt, or null once reviewed.
String? thAutoConfirmLine(DirectReceipt receipt, {required bool forTradie}) {
  final at = receipt.autoConfirmAtUtc;
  if (!receipt.isSubmitted || at == null) return null;
  final when = DateFormat.MMMEd().add_jm().format(at.toLocal());
  return forTradie
      ? 'If you do not respond, this is confirmed automatically on $when.'
      : 'If the tradie does not respond, it is confirmed automatically on $when.';
}

/// Static help card (SPECS §15, "Help for disputes"). Draft wording pending a
/// legal read; it carries no dollar limit so it cannot go stale.
class ThNeedHelpCard extends StatelessWidget {
  const ThNeedHelpCard({super.key});

  @override
  Widget build(BuildContext context) => const THCard(
    key: Key('need_help_card'),
    children: [
      THText('Need help?', style: THTextStyle.title),
      SizedBox(height: Space.s1),
      THText(
        'Can’t agree on payment? Citizens Advice Bureau can explain your '
        'options. You may also be able to take a claim to the Disputes '
        'Tribunal.',
        style: THTextStyle.body,
        tone: THTone.soft,
      ),
    ],
  );
}
