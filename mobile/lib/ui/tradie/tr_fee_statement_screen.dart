import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../models/direct_payment.dart';
import '../../repositories/direct_payments_repository.dart'
    show DirectPaymentException;
import '../../utils/money.dart';
import '../../viewmodels/direct_payment_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../feedback/th_state_view.dart';
import '../shared/th_receipt_sheet.dart';
import 'tr_fee_parts.dart';

/// One weekly fee statement (P13-08, M8.4): the jobs on it, the account to
/// pay (with the reference to quote), receipts and their status, and receipt
/// upload. When no fee account is configured it says to contact support and
/// shows no placeholder account.
class TrFeeStatementScreen extends ConsumerStatefulWidget {
  const TrFeeStatementScreen({super.key, required this.statementId});

  final int statementId;

  @override
  ConsumerState<TrFeeStatementScreen> createState() =>
      _TrFeeStatementScreenState();
}

class _TrFeeStatementScreenState extends ConsumerState<TrFeeStatementScreen> {
  bool _busy = false;

  Future<void> _upload(FeeStatementDetail detail) async {
    final balance = detail.summary.balance;
    final result = await showThReceiptSheet(
      context,
      themeMode: ref.read(themeModeProvider),
      title: 'Upload your payment receipt',
      message:
          'Enter the amount shown on your bank receipt. Staff check it '
          'against our account, then your statement is updated.',
      confirmLabel: 'Send receipt',
      suggestedAmount: balance,
    );
    if (result == null || !mounted) return;
    setState(() => _busy = true);
    try {
      await ref
          .read(directPaymentsRepositoryProvider)
          .submitFeeReceipt(
            widget.statementId,
            amount: result.amount,
            filePath: result.path,
          );
      ref.invalidate(feeStatementProvider(widget.statementId));
      ref.invalidate(tradieFeesProvider);
      if (mounted) THNotice.success(context, 'Receipt sent to staff.');
    } catch (e) {
      if (mounted) THNotice.errorDynamic(context, '$e');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _copy(String value, String label) async {
    await Clipboard.setData(ClipboardData(text: value));
    if (mounted) THNotice.info(context, '$label copied.');
  }

  @override
  Widget build(BuildContext context) {
    final detail = ref.watch(feeStatementProvider(widget.statementId));
    final loaded = detail.valueOrNull;
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        key: const Key('fee_statement_screen'),
        appBar: THAppBar(
          title: 'Fee statement',
          subtitle: loaded == null ? null : trFeePeriodLabel(loaded.summary),
        ),
        stickyBar:
            loaded != null && loaded.canSubmitReceipt && loaded.payTo != null
            ? THStickyBar(
                children: [
                  THButton(
                    key: const Key('fee_upload_button'),
                    label: 'Upload receipt',
                    kind: THButtonKind.accent,
                    loading: _busy,
                    onPressed: _busy ? null : () => _upload(loaded),
                  ),
                ],
              )
            : null,
        scrollable: true,
        body: detail.when(
          loading: () =>
              const ThStateView.loading(label: 'Loading statement...'),
          error: (error, _) => ThStateView.error(
            message: error is DirectPaymentException
                ? error.message
                : 'Could not load this statement. Please try again.',
            onRetry: () =>
                ref.invalidate(feeStatementProvider(widget.statementId)),
          ),
          data: _content,
        ),
      ),
    );
  }

