import 'package:flutter/material.dart';

import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// Branded dialog: surface, radius and type come from the theme's
/// `dialogTheme`; actions are full-width [THButton]s stacked with the main
/// action first, so long labels never truncate.
class THDialog extends StatelessWidget {
  const THDialog({
    super.key,
    required this.title,
    this.message,
    this.content,
    required this.actions,
  }) : assert(message != null || content != null);

  final String title;
  final String? message;
  final Widget? content;

  /// Usually [THButton]s, main action first.
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    // Plain Dialog, not AlertDialog: AlertDialog wraps its child in
    // IntrinsicWidth, which cannot measure content containing LayoutBuilder
    // (e.g. THKeyValue rows).
    return Dialog(
      backgroundColor: c.surface,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(Radii.card),
        side: BorderSide(color: c.line),
      ),
      insetPadding: const EdgeInsets.symmetric(
        horizontal: Space.s6,
        vertical: Space.s6,
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(
              Space.s5,
              Space.s5,
              Space.s5,
              Space.s2,
            ),
            child: Text(title, style: THType.title.copyWith(color: c.text)),
          ),
          Flexible(
            child: SingleChildScrollView(
              padding: const EdgeInsets.symmetric(horizontal: Space.s5),
              child:
                  content ??
                  Text(
                    message!,
                    style: THType.body.copyWith(color: c.textSoft),
                  ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.all(Space.s5),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: Space.s2,
              children: actions,
            ),
          ),
        ],
      ),
    );
  }
}

/// Confirm / cancel dialog. Resolves to true only on confirm; dismissing
/// resolves to false. [destructive] styles the confirm button as danger.
Future<bool> showThConfirmDialog(
  BuildContext context, {
  required String title,
  required String message,
  required String confirmLabel,
  String cancelLabel = 'Cancel',
  bool destructive = false,
}) async {
  final result = await showDialog<bool>(
    context: context,
    builder: (ctx) => THDialog(
      title: title,
      message: message,
      actions: [
        THButton(
          label: confirmLabel,
          size: THButtonSize.sm,
          kind: destructive ? THButtonKind.danger : THButtonKind.primary,
          onPressed: () => Navigator.pop(ctx, true),
        ),
        THButton(
          label: cancelLabel,
          size: THButtonSize.sm,
          kind: THButtonKind.secondary,
          onPressed: () => Navigator.pop(ctx, false),
        ),
      ],
    ),
  );
  return result ?? false;
}

/// "Report abuse" dialog shared by chat and public profiles. Resolves to the
/// trimmed reason (possibly empty) on Report, or null when cancelled.
Future<String?> showThReportDialog(BuildContext context) {
  return showDialog<String>(
    context: context,
    builder: (ctx) => const _ThReportDialog(),
  );
}

/// Owns the reason [TextEditingController] so it is disposed with the dialog
/// route, not while the dismiss transition is still animating the field out.
class _ThReportDialog extends StatefulWidget {
  const _ThReportDialog();

  @override
  State<_ThReportDialog> createState() => _ThReportDialogState();
}

class _ThReportDialogState extends State<_ThReportDialog> {
  final _controller = TextEditingController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return THDialog(
      title: 'Report abuse',
      content: THTextField(
        label: 'What happened? (optional)',
        controller: _controller,
        minLines: 3,
        maxLines: 3,
      ),
      actions: [
        THButton(
          label: 'Report',
          size: THButtonSize.sm,
          kind: THButtonKind.danger,
          onPressed: () => Navigator.pop(context, _controller.text.trim()),
        ),
        THButton(
          label: 'Cancel',
          size: THButtonSize.sm,
          kind: THButtonKind.secondary,
          onPressed: () => Navigator.pop(context),
        ),
      ],
    );
  }
}
