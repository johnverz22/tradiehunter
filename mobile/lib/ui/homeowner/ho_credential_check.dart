// P14 (M7.3): the homeowner checks who is coming before work starts.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../models/credential_check.dart';
import '../../models/marketplace.dart';
import '../../network/external_launcher.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../feedback/th_state_view.dart';
import 'ho_job_detail_providers.dart';

final hoCredentialCheckProvider = FutureProvider.autoDispose
    .family<CredentialCheck, String>(
      (ref, jobId) =>
          ref.watch(jobsRepositoryProvider).getCredentialCheck(jobId),
    );

/// Card on the booked job. Shown only when the job carries a check.
class HoCredentialCheckCard extends StatelessWidget {
  const HoCredentialCheckCard({super.key, required this.job});

  final Job job;

  @override
  Widget build(BuildContext context) {
    final check = job.credentialCheck!;
    final (title, body) = check.isConfirmed
        ? (
            'Check done',
            'You confirmed the details. You can still report a problem '
                'before work starts.',
          )
        : check.required
        ? (
            'Check the licence',
            'Work can’t start until you check your tradie’s licence.',
          )
        : (
            'Check who’s coming',
            'Confirm your tradie’s identity when they arrive.',
          );
    return THCard(
      tone: check.blocksStart ? THCardTone.accent : THCardTone.defaultTone,
      children: [
        THText(title, style: THTextStyle.title),
        THText(body, style: THTextStyle.meta, tone: THTone.soft),
        const SizedBox(height: Space.s3),
        THButton(
          key: const Key('credential_check_open'),
          label: check.isConfirmed ? 'View details' : 'Check now',
          kind: check.blocksStart
              ? THButtonKind.accent
              : THButtonKind.secondary,
          onPressed: () => Navigator.of(context).push(
            MaterialPageRoute<void>(
              builder: (_) => HoCredentialCheckScreen(jobId: job.id),
            ),
          ),
        ),
      ],
    );
  }
}

class HoCredentialCheckScreen extends ConsumerStatefulWidget {
  const HoCredentialCheckScreen({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<HoCredentialCheckScreen> createState() =>
      _HoCredentialCheckScreenState();
}

class _HoCredentialCheckScreenState
    extends ConsumerState<HoCredentialCheckScreen> {
  final _reason = TextEditingController();
  bool _rejecting = false;
  bool _busy = false;
  String? _reasonError;

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  Future<void> _respond({required bool confirm}) async {
    final reason = _reason.text.trim();
    if (!confirm && reason.isEmpty) {
      setState(() => _reasonError = 'Tell us what was wrong.');
      return;
    }
    setState(() => _busy = true);
    try {
      await ref
          .read(jobsRepositoryProvider)
          .respondCredentialCheck(
            widget.jobId,
            confirm: confirm,
            reason: confirm ? null : reason,
          );
      if (!mounted) return;
      if (!confirm) {
        ref
            .read(jobsViewModelProvider.notifier)
            .applyStatusUpdate(widget.jobId, 'Cancelled');
      }
      ref.invalidate(hoJobDetailProvider(widget.jobId));
      THNotice.success(
        context,
        confirm ? NoticeCopy.credentialConfirmed : NoticeCopy.jobCancelled,
      );
      Navigator.of(context).pop();
    } on ProfileApiException catch (e) {
      if (!mounted) return;
      THNotice.errorDynamic(context, e.message);
      // The job or licence may have changed under us.
      ref.invalidate(hoCredentialCheckProvider(widget.jobId));
      setState(() => _busy = false);
    }
  }

  Future<void> _openRegister(String url) async {
    final opened = await ref.read(externalLauncherProvider).openWeb(url);
    if (!opened && mounted) {
      THNotice.warning(context, 'Couldn’t open the register.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final data = ref.watch(hoCredentialCheckProvider(widget.jobId));
    final check = data.valueOrNull;
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: THScaffold(
        appBar: const THAppBar(title: 'Check your tradie'),
        stickyBar: check == null || !check.canRespond ? null : _actions(check),
        body: data.when(
          loading: () => const ThStateView.loading(label: 'Loading details...'),
          error: (_, _) => ThStateView.error(
            message: 'Could not load the details. Please try again.',
            onRetry: () =>
                ref.invalidate(hoCredentialCheckProvider(widget.jobId)),
          ),
          data: _details,
        ),
      ),
    );
  }

  Widget _actions(CredentialCheck check) {
    final missingLicence = check.requiresLicence && check.licence == null;
    return THStickyBar(
      children: [
        if (_rejecting) ...[
          THButton(
            label: 'Back',
            kind: THButtonKind.secondary,
            onPressed: _busy ? null : () => setState(() => _rejecting = false),
          ),
          THButton(
            key: const Key('credential_reject_submit'),
            label: 'Reject and cancel job',
            kind: THButtonKind.danger,
            loading: _busy,
            onPressed: _busy ? null : () => _respond(confirm: false),
          ),
        ] else ...[
          THButton(
            key: const Key('credential_reject_start'),
            label: 'Something’s wrong',
            kind: THButtonKind.secondary,
            onPressed: _busy ? null : () => setState(() => _rejecting = true),
          ),
          if (!check.isConfirmed)
            THButton(
              key: const Key('credential_confirm'),
              label: 'Confirm details',
              loading: _busy,
              onPressed: _busy || missingLicence
                  ? null
                  : () => _respond(confirm: true),
            ),
        ],
      ],
    );
  }

  Widget _details(CredentialCheck check) {
    final licence = check.licence;
    final url = licence?.registerUrl;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        THCard(
          children: [
            THText(check.tradieName ?? 'Your tradie', style: THTextStyle.title),
            const THText(
              'Ask to see their photo ID and check the name matches.',
              style: THTextStyle.meta,
              tone: THTone.soft,
            ),
          ],
        ),
        if (licence != null)
          THCard(
            children: [
              if (licence.board != null) THKeyValue('Board', licence.board!),
              if (licence.licenceClass != null)
                THKeyValue('Class', licence.licenceClass!, divider: true),
              if (licence.number != null)
                THKeyValue('Licence number', licence.number!, divider: true),
              if (licence.expiresOn != null)
                THKeyValue(
                  'Valid until',
                  DateFormat.yMMMd().format(licence.expiresOn!),
                  divider: true,
                ),
              if (licence.selfDeclared)
                const THText(
                  'Self-declared by the tradie. Not yet checked by us.',
                  style: THTextStyle.meta,
                  tone: THTone.soft,
                ),
              if (url != null) ...[
                const SizedBox(height: Space.s3),
                THButton(
                  key: const Key('credential_register_link'),
                  label: 'Check the public register',
                  kind: THButtonKind.secondary,
                  icon: Icons.open_in_new_rounded,
                  onPressed: () => _openRegister(url),
                ),
              ],
            ],
          )
        else if (check.requiresLicence)
          const THCard(
            tone: THCardTone.danger,
            children: [
              THText('There is no current licence on file for this work.'),
            ],
          ),
        if (_rejecting)
          THCard(
            children: [
              const THText(
                'This cancels the job with no fee. Your reason goes to our '
                'team, not to the tradie.',
                style: THTextStyle.meta,
              ),
              const SizedBox(height: Space.s3),
              THTextField(
                key: const Key('credential_reason'),
                label: 'What was wrong?',
                controller: _reason,
                minLines: 3,
                maxLines: 5,
                maxLength: 1000,
                errorText: _reasonError,
                textCapitalization: TextCapitalization.sentences,
              ),
            ],
          ),
      ],
    );
  }
}
