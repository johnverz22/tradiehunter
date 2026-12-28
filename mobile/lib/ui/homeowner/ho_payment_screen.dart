import 'dart:async';

import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:intl/intl.dart';

import '../feedback/th_notice.dart';
import '../../models/marketplace.dart';
import '../../models/payment.dart';
import '../../utils/money.dart';
import '../../viewmodels/locale_viewmodel.dart';
import '../../viewmodels/payment_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../shared/job_live_updates.dart';

class HoPaymentScreen extends ConsumerStatefulWidget {
  const HoPaymentScreen({super.key, required this.jobId, this.pickReceipt});
  final String jobId;

  /// Returns the path of the chosen receipt. The gallery picker unless a test
  /// supplies its own.
  final Future<String?> Function()? pickReceipt;

  @override
  ConsumerState<HoPaymentScreen> createState() => _HoPaymentScreenState();
}

class _HoPaymentScreenState extends ConsumerState<HoPaymentScreen> {
  final _picker = ImagePicker();

  /// Guards the hand-off to the status screen: rebuilds during the route
  /// transition must not navigate a second time.
  bool _leaving = false;

  void _showStatus() {
    if (_leaving) return;
    _leaving = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        context.pushReplacement('/jobs/${widget.jobId}/payment/status');
      }
    });
  }

  @override
  void initState() {
    super.initState();
    Future.microtask(
      () => ref.read(paymentViewModelProvider(widget.jobId).notifier).load(),
    );
  }

  Future<String?> _pickFromGallery() async {
    final picked = await _picker.pickImage(
      source: ImageSource.gallery,
      maxWidth: 2000,
      maxHeight: 2000,
      imageQuality: 90,
    );
    return picked?.path;
  }

  Future<void> _upload() async {
    final path = await (widget.pickReceipt ?? _pickFromGallery)();
    if (path == null || !mounted) return;
    // On success the new state is "submitted", and build() hands over to the
    // status screen.
    await ref
        .read(paymentViewModelProvider(widget.jobId).notifier)
        .uploadReceipt(path);
  }

  Future<void> _copy(String value, String label) async {
    await Clipboard.setData(ClipboardData(text: value));
    if (mounted) {
      THNotice.info(context, '$label copied.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(paymentViewModelProvider(widget.jobId));
    final payment = state.payment;
    final bank = payment?.bankDetails;
    final bankReady = bank?.isAvailable ?? false;
    // Nothing left to pay once a receipt is in review or verified, so no
    // transfer instructions or warnings: show the status screen instead.
    final settled =
        payment?.stage == PaymentStage.submitted ||
        payment?.stage == PaymentStage.verified;
    if (settled) _showStatus();
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        key: const Key('payment_screen'),
        appBar: THAppBar(title: 'Payment', subtitle: payment?.jobTitle),
        stickyBar: !settled && payment?.canUploadReceipt == true
            ? THStickyBar(
                children: [
                  if (!bankReady)
                    Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        const THText(
                          'Upload is available once valid bank details are shown.',
                          key: Key('upload_disabled_hint'),
                          style: THTextStyle.meta,
                          align: TextAlign.center,
                        ),
                        const SizedBox(height: Space.s2),
                        THButton(
                          label: state.isLoading
                              ? 'Refreshing…'
                              : 'Refresh payment details',
                          loading: state.isLoading,
                          onPressed: () => ref
                              .read(
                                paymentViewModelProvider(widget.jobId).notifier,
                              )
                              .load(),
                        ),
                      ],
                    )
                  else
                    THButton(
                      key: const Key('upload_receipt_button'),
                      label: state.isUploading
                          ? 'Uploading…'
                          : 'Upload bank receipt',
                      kind: THButtonKind.accent,
                      loading: state.isUploading,
                      onPressed: _upload,
                    ),
                ],
              )
            : null,
        scrollable: true,
        body: settled || (state.isLoading && payment == null)
            ? const Center(child: CircularProgressIndicator())
            : payment == null
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  THText(
                    state.error ?? 'Payment details are unavailable.',
                    tone: THTone.danger,
                  ),
                  const SizedBox(height: Space.s3),
                  THButton(
                    label: 'Try again',
                    kind: THButtonKind.secondary,
                    onPressed: () => ref
                        .read(paymentViewModelProvider(widget.jobId).notifier)
                        .load(),
                  ),
                ],
              )
            : _details(context, state, payment, bankReady),
      ),
    );
  }

  Widget _details(
    BuildContext context,
    PaymentState state,
    PaymentStatus payment,
    bool bankReady,
  ) {
    final job = ref.watch(paymentJobProvider(widget.jobId)).valueOrNull;
    final bank = payment.bankDetails;
    final locale = ref.watch(localeConfigProvider).valueOrNull;
    final disclaimer = locale?['materialsDisclaimer'] as String?;
    final hasLabour = job?.labourAmount != null;
    final hasLegacy = job != null && job.hours > 0 && job.hourlyRate != null;
    final adjustments = job?.adjustmentsTotal;
    final hasExtras = adjustments != null && adjustments > Decimal.zero;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        if (state.error != null) THText(state.error!, tone: THTone.danger),
        THAmountHero(
          eyebrow: 'AMOUNT TO PAY',
          amount: formatMoney(payment.amount),
          details: [
            // Only when the labour line accounts for the amount by itself.
            if (!hasExtras && (hasLabour || hasLegacy)) _labourLabel(job!),
            '${payment.currency} · incl. GST',
          ],
        ),
        THCard(
          children: [
            if (hasLabour)
              THKeyValue(
                _labourLabel(job!),
                formatMoney(job.labourAmount!),
                bold: true,
              )
            else if (hasLegacy)
              THKeyValue(
                _labourLabel(job),
                formatMoney(job.hourlyRate! * Decimal.fromInt(job.hours)),
                bold: true,
              ),
            if (hasExtras)
              THKeyValue(
                'Approved extras',
                formatMoney(adjustments),
                bold: true,
                divider: true,
              ),
            THKeyValue(
              'Job total',
              formatMoney(payment.amount),
              bold: true,
              strong: true,
              divider: hasLabour || hasLegacy || hasExtras,
            ),
            // Stage lives in the card, not above the hero. Nothing to say
            // while the transfer is simply pending.
            if (payment.stage != PaymentStage.pending)
              THKeyValue(
                'Status',
                payment.displayLabel,
                badge: payment.stage == PaymentStage.verified
                    ? THBadgeKind.ok
                    : payment.stage == PaymentStage.rejected ||
                          payment.isClosed ||
                          payment.isOverdueButPayable
                    ? THBadgeKind.danger
                    : THBadgeKind.accent,
                divider: true,
              ),
            if (payment.isOverdueButPayable)
              THKeyValue(
                'Was due',
                DateFormat.MMMEd().add_jm().format(payment.dueAtUtc),
                divider: true,
              ),
          ],
        ),
        if (payment.isOverdueButPayable)
          const THCard(
            tone: THCardTone.accent,
            children: [
              THText(
                'This payment is past its due date, but you can still pay. '
                'Transfer the amount and upload your receipt.',
                style: THTextStyle.meta,
              ),
            ],
          ),
        if (payment.isClosed)
          const THCard(
            tone: THCardTone.danger,
            children: [
              THText(
                'This payment window has closed and the job was released. '
                'If you have already paid, contact support.',
                tone: THTone.danger,
              ),
            ],
          ),
        if (disclaimer?.isNotEmpty == true)
          THCard(
            tone: THCardTone.accent,
            children: [THText(disclaimer!, style: THTextStyle.meta)],
          ),
        if (payment.isClosed)
          const SizedBox.shrink()
        else if (bankReady) ...[
          THCard(
            children: [
              THKeyValue('Account name', bank!.accountName, bold: true),
              THKeyValue(
                'Account number',
                bank.accountNumber,
                bold: true,
                divider: true,
              ),
              InkWell(
                key: const Key('copy_reference_button'),
                onTap: () => _copy(payment.reference, 'Reference'),
                child: THKeyValue(
                  'Reference',
                  payment.reference,
                  bold: true,
                  divider: true,
                  copy: true,
                ),
              ),
            ],
          ),
          if (payment.canUploadReceipt)
            InkWell(
              key: const Key('upload_receipt_box'),
              onTap: state.isUploading ? null : _upload,
              borderRadius: BorderRadius.circular(Radii.tile),
              child: const THDashBox(
                icon: Icons.upload_rounded,
                title: 'Upload your receipt',
                subtitle: 'Staff verify it, then the job completes',
              ),
            ),
        ] else
          THCard(
            tone: THCardTone.danger,
            children: [
              const THText(
                'Bank transfer details are unavailable. Do not transfer money until valid instructions are shown.',
                tone: THTone.danger,
              ),
            ],
          ),
        if (payment.stage == PaymentStage.rejected)
          THCard(
            tone: THCardTone.danger,
            children: [
              const THText(
                'Receipt needs another look',
                style: THTextStyle.title,
                tone: THTone.danger,
              ),
              THText(
                payment.rejectReason ?? 'The receipt could not be accepted.',
                tone: THTone.soft,
              ),
              if (payment.reUploadCount > 0)
                THText(
                  'Sent back ${payment.reUploadCount} ${payment.reUploadCount == 1 ? 'time' : 'times'}.',
                  style: THTextStyle.meta,
                ),
            ],
          ),
      ],
    );
  }

  /// "Labour · 2.5 h × $85" (mockup ho_payment). Falls back to "Labour" when
  /// hours or rate are missing; never invents a figure.
  String _labourLabel(Job job) {
    final hours = job.finalHours ?? job.estimatedHours ?? job.hours.toDouble();
    final rate = job.hourlyRate;
    if (hours <= 0 || rate == null) return 'Labour';
    final h = hours == hours.roundToDouble()
        ? hours.toInt().toString()
        : hours.toString();
    final r = formatMoney(rate).replaceFirst(RegExp(r'\.00$'), '');
    return 'Labour · $h h × $r';
  }
}

