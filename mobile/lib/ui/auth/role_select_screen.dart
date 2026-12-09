// ThRoleSelectScreen: v2 post-Google role picker (migration plan 3.2,
// id `role_select`).
//
// Hand-owned port of views/auth/role_select_screen.dart — same props
// (userId + P9-02 one-time registrationToken), same PopScope(no back), same
// disabled-until-selected Continue (D-6: no preselect), same routing (role 1 → /tradie/onboarding,
// role 0 → /home), same keys and card semantics. The gallery stub's "You can
// switch later in settings." copy is deliberately NOT used — tests assert it
// never appears (the backend does not support switching yet).
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../../viewmodels/auth_viewmodel.dart';
import '../../viewmodels/profile_viewmodel.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';

class ThRoleSelectScreen extends ConsumerStatefulWidget {
  final String userId;

  /// P9-02: one-time token from GoogleLogin — required by
  /// PATCH /api/auth/complete-registration.
  final String registrationToken;

  const ThRoleSelectScreen({
    super.key,
    required this.userId,
    required this.registrationToken,
  });

  @override
  ConsumerState<ThRoleSelectScreen> createState() => _ThRoleSelectScreenState();
}

class _ThRoleSelectScreenState extends ConsumerState<ThRoleSelectScreen> {
  int? _selectedRole;

  @override
  Widget build(BuildContext context) {
    final authState = ref.watch(authViewModelProvider);

    Future<void> pickRole(int role) async {
      final success = await ref
          .read(authViewModelProvider.notifier)
          .completeRegistration(widget.userId, widget.registrationToken, role);
      if (success && context.mounted) {
        // UserRole: Homeowner=0, Tradie=1.
        ref.invalidate(profileViewModelProvider);
        // New tradies go straight into the P1-09 onboarding wizard — without
        // a trade, a geo point, a schedule and a verified credential they can
        // never be matched, so the dashboard would be a dead end.
        context.go(role == 1 ? '/tradie/onboarding' : '/home');
      }
    }

    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final c = context.th;
          return PopScope(
            // Prevent back navigation — a stub account already exists on the
            // backend. The user must pick a role to complete sign-up.
            canPop: false,
            child: Scaffold(
              backgroundColor: c.paper,
              bottomNavigationBar: SafeArea(
                child: Padding(
                  padding: const EdgeInsets.fromLTRB(
                    Sizes.gutter,
                    Space.s2,
                    Sizes.gutter,
                    Space.s4,
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: Space.s2,
                    children: [
                      if (_selectedRole == null)
                        Text(
                          "Choose how you'll use TradieHunter",
                          key: const Key('role_helper'),
                          textAlign: TextAlign.center,
                          style: THType.meta.copyWith(color: c.textSoft),
                        ),
                      THButton(
                        label: 'Continue',
                        loading: authState.isLoading,
                        onPressed: _selectedRole == null
                            ? null
                            : () => pickRole(_selectedRole!),
                      ),
                    ],
                  ),
                ),
              ),
              body: SafeArea(
                bottom: false,
                child: Center(
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(
                      maxWidth: 480, // one-off: v1 auth form width
                    ),
                    child: SingleChildScrollView(
                      padding: const EdgeInsets.symmetric(
                        horizontal: Sizes.gutter,
                        vertical: Space.s8,
                      ),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          // Heading (left-aligned, per S08)
                          Text(
                            'How will you use\nTradieHunter?',
                            style: THType.h1.copyWith(
                              color: c.text,
                              fontWeight: FW.bold,
                              height: 1.2,
                            ),
                          ),
                          const SizedBox(height: Space.s8),
                          if (authState.error != null)
                            Padding(
                              padding: const EdgeInsets.only(bottom: Space.s4),
                              child: Text(
                                authState.error!,
                                style: THType.body.copyWith(color: c.danger),
                              ),
                            ),
                          _ThRoleChoice(
                            image: 'assets/illustrations/role_homeowner.png',
                            icon: Icons.home_rounded,
                            title: 'Homeowner',
                            description: 'Post jobs and hire local tradies',
                            selected: _selectedRole == 0,
                            onPressed: authState.isLoading
                                ? null
                                : () => setState(() => _selectedRole = 0),
                          ),
                          const SizedBox(height: Space.s4),
                          _ThRoleChoice(
                            image: 'assets/illustrations/role_tradie.png',
                            icon: Icons.handyman_rounded,
                            title: 'Tradie',
                            description: 'Find work and grow your business',
                            selected: _selectedRole == 1,
                            onPressed: authState.isLoading
                                ? null
                                : () => setState(() => _selectedRole = 1),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            ),
          );
        },
      ),
    );
  }
}

/// Role choice card — carries the v1 semantics contract:
/// `Semantics(selected, inMutuallyExclusiveGroup, button, label: '$title: $description')`
/// and the `ValueKey('checked') / ValueKey('unchecked')` radio indicator.
class _ThRoleChoice extends StatelessWidget {
  final String image;
  final String title;
  final String description;
  final IconData icon;
  final bool selected;
  final VoidCallback? onPressed;

