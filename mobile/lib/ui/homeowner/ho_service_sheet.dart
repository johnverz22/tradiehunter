import 'package:flutter/material.dart';

import '../../models/marketplace.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../shared/th_category_browser.dart';

/// Service picker sheet. The mockup only draws a chevron field, so the sheet
/// is composed from TH* primitives (`needs-design`, G-8).
Future<ServiceOption?> showThServiceSheet(
  BuildContext context, {
  required List<ServiceOption> services,
  ServiceOption? selected,
}) {
  final theme = Theme.of(context);
  return showModalBottomSheet<ServiceOption>(
    context: context,
    isScrollControlled: true,
    backgroundColor: Colors.transparent,
    builder: (ctx) {
      return Theme(
        data: theme,
        child: Builder(
          builder: (ctx) {
            final c = ctx.th;
            return FractionallySizedBox(
              heightFactor: 0.6,
              child: Container(
                decoration: BoxDecoration(
                  color: c.surface,
                  borderRadius: const BorderRadius.vertical(
                    top: Radius.circular(Radii.sheet),
                  ),
                ),
                child: SafeArea(
                  top: false,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Padding(
                        padding: const EdgeInsets.fromLTRB(
                          Sizes.gutter,
                          Space.s4,
                          Sizes.gutter,
                          Space.s2,
                        ),
                        child: THText(
                          'Choose a service',
                          style: THTextStyle.title,
                        ),
                      ),
                      Expanded(
                        child: ThCategoryBrowser<ServiceOption>(
                          services: services,
                          selectedId: selected?.id,
                          onSelected: (service) => Navigator.pop(ctx, service),
                          padding: const EdgeInsets.fromLTRB(
                            Sizes.gutter,
                            Space.s1,
                            Sizes.gutter,
                            Space.s4,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      );
    },
  );
}
