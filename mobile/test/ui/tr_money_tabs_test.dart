// Earnings and Fees live in the tab shell: all five tradie tabs work from both,
// with Profile active, and public profiles still resolve.
import 'package:dio/dio.dart';
import 'package:fixo/models/direct_payment.dart';
import 'package:fixo/models/marketplace.dart';
import 'package:fixo/repositories/chat_reviews_repository.dart';
import 'package:fixo/repositories/direct_payments_repository.dart';
import 'package:fixo/repositories/profile_repository.dart';
import 'package:fixo/router/app_router.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:fixo/ui/shared/th_shell.dart';
import 'package:fixo/ui/tradie/tr_earnings_screen.dart';
import 'package:fixo/ui/tradie/tr_fees_screen.dart';
import 'package:fixo/viewmodels/direct_payment_viewmodel.dart';
import 'package:fixo/viewmodels/jobs_viewmodel.dart'
    show chatRepositoryProvider;
import 'package:fixo/viewmodels/profile_viewmodel.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'phase3_test_setup.dart';

class _ProfileRepo extends ProfileRepository {
  _ProfileRepo() : super(Dio(), const FlutterSecureStorage());

  @override
  Future<Map<String, dynamic>> getCurrentProfile() async => {'role': 1};

  @override
  Future<TradieEarnings> getEarnings() async => TradieEarnings(
    periodStartUtc: DateTime.utc(2026, 12, 27, 11),
    periodEndUtc: DateTime.utc(2027, 1, 3, 11),
    asOfUtc: DateTime.utc(2026, 12, 28),
    timeZone: 'Pacific/Auckland',
  );
}

class _ChatRepo extends ChatRepository {
  _ChatRepo() : super(Dio(), const FlutterSecureStorage());

  @override
  Future<List<ConversationSummary>> getConversations() async => const [];
}

class _FeesRepo extends DirectPaymentsRepository {
  _FeesRepo() : super(Dio());

  @override
  Future<TradieFees> getFees() async =>
      TradieFees.tryFromJson(const {'accruedAmount': '0'})!;
}

const _tabs = {
  'dock_home': '/tradie',
  'dock_jobs': '/jobs',
  'dock_chat': '/messages',
  'dock_notifications': '/alerts',
  'dock_profile': '/profile',
};

Future<GoRouter> _pumpShell(WidgetTester tester) async {
  tester.view.physicalSize = const Size(390, 844);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  final router = GoRouter(
    initialLocation: '/profile',
    routes: [
      ShellRoute(
        builder: (_, _, child) => ThShell(child: child),
        routes: [
          for (final path in _tabs.values)
            GoRoute(path: path, builder: (_, _) => Text('AT $path')),
          GoRoute(
            path: '/tradie/earnings',
            builder: (_, _) => const TrEarningsScreen(),
          ),
          GoRoute(
            path: '/tradie/fees',
            builder: (_, _) => const TrFeesScreen(),
          ),
        ],
      ),
    ],
  );
  addTearDown(router.dispose);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        profileRepositoryProvider.overrideWithValue(_ProfileRepo()),
        chatRepositoryProvider.overrideWithValue(_ChatRepo()),
        directPaymentsRepositoryProvider.overrideWithValue(_FeesRepo()),
      ],
      child: MaterialApp.router(routerConfig: router),
    ),
  );
  await tester.pumpAndSettle();
  return router;
}

void main() {
  setUpAll(() async {
    await loadPhase3Fixtures();
    FlutterSecureStorage.setMockInitialValues({});
  });
  setUp(() => SharedPreferences.setMockInitialValues({}));

  group('real router', () {
    for (final path in ['/tradie/earnings', '/tradie/fees']) {
      test('$path resolves inside the shell, not as a profile id', () {
        final match = appRouter.configuration.findMatch(Uri.parse(path));
        expect(match.fullPath, path);
        expect(match.matches.single, isA<ShellRouteMatch>());
      });
    }

    test('public profiles and fee statements still resolve', () {
      String resolve(String location) =>
          appRouter.configuration.findMatch(Uri.parse(location)).fullPath;
      expect(resolve('/tradie/abc-123'), '/tradie/:id');
      expect(resolve('/tradie/fees/7'), '/tradie/fees/:statementId');
    });
  });

  for (final screen in ['/tradie/earnings', '/tradie/fees']) {
    testWidgets('every tab works from $screen and Back returns', (
      tester,
    ) async {
      final router = await _pumpShell(tester);

      for (final tab in _tabs.entries) {
        router.go('/profile');
        await tester.pumpAndSettle();
        router.push(screen);
        await tester.pumpAndSettle();

        final dock = tester.widget<THDock>(find.byType(THDock));
        expect(dock.active, THDockTab.profile);
        expect(
          tester
              .widget<THGlyph>(
                find.descendant(
                  of: find.byKey(const Key('dock_profile')),
                  matching: find.byType(THGlyph),
                ),
              )
              .filled,
          isTrue,
        );

        await tester.tap(find.byKey(Key(tab.key)));
        await tester.pumpAndSettle();
        expect(find.text('AT ${tab.value}'), findsOneWidget, reason: tab.key);
      }

      router.go('/profile');
      await tester.pumpAndSettle();
      router.push(screen);
      await tester.pumpAndSettle();
      await tester.tap(
        find.descendant(
          of: find.byType(THAppBar),
          matching: find.byType(THIconButton),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.text('AT /profile'), findsOneWidget);
    });
  }
}
