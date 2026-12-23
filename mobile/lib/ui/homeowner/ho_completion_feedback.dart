// P14 (M7.5): the insurance question and an optional concern, once per job.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../models/credential_check.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../shared/th_choice_pills.dart';

final hoCompletionFeedbackProvider = FutureProvider.autoDispose
    .family<CompletionFeedback, String>(
      (ref, jobId) =>
          ref.watch(jobsRepositoryProvider).completionFeedback(jobId),
    );

/// Optional card: it shows nothing while loading, on error or when not offered.
class HoCompletionFeedbackCard extends ConsumerStatefulWidget {
  const HoCompletionFeedbackCard({super.key, required this.jobId});

  final String jobId;

  @override
  ConsumerState<HoCompletionFeedbackCard> createState() =>
      _HoCompletionFeedbackCardState();
}

class _HoCompletionFeedbackCardState
    extends ConsumerState<HoCompletionFeedbackCard> {
  static const _answers = {'Yes': 'Yes', 'No': 'No', 'DidNotAsk': 'Didn’t ask'};

  final _concern = TextEditingController();
  String? _answer;
  bool _busy = false;

  @override
  void dispose() {
    _concern.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    final concern = _concern.text.trim();
    if (_answer == null && concern.isEmpty) {
      THNotice.warning(context, 'Choose an answer or add a concern.');
      return;
    }
    setState(() => _busy = true);
    try {
      await ref
          .read(jobsRepositoryProvider)
          .completionFeedback(
            widget.jobId,
            insuranceAnswer: _answer,
            concern: concern.isEmpty ? null : concern,
          );
      if (!mounted) return;
      ref.invalidate(hoCompletionFeedbackProvider(widget.jobId));
    } on ProfileApiException catch (e) {
      if (mounted) THNotice.errorDynamic(context, e.message);
    }
    if (mounted) setState(() => _busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final data = ref
        .watch(hoCompletionFeedbackProvider(widget.jobId))
        .valueOrNull;
    if (data == null || (!data.canSubmit && !data.sent)) {
      return const SizedBox.shrink();
    }
    if (data.sent) {
      return const THCard(children: [THText('Thanks, your answer was sent.')]);
    }
    return THCard(
      children: [
        const THText(
          'Did you see proof of insurance?',
          style: THTextStyle.title,
        ),
        const SizedBox(height: Space.s2),
        ThChoicePills(
          items: [
            for (final answer in _answers.entries)
              ThChoicePillItem(
                key: Key('insurance_${answer.key}'),
                label: answer.value,
                selected: _answer == answer.key,
                onSelected: () => setState(() => _answer = answer.key),
              ),
          ],
        ),
        const SizedBox(height: Space.s3),
        THTextField(
          key: const Key('feedback_concern'),
          label: 'Any concern about licence or insurance? (optional)',
          controller: _concern,
          minLines: 2,
          maxLines: 4,
          maxLength: 1000,
        ),
        const THText(
          'Only our team sees this, not the tradie.',
          style: THTextStyle.meta,
          tone: THTone.soft,
        ),
        const SizedBox(height: Space.s3),
        THButton(
          key: const Key('feedback_send'),
          label: 'Send',
          kind: THButtonKind.secondary,
          loading: _busy,
          onPressed: _busy ? null : _send,
        ),
      ],
    );
  }
}
