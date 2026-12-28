import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../../models/direct_payment.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// Badge for a fee statement. A statement past its due date with money left
/// reads as overdue even if the stored status has not been swept yet.
(String, THBadgeKind) trFeeStatementBadge(
  FeeStatementSummary statement, [
  DateTime? now,
]) {
  if (statement.stage == FeeStatementStage.settled) {
    return ('Paid', THBadgeKind.ok);
  }
  if (statement.stage == FeeStatementStage.overdue ||
      statement.isPastDue(now)) {
    return ('Overdue', THBadgeKind.danger);
  }
  if (statement.stage == FeeStatementStage.submitted) {
    return ('Receipt sent', THBadgeKind.brand);
  }
  if (statement.stage == FeeStatementStage.issued) {
    return ('To pay', THBadgeKind.accent);
  }
  return ('Status unavailable', THBadgeKind.glass);
}

/// "Mar 3 – Mar 9" from the statement's period. The server closes periods on
/// UTC days, so the dates are read in UTC and every device shows the same ones.
/// The end of a period is exclusive, so the last day shown is the day before it.
String trFeePeriodLabel(FeeStatementSummary statement) {
  final fmt = DateFormat.MMMd();
  final start = statement.periodStartUtc.toUtc();
  final end = statement.periodEndUtc.toUtc().subtract(
    const Duration(seconds: 1),
  );
  return '${fmt.format(start)} – ${fmt.format(end)}';
}

/// Shown while a statement is overdue: names the reason and the way out.
class TrFreezeBanner extends StatelessWidget {
  const TrFreezeBanner({super.key, required this.overdueCount, this.onTap});

  final int overdueCount;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => InkWell(
    onTap: onTap,
    borderRadius: BorderRadius.circular(Radii.card),
    child: ConstrainedBox(
      constraints: const BoxConstraints(minHeight: Sizes.tapMin),
      child: THCard(
        key: const Key('fees_freeze_banner'),
        tone: THCardTone.danger,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: Space.s2_5,
            children: [
              Icon(
                Icons.pause_circle_outline_rounded,
                size: Sizes.iconLg,
                color: context.th.danger,
              ),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    const THText(
                      'New work is paused',
                      style: THTextStyle.title,
                      tone: THTone.danger,
                    ),
                    const SizedBox(height: Space.s1),
                    THText(
                      overdueCount > 1
                          ? '$overdueCount fee statements are overdue. Pay '
                                'them and upload your receipts. Your jobs in '
                                'progress carry on, and new work resumes '
                                'once staff verify your payment.'
                          : 'A fee statement is overdue. Pay it and upload '
                                'your receipt. Your jobs in progress carry '
                                'on, and new work resumes once staff verify '
                                'your payment.',
                      style: THTextStyle.body,
                    ),
                  ],
                ),
              ),
            ],
          ),
        ],
      ),
    ),
  );
}
