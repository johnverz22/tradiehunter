import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../models/direct_payment.dart';
import '../../utils/money.dart';
import '../../viewmodels/direct_payment_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../shared/job_live_updates.dart';
import '../shared/th_direct_receipt_tile.dart';
import '../shared/th_reason_sheet.dart';
import '../shared/th_receipt_sheet.dart';
import 'ho_job_detail_providers.dart';

/// Direct payment mode (P13-08, M8.1 and M8.2): the homeowner pays the tradie
/// and uploads the receipt. Shows the tradie's pay-to details, what is still
/// to pay, the receipts and their status, resubmit after a rejection, and
/// "Escalate to staff" (put up front after two rejections).
///
/// Every figure comes from `GET /api/jobs/{id}/direct-payment`; the app does
/// no fee maths of its own.
class HoDirectPaymentScreen extends ConsumerStatefulWidget {
  const HoDirectPaymentScreen({super.key, required this.jobId});

  static const String routeName = 'direct-payment';
  static String pathFor(String jobId) => '/jobs/$jobId/direct-payment';

  final String jobId;

  @override
  ConsumerState<HoDirectPaymentScreen> createState() =>
      _HoDirectPaymentScreenState();
}

class _HoDirectPaymentScreenState extends ConsumerState<HoDirectPaymentScreen>
    with JobLiveUpdates<HoDirectPaymentScreen> {
  @override
  String get liveJobId => widget.jobId;

  @override
  void initState() {
    super.initState();
    startJobLiveUpdates();
    Future.microtask(
      () => ref.read(directPaymentProvider(widget.jobId).notifier).load(),
    );
  }

  @override
  void onJobLiveUpdate() {
    ref.read(directPaymentProvider(widget.jobId).notifier).load();
    ref.invalidate(hoJobDetailProvider(widget.jobId));
  }

  DirectPaymentNotifier get _notifier =>
      ref.read(directPaymentProvider(widget.jobId).notifier);

  Future<void> _uploadReceipt(DirectPaymentSummary summary) async {
    final result = await showThReceiptSheet(
      context,
      themeMode: ref.read(themeModeProvider),
      title: 'Upload your receipt',
      message:
          'Enter the amount shown on your bank receipt. Your tradie checks it '
          'against their account.',
      confirmLabel: 'Send receipt',
      maxAmount: summary.remainingToSubmit,
      suggestedAmount: summary.remainingToSubmit > summary.balance
          ? summary.balance
          : summary.remainingToSubmit,
    );
    if (result == null || !mounted) return;
    final ok = await _notifier.submitReceipt(
      amount: result.amount,
      filePath: result.path,
    );
    if (!mounted) return;
    if (ok) {
      ref.invalidate(hoJobDetailProvider(widget.jobId));
      THNotice.success(context, 'Receipt sent to your tradie.');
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
          'what is stopping the payment from being confirmed.',
      fieldLabel: 'What happened? (optional)',
      confirmLabel: 'Send to staff',
      required: false,
      maxLength: 1500,
    );
    if (note == null || !mounted) return;
    final ok = await _notifier.escalate(note: note);
    if (!mounted) return;
    if (ok) {
      ref.invalidate(hoJobDetailProvider(widget.jobId));
      THNotice.success(context, 'Sent to staff. We will be in touch.');
    } else {
      _showError();
    }
  }

  void _showError() {
    final message = ref.read(directPaymentProvider(widget.jobId)).error;
    if (message != null) THNotice.errorDynamic(context, message);
  }

  Future<void> _copy(String value, String label) async {
    await Clipboard.setData(ClipboardData(text: value));
    if (mounted) THNotice.info(context, '$label copied.');
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(directPaymentProvider(widget.jobId));
    final summary = state.summary;
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        key: const Key('direct_payment_screen'),
        appBar: const THAppBar(title: 'Payment'),
        stickyBar: summary == null || state.isLoading
            ? null
            : _actions(summary, state.isBusy),
        scrollable: true,
        body: summary == null
            ? _unavailable(state)
            : _content(context, summary, state.error),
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

  THStickyBar? _actions(DirectPaymentSummary summary, bool busy) {
    final canUpload = summary.canSubmitReceipt;
    final canEscalate = summary.canEscalate && !summary.disputeOpen;
    if (!canUpload && !canEscalate) return null;
    // One gold action per screen: after two rejections escalating leads.
    final escalateFirst = summary.suggestEscalation && canEscalate;
    final upload = THButton(
      key: const Key('direct_upload_button'),
      label: summary.receipts.any((r) => r.isRejected)
          ? 'Upload a new receipt'
          : 'Upload receipt',
      kind: escalateFirst ? THButtonKind.secondary : THButtonKind.accent,
      loading: busy,
      onPressed: busy || summary.payTo?.isAvailable != true
          ? null
          : () => _uploadReceipt(summary),
    );
    final escalate = THButton(
      key: const Key('direct_escalate_button'),
      label: 'Escalate to staff',
      kind: escalateFirst ? THButtonKind.accent : THButtonKind.secondary,
      onPressed: busy ? null : _escalate,
    );
    return THStickyBar(
      children: [
        // Secondary on the left, the gold action on the right.
        if (escalateFirst) ...[
          if (canUpload) upload,
          escalate,
        ] else ...[
          if (canEscalate) escalate,
          if (canUpload) upload,
        ],
      ],
    );
  }

  Widget _content(
    BuildContext context,
    DirectPaymentSummary summary,
    String? error,
  ) {
    final job = ref.watch(hoJobDetailProvider(widget.jobId)).valueOrNull?.job;
    final tradieName = job?.matchedTradieName;
    final showFee = !summary.feeWaived && summary.homeownerFee > Decimal.zero;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        if (error != null) THText(error, tone: THTone.danger),
        THHero(
          children: [
            const THText(
              'STILL TO PAY',
              style: THTextStyle.label,
              tone: THTone.gold,
            ),
            const SizedBox(height: Space.s2),
            THText(
              formatMoney(summary.balance),
              style: THTextStyle.moneyLg,
              tone: THTone.onHero,
            ),
            THText(
              tradieName == null
                  ? 'Pay your tradie directly, then upload the receipt.'
                  : 'Pay $tradieName directly, then upload the receipt.',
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
                'TradieHunter fee',
                formatMoney(summary.homeownerFee),
                key: const Key('direct_fee_notice'),
                bold: true,
                divider: true,
              ),
            THKeyValue(
              'Total to pay',
              formatMoney(summary.amountDue),
              bold: true,
              strong: true,
              divider: true,
            ),
            if (summary.confirmedTotal > Decimal.zero)
              THKeyValue(
                'Confirmed by your tradie',
                formatMoney(summary.confirmedTotal),
                divider: true,
              ),
            if (summary.submittedTotal > Decimal.zero)
              THKeyValue(
                'Waiting for your tradie',
                formatMoney(summary.submittedTotal),
                divider: true,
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
        if (summary.canSubmitReceipt) _payTo(summary),
        if (summary.receipts.isNotEmpty) _receipts(summary),
        const ThNeedHelpCard(),
      ],
    );
  }

  Widget _payTo(DirectPaymentSummary summary) {
    final payTo = summary.payTo;
    if (payTo == null || !payTo.isAvailable) {
      return const THCard(
        tone: THCardTone.danger,
        children: [
          THText(
            'Your tradie’s account details are unavailable. Do not transfer '
            'money until they are shown.',
            tone: THTone.danger,
          ),
        ],
      );
    }
    return THCard(
      key: const Key('direct_pay_to_card'),
      children: [
        const THText('Pay to', style: THTextStyle.title),
        const SizedBox(height: Space.s2),
        THKeyValue('Account name', payTo.accountName, bold: true),
        InkWell(
          key: const Key('copy_account_button'),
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
            key: const Key('copy_reference_button'),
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

  Widget _receipts(DirectPaymentSummary summary) => THCard(
    key: const Key('direct_receipts_card'),
    children: [
      const THText('Your receipts', style: THTextStyle.title),
      const SizedBox(height: Space.s3),
      for (var i = 0; i < summary.receipts.length; i++) ...[
        if (i > 0) const THDivider(),
        ThDirectReceiptTile(
          receipt: summary.receipts[i],
          footer: thAutoConfirmLine(summary.receipts[i], forTradie: false),
        ),
      ],
      if (summary.rejectionCount > 0 && summary.canSubmitReceipt) ...[
        const SizedBox(height: Space.s3),
        THText(
          summary.suggestEscalation
              ? 'Your receipt has been sent back ${summary.rejectionCount} '
                    'times. You can ask staff to step in.'
              : 'You can upload a new receipt for the amount still to pay.',
          style: THTextStyle.meta,
          tone: THTone.soft,
        ),
      ],
    ],
  );
}
