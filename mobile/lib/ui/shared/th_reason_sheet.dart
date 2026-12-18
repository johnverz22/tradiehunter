import 'package:flutter/material.dart';

import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// Asks for a short written reason (or optional note) and returns it, or null
/// when dismissed. Used for rejecting a receipt and for escalating to staff.
Future<String?> showThReasonSheet(
  BuildContext context, {
  required ThemeMode themeMode,
  required String title,
  required String message,
  required String fieldLabel,
  required String confirmLabel,
  bool required = true,
  int maxLength = 500,
  THButtonKind confirmKind = THButtonKind.primary,
}) => showModalBottomSheet<String>(
  context: context,
  isScrollControlled: true,
  useSafeArea: true,
  builder: (_) => ThScope(
    themeMode: themeMode,
    child: ThReasonSheet(
      title: title,
      message: message,
      fieldLabel: fieldLabel,
      confirmLabel: confirmLabel,
      required: required,
      maxLength: maxLength,
      confirmKind: confirmKind,
    ),
  ),
);

class ThReasonSheet extends StatefulWidget {
  const ThReasonSheet({
    super.key,
    required this.title,
    required this.message,
    required this.fieldLabel,
    required this.confirmLabel,
    this.required = true,
    this.maxLength = 500,
    this.confirmKind = THButtonKind.primary,
  });

  final String title;
  final String message;
  final String fieldLabel;
  final String confirmLabel;
  final bool required;
  final int maxLength;
  final THButtonKind confirmKind;

  @override
  State<ThReasonSheet> createState() => _ThReasonSheetState();
}

class _ThReasonSheetState extends State<ThReasonSheet> {
  final _controller = TextEditingController();
  bool _submitted = false;

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  void _confirm() {
    final text = _controller.text.trim();
    if (widget.required && text.isEmpty) {
      setState(() => _submitted = true);
      return;
    }
    Navigator.pop(context, text);
  }

  @override
  Widget build(BuildContext context) => SafeArea(
    child: Padding(
      padding: EdgeInsets.fromLTRB(
        Sizes.gutter,
        Space.s5,
        Sizes.gutter,
        MediaQuery.viewInsetsOf(context).bottom + Space.s5,
      ),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: Space.s3,
          children: [
            THText(widget.title, style: THTextStyle.h2),
            THText(widget.message, style: THTextStyle.body, tone: THTone.soft),
            THTextField(
              key: const Key('reason_field'),
              label: widget.fieldLabel,
              controller: _controller,
              maxLines: 3,
              maxLength: widget.maxLength,
              errorText: _submitted && _controller.text.trim().isEmpty
                  ? 'Please add a short reason.'
                  : null,
              onChanged: (_) {
                if (_submitted) setState(() {});
              },
            ),
            THButton(
              key: const Key('reason_sheet_confirm'),
              label: widget.confirmLabel,
              kind: widget.confirmKind,
              onPressed: _confirm,
            ),
          ],
        ),
      ),
    ),
  );
}
