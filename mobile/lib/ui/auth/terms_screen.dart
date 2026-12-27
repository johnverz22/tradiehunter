// Terms and Privacy. The web pages are the only copy of the legal text, so the
// app opens them and never carries its own wording.
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../network/external_launcher.dart';
import '../../viewmodels/locale_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';

class ThTermsScreen extends ConsumerWidget {
  const ThTermsScreen({super.key});

  Future<void> _open(BuildContext context, WidgetRef ref, String url) async {
    final opened = await ref.read(externalLauncherProvider).openWeb(url);
    if (!opened && context.mounted) {
      THNotice.warning(context, 'Couldn’t open the page.');
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final config = ref.watch(localeConfigProvider);
    final terms = localeConfigUrl(config.valueOrNull, 'termsOfServiceUrl');
    final privacy = localeConfigUrl(config.valueOrNull, 'privacyPolicyUrl');

    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final c = context.th;
          return Scaffold(
            key: const Key('terms_screen'),
            backgroundColor: c.paper,
            appBar: const THAppBar(title: 'Terms and Conditions'),
            body: SafeArea(
              top: false,
              child: ListView(
                padding: const EdgeInsets.all(Sizes.gutter),
                children: [
                  Text(
                    'Our Terms of Service and Privacy Policy open in your browser.',
                    style: THType.body.copyWith(color: c.textSoft),
                  ),
                  const SizedBox(height: Space.s5),
                  if (config.isLoading)
                    const THButton(label: 'Loading', loading: true)
                  else if (terms == null || privacy == null) ...[
                    Text(
                      'We couldn’t load the links. Check your connection and try again.',
                      style: THType.body.copyWith(color: c.text),
                    ),
                    const SizedBox(height: Space.s4),
                    THButton(
                      key: const Key('terms_retry'),
                      label: 'Try again',
                      onPressed: () => ref.invalidate(localeConfigProvider),
                    ),
                  ] else ...[
                    THButton(
                      key: const Key('terms_open'),
                      label: 'Read Terms of Service',
                      onPressed: () => _open(context, ref, terms),
                    ),
                    const SizedBox(height: Space.s4),
                    THButton(
                      key: const Key('privacy_open'),
                      label: 'Read Privacy Policy',
                      kind: THButtonKind.secondary,
                      onPressed: () => _open(context, ref, privacy),
                    ),
                  ],
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}
