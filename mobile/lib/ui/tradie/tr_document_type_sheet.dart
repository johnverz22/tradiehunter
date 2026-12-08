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

/// Asks which offered service a document covers. Returns null when dismissed;
/// a null `serviceId` means it is not specific to one service.
Future<({int? serviceId})?> showTrDocumentServiceSheet(
  BuildContext context, {
  required ThemeMode themeMode,
  required Map<int, String> services,
}) => showModalBottomSheet<({int? serviceId})>(
  context: context,
  useRootNavigator: true,
  isScrollControlled: true,
  backgroundColor: Colors.transparent,
  builder: (_) => ThScope(
    themeMode: themeMode,
    child: _TrDocumentServiceSheet(services: services),
  ),
);

class _TrDocumentServiceSheet extends StatelessWidget {
  const _TrDocumentServiceSheet({required this.services});

  final Map<int, String> services;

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
            const THText(
              'Which service does it cover?',
              style: THTextStyle.title,
            ),
            for (final service in services.entries)
              ListTile(
                key: Key('document_service_${service.key}'),
                contentPadding: EdgeInsets.zero,
                title: THText(service.value, style: THTextStyle.body),
                trailing: const Icon(Icons.chevron_right_rounded),
                onTap: () =>
                    Navigator.of(context).pop((serviceId: service.key)),
              ),
            ListTile(
              key: const Key('document_service_none'),
              contentPadding: EdgeInsets.zero,
              title: const THText(
                'Not for one specific service',
                style: THTextStyle.body,
              ),
              trailing: const Icon(Icons.chevron_right_rounded),
              onTap: () => Navigator.of(context).pop((serviceId: null)),
            ),
          ],
        ),
      ),
    ),
  );
}
