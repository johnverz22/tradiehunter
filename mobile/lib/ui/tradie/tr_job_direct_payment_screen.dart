import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../services/secure_screen.dart';
import '../../models/direct_payment.dart';
import '../../models/marketplace.dart';
import '../../utils/money.dart';
import '../../viewmodels/direct_payment_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../shared/th_dialog.dart';
import '../shared/th_direct_receipt_tile.dart';
import '../shared/th_reason_sheet.dart';
import '../shared/th_signed_image.dart';
import 'tr_job_parts.dart';
import 'tr_job_providers.dart';

/// Direct payment mode (P13-08, M8.3): the tradie's side of a job waiting for
/// the homeowner's payment. Lists the receipts, with confirm and
/// reject-with-reason, the auto-confirm countdown, and escalate.
///
/// Confirming says "this money reached my account", so it always asks first.
/// Amounts come from `GET /api/jobs/{id}/direct-payment`.
class TrJobDirectPaymentScreen extends ConsumerStatefulWidget {
  const TrJobDirectPaymentScreen({super.key, required this.job});

  final Job job;

  @override
  ConsumerState<TrJobDirectPaymentScreen> createState() =>
      _TrJobDirectPaymentScreenState();
}

class _TrJobDirectPaymentScreenState
    extends ConsumerState<TrJobDirectPaymentScreen> {
  DirectPaymentNotifier get _notifier =>
      ref.read(directPaymentProvider(widget.job.id).notifier);

  @override
  void initState() {
    super.initState();
    Future.microtask(() => _notifier.load());
  }

  @override
  void didUpdateWidget(TrJobDirectPaymentScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    // A status event (receipt sent, confirmed, auto-confirmed) re-reads the
    // receipts so the list never shows a stale state.
    if (oldWidget.job.status != widget.job.status) {
      Future.microtask(() => _notifier.load());
    }
  }

  void _refreshJob() => ref.invalidate(trJobDetailProvider(widget.job.id));

  void _showError() {
    final message = ref.read(directPaymentProvider(widget.job.id)).error;
    if (message != null) THNotice.errorDynamic(context, message);
  }

  Future<void> _confirm(DirectReceipt receipt) async {
    final themeMode = ref.read(themeModeProvider);
    final yes = await showDialog<bool>(
      context: context,
      builder: (dialogContext) => ThScope(
        themeMode: themeMode,
        child: THDialog(
          title: 'Did the money arrive?',
          message:
              'Only confirm if ${formatMoney(receipt.amount)} is in your '
              'account. Confirming counts it as paid.',
          actions: [
            THButton(
              key: const Key('direct_confirm_yes'),
              label: 'Yes, I received it',
              onPressed: () => Navigator.pop(dialogContext, true),
            ),
            THButton(
              label: 'Not yet',
              kind: THButtonKind.secondary,
              onPressed: () => Navigator.pop(dialogContext, false),
            ),
          ],
        ),
      ),
    );
    if (yes != true || !mounted) return;
    final ok = await _notifier.confirm(receipt.id);
    if (!mounted) return;
    if (ok) {
      _refreshJob();
      THNotice.success(context, 'Payment confirmed.');
    } else {
      _showError();
    }
  }

  Future<void> _reject(DirectReceipt receipt) async {
    final reason = await showThReasonSheet(
      context,
      themeMode: ref.read(themeModeProvider),
      title: 'Reject this receipt',
      message:
          'The homeowner sees your reason and can upload another receipt. '
          'Say what does not match, for example the amount.',
      fieldLabel: 'Reason',
      confirmLabel: 'Reject receipt',
      confirmKind: THButtonKind.danger,
    );
    if (reason == null || !mounted) return;
    final ok = await _notifier.reject(receipt.id, reason);
    if (!mounted) return;
    if (ok) {
      _refreshJob();
      THNotice.success(context, 'Receipt sent back to the homeowner.');
    } else {
      _showError();
    }
  }

  Future<void> _escalate() async {
    final note = await showThReasonSheet(
      context,
      themeMode: ref.read(themeModeProvider),
      title: 'Escalate to staff',
      message:
          'Our team will look at the receipts and help settle this. Tell us '
          'what is going wrong.',
      fieldLabel: 'What happened? (optional)',
      confirmLabel: 'Send to staff',
      required: false,
      maxLength: 1500,
    );
    if (note == null || !mounted) return;
    final ok = await _notifier.escalate(note: note);
    if (!mounted) return;
    if (ok) {
      _refreshJob();
      THNotice.success(context, 'Sent to staff. We will be in touch.');
    } else {
      _showError();
    }
  }

  void _viewReceipt(DirectReceipt receipt) {
    final url = receipt.receiptUrl;
    if (url == null || url.isEmpty) return;
    final themeMode = ref.read(themeModeProvider);
    showDialog<void>(
      context: context,
      builder: (dialogContext) => ThScope(
        themeMode: themeMode,
        child: THDialog(
          title: formatMoney(receipt.amount),
          // Watches the summary so a reload swaps in the fresh signed URL.
          content: Consumer(
            builder: (_, ref, _) {
              final id = widget.job.id;
              final current = ref
                  .watch(directPaymentProvider(id))
                  .summary
                  ?.receipts
                  .where((r) => r.id == receipt.id)
                  .firstOrNull;
              return ThSignedImage(
                current?.receiptUrl ?? url,
                fit: BoxFit.contain,
                onExpired: () =>
                    ref.read(directPaymentProvider(id).notifier).load(),
                errorBuilder: (_) => const THText(
                  'The receipt image could not be loaded.',
                  tone: THTone.danger,
                ),
              );
            },
          ),
          actions: [
            THButton(
              label: 'Close',
              kind: THButtonKind.secondary,
              onPressed: () => Navigator.pop(dialogContext),
            ),
          ],
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final job = widget.job;
    final state = ref.watch(directPaymentProvider(job.id));
    final summary = state.summary;
    return SecureScreen(
      child: ThScope(
        themeMode: ref.watch(themeModeProvider),
        child: THScaffold(
          key: ValueKey('tradie_job_${job.id}'),
          appBar: THAppBar(title: job.title, subtitle: job.categoryLabel),
          scrollable: true,
          body: summary == null
              ? _unavailable(state)
              : _content(summary, state),
        ),
      ),
    );
  }

  Widget _unavailable(DirectPaymentState state) {
    if (state.isLoading) {
      return const Center(child: CircularProgressIndicator());
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        THText(
          state.error ?? 'Payment details are unavailable.',
          tone: THTone.danger,
        ),
        THButton(
          label: 'Try again',
          kind: THButtonKind.secondary,
          onPressed: _notifier.load,
        ),
      ],
    );
  }

  Widget _content(DirectPaymentSummary summary, DirectPaymentState state) {
    final job = widget.job;
    final showFee = !summary.feeWaived && summary.homeownerFee > Decimal.zero;
    final pending = summary.pending;
    final reviewing = pending.isNotEmpty;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        if (state.error != null) THText(state.error!, tone: THTone.danger),
        THCard(
          children: [
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                const Expanded(
                  child: THText('Payment', style: THTextStyle.title),
                ),
                THBadge(
                  reviewing ? 'Receipt to check' : 'Awaiting payment',
                  kind: THBadgeKind.accent,
                ),
              ],
            ),
            if (job.referenceCode?.isNotEmpty == true) ...[
              const SizedBox(height: Space.s2),
              Align(
                alignment: Alignment.centerLeft,
                child: TrJobCodeBadge(referenceCode: job.referenceCode!),
              ),
            ],
          ],
        ),
        THHero(
          children: [
            const THText(
              'STILL TO RECEIVE',
              style: THTextStyle.label,
              tone: THTone.gold,
            ),
            const SizedBox(height: Space.s2),
            THText(
              formatMoney(summary.balance),
              style: THTextStyle.moneyLg,
              tone: THTone.onHero,
            ),
            const THText(
              'The homeowner pays you directly, into your bank account.',
              style: THTextStyle.meta,
              tone: THTone.onHeroSoft,
            ),
          ],
        ),
        THCard(
          children: [
            THKeyValue(
              'Job total',
              formatMoney(summary.finalAmount),
              bold: true,
            ),
            if (showFee)
              THKeyValue(
                'Homeowner fee for TradieHunter',
                formatMoney(summary.homeownerFee),
                bold: true,
                divider: true,
              ),
            THKeyValue(
              'Total from homeowner',
              formatMoney(summary.amountDue),
              bold: true,
              strong: true,
              divider: true,
            ),
            if (summary.confirmedTotal > Decimal.zero)
              THKeyValue(
                'Confirmed by you',
                formatMoney(summary.confirmedTotal),
                divider: true,
              ),
            if (summary.submittedTotal > Decimal.zero)
              THKeyValue(
                'Waiting for you to check',
                formatMoney(summary.submittedTotal),
                divider: true,
              ),
            const SizedBox(height: Space.s2),
            const THText(
              'TradieHunter’s fees for this job go on your weekly fee '
              'statement. You do not pay them here.',
              style: THTextStyle.meta,
              tone: THTone.soft,
            ),
          ],
        ),
        if (summary.disputeOpen)
          const THCard(
            tone: THCardTone.accent,
            children: [
              THText(
                'Staff are looking at this payment. You do not need to do '
                'anything else for now.',
                style: THTextStyle.body,
              ),
            ],
          ),
        if (summary.receipts.isEmpty)
          const THCard(
            children: [
              THText(
                'Waiting for the homeowner to pay and upload a receipt. You '
                'will be told when it arrives.',
                style: THTextStyle.body,
                tone: THTone.soft,
              ),
            ],
          )
        else
          _receipts(summary, state.isBusy),
        if (summary.canEscalate && !summary.disputeOpen)
          THButton(
            key: const Key('direct_escalate_button'),
            label: 'Escalate to staff',
            kind: THButtonKind.secondary,
            onPressed: state.isBusy ? null : _escalate,
          ),
        THButton(
          label: 'Message homeowner',
          icon: Icons.chat_bubble_outline_rounded,
          kind: THButtonKind.secondary,
          onPressed: () => context.push('/chat/${job.id}'),
        ),
        const ThNeedHelpCard(),
      ],
    );
  }

  Widget _receipts(DirectPaymentSummary summary, bool busy) => THCard(
    key: const Key('direct_receipts_card'),
    children: [
      const THText('Receipts', style: THTextStyle.title),
      const SizedBox(height: Space.s3),
      if (summary.reference.isNotEmpty)
        THKeyValue(
          'Bank reference',
          summary.reference,
          bold: true,
          divider: true,
        ),
      for (var i = 0; i < summary.receipts.length; i++) ...[
        if (i > 0) const THDivider(),
        ThDirectReceiptTile(
          receipt: summary.receipts[i],
          footer: thAutoConfirmLine(summary.receipts[i], forTradie: true),
          actions: [
            if (summary.receipts[i].receiptUrl?.isNotEmpty == true)
              THButton(
                key: Key('direct_view_${summary.receipts[i].id}'),
                label: 'View receipt',
                icon: Icons.receipt_long_outlined,
                kind: THButtonKind.ghost,
                size: THButtonSize.sm,
                onPressed: () => _viewReceipt(summary.receipts[i]),
              ),
            if (summary.receipts[i].isSubmitted && !summary.disputeOpen) ...[
              THButton(
                key: Key('direct_confirm_${summary.receipts[i].id}'),
                label: 'Confirm payment received',
                loading: busy,
                onPressed: busy ? null : () => _confirm(summary.receipts[i]),
              ),
              THButton(
                key: Key('direct_reject_${summary.receipts[i].id}'),
                label: 'Reject receipt',
                kind: THButtonKind.secondary,
                onPressed: busy ? null : () => _reject(summary.receipts[i]),
              ),
            ],
          ],
        ),
      ],
    ],
  );
}
