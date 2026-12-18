import 'dart:io';

import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';

import '../../utils/money.dart';
import '../../utils/money_input.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// What the sheet hands back: the amount as wire text and the picked file.
class ThReceiptResult {
  const ThReceiptResult({required this.amount, required this.path});
  final String amount;
  final String path;
}

/// Receipt upload with an amount field, used for homeowner receipts on a
/// Direct job and for a tradie's fee statement receipts.
Future<ThReceiptResult?> showThReceiptSheet(
  BuildContext context, {
  required ThemeMode themeMode,
  required String title,
  required String message,
  required String confirmLabel,
  Decimal? maxAmount,
  Decimal? suggestedAmount,
}) => showModalBottomSheet<ThReceiptResult>(
  context: context,
  isScrollControlled: true,
  useSafeArea: true,
  builder: (_) => ThScope(
    themeMode: themeMode,
    child: ThReceiptSheet(
      title: title,
      message: message,
      confirmLabel: confirmLabel,
      maxAmount: maxAmount,
      suggestedAmount: suggestedAmount,
    ),
  ),
);

class ThReceiptSheet extends StatefulWidget {
  const ThReceiptSheet({
    super.key,
    required this.title,
    required this.message,
    required this.confirmLabel,
    this.maxAmount,
    this.suggestedAmount,
  });

  final String title;
  final String message;
  final String confirmLabel;

  /// The most the receipt may declare (what is still to pay). Null = no cap.
  final Decimal? maxAmount;
  final Decimal? suggestedAmount;

  @override
  State<ThReceiptSheet> createState() => _ThReceiptSheetState();
}

class _ThReceiptSheetState extends State<ThReceiptSheet> {
  final _picker = ImagePicker();
  late final TextEditingController _amount = TextEditingController(
    text: widget.suggestedAmount == null
        ? ''
        : moneyWireString(widget.suggestedAmount!),
  );
  String? _path;
  bool _submitted = false;

  @override
  void dispose() {
    _amount.dispose();
    super.dispose();
  }

  Future<void> _pick(ImageSource source) async {
    final picked = await _picker.pickImage(
      source: source,
      maxWidth: 2000,
      maxHeight: 2000,
      imageQuality: 90,
    );
    if (picked != null && mounted) setState(() => _path = picked.path);
  }

  String? get _amountError {
    if (!_submitted) return null;
    final value = parseMoneyInput(_amount.text);
    if (value == null) return 'Enter an amount, for example 120.50.';
    final cap = widget.maxAmount;
    if (cap != null && value > cap) {
      return 'That is more than the ${formatMoney(cap)} still to pay.';
    }
    return null;
  }

  void _confirm() {
    setState(() => _submitted = true);
    final value = parseMoneyInput(_amount.text);
    if (value == null || _path == null || _amountError != null) return;
    Navigator.pop(
      context,
      ThReceiptResult(amount: moneyWireString(value), path: _path!),
    );
  }

  @override
  Widget build(BuildContext context) {
    final picked = _path;
    return SafeArea(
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
              THText(
                widget.message,
                style: THTextStyle.body,
                tone: THTone.soft,
              ),
              THTextField(
                key: const Key('receipt_amount_field'),
                label: 'Amount on the receipt',
                hint: '0.00',
                controller: _amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                errorText: _amountError,
                onChanged: (_) => setState(() {}),
              ),
              if (picked != null)
                ClipRRect(
                  borderRadius: BorderRadius.circular(Radii.tile),
                  child: Image.file(
                    File(picked),
                    height: Sizes.tapMin * 3,
                    fit: BoxFit.cover,
                    errorBuilder: (_, _, _) => const THDashBox(
                      icon: Icons.receipt_long_outlined,
                      title: 'Receipt selected',
                    ),
                  ),
                ),
              THButton(
                key: const Key('receipt_pick_gallery'),
                label: picked == null
                    ? 'Choose a receipt photo'
                    : 'Change photo',
                icon: Icons.photo_library_outlined,
                kind: THButtonKind.secondary,
                onPressed: () => _pick(ImageSource.gallery),
              ),
              THButton(
                key: const Key('receipt_pick_camera'),
                label: 'Take a photo',
                icon: Icons.photo_camera_outlined,
                kind: THButtonKind.secondary,
                onPressed: () => _pick(ImageSource.camera),
              ),
              if (_submitted && picked == null)
                const THText(
                  'Add a photo of the receipt.',
                  style: THTextStyle.meta,
                  tone: THTone.danger,
                ),
              THButton(
                key: const Key('receipt_sheet_confirm'),
                label: widget.confirmLabel,
                kind: THButtonKind.accent,
                onPressed: _confirm,
              ),
            ],
          ),
        ),
      ),
    );
  }
}
