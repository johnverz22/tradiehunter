// P14 (M7.6): the tradie's warnings and the one-time dispute form.
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../models/warning.dart';
import '../../repositories/profile_repository.dart';
import '../../repositories/warnings_repository.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../../viewmodels/warnings_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../feedback/th_state_view.dart';

class TrWarningsScreen extends ConsumerWidget {
  const TrWarningsScreen({super.key});

  static const String route = '/tradie/warnings';

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final themeMode = ref.watch(themeModeProvider);
    final warnings = ref.watch(trWarningsProvider);
    return ThScope(
      themeMode: themeMode,
      child: THScaffold(
        key: const Key('tradie_warnings_screen'),
        appBar: const THAppBar(title: 'Warnings'),
        scrollable: true,
        body: warnings.when(
          loading: () =>
              const ThStateView.loading(label: 'Loading warnings...'),
          error: (_, _) => ThStateView.error(
            message: 'Could not load your warnings. Please try again.',
            onRetry: () => ref.invalidate(trWarningsProvider),
          ),
          data: (rows) => rows.isEmpty
              ? const ThStateView.empty(
                  icon: Icons.check_circle_outline_rounded,
                  title: 'No warnings',
                )
              : Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: Space.s3,
                  children: [
                    for (final warning in rows)
                      TrWarningCard(
                        warning: warning,
                        onDispute: () async {
                          final sent = await showModalBottomSheet<bool>(
                            context: context,
                            useRootNavigator: true,
                            isScrollControlled: true,
                            builder: (_) => ThScope(
                              themeMode: themeMode,
                              child: TrDisputeSheet(warningId: warning.id),
                            ),
                          );
                          if (sent == true) ref.invalidate(trWarningsProvider);
                        },
                      ),
                  ],
                ),
        ),
      ),
    );
  }
}

class TrWarningCard extends StatelessWidget {
  const TrWarningCard({
    super.key,
    required this.warning,
    required this.onDispute,
  });

  final UserWarning warning;
  final VoidCallback onDispute;

  @override
  Widget build(BuildContext context) {
    final deadline = DateFormat.yMMMd().add_jm().format(
      warning.deadline.toLocal(),
    );
    return THCard(
      children: [
        Align(
          alignment: AlignmentDirectional.centerStart,
          child: THBadge(
            warning.statusLabel,
            kind: warning.outcome == 'Withdrawn'
                ? THBadgeKind.ok
                : THBadgeKind.danger,
          ),
        ),
        const SizedBox(height: Space.s2),
        THText(warning.reason),
        if (warning.jobTitle != null) ...[
          const SizedBox(height: Space.s2),
          THText(
            'Job: ${warning.jobTitle}',
            style: THTextStyle.meta,
            tone: THTone.soft,
          ),
        ],
        if (warning.reportText != null)
          THText(
            'Report: ${warning.reportText}',
            style: THTextStyle.meta,
            tone: THTone.soft,
          ),
        if (warning.disputeText != null) ...[
          const SizedBox(height: Space.s2),
          THText('Your dispute: ${warning.disputeText}'),
        ],
        if (warning.decisionNote != null) ...[
          const SizedBox(height: Space.s2),
          THText('Our decision: ${warning.decisionNote}'),
        ],
        if (warning.canDispute) ...[
          const SizedBox(height: Space.s2),
          THText(
            'You can dispute this once, until $deadline.',
            style: THTextStyle.meta,
            tone: THTone.soft,
          ),
          const SizedBox(height: Space.s3),
          THButton(
            key: Key('warning_dispute_${warning.id}'),
            label: 'Dispute warning',
            kind: THButtonKind.secondary,
            onPressed: onDispute,
          ),
        ],
      ],
    );
  }
}

/// Pops `true` once the dispute is sent.
class TrDisputeSheet extends ConsumerStatefulWidget {
  const TrDisputeSheet({super.key, required this.warningId});

  final int warningId;

  @override
  ConsumerState<TrDisputeSheet> createState() => _TrDisputeSheetState();
}

class _TrDisputeSheetState extends ConsumerState<TrDisputeSheet> {
  final _text = TextEditingController();
  final List<({String path, String name})> _files = [];
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  Future<void> _pick() async {
    final picked = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: kWarningFileExtensions,
    );
    if (!mounted || picked.isEmpty) return;
    setState(() {
      for (final file in picked) {
        final path = file.path;
        if (path != null && _files.length < kMaxWarningFiles) {
          _files.add((path: path, name: file.name));
        }
      }
    });
  }

  Future<void> _send() async {
    final text = _text.text.trim();
    if (text.isEmpty) {
      setState(() => _error = 'Explain why you dispute this warning.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(warningsRepositoryProvider).dispute(
        widget.warningId,
        text,
        [for (final file in _files) file.path],
      );
      if (!mounted) return;
      THNotice.success(context, 'Dispute sent for review.');
      Navigator.of(context).pop(true);
    } on ProfileApiException catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = e.message;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => SafeArea(
    child: SingleChildScrollView(
      padding: EdgeInsets.only(
        left: Space.s4,
        right: Space.s4,
        top: Space.s4,
        bottom: Space.s4 + MediaQuery.viewInsetsOf(context).bottom,
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: Space.s3,
        children: [
          const THText('Dispute warning', style: THTextStyle.title),
          THTextField(
            key: const Key('dispute_text'),
            label: 'What happened',
            controller: _text,
            minLines: 4,
            maxLines: 8,
            maxLength: 4000,
          ),
          for (var i = 0; i < _files.length; i++)
            Row(
              children: [
                Expanded(child: THText(_files[i].name)),
                IconButton(
                  tooltip: 'Remove file ${i + 1}',
                  onPressed: _busy
                      ? null
                      : () => setState(() => _files.removeAt(i)),
                  icon: const THIcon(Icons.close_rounded, tone: THTone.danger),
                ),
              ],
            ),
          if (_files.length < kMaxWarningFiles)
            THButton(
              key: const Key('dispute_attach'),
              label: 'Attach files (optional)',
              kind: THButtonKind.ghost,
              onPressed: _busy ? null : _pick,
            ),
          if (_error != null) THText(_error!, tone: THTone.danger),
          THButton(
            key: const Key('dispute_send'),
            label: 'Send dispute',
            loading: _busy,
            onPressed: _busy ? null : _send,
          ),
        ],
      ),
    ),
  );
}
