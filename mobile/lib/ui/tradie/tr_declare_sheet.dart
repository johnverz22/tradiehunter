// P14 (M7.1): declare licence, insurance or certificate details.
import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../../services/secure_screen.dart';
import '../../models/tradie_onboarding.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../shared/th_choice_pills.dart';

typedef TrDeclareAnswer = ({
  CredentialDeclaration declaration,
  bool attachFile,
});

Future<TrDeclareAnswer?> showTrDeclareSheet(
  BuildContext context, {
  required ThemeMode themeMode,
  required CredentialKind kind,
}) => showModalBottomSheet<TrDeclareAnswer>(
  context: context,
  useRootNavigator: true,
  isScrollControlled: true,
  builder: (_) => ThScope(
    themeMode: themeMode,
    child: SecureScreen(child: TrDeclareSheet(kind: kind)),
  ),
);

class TrDeclareSheet extends StatefulWidget {
  const TrDeclareSheet({super.key, required this.kind});

  final CredentialKind kind;

  @override
  State<TrDeclareSheet> createState() => _TrDeclareSheetState();
}

class _TrDeclareSheetState extends State<TrDeclareSheet> {
  static const _boards = ['PGDB', 'EWRB', 'LBP'];

  final _number = TextEditingController();
  String? _board;
  DateTime? _expires;
  String? _error;

  @override
  void dispose() {
    _number.dispose();
    super.dispose();
  }

  Future<void> _pickDate() async {
    final now = DateTime.now();
    final picked = await showDatePicker(
      context: context,
      initialDate: _expires ?? now.add(const Duration(days: 365)),
      firstDate: now,
      lastDate: DateTime(now.year + 20),
    );
    if (picked != null && mounted) setState(() => _expires = picked);
  }

  void _save({required bool attachFile}) {
    final isLicence = widget.kind == CredentialKind.license;
    final number = _number.text.trim();
    final error = isLicence && (_board == null || number.isEmpty)
        ? 'Choose the board and enter the licence number.'
        : widget.kind != CredentialKind.certification && _expires == null
        ? 'Choose the expiry date.'
        : null;
    if (error != null) {
      setState(() => _error = error);
      return;
    }
    Navigator.of(context).pop((
      declaration: CredentialDeclaration(
        licenceBoard: isLicence ? _board : null,
        licenceNumber: isLicence ? number : null,
        expiresOn: _expires,
      ),
      attachFile: attachFile,
    ));
  }

  @override
  Widget build(BuildContext context) {
    final isCertificate = widget.kind == CredentialKind.certification;
    return SafeArea(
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
            THText(widget.kind.label, style: THTextStyle.title),
            const THText(
              'You are declaring these details. Homeowners see them as '
              'self-declared.',
              style: THTextStyle.meta,
              tone: THTone.soft,
            ),
            if (widget.kind == CredentialKind.license) ...[
              ThChoicePills(
                items: [
                  for (final board in _boards)
                    ThChoicePillItem(
                      key: Key('declare_board_$board'),
                      label: board,
                      selected: _board == board,
                      onSelected: () => setState(() => _board = board),
                    ),
                ],
              ),
              THTextField(
                key: const Key('declare_number'),
                label: 'Licence number',
                controller: _number,
                maxLength: 50,
              ),
            ],
            if (!isCertificate)
              THButton(
                key: const Key('declare_expiry'),
                label: _expires == null
                    ? 'Choose expiry date'
                    : 'Expires ${DateFormat.yMMMd().format(_expires!)}',
                kind: THButtonKind.secondary,
                onPressed: _pickDate,
              ),
            if (_error != null) THText(_error!, tone: THTone.danger),
            THButton(
              key: const Key('declare_save'),
              label: 'Save without a file',
              onPressed: () => _save(attachFile: false),
            ),
            THButton(
              key: const Key('declare_attach'),
              label: 'Attach a file and save',
              kind: THButtonKind.secondary,
              onPressed: () => _save(attachFile: true),
            ),
          ],
        ),
      ),
    );
  }
}
