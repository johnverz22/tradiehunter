import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:intl/intl.dart';

import '../../models/direct_payment.dart';
import '../../utils/money.dart';
import '../../viewmodels/direct_payment_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_state_view.dart';
import 'tr_fee_parts.dart';

/// Direct payment mode (P13-08, M8.4): what the tradie owes TradieHunter.
/// Accrued fees not yet on a statement, the weekly statements, and a freeze
/// banner that says why new work is paused. Every figure is the server's.
class TrFeesScreen extends ConsumerWidget {
  const TrFeesScreen({super.key});

  static const String route = '/tradie/fees';
  static String statementPath(int id) => '/tradie/fees/$id';

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final fees = ref.watch(tradieFeesProvider);
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        key: const Key('tradie_fees_screen'),
        appBar: const THAppBar(title: 'Fees'),
        dock: const THDock(role: THDockRole.tradie, active: THDockTab.profile),
        scrollable: true,
        body: fees.when(
          loading: () => const ThStateView.loading(label: 'Loading fees...'),
          error: (_, _) => ThStateView.error(
            message: 'Could not load your fees. Please try again.',
            onRetry: () => ref.invalidate(tradieFeesProvider),
          ),
          data: (data) => _FeesBody(
            fees: data,
            onRefresh: () => ref.invalidate(tradieFeesProvider),
          ),
        ),
      ),
    );
  }
}

class _FeesBody extends StatelessWidget {
  const _FeesBody({required this.fees, required this.onRefresh});

  final TradieFees fees;
  final VoidCallback onRefresh;

  @override
  Widget build(BuildContext context) {
    final overdueCount = fees.overdueStatementCount > 0
        ? fees.overdueStatementCount
        : fees.statements.where((s) => s.isPastDue()).length;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        if (fees.frozen || overdueCount > 0)
          TrFreezeBanner(overdueCount: overdueCount == 0 ? 1 : overdueCount),
        THHero(
          key: const Key('fees_accrued_hero'),
          children: [
            const THText(
              'BUILDING UP FOR YOUR NEXT STATEMENT',
              style: THTextStyle.label,
              tone: THTone.gold,
            ),
            const SizedBox(height: Space.s2),
            THText(
              formatMoney(fees.accruedAmount),
              style: THTextStyle.moneyLg,
              tone: THTone.onHero,
            ),
            THText(
              fees.accruedJobCount == 1
                  ? 'From 1 completed job'
                  : 'From ${fees.accruedJobCount} completed jobs',
              style: THTextStyle.meta,
              tone: THTone.onHeroSoft,
            ),
            if (fees.creditAvailable > Decimal.zero)
              THText(
                '${formatMoney(fees.creditAvailable)} credit comes off your '
                'next statement.',
                style: THTextStyle.meta,
                tone: THTone.onHeroSoft,
              ),
          ],
        ),
        if (fees.contactSupport)
          const THCard(
            key: Key('fees_contact_support'),
            tone: THCardTone.accent,
            children: [
              THText(
                'Fee payment details are not set up yet. Contact support '
                'before you pay a statement.',
                style: THTextStyle.body,
              ),
            ],
          ),
        const THText('Statements', style: THTextStyle.title),
        if (fees.statements.isEmpty)
          const THCard(
            children: [
              THText(
                'No statements yet. One is issued each week when you owe '
                'fees.',
                style: THTextStyle.body,
                tone: THTone.soft,
              ),
            ],
          )
        else
          for (final statement in fees.statements)
            _StatementTile(
              statement: statement,
              onTap: () =>
                  context.push(TrFeesScreen.statementPath(statement.id)),
            ),
      ],
    );
  }
}

class _StatementTile extends StatelessWidget {
  const _StatementTile({required this.statement, required this.onTap});

  final FeeStatementSummary statement;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final (label, kind) = trFeeStatementBadge(statement);
    final settled = statement.stage == FeeStatementStage.settled;
    return InkWell(
      key: Key('fee_statement_${statement.id}'),
      onTap: onTap,
      borderRadius: BorderRadius.circular(Radii.card),
      child: ConstrainedBox(
        constraints: const BoxConstraints(minHeight: Sizes.tapMin),
        child: THCard(
          children: [
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      THText(
                        trFeePeriodLabel(statement),
                        style: THTextStyle.title,
                      ),
                      THText(
                        statement.jobCount == 1
                            ? '1 job'
                            : '${statement.jobCount} jobs',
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
            const SizedBox(height: Space.s3),
            THKeyValue(
              settled ? 'Paid' : 'Still to pay',
              formatMoney(settled ? statement.netDue : statement.balance),
              bold: true,
            ),
            if (!settled)
              THKeyValue(
                'Due',
                DateFormat.MMMEd().format(statement.dueAtUtc.toLocal()),
                tone: statement.isPastDue() ? THTone.danger : THTone.base,
                divider: true,
              ),
            if (statement.pendingReceiptCount > 0)
              const THKeyValue(
                'Receipt',
                'Waiting for staff to check',
                divider: true,
              ),
          ],
        ),
      ),
    );
  }
}