class HoPaymentStatusScreen extends ConsumerStatefulWidget {
  const HoPaymentStatusScreen({super.key, required this.jobId});
  final String jobId;

  @override
  ConsumerState<HoPaymentStatusScreen> createState() =>
      _HoPaymentStatusScreenState();
}

class _HoPaymentStatusScreenState extends ConsumerState<HoPaymentStatusScreen>
    with JobLiveUpdates<HoPaymentStatusScreen> {
  @override
  String get liveJobId => widget.jobId;

  // Verify / reject both move the job status server-side, so the job group's
  // JobStatusChanged is the cue to re-read the payment. Adjustments don't
  // affect the receipt.
  @override
  bool get liveIncludesAdjustments => false;

  @override
  void onJobLiveUpdate() {
    unawaited(ref.read(paymentViewModelProvider(widget.jobId).notifier).load());
  }

  @override
  void initState() {
    super.initState();
    Future.microtask(
      () => ref.read(paymentViewModelProvider(widget.jobId).notifier).load(),
    );
    startJobLiveUpdates();
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(paymentViewModelProvider(widget.jobId));
    final payment = state.payment;
    // Status is a post-submission view. While the transfer is still pending
    // the payment screen is the one place to act, so never show a "status"
    // sub-screen for it.
    if (payment?.stage == PaymentStage.pending) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) context.pushReplacement('/jobs/${widget.jobId}/payment');
      });
    }
    final isV2 =
        ref.watch(paymentJobProvider(widget.jobId)).valueOrNull?.usesV2Flow ??
        true;
    final stage = payment?.stage;
    final title = switch (stage) {
      PaymentStage.verified => 'Payment confirmed',
      PaymentStage.rejected => 'Receipt needs another look',
      PaymentStage.expired =>
        payment!.isOverdueButPayable
            ? 'Payment overdue'
            : 'Payment window expired',
      PaymentStage.submitted => 'Receipt sent for review',
      _ => 'Payment status',
    };
    final description = switch (stage) {
      PaymentStage.verified =>
        isV2
            ? 'Your payment has been verified and the completed work is settled.'
            : 'Your payment has been verified. The job is booked with your tradie.',
      PaymentStage.rejected =>
        payment?.rejectReason ?? 'Please upload a clearer receipt.',
      PaymentStage.expired =>
        payment!.isOverdueButPayable
            ? 'This payment is past its due date, but you can still pay. '
                  'Transfer the amount and upload your receipt.'
            : isV2
            ? 'The payment window closed without a receipt. Contact support for help.'
            : 'This match has been released. Start again to find another tradie.',
      PaymentStage.submitted => 'Our team is checking your receipt. We usually verify within one business day.',
      _ => state.error ?? 'Payment status is unavailable.',
    };
    final kind = stage == PaymentStage.verified
        ? THBadgeKind.ok
        : stage == PaymentStage.rejected || stage == PaymentStage.expired
        ? THBadgeKind.danger
        : THBadgeKind.accent;
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        key: const Key('payment_status_screen'),
        appBar: const THAppBar(title: 'Payment status'),
        stickyBar: payment == null
            ? null
            : THStickyBar(
                children: [
                  THButton(
                    label: 'Back to job',
                    kind: THButtonKind.secondary,
                    onPressed: () => context.go('/jobs/${widget.jobId}/detail'),
                  ),
                  if (stage == PaymentStage.rejected)
                    THButton(
                      label: 'Upload again',
                      kind: THButtonKind.accent,
                      onPressed: () => context.pushReplacement(
                        '/jobs/${widget.jobId}/payment',
                      ),
                    ),
                  if (payment.isOverdueButPayable)
                    THButton(
                      label: 'Pay now',
                      kind: THButtonKind.accent,
                      onPressed: () => context.pushReplacement(
                        '/jobs/${widget.jobId}/payment',
                      ),
                    )
                  else if (stage == PaymentStage.expired && isV2)
                    THButton(
                      label: 'Contact support',
                      onPressed: () => context.push('/settings'),
                    ),
                ],
              ),
        scrollable: true,
        body: payment == null
            ? Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  THText(
                    state.error ?? 'Loading payment status…',
                    tone: state.error == null ? THTone.soft : THTone.danger,
                  ),
                  if (state.error != null)
                    THButton(
                      label: 'Try again',
                      kind: THButtonKind.secondary,
                      onPressed: () => ref
                          .read(paymentViewModelProvider(widget.jobId).notifier)
                          .load(),
                    ),
                ],
              )
            : Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: Space.s3,
                children: [
                  const SizedBox(height: Space.s3),
                  _StatusHeader(
                    title: title,
                    description: description,
                    kind: kind,
                  ),
                  THCard(
                    children: [
                      THKeyValue(
                        'Amount',
                        '${formatMoney(payment.amount)} ${payment.currency}',
                        bold: true,
                      ),
                      THKeyValue(
                        'Reference',
                        payment.reference,
                        bold: true,
                        divider: true,
                      ),
                      if (payment.submittedAtUtc case final submitted?)
                        THKeyValue(
                          'Submitted',
                          DateFormat.MMMEd().add_jm().format(submitted),
                          divider: true,
                        ),
                      THKeyValue(
                        'Status',
                        payment.displayLabel,
                        badge: stage == PaymentStage.verified
                            ? THBadgeKind.ok
                            : kind,
                        divider: true,
                      ),
                    ],
                  ),
                ],
              ),
      ),
    );
  }
}

