// Feed blocks for the v2 tradie home (`tr_home`): setup alert, shortcuts and
// the inbox preview. Pure presentation.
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

/// Side of the tinted square behind a row icon.
const double _kRowIconBox = 38.0;

/// Account state plus the setup items (credentials and the rest) still open.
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
    final detail = items.isEmpty
        ? trSetupStateBody(readiness.state)
        : items
              .map((i) => '${trSetupCopyFor(i.code).title}: ${trSetupBadge(i)}')
              .join(' · ');
    return _RowCard(
      key: const Key('home_setup_alert'),
      tone: readiness.state == TradieSetupState.actionNeeded
          ? THCardTone.danger
          : THCardTone.accent,
      rows: [
        _Row(
          icon: Icons.assignment_late_outlined,
          title: readiness.state == TradieSetupState.live
              ? 'Finish your profile'
              : trSetupStateTitle(readiness.state),
          body: detail,
          bodyLines: 3,
          onTap: onReview,
        ),
      ],
    );
  }
}

/// An optional setup item, kept quiet at the foot of the page.
class TrOptionalSetupRow extends StatelessWidget {
  const TrOptionalSetupRow({
    super.key,
    required this.item,
    required this.onTap,
  });
  final ReadinessItem item;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => _RowCard(
    key: const Key('home_optional_setup'),
    rows: [
      _Row(
        icon: Icons.storefront_outlined,
        title: trSetupCopyFor(item.code).title,
        body: 'Optional',
        onTap: onTap,
      ),
    ],
  );
}

/// Four shortcuts that fill the home when there is no work to show.
class TrShortcuts extends StatelessWidget {
  const TrShortcuts({
    super.key,
    required this.needsServices,
    required this.onBrowseJobs,
    required this.onEditArea,
    required this.onEditRates,
  });

  /// True when the rates loaded and the tradie offers no service yet.
  final bool needsServices;
  final VoidCallback onBrowseJobs;
  final VoidCallback onEditArea;
  final VoidCallback onEditRates;

  @override
  Widget build(BuildContext context) {
    final tiles = [
      _Shortcut(
        icon: Icons.work_outline_rounded,
        title: 'Browse jobs',
        body: 'Open projects to quote',
        onTap: onBrowseJobs,
      ),
      _Shortcut(
        icon: Icons.schedule_rounded,
        title: 'Working hours',
        body: 'When you take jobs',
        onTap: onEditArea,
      ),
      _Shortcut(
        icon: Icons.place_outlined,
        title: 'Service area',
        body: 'How far you travel',
        onTap: onEditArea,
      ),
      _Shortcut(
        icon: Icons.sell_outlined,
        title: needsServices ? 'Add services' : 'Rates',
        body: needsServices ? 'So jobs can find you' : 'Your hourly prices',
        onTap: onEditRates,
      ),
    ];
    // One column at large text sizes, otherwise two.
    final perRow = MediaQuery.textScalerOf(context).scale(14.0) > 18.2 ? 1 : 2;
    return Column(
      key: const Key('home_shortcuts'),
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s2_5,
      children: [
        const TrSectionLabel('Get your next job'),
        for (var i = 0; i < tiles.length; i += perRow)
          IntrinsicHeight(
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: Space.s2_5,
              children: [
                for (final t in tiles.skip(i).take(perRow)) Expanded(child: t),
              ],
            ),
          ),
      ],
    );
  }
}

class _Shortcut extends StatelessWidget {
  const _Shortcut({
    required this.icon,
    required this.title,
    required this.body,
    required this.onTap,
  });
  final IconData icon;
  final String title;
  final String body;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Semantics(
    button: true,
    label: '$title, $body',
    onTap: onTap,
    excludeSemantics: true,
    child: InkWell(
      borderRadius: BorderRadius.circular(Radii.card),
      onTap: onTap,
      child: THCard(
        padding: Space.s3_5,
        children: [
          Align(
            alignment: AlignmentDirectional.centerStart,
            child: Icon(icon, size: Sizes.iconLg, color: context.th.textBrand),
          ),
          const SizedBox(height: Space.s2),
          THText(title, style: THTextStyle.meta, bold: true),
          THText(body, style: THTextStyle.meta, tone: THTone.soft),
        ],
      ),
    ),
  );
}

/// Latest messages and notifications. With neither, one "Inbox" card links to
/// both.
class TrInbox extends StatelessWidget {
  const TrInbox({
    super.key,
    required this.conversations,
    required this.notifications,
    required this.isUnread,
    required this.onOpenChat,
    required this.onOpenMessages,
    required this.onOpenNotifications,
  });