  const _ThRoleChoice({
    required this.image,
    required this.title,
    required this.description,
    required this.icon,
    required this.selected,
    this.onPressed,
  });

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Semantics(
      selected: selected,
      inMutuallyExclusiveGroup: true,
      button: true,
      label: '$title: $description',
      child: GestureDetector(
        onTap: onPressed,
        child: AnimatedContainer(
          duration: THDurations.fast,
          clipBehavior: Clip.antiAlias,
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(Radii.card),
          ),
          // Border sits in the foreground so the photo doesn't cover it.
          foregroundDecoration: BoxDecoration(
            // Mockup `role_select`: the chosen card is accent-toned
            // (gold border + check), not brand navy.
            borderRadius: BorderRadius.circular(Radii.card),
            border: Border.all(
              color: selected ? c.accent : c.onHero.withValues(alpha: 0.35),
              width: selected ? Sizes.borderStrong : 1,
            ),
          ),
          child: Stack(
            children: [
              Positioned.fill(
                child: Image.asset(
                  image,
                  fit: BoxFit.cover,
                  filterQuality: FilterQuality.medium,
                ),
              ),
              // Navy scrim keeps the fixed photo legible under on-image
              // (white) text in both light and dark themes.
              Positioned.fill(
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    gradient: LinearGradient(
                      colors: [
                        c.heroStart.withValues(alpha: 0.72),
                        c.heroEnd.withValues(alpha: 0.45),
                      ],
                    ),
                  ),
                ),
              ),
              // Selected state keeps the mockup's accent tint as a gold wash
              // over the photo (the card fill is now the image itself).
              if (selected)
                Positioned.fill(
                  child: ColoredBox(color: c.accent.withValues(alpha: 0.14)),
                ),
              ConstrainedBox(
                // Tall, easy-to-hit choice cards (about 128 px).
                constraints: const BoxConstraints(
                  minHeight: Sizes.avatarLg * 2,
                ),
                child: Center(
                  child: Padding(
                    padding: const EdgeInsets.all(Space.s4),
                    child: Row(
                      spacing: Space.s3,
                      children: [
                        Container(
                          width: Sizes.tapMin,
                          height: Sizes.tapMin,
                          decoration: BoxDecoration(
                            color: c.onHero.withValues(alpha: 0.18),
                            borderRadius: BorderRadius.circular(Radii.control),
                          ),
                          child: Icon(icon, size: 22, color: c.onHero),
                        ),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            spacing: Space.s1,
                            children: [
                              Text(
                                title,
                                style: THType.title.copyWith(
                                  color: c.onHero,
                                  fontWeight: FW.semibold,
                                ),
                              ),
                              Text(
                                description,
                                style: THType.meta.copyWith(
                                  color: c.onHero.withValues(alpha: 0.85),
                                ),
                              ),
                            ],
                          ),
                        ),
                        AnimatedSwitcher(
                          duration: THDurations.fast,
                          child: selected
                              ? Container(
                                  key: const ValueKey('checked'),
                                  width: Space.s6,
                                  height: Space.s6,
                                  decoration: BoxDecoration(
                                    color: c.accent,
                                    shape: BoxShape.circle,
                                  ),
                                  child: Icon(
                                    Icons.check_rounded,
                                    size: Sizes.icon,
                                    color: c.onAccent,
                                  ),
                                )
                              : Container(
                                  key: const ValueKey('unchecked'),
                                  width: Space.s6,
                                  height: Space.s6,
                                  decoration: BoxDecoration(
                                    color: c.onHero.withValues(alpha: 0.15),
                                    shape: BoxShape.circle,
                                    border: Border.all(
                                      color: c.onHero.withValues(alpha: 0.6),
                                      width: Sizes.borderStrong,
                                    ),
                                  ),
                                ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