/// Centred outcome of the payment: icon, headline and what happens next.
class _StatusHeader extends StatelessWidget {
  const _StatusHeader({
    required this.title,
    required this.description,
    required this.kind,
  });

  final String title;
  final String description;
  final THBadgeKind kind;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final (tint, color, icon) = switch (kind) {
      THBadgeKind.ok => (c.successTint, c.success, Icons.check_rounded),
      THBadgeKind.danger => (
        c.dangerTint,
        c.danger,
        Icons.priority_high_rounded,
      ),
      _ => (c.accentTint, c.accentText, Icons.hourglass_top_rounded),
    };
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Space.s3),
      child: Column(
        spacing: Space.s3,
        children: [
          ExcludeSemantics(
            child: Container(
              width: Sizes.avatar,
              height: Sizes.avatar,
              decoration: BoxDecoration(color: tint, shape: BoxShape.circle),
              child: Icon(icon, size: Sizes.iconLg, color: color),
            ),
          ),
          Semantics(
            header: true,
            child: Text(
              title,
              textAlign: TextAlign.center,
              style: THType.title.copyWith(color: c.text),
            ),
          ),
          Text(
            description,
            textAlign: TextAlign.center,
            style: THType.body.copyWith(color: c.textSoft),
          ),
        ],
      ),
    );
  }
}
