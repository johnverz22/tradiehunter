import 'package:fixo/network/external_launcher.dart';
import 'package:fixo/ui/auth/terms_screen.dart';
import 'package:fixo/viewmodels/locale_viewmodel.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

class _Launcher extends ExternalLauncher {
  final opened = <String>[];

  @override
  Future<bool> openWeb(String url) async {
    opened.add(url);
    return true;
  }
}

void main() {
  setUp(() => SharedPreferences.setMockInitialValues({}));

  Future<_Launcher> mount(
    WidgetTester tester,
    Map<String, dynamic>? config,
  ) async {
    final launcher = _Launcher();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          localeConfigProvider.overrideWith((ref) async => config),
          externalLauncherProvider.overrideWithValue(launcher),
        ],
        child: const MaterialApp(home: ThTermsScreen()),
      ),
    );
    await tester.pumpAndSettle();
    return launcher;
  }

  testWidgets('opens the web Terms and Privacy pages', (tester) async {
    final launcher = await mount(tester, const {
      'locale': {
        'termsOfServiceUrl': 'https://example.test/terms/',
        'privacyPolicyUrl': 'https://example.test/privacy/',
      },
    });

    await tester.tap(find.byKey(const Key('terms_open')));
    await tester.tap(find.byKey(const Key('privacy_open')));

    expect(launcher.opened, [
      'https://example.test/terms/',
      'https://example.test/privacy/',
    ]);
  });

  testWidgets('offers a retry when the links cannot load', (tester) async {
    await mount(tester, null);

    expect(find.byKey(const Key('terms_retry')), findsOneWidget);
    expect(find.byKey(const Key('terms_open')), findsNothing);
  });
}
