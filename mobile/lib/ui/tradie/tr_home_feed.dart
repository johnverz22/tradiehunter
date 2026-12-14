// Feed blocks for the v2 tradie home (`tr_home`): setup alerts, latest
// messages and notifications, and the next-step card. Pure presentation.
import 'package:flutter/material.dart';

import '../../models/marketplace.dart';
import '../../models/tradie_readiness.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../shared/messages_list_screen.dart' show thConversationTimeLabel;
import '../shared/notification_center.dart';
import 'tr_home_mapper.dart';
import 'tr_home_parts.dart' show TrSectionLabel;
import 'tr_setup_mapper.dart';

/// Account state plus each setup item (credentials and the rest) still open.
class TrSetupAlert extends StatelessWidget {
  const TrSetupAlert({
    super.key,
    required this.readiness,
    required this.onReview,
  });
  final TradieReadiness readiness;
  final VoidCallback onReview;

  @override
  Widget build(BuildContext context) {
    final items = trSetupAlertItems(readiness);
    return THCard(
      key: const Key('home_setup_alert'),
      tone: readiness.state == TradieSetupState.actionNeeded
          ? THCardTone.danger
          : THCardTone.accent,
      children: [
        THText(
          readiness.state == TradieSetupState.live
              ? 'Finish your profile'
              : trSetupStateTitle(readiness.state),
          style: THTextStyle.title,
        ),
        const SizedBox(height: Space.s2),
        if (items.isEmpty)
          THText(
            trSetupStateBody(readiness.state),
            style: THTextStyle.meta,
            tone: THTone.soft,
          ),
        for (final item in items)
          Padding(
            padding: const EdgeInsets.only(bottom: Space.s1_5),
            child: Row(
              spacing: Space.s2,
              children: [
                Expanded(
                  child: THText(
                    trSetupCopyFor(item.code).title,
                    style: THTextStyle.meta,
                  ),
                ),
                THBadge(
                  trSetupBadge(item),
                  kind: item.detail == 'rejected'
                      ? THBadgeKind.danger
                      : THBadgeKind.accent,
                ),
              ],
            ),
          ),
        const SizedBox(height: Space.s2),
        THButton(
          label: 'Review my setup',
          kind: THButtonKind.secondary,
          size: THButtonSize.sm,
          onPressed: onReview,
        ),
      ],
    );
  }
}

/// Newest conversations. Hidden when there are no messages.
class TrLatestMessages extends StatelessWidget {
  const TrLatestMessages({
    super.key,
    required this.conversations,
    required this.onOpen,
    required this.onSeeAll,
  });
  final List<ConversationSummary> conversations;
  final void Function(ConversationSummary) onOpen;
  final VoidCallback onSeeAll;

  @override
  Widget build(BuildContext context) {
    if (conversations.isEmpty) return const SizedBox.shrink();
    return Column(
      key: const Key('home_latest_messages'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        const TrSectionLabel('Latest messages'),
        for (final c in conversations)
          _FeedRow(
            title: c.otherFirstName.isNotEmpty ? c.otherFirstName : c.jobTitle,
            body: c.lastMessageMine ? 'You: ${c.lastMessage}' : c.lastMessage,
            time: c.lastMessageAtUtc,
            unread: c.unreadCount > 0,
            onTap: () => onOpen(c),
          ),
        THButton(
          label: 'See all messages',
          kind: THButtonKind.ghost,
          size: THButtonSize.sm,
          onPressed: onSeeAll,
        ),
      ],
    );
  }
}

/// Newest notifications recorded on this device. Hidden when there are none.
class TrLatestNotifications extends StatelessWidget {
  const TrLatestNotifications({
    super.key,
    required this.items,
    required this.isUnread,
    required this.onOpen,
  });
  final List<ThNotification> items;
  final bool Function(ThNotification) isUnread;
  final VoidCallback onOpen;

  @override
  Widget build(BuildContext context) {
    if (items.isEmpty) return const SizedBox.shrink();
    return Column(
      key: const Key('home_latest_notifications'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        const TrSectionLabel('Latest notifications'),
        for (final n in items)
          _FeedRow(
            title: n.title,
            body: n.body,
            time: n.receivedAt,
            unread: isUnread(n),
            onTap: onOpen,
          ),
        THButton(
          label: 'See all notifications',
          kind: THButtonKind.ghost,
          size: THButtonSize.sm,
          onPressed: onOpen,
        ),
      ],
    );
  }
}

/// Compact two-line row shared by messages and notifications.
class _FeedRow extends StatelessWidget {
  const _FeedRow({
    required this.title,
    required this.unread,
    required this.onTap,
    this.body,
    this.time,
  });
  final String title;
  final String? body;
  final DateTime? time;
  final bool unread;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final when = time == null ? null : thConversationTimeLabel(time!);
    return Semantics(
      button: true,
      label: [if (unread) 'Unread', title, ?body, ?when].join(', '),
      onTap: onTap,
      excludeSemantics: true,
      child: InkWell(
        borderRadius: BorderRadius.circular(Radii.card),
        onTap: onTap,
        child: THCard(
          padding: Space.s3,
          children: [
            Row(
              spacing: Space.s2,
              children: [
                if (unread)
                  Icon(Icons.circle, size: Sizes.unreadDot, color: c.accent),
                Expanded(
                  child: Text(
                    title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: THType.body.copyWith(
                      color: c.text,
                      fontWeight: FW.semibold,
                    ),
                  ),
                ),
                if (when != null)
                  THText(when, style: THTextStyle.meta, tone: THTone.soft),
              ],
            ),
            if ((body ?? '').isNotEmpty)
              Text(
                body!,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: THType.meta.copyWith(color: c.textSoft),
              ),
          ],
        ),
      ),
    );
  }
}

/// Fills an empty home with something to do, chosen from the tradie's state.
class TrNextStepCard extends StatelessWidget {
  const TrNextStepCard({
    super.key,
    required this.needsServices,
    required this.tip,
    required this.onAddServices,
    required this.onBrowseJobs,
    required this.onEditArea,
  });

  /// True when the rates loaded and the tradie offers no service yet.
  final bool needsServices;
  final String tip;
  final VoidCallback onAddServices;
  final VoidCallback onBrowseJobs;
  final VoidCallback onEditArea;

  @override
  Widget build(BuildContext context) => THCard(
    key: const Key('home_next_step'),
    children: [
      THText(
        needsServices ? 'Add your services' : 'No active jobs right now',
        style: THTextStyle.title,
      ),
      const SizedBox(height: Space.s1),
      THText(
        needsServices
            ? 'Choose the services you offer so matching jobs can find you.'
            : tip,
        style: THTextStyle.meta,
        tone: THTone.soft,
      ),
      const SizedBox(height: Space.s3),
      THButton(
        label: needsServices ? 'Add services' : 'Browse open jobs',
        size: THButtonSize.sm,
        onPressed: needsServices ? onAddServices : onBrowseJobs,
      ),
      if (!needsServices)
        THButton(
          label: 'Update work area and hours',
          kind: THButtonKind.ghost,
          size: THButtonSize.sm,
          onPressed: onEditArea,
        ),
    ],
  );
}
