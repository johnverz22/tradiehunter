// ThSplashScreen: v2 splash (migration plan 3.2, id `splash`).
//
// Hand-owned port of views/splash_screen.dart. Identical boot logic
// (first-launch → onboarding; JWT → role route; 2s delay; 12s role timeout)
// painted with TH tokens over a full-bleed photograph. Class is named
// ThSplashScreen so the router can import v1 and v2 side by side.
import 'package:flutter/material.dart';
import 'package:flutter/services.dart' show SystemUiOverlayStyle;
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../../viewmodels/auth_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';

class ThSplashScreen extends ConsumerStatefulWidget {
  const ThSplashScreen({super.key});

  @override
  ConsumerState<ThSplashScreen> createState() => _ThSplashScreenState();
}

class _ThSplashScreenState extends ConsumerState<ThSplashScreen> {
  final _storage = const FlutterSecureStorage();

  @override
  void initState() {
    super.initState();
    _checkAppState();
  }

  Future<void> _checkAppState() async {
    try {
      await Future.delayed(THDurations.splashIntro);
      if (!mounted) return;

      final prefs = await SharedPreferences.getInstance();
      final isFirstLaunch = prefs.getBool('is_first_launch') ?? true;

      if (isFirstLaunch) {
        await prefs.setBool('is_first_launch', false);
        if (mounted) context.go('/onboarding');
        return;
      }

      final token = await _storage.read(key: 'jwt_token');
      if (!mounted) return;

      if (token != null) {
        // Role fetch is time-boxed: any failure (offline, stale token,
        // timeout) falls through to /auth rather than stranding the user.
        final destination = await getRoleRoute(
          ref.read(sharedProfileRepositoryProvider),
        ).timeout(const Duration(seconds: 12), onTimeout: () => '/auth');
        if (mounted) context.go(destination);
      } else {
        context.go('/auth');
      }
    } catch (_) {
      if (mounted) context.go('/auth');
    }
  }

  @override
  Widget build(BuildContext context) {
    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final c = context.th;
          return Scaffold(
            body: AnnotatedRegion<SystemUiOverlayStyle>(
              // Fixed dark photo background → light status-bar icons in both
              // themes (overrides the theme-aware style from main.dart).
              value: SystemUiOverlayStyle.light,
              child: Stack(
                children: [
                  // Full-bleed photographic background.
                  Positioned.fill(
                    child: Image.asset(
                      'assets/illustrations/splash_background.png',
                      fit: BoxFit.cover,
                      filterQuality: FilterQuality.medium,
                    ),
                  ),
                  // Scrim keeps the wordmark legible over the photo.
                  Positioned.fill(
                    child: DecoratedBox(
                      decoration: BoxDecoration(
                        gradient: LinearGradient(
                          begin: Alignment.topCenter,
                          end: Alignment.bottomCenter,
                          colors: [
                            c.heroStart.withValues(alpha: 0.45),
                            Colors.transparent,
                            c.heroEnd.withValues(alpha: 0.6),
                          ],
                          stops: const [0.0, 0.45, 1.0],
                        ),
                      ),
                    ),
                  ),
                  // Wordmark + rule + tagline — upper third, over the blue sky.
                  Align(
                    alignment: const Alignment(0, -0.55),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const ThBrandMark(onDark: true),
                        const SizedBox(height: Space.s3),
                        THWordmark(large: true),
                        const SizedBox(height: Space.s3),
                        // Amber rule
                        Container(
                          width: Space.s8,
                          height: 2,
                          decoration: BoxDecoration(
                            color: c.heroGold,
                            borderRadius: BorderRadius.circular(Radii.hairline),
                          ),
                        ),
                        const SizedBox(height: Space.s3),
                        Text(
                          'Trusted tradies, sorted fast.',
                          style: THType.body.copyWith(
                            fontWeight: FW.medium,
                            color: c.onHero,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}