  /// Null while loading or after a failure: never reported as "none".
  final List<ConversationSummary>? conversations;
  final List<ThNotification> notifications;
  final bool Function(ThNotification) isUnread;
  final void Function(ConversationSummary) onOpenChat;
  final VoidCallback onOpenMessages;
  final VoidCallback onOpenNotifications;

  @override
  Widget build(BuildContext context) {
    final chats = conversations ?? const <ConversationSummary>[];
    if (chats.isEmpty && notifications.isEmpty) {
      return _section('Inbox', null, [
        _Row(
          icon: Icons.chat_bubble_outline_rounded,
          title: 'Messages',
          body: conversations == null ? 'Open messages' : 'No messages yet',
          onTap: onOpenMessages,
        ),
        _Row(
          icon: Icons.notifications_none_rounded,
          title: 'Notifications',
          body: 'Nothing new',
          onTap: onOpenNotifications,
        ),
      ]);
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: Space.s3,
      children: [
        if (chats.isNotEmpty)
          _section('Latest messages', onOpenMessages, [
            for (final c in chats)
              _Row(
                icon: Icons.chat_bubble_outline_rounded,
                title: c.otherFirstName.isNotEmpty
                    ? c.otherFirstName
                    : c.jobTitle,
                body: c.lastMessageMine
                    ? 'You: ${c.lastMessage}'
                    : c.lastMessage,
                time: c.lastMessageAtUtc,
                unread: c.unreadCount > 0,
                onTap: () => onOpenChat(c),
              ),
          ]),
        if (notifications.isNotEmpty)
          _section('Notifications', onOpenNotifications, [
            for (final n in notifications)
              _Row(
                icon: Icons.notifications_none_rounded,
                title: n.title,
                body: n.body,
                time: n.receivedAt,
                unread: isUnread(n),
                onTap: onOpenNotifications,
              ),
          ]),
      ],
    );
  }

  Widget _section(String title, VoidCallback? onSeeAll, List<_Row> rows) =>
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: Space.s2_5,
        children: [
          Row(
            children: [
              Expanded(child: TrSectionLabel(title)),
              if (onSeeAll != null)
                THButton(
                  label: 'See all',
                  kind: THButtonKind.ghost,
                  size: THButtonSize.sm,
                  fullWidth: false,
                  onPressed: onSeeAll,
                ),
            ],
          ),
          _RowCard(rows: rows),
        ],
      );
}

/// Rows grouped in one card, separated by hairlines.
class _RowCard extends StatelessWidget {
  const _RowCard({
    super.key,
    required this.rows,
    this.tone = THCardTone.defaultTone,
  });
  final List<_Row> rows;
  final THCardTone tone;

  @override
  Widget build(BuildContext context) => THCard(
    tone: tone,
    padding: Space.s1,
    children: [
      for (final (i, row) in rows.indexed) ...[
        if (i > 0) Divider(height: Radii.hairline, color: context.th.line),
        row,
      ],
    ],
  );
}

class _Row extends StatelessWidget {
  const _Row({
    required this.icon,
    required this.title,
    required this.onTap,
    this.body,
    this.bodyLines = 1,
    this.time,
    this.unread = false,
  });
  final IconData icon;
  final String title;
  final String? body;
  final int bodyLines;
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
      child: Material(
        type: MaterialType.transparency,
        child: InkWell(
          borderRadius: BorderRadius.circular(Radii.control),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.all(Space.s2_5),
            child: Row(
              spacing: Space.s3,
              children: [
                Container(
                  width: _kRowIconBox,
                  height: _kRowIconBox,
                  decoration: BoxDecoration(
                    color: c.tintBrand,
                    borderRadius: BorderRadius.circular(Radii.small),
                  ),
                  child: Icon(icon, size: Sizes.icon, color: c.textBrand),
                ),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: THType.body.copyWith(
                          color: c.text,
                          fontWeight: FW.semibold,
                        ),
                      ),
                      if ((body ?? '').isNotEmpty)
                        Text(
                          body!,
                          maxLines: bodyLines,
                          overflow: TextOverflow.ellipsis,
                          style: THType.meta.copyWith(color: c.textSoft),
                        ),
                    ],
                  ),
                ),
                if (unread)
                  Icon(Icons.circle, size: Sizes.unreadDot, color: c.accent),
                if (when != null)
                  THText(when, style: THTextStyle.meta, tone: THTone.soft)
                else
                  Icon(
                    Icons.chevron_right_rounded,
                    size: Sizes.icon,
                    color: c.textSoft,
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