  Widget _content(FeeStatementDetail detail) {
    final s = detail.summary;
    final (badgeLabel, badgeKind) = trFeeStatementBadge(s);
    final settled = s.stage == FeeStatementStage.settled;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        THHero(
          children: [
            THText(
              settled ? 'PAID' : 'STILL TO PAY',
              style: THTextStyle.label,
              tone: THTone.gold,
            ),
            const SizedBox(height: Space.s2),
            THText(
              formatMoney(settled ? s.netDue : s.balance),
              style: THTextStyle.moneyLg,
              tone: THTone.onHero,
            ),
            if (!settled)
              THText(
                'Due ${DateFormat.MMMEd().format(s.dueAtUtc.toLocal())}',
                style: THTextStyle.meta,
                tone: THTone.onHeroSoft,
              ),
          ],
        ),
        THCard(
          children: [
            THKeyValue('Status', badgeLabel, badge: badgeKind),
            THKeyValue(
              'Fees on ${s.jobCount == 1 ? '1 job' : '${s.jobCount} jobs'}',
              formatMoney(s.totalDue),
              bold: true,
              divider: true,
            ),
            if (s.creditApplied > Decimal.zero)
              THKeyValue(
                'Credit applied',
                '−${formatMoney(s.creditApplied)}',
                divider: true,
              ),
            THKeyValue(
              'To pay',
              formatMoney(s.netDue),
              bold: true,
              strong: true,
              divider: true,
            ),
            if (s.amountVerified > Decimal.zero)
              THKeyValue(
                'Verified so far',
                formatMoney(s.amountVerified),
                divider: true,
              ),
          ],
        ),
        _payTo(detail),
        if (detail.entries.isNotEmpty) _entries(detail),
        if (detail.receipts.isNotEmpty) _receipts(detail),
      ],
    );
  }

  Widget _payTo(FeeStatementDetail detail) {
    final payTo = detail.payTo;
    if (detail.contactSupport || payTo == null) {
      return const THCard(
        key: Key('fee_contact_support'),
        tone: THCardTone.accent,
        children: [
          THText(
            'Fee payment details are not set up yet. Contact support before '
            'you pay.',
            style: THTextStyle.body,
          ),
        ],
      );
    }
    if (!detail.canSubmitReceipt && detail.summary.balance <= Decimal.zero) {
      return const SizedBox.shrink();
    }
    return THCard(
      key: const Key('fee_pay_to_card'),
      children: [
        const THText('Pay TradieHunter', style: THTextStyle.title),
        const SizedBox(height: Space.s2),
        THKeyValue('Account name', payTo.accountName, bold: true),
        InkWell(
          key: const Key('copy_fee_account_button'),
          onTap: () => _copy(payTo.accountNumber, 'Account number'),
          child: THKeyValue(
            'Account number',
            payTo.accountNumber,
            bold: true,
            divider: true,
            copy: true,
          ),
        ),
        if (payTo.reference.isNotEmpty)
          InkWell(
            key: const Key('copy_fee_reference_button'),
            onTap: () => _copy(payTo.reference, 'Reference'),
            child: THKeyValue(
              'Reference',
              payTo.reference,
              bold: true,
              divider: true,
              copy: true,
            ),
          ),
      ],
    );
  }

  Widget _entries(FeeStatementDetail detail) => THCard(
    children: [
      const THText('Jobs on this statement', style: THTextStyle.title),
      const SizedBox(height: Space.s2),
      for (var i = 0; i < detail.entries.length; i++)
        THKeyValue(
          detail.entries[i].jobTitle.isEmpty
              ? 'Job ${detail.entries[i].jobId}'
              : detail.entries[i].jobTitle,
          formatMoney(detail.entries[i].platformOwed),
          divider: i > 0,
        ),
    ],
  );

  Widget _receipts(FeeStatementDetail detail) => THCard(
    key: const Key('fee_receipts_card'),
    children: [
      const THText('Your receipts', style: THTextStyle.title),
      const SizedBox(height: Space.s2),
      for (var i = 0; i < detail.receipts.length; i++) ...[
        if (i > 0) const THDivider(),
        _ReceiptRow(receipt: detail.receipts[i]),
      ],
    ],
  );
}

class _ReceiptRow extends StatelessWidget {
  const _ReceiptRow({required this.receipt});

  final FeeStatementReceipt receipt;

  @override
  Widget build(BuildContext context) {
    final (label, kind) = receipt.isVerified
        ? ('Verified', THBadgeKind.ok)
        : receipt.isRejected
        ? ('Not accepted', THBadgeKind.danger)
        : ('Waiting for staff', THBadgeKind.accent);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s1,
      children: [
        Row(
          children: [
            Expanded(
              child: THText(
                formatMoney(receipt.declaredAmount),
                style: THTextStyle.title,
              ),
            ),
            Flexible(child: THBadge(label, kind: kind)),
          ],
        ),
        if (receipt.isVerified && receipt.verifiedAmount != null)
          THText(
            '${formatMoney(receipt.verifiedAmount!)} received.',
            style: THTextStyle.meta,
            tone: THTone.soft,
          ),
        if (receipt.isRejected && receipt.rejectReason?.isNotEmpty == true)
          THText(
            'Reason: ${receipt.rejectReason}',
            style: THTextStyle.meta,
            tone: THTone.danger,
          ),
      ],
    );
  }
}
