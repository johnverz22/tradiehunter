// 13b S2: the tradie setup checklist. One account state at the top and one
// row per setup item; each row opens the wizard on the step that edits it.

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../models/tradie_readiness.dart';
import '../../viewmodels/theme_mode_viewmodel.dart';
import '../../viewmodels/tradie_readiness_viewmodel.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_state_view.dart';
import 'tr_setup_mapper.dart';

class TrSetupChecklistScreen extends ConsumerWidget {
  const TrSetupChecklistScreen({super.key});

  static const String route = '/tradie/setup';

  @override
  Widget build(BuildContext context, WidgetRef ref) => ThScope(
    themeMode: ref.watch(themeModeProvider),
    child: Builder(builder: (ctx) => _page(ctx, ref)),
  );

  Future<void> _open(BuildContext context, WidgetRef ref, String code) async {
    final step = trSetupCopyFor(code).step;
    await context.push('/tradie/onboarding?step=$step');
    ref.invalidate(tradieReadinessProvider);
  }

  Widget _page(BuildContext context, WidgetRef ref) {
    final readiness = ref.watch(tradieReadinessProvider);
    return THScaffold(
      appBar: const THAppBar(
        title: 'Set up your account',
        subtitle: 'What we need before you can take jobs',
      ),
      stickyBar: readiness.maybeWhen(
        data: (r) => THStickyBar(
          children: [
            Expanded(
              child: THButton(
                key: const Key('setup_continue_button'),
                label: r.state.needsSetup ? 'Skip for now' : 'Go to home',
                kind: r.state.needsSetup
                    ? THButtonKind.secondary
                    : THButtonKind.accent,
                onPressed: () => context.go('/tradie'),
              ),
            ),
          ],
        ),
        orElse: () => null,
      ),
      scrollable: true,
      body: readiness.when(
        loading: () => ThStateView.loading(),
        error: (_, _) => ThStateView.error(
          message: 'Could not load your setup. Please try again.',
          onRetry: () => ref.invalidate(tradieReadinessProvider),
        ),
        data: (r) => _content(context, ref, r),
      ),
    );
  }

  Widget _content(BuildContext context, WidgetRef ref, TradieReadiness r) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        THCard(
          key: const Key('setup_state_card'),
          tone: r.state == TradieSetupState.actionNeeded
              ? THCardTone.danger
              : THCardTone.defaultTone,
          children: [
            THText(trSetupStateTitle(r.state), style: THTextStyle.title),
            const SizedBox(height: Space.s1),
            THText(
              trSetupStateBody(r.state),
              style: THTextStyle.meta,
              tone: THTone.soft,
            ),
          ],
        ),
        for (final item in r.items) _row(context, ref, item),
      ],
    );
  }

  Widget _row(BuildContext context, WidgetRef ref, ReadinessItem item) {
    final copy = trSetupCopyFor(item.code);
    return Semantics(
      button: true,
      child: InkWell(
        key: Key('setup_row_${item.code}'),
        borderRadius: BorderRadius.circular(Radii.card),
        onTap: () => _open(context, ref, item.code),
        child: THListRow(
          icon: item.done
              ? Icons.check_circle_rounded
              : _iconFor(item.code),
          title: copy.title,
          subtitle: copy.subtitle.isEmpty ? null : copy.subtitle,
          badge: trSetupBadge(item),
        ),
      ),
    );
  }

  IconData _iconFor(String code) => switch (code) {
    'work_area' => Icons.place_rounded,
    'hours' => Icons.schedule_rounded,
    'trades_rates' => Icons.handyman_rounded,
    'credentials' => Icons.verified_user_rounded,
    'payout' => Icons.account_balance_rounded,
    _ => Icons.storefront_rounded,
  };
}
