import 'package:flutter/material.dart';

import '../../models/tradie_onboarding.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';

/// Asks what a verification document is before it is picked and uploaded.
/// Returns null when dismissed.
Future<CredentialKind?> showTrDocumentTypeSheet(
  BuildContext context, {
  required ThemeMode themeMode,
}) => showModalBottomSheet<CredentialKind>(
  context: context,
  useRootNavigator: true,
  isScrollControlled: true,
  backgroundColor: Colors.transparent,
  builder: (_) =>
      ThScope(themeMode: themeMode, child: const _TrDocumentTypeSheet()),
);

class _TrDocumentTypeSheet extends StatelessWidget {
  const _TrDocumentTypeSheet();

  @override
  Widget build(BuildContext context) => Material(
    color: context.th.surface,
    borderRadius: const BorderRadius.vertical(
      top: Radius.circular(Radii.sheet),
    ),
    child: SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(Space.s5),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: Space.s2,
          children: [
            const THText('What is this document?', style: THTextStyle.title),
            for (final kind in CredentialKind.values)
              ListTile(
                key: Key('document_type_${kind.name}'),
                contentPadding: EdgeInsets.zero,
                title: THText(kind.label, style: THTextStyle.body),
                trailing: const Icon(Icons.chevron_right_rounded),
                onTap: () => Navigator.of(context).pop(kind),
              ),
          ],
        ),
      ),
    ),
  );
}
