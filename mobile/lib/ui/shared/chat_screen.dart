// ThChatScreen: v2 job chat (migration plan 3.3, id `chat`).
//
// Hand-owned port of views/chat/chat_screen.dart + the pieces of
// views/widgets/chat_widgets.dart it composes (bubbles, composer, quick
// replies, date separators, status pill). Behavioural parity checklist
// (every action routes to the same viewmodels/repositories as v1):
//   • participant-first header (contact endpoint → message sender → job title)
//   • Call only when the server authorized a number (Booked+)
//   • Schedule action at Booked/InProgress → ThScheduleSheet (transitional
//     coexistence, like THNotice → v1 host; the sheet moves to v2 with the
//     job-detail screens in a later phase)
//   • safety menu (report abuse / block user) via profileRepository
//   • quick replies populate the composer, never auto-send
//   • send clears the field first, goes hub-first via ChatNotifier.sendMessage
//   • truthful failed-send retry ('Not sent — tap to retry')
//   • locked composer for Completed/Cancelled/Disputed (ChatService.IsChatOpenAsync)
//   • status pill ('Step N of 4 · …'), chat-closed banner, date separators
//   • reversed list: newest sits above the composer at offset 0, loadMore
//     near the far end; an incoming message never moves someone reading history
//   • approved extra costs render inline as the mockup's accent system card.
//     The chat has no server-side system messages, so the card is derived from
//     GET /api/jobs/{id}/adjustments (amount + responded-at, nothing invented)
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';

import '../../models/marketplace.dart';
import '../../network/api_error.dart';
import '../../network/external_launcher.dart';
import '../../utils/money.dart';
import '../../viewmodels/jobs_viewmodel.dart';
import '../../viewmodels/chat_viewmodel.dart';
import '../../viewmodels/profile_viewmodel.dart';
import 'chat_bubble.dart';
import 'th_fade_end.dart';
import 'th_schedule_sheet.dart';
import '../design/th_scope.dart';
import '../design/th_tokens.dart';
import '../design/th_widgets.dart';
import '../feedback/th_notice.dart';
import '../feedback/th_state_view.dart';
import 'th_shell.dart' show kThMaxContentWidth;
import '../../viewmodels/theme_mode_viewmodel.dart';
import 'th_dialog.dart';

/// Role-appropriate quick replies — populate the composer for editing,
/// never auto-send.
const _homeownerReplies = [
  'Thanks!',
  'That works for me.',
  'When can you start?',
  'Could you send a receipt?',
];
const _tradieReplies = [
  'Thanks!',
  "I'm on my way.",
  'Running a bit late — sorry!',
  'All done — sending photos now.',
];

/// Statuses where the backend serves the participant contact (Booked+).
const _contactableStatuses = {
  'Booked',
  'InProgress',
  'AwaitingConfirmation',
  'Completed',
  'Disputed',
};

/// Mirrors ChatService.IsChatOpenAsync — new messages are rejected
/// server-side for Completed, Cancelled and Disputed jobs.
const _lockedStatuses = {'Completed', 'Cancelled', 'Disputed'};

/// How close (logical pixels) to either end of the list counts as being there.
const _edgeSlop = 50.0;

/// Messages from one sender closer together than this form one group.
const _groupWindow = Duration(minutes: 5);

/// A silence at least this long gets a time divider.
const _dividerAfter = Duration(minutes: 15);

/// Extra costs for a job, read to draw approved ones as system cards. The
/// repository returns an empty list when the call fails, so this never
/// surfaces an error into the chat.
final _chatAdjustmentsProvider = FutureProvider.autoDispose
    .family<List<JobAdjustment>, String>(
      (ref, jobId) => ref.watch(jobsRepositoryProvider).getAdjustments(jobId),
    );

class ThChatScreen extends ConsumerStatefulWidget {
  final String jobId;
  final bool embedded;

  const ThChatScreen({super.key, required this.jobId, this.embedded = false});

  @override
  ConsumerState<ThChatScreen> createState() => _ThChatScreenState();
}

class _ThChatScreenState extends ConsumerState<ThChatScreen>
    with WidgetsBindingObserver {
  final _inputCtrl = TextEditingController();
  final _inputFocus = FocusNode();
  final _scrollCtrl = ScrollController();
  static const _historyKey = ValueKey('chat_history');

  /// Ids on screen when the reader left the bottom; null while they are at
  /// it. Incoming messages not in here are laid out on the far side of the
  /// scroll anchor, so they do not move what is being read.
  Set<String>? _seenWhenAway;

  JobContact? _contact;
  bool _contactFetched = false;
  Job? _fetchedJob;
  bool _jobFetchAttempted = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _scrollCtrl.addListener(_onScroll);
    Future.microtask(_fetchMissingJob);
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed ||
        state == AppLifecycleState.paused) {
      ref
          .read(chatNotifierProvider(widget.jobId).notifier)
          .onAppLifecycleChanged(state == AppLifecycleState.resumed);
    }
  }

  bool get _atBottom {
    if (!_scrollCtrl.hasClients) return true;
    final position = _scrollCtrl.position;
    return position.pixels <= position.minScrollExtent + _edgeSlop;
  }

  /// Return to the newest message (offset 0, or below it while messages that
  /// arrived during reading are still held past the anchor).
  void _scrollToBottom() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_scrollCtrl.hasClients) return;
      _scrollCtrl.animateTo(
        _scrollCtrl.position.minScrollExtent,
        duration: THMotion.duration(context, THMotion.chatScroll),
        curve: THMotion.curve(context, THMotion.chatCurve),
      );
    });
  }

  void _onScroll() {
    final position = _scrollCtrl.position;
    if (!_atBottom) {
      _seenWhenAway ??= _currentIds();
    }
    if (position.pixels >= position.maxScrollExtent - _edgeSlop) {
      ref.read(chatNotifierProvider(widget.jobId).notifier).loadMore();
    }
  }

  Set<String> _currentIds() => {
    for (final m in ref.read(chatNotifierProvider(widget.jobId)).messages) m.id,
    // Only if already loaded: reading it cold would start a request.
    if (ref.exists(_chatAdjustmentsProvider(widget.jobId)))
      for (final a
          in ref.read(_chatAdjustmentsProvider(widget.jobId)).valueOrNull ??
              const <JobAdjustment>[])
        a.id,
  };

  /// Back at the bottom: fold held messages into the history, which makes the
  /// newest one offset 0 again.
  bool _onScrollEnd(ScrollEndNotification notification) {
    if (_seenWhenAway == null || !_atBottom) return false;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || _seenWhenAway == null || !_atBottom) return;
      setState(() => _seenWhenAway = null);
      if (_scrollCtrl.hasClients && _scrollCtrl.position.pixels < 0) {
        _scrollCtrl.jumpTo(0);
      }
    });
    return false;
  }

  /// Deep links can land here with the jobs list not loaded — fetch the job
  /// once so the header/lock state is truthful instead of blank.
  Future<void> _fetchMissingJob() async {
    if (_jobFetchAttempted) return;
    _jobFetchAttempted = true;
    final jobs = ref.read(jobsViewModelProvider).jobs;
    if (jobs.any((j) => j.id == widget.jobId)) return;
    try {
      final job = await ref
          .read(jobsRepositoryProvider)
          .getJobById(widget.jobId);
      if (mounted) setState(() => _fetchedJob = job);
    } catch (_) {
      // Leave the header on its job-title/'Chat' fallbacks.
    }
  }

  /// Fetch the participant contact once the job reaches a contactable status.
  /// The endpoint is NotFound before Booked — nothing is shown then.
  Future<void> _fetchContact(String status) async {
    if (_contactFetched || !_contactableStatuses.contains(status)) return;
    _contactFetched = true;
    final contact = await ref
        .read(jobsRepositoryProvider)
        .getJobContact(widget.jobId);
    if (mounted) setState(() => _contact = contact);
  }

  Future<void> _send() async {
    final text = _inputCtrl.text.trim();
    if (text.isEmpty) return;
    _inputCtrl.clear();
    await ref
        .read(chatNotifierProvider(widget.jobId).notifier)
        .sendMessage(text);
  }

  Future<void> _call() async {
    final phone = _contact?.phoneNumber?.trim();
    if (phone == null || phone.isEmpty) return;
    final ok = await ref.read(externalLauncherProvider).callPhone(phone);
    if (!ok && mounted) {
      THNotice.warning(context, NoticeCopy.noCallApp);
    }
  }

  /// P8-02: the "other party" is the matched tradie when known; otherwise the
  /// report/block still works from the public profile screen.
  Future<void> _onSafetyAction(
    BuildContext context,
    String action,
    Job? job,
  ) async {
    final otherId = job?.matchedTradieId;
    if (otherId == null || otherId.isEmpty) {
      if (!context.mounted) return;
      THNotice.info(context, NoticeCopy.noOtherUser);
      return;
    }
    final repo = ref.read(profileRepositoryProvider);
    try {
      if (action == 'block') {
        final confirm = await showThConfirmDialog(
          context,
          title: 'Block user?',
          message: 'You will no longer be matched with this user.',
          confirmLabel: 'Block',
          destructive: true,
        );
        if (confirm != true) return;
        await repo.blockUser(otherId);
        if (!context.mounted) return;
        THNotice.info(context, NoticeCopy.userBlocked);
      } else {
        final reason = await showThReportDialog(context);
        if (reason == null) return;
        await repo.reportUser(otherId, reason: reason);
        if (!context.mounted) return;
        THNotice.success(context, NoticeCopy.reportSent);
      }
    } catch (e) {
      if (!context.mounted) return;
      final msg = e is DioException
          ? friendlyDioError(e, tag: 'ChatScreen.safety')
          : e.toString();
      THNotice.errorDynamic(context, msg);
    }
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _inputCtrl.dispose();
    _inputFocus.dispose();
    _scrollCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final chatState = ref.watch(chatNotifierProvider(widget.jobId));
    final jobsState = ref.watch(jobsViewModelProvider);
    final listed = jobsState.jobs.cast<Job?>().firstWhere(
      (j) => j?.id == widget.jobId,
      orElse: () => null,
    );
    final job = listed ?? _fetchedJob;
    final status = job?.status ?? '';

    // Fetch the participant contact when the job is (or becomes) contactable.
    if (status.isNotEmpty) {
      Future.microtask(() => _fetchContact(status));
    }

    // Locked exactly per ChatService.IsChatOpenAsync.
    final isChatLocked = _lockedStatuses.contains(status);

    // Participant-first header: the counterparty's first name when the
    // authorized contact endpoint serves it, else the other party's name
    // from their messages, else the job title.
    final otherName = _contact?.firstName.trim() ?? '';
    final senderName = chatState.messages
        .where((m) => !m.sentByMe && m.senderName.isNotEmpty)
        .map((m) => m.senderName.trim())
        .firstOrNull;
    final participant = otherName.isNotEmpty ? otherName : (senderName ?? '');
    final title = participant.isNotEmpty ? participant : (job?.title ?? 'Chat');
    final subtitle = participant.isNotEmpty ? job?.title : null;

    final role = ref.watch(profileViewModelProvider).profile?['role'];
    final quickReplies = role == 1 ? _tradieReplies : _homeownerReplies;
    final hasPhone = _contact?.phoneNumber?.trim().isNotEmpty == true;

    // Follow new messages only if the reader sent one or is already at the
    // bottom. Older pages leave the newest id unchanged.
    ref.listen(chatNotifierProvider(widget.jobId), (prev, next) {
      if (prev == null || next.messages.length <= prev.messages.length) return;
      final newest = next.messages.last;
      if (prev.messages.isNotEmpty && prev.messages.last.id == newest.id) {
        return;
      }
      if (newest.sentByMe) _seenWhenAway = null;
      if (newest.sentByMe || _atBottom) _scrollToBottom();
      // A reply often follows a decision on an extra cost: re-read it.
      ref.invalidate(_chatAdjustmentsProvider(widget.jobId));
    });

    // Verified: we treat InProgress / Booked / Completed as verified contexts.
    final isVerified = _contactableStatuses.contains(status);

    // Approved extra costs become inline system cards (Booked+ only; the
    // endpoint has nothing earlier). valueOrNull keeps the previous list while
    // a refresh is in flight, so cards do not blink out on every new message.
    final adjustments = isVerified
        ? (ref.watch(_chatAdjustmentsProvider(widget.jobId)).valueOrNull ??
              const <JobAdjustment>[])
        : const <JobAdjustment>[];
    final items = _buildChatItems(
      chatState.messages,
      adjustments,
      hasMore: chatState.hasMore,
      seenWhenAway: _seenWhenAway,
    );
    // items[split..] arrived while the reader was away from the bottom.
    final split = _heldSplit(items, _seenWhenAway);

    Widget row(_ListItem item) => switch (item) {
      _DateSeparatorItem(:final timestamp) => _ThChatDateSeparator(
        timestampUtc: timestamp,
      ),
      _SystemEventItem(:final text) => Padding(
        padding: const EdgeInsets.only(bottom: Space.s3),
        child: _ThChatSystemCard(text: text),
      ),
      _MessageItem(:final message, :final isLastInGroup) => Padding(
        padding: EdgeInsets.only(bottom: isLastInGroup ? Space.s3 : Space.s1),
        child: ThChatBubble(
          message: message,
          isLastInGroup: isLastInGroup,
          failed: chatState.failedIds.contains(message.id),
          onRetry: () => ref
              .read(chatNotifierProvider(widget.jobId).notifier)
              .retryMessage(message.id),
        ),
      ),
    };

    return ThScope(
      themeMode: ref.watch(themeModeProvider),
      child: Builder(
        builder: (context) {
          final c = context.th;
          return Scaffold(
            backgroundColor: c.paper,
            appBar: THAppBar(
              title: title,
              subtitle: subtitle,
              // Mockup `chat`: back arrow + title/subtitle. THAppBar's `leading`
              // replaces the back button, so a pushed chat passes none (an
              // avatar + back + three actions also cannot fit at 320 pt). The
              // embedded master-detail pane has no back and room for the avatar.
              showBack: !widget.embedded,
              leading: widget.embedded
                  ? _ThChatAvatar(
                      initials: participant.isNotEmpty
                          ? participant[0].toUpperCase()
                          : '?',
                      verified: isVerified,
                    )
                  : null,
              actions: [
                if (status == 'Booked' || status == 'InProgress')
                  THIconButton(
                    icon: Icons.calendar_month_outlined,
                    semanticLabel: 'Schedule',
                    onPressed: () =>
                        ThScheduleSheet.show(context, jobId: widget.jobId),
                  ),
                // Call is shown only when the server authorized a real number.
                if (hasPhone)
                  THIconButton(
                    icon: Icons.phone_outlined,
                    semanticLabel: 'Call',
                    onPressed: _call,
                  ),
                // P8-02: safety menu — report abuse or block the other party.
                PopupMenuButton<String>(
                  tooltip: 'More options',
                  icon: Icon(Icons.more_vert, color: c.textSoft),
                  onSelected: (v) => _onSafetyAction(context, v, job),
                  itemBuilder: (_) => const [
                    PopupMenuItem(value: 'report', child: Text('Report abuse')),
                    PopupMenuItem(value: 'block', child: Text('Block user')),
                  ],
                ),
              ],
            ),
            body: SafeArea(
              top: false,
              child: Column(
                children: [
                  // ── Status pill below the header ────────────────────────
                  if (status.isNotEmpty)
                    Padding(
                      padding: const EdgeInsets.fromLTRB(
                        Sizes.gutter,
                        Space.s2_5,
                        Sizes.gutter,
                        Space.s1,
                      ),
                      child: Center(
                        child: THBadge(
                          _statusLabel(status),
                          kind: status == 'Disputed'
                              ? THBadgeKind.danger
                              : THBadgeKind.brand,
                          icon: status == 'Disputed'
                              ? Icons.warning_amber_rounded
                              : Icons.access_time_rounded,
                        ),
                      ),
                    ),
                  // ── Chat-closed banner ──────────────────────────────────
                  if (isChatLocked)
                    Container(
                      width: double.infinity,
                      padding: const EdgeInsets.symmetric(
                        horizontal: Sizes.gutter,
                        vertical: Space.s2_5,
                      ),
                      color: c.surfaceAlt,
                      child: Row(
                        mainAxisAlignment: MainAxisAlignment.center,
                        spacing: Space.s2,
                        children: [
                          Icon(Icons.lock_outline, size: 16, color: c.textSoft),
                          Flexible(
                            child: Text(
                              switch (status) {
                                'Completed' =>
                                  'Chat is closed — job completed.',
                                'Disputed' => 'Chat is closed — job disputed.',
                                _ => 'Chat is closed — job cancelled.',
                              },
                              textAlign: TextAlign.center,
                              style: THType.meta.copyWith(color: c.textSoft),
                            ),
                          ),
                        ],
                      ),
                    ),
                  // ── Messages list ───────────────────────────────────────
                  Expanded(
                    child: chatState.isLoading && chatState.messages.isEmpty
                        ? Center(
                            child: CircularProgressIndicator(color: c.brand),
                          )
                        : chatState.loadError != null &&
                              chatState.messages.isEmpty
                        ? Center(
                            child: ThStateView.error(
                              message: 'Could not load messages.',
                              onRetry: () => ref
                                  .read(
                                    chatNotifierProvider(widget.jobId).notifier,
                                  )
                                  .reload(),
                            ),
                          )
                        : Align(
                            alignment: Alignment.topCenter,
                            child: ConstrainedBox(
                              constraints: const BoxConstraints(
                                maxWidth: kThMaxContentWidth,
                              ),
                              child: NotificationListener<ScrollEndNotification>(
                                onNotification: _onScrollEnd,
                                // Index 0 of the history is the newest item.
                                // Held messages grow the other way from the
                                // anchor.
                                child: CustomScrollView(
                                  controller: _scrollCtrl,
                                  reverse: true,
                                  center: _historyKey,
                                  slivers: [
                                    if (split < items.length)
                                      SliverPadding(
                                        padding: const EdgeInsets.fromLTRB(
                                          Space.s4,
                                          0,
                                          Space.s4,
                                          Space.s4,
                                        ),
                                        sliver: SliverList.builder(
                                          itemCount: items.length - split,
                                          itemBuilder: (context, index) =>
                                              row(items[split + index]),
                                        ),
                                      ),
                                    SliverPadding(
                                      key: _historyKey,
                                      padding: const EdgeInsets.all(Space.s4),
                                      sliver: SliverList.builder(
                                        itemCount:
                                            split + (chatState.hasMore ? 1 : 0),
                                        itemBuilder: (context, index) {
                                          if (index == split) {
                                            return Center(
                                              child: Padding(
                                                padding: const EdgeInsets.all(
                                                  Space.s2,
                                                ),
                                                child: SizedBox.square(
                                                  dimension: Sizes.iconLg,
                                                  child:
                                                      CircularProgressIndicator(
                                                        strokeWidth: 2.5,
                                                        color: c.brand,
                                                      ),
                                                ),
                                              ),
                                            );
                                          }
                                          return row(items[split - 1 - index]);
                                        },
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                          ),
                  ),
                ],
              ),
            ),
            // ── Input bar — extends background behind home indicator ─────
            bottomNavigationBar: Container(
              color: c.surfaceAlt,
              padding: EdgeInsets.fromLTRB(
                Space.s3,
                Space.s2,
                Space.s3,
                MediaQuery.of(context).viewInsets.bottom +
                    MediaQuery.of(context).padding.bottom +
                    Space.s2,
              ),
              child: Align(
                alignment: Alignment.topCenter,
                heightFactor: 1.0,
                child: ConstrainedBox(
                  constraints: const BoxConstraints(
                    maxWidth: kThMaxContentWidth,
                  ),
                  child: isChatLocked
                      ? Padding(
                          padding: const EdgeInsets.symmetric(
                            vertical: Space.s2,
                            horizontal: Space.s1,
                          ),
                          child: Text(
                            'Messaging is disabled for this job.',
                            textAlign: TextAlign.center,
                            style: THType.meta.copyWith(color: c.textSoft),
                          ),
                        )
                      : _ThChatComposer(
                          controller: _inputCtrl,
                          focusNode: _inputFocus,
                          onSend: _send,
                          quickReplies: quickReplies,
                          hintText: participant.isNotEmpty
                              ? 'Message $participant…'
                              : null,
                          onAttach: () => THNotice.info(
                            context,
                            NoticeCopy.photoUnavailable,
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

// ── Message list helpers ──────────────────────────────────────────────────────

/// Sealed item types for the message list — either a date separator or a bubble.
sealed class _ListItem {}

class _DateSeparatorItem extends _ListItem {
  final DateTime timestamp;
  _DateSeparatorItem(this.timestamp);
}

class _MessageItem extends _ListItem {
  final ChatMessage message;

  /// Carries the time and the tail corner, and the wider gap below.
  bool isLastInGroup = true;
  _MessageItem(this.message);
}

/// A job event drawn between bubbles (the mockup's accent system card).
class _SystemEventItem extends _ListItem {
  final String id;
  final DateTime timestamp;
  final String text;
  _SystemEventItem({
    required this.id,
    required this.timestamp,
    required this.text,
  });
}

/// Builds the interleaved list of separators, bubbles and system cards.
/// A separator is inserted before the first message, on a new (local) day, and
/// after [_dividerAfter] of silence since the previous message.
/// Messages share a group when they have the same sender, are less than
/// [_groupWindow] apart, and no separator or system card sits between them.
/// With [seenWhenAway] set, a group also ends where unseen incoming messages
/// begin, so their arrival does not resize the bubble being read.
/// A system card is shown for each *approved* extra cost, placed by its
/// responded-at time (created-at if the server sent none). While older pages
/// of history are still unloaded ([hasMore]) a card older than the oldest
/// loaded message is held back, so it never lands above messages it follows.
List<_ListItem> _buildChatItems(
  List<ChatMessage> messages,
  List<JobAdjustment> adjustments, {
  bool hasMore = false,
  Set<String>? seenWhenAway,
}) {
  final oldestLoaded = messages.isEmpty ? null : messages.first.sentAtUtc;
  final events =
      <_SystemEventItem>[
          for (final a in adjustments)
            if (a.isApproved)
              _SystemEventItem(
                id: a.id,
                timestamp: a.respondedAtUtc ?? a.createdAtUtc,
                text: 'Extra cost ${formatMoney(a.amount)} approved',
              ),
        ].where((e) {
          if (!hasMore) return true;
          return oldestLoaded != null && !e.timestamp.isBefore(oldestLoaded);
        }).toList()
        ..sort((a, b) => a.timestamp.compareTo(b.timestamp));

  final items = <_ListItem>[];
  ChatMessage? previousMessage;
  _MessageItem? groupTail; // null once something ends the group
  var nextEvent = 0;

  void flushEventsBefore(DateTime? limit) {
    while (nextEvent < events.length &&
        (limit == null || events[nextEvent].timestamp.isBefore(limit))) {
      items.add(events[nextEvent++]);
      groupTail = null; // a card ends the visual group
    }
  }

  for (final m in messages) {
    flushEventsBefore(m.sentAtUtc);

    final before = previousMessage;
    final needsSeparator =
        before == null ||
        !DateUtils.isSameDay(
          before.sentAtUtc.toLocal(),
          m.sentAtUtc.toLocal(),
        ) ||
        m.sentAtUtc.difference(before.sentAtUtc) >= _dividerAfter;
    if (needsSeparator) {
      items.add(_DateSeparatorItem(m.sentAtUtc));
      groupTail = null;
    }

    final tail = groupTail;
    final item = _MessageItem(m);
    if (tail != null &&
        _sameSender(tail.message, m) &&
        m.sentAtUtc.difference(tail.message.sentAtUtc).abs() < _groupWindow &&
        !_startsUnseen(tail.message, m, seenWhenAway)) {
      tail.isLastInGroup = false;
    }
    items.add(item);
    groupTail = item;
    previousMessage = m;
  }
  flushEventsBefore(null);
  return items;
}

bool _sameSender(ChatMessage a, ChatMessage b) =>
    a.sentByMe == b.sentByMe &&
    (a.sentByMe || a.senderId.toLowerCase() == b.senderId.toLowerCase());

bool _startsUnseen(ChatMessage before, ChatMessage next, Set<String>? seen) =>
    seen != null &&
    !next.sentByMe &&
    seen.contains(before.id) &&
    !seen.contains(next.id);

/// Where the trailing run of unseen items begins ([items.length] if none).
int _heldSplit(List<_ListItem> items, Set<String>? seen) {
  var split = items.length;
  if (seen == null) return split;
  while (split > 0) {
    final unseen = switch (items[split - 1]) {
      _DateSeparatorItem() => true,
      _MessageItem(:final message) =>
        !message.sentByMe && !seen.contains(message.id),
      _SystemEventItem(:final id) => !seen.contains(id),
    };
    if (!unseen) break;
    split--;
  }
  return split;
}

/// Human-readable step label from raw status string (v1 _ChatStatusPill).
String _statusLabel(String status) => switch (status) {
  'Requested' => 'Step 1 of 4 · Requested',
  'Booked' => 'Step 2 of 4 · Booked',
  'InProgress' || 'In Progress' => 'Step 3 of 4 · In progress',
  'AwaitingConfirmation' => 'Step 4 of 4 · Awaiting confirmation',
  'Completed' => 'Step 4 of 4 · Completed',
  'Cancelled' => 'Cancelled',
  'Disputed' => 'Disputed',
  _ => status,
};

/// Avatar with an optional green verified badge (needs-design: same concept
/// as the v1 _ChatAvatar, TH tokens).
class _ThChatAvatar extends StatelessWidget {
  final String initials;
  final bool verified;

  const _ThChatAvatar({required this.initials, this.verified = false});

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return THAvatar(initials, size: THAvatarSize.sm).verified(verified, c);
  }
}

extension on THAvatar {
  Widget verified(bool on, THColors c) {
    if (!on) return this;
    return SizedBox(
      width: Sizes.avatarSm + Space.s1,
      height: Sizes.avatarSm + Space.s1,
      child: Stack(
        clipBehavior: Clip.none,
        children: [
          this,
          Positioned(
            right: 0,
            bottom: 0,
            child: Container(
              width: Space.s4,
              height: Space.s4,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: c.success,
                border: Border.all(color: c.paper, width: Sizes.borderStrong),
              ),
              child: Icon(Icons.check, size: Sizes.iconSm, color: c.onBrand),
            ),
          ),
        ],
      ),
    );
  }
}

/// Centred timestamp divider between message groups — e.g. "Today 1:47 pm".
class _ThChatDateSeparator extends StatelessWidget {
  final DateTime timestampUtc;

  const _ThChatDateSeparator({required this.timestampUtc});

  String _label() {
    final local = timestampUtc.toLocal();
    final now = DateTime.now();
    final today = DateTime(now.year, now.month, now.day);
    final day = DateTime(local.year, local.month, local.day);
    final diff = today.difference(day).inDays;
    final time = DateFormat('h:mm a').format(local);
    if (diff <= 0) return 'Today $time';
    if (diff == 1) return 'Yesterday $time';
    if (diff < 7) return '${DateFormat('EEEE').format(local)} $time';
    return DateFormat('d MMM').format(local);
  }

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: Space.s4),
      child: Row(
        spacing: Space.s3,
        children: [
          Expanded(child: Container(height: 1, color: c.line)),
          // Non-flex, so the two hairlines share the leftover space equally
          // and the label sits exactly in the centre.
          ConstrainedBox(
            constraints: BoxConstraints(
              maxWidth: MediaQuery.sizeOf(context).width * 0.6,
            ),
            child: Text(
              _label(),
              textAlign: TextAlign.center,
              style: THType.meta.copyWith(
                fontWeight: FW.medium,
                color: c.textSoft,
              ),
            ),
          ),
          Expanded(child: Container(height: 1, color: c.line)),
        ],
      ),
    );
  }
}

/// Accent card for a job event between bubbles (mockup `chat`: check icon +
/// one meta line). Not a message: no sender, no time, no retry.
class _ThChatSystemCard extends StatelessWidget {
  final String text;

  const _ThChatSystemCard({required this.text});

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return THCard(
      tone: THCardTone.accent,
      padding: Space.s3,
      children: [
        Row(
          spacing: Space.s2_5,
          children: [
            Icon(
              Icons.check_circle_rounded,
              size: Sizes.icon,
              color: c.success,
            ),
            Expanded(
              child: Text(text, style: THType.meta.copyWith(color: c.text)),
            ),
          ],
        ),
      ],
    );
  }
}

/// Message composer: optional role-appropriate [quickReplies] that populate
/// the field for editing (never auto-send), an attach action, the text field
/// and a ≥48px send button. TH-token repaint of v1 ChatComposer.
class _ThChatComposer extends StatelessWidget {
  final TextEditingController controller;
  final FocusNode? focusNode;
  final VoidCallback onSend;
  final VoidCallback? onAttach;
  final List<String> quickReplies;
  final String? hintText;

  const _ThChatComposer({
    required this.controller,
    required this.onSend,
    this.focusNode,
    this.onAttach,
    this.quickReplies = const [],
    this.hintText,
  });

  void _applyQuickReply(String text) {
    controller.value = TextEditingValue(
      text: text,
      selection: TextSelection.collapsed(offset: text.length),
    );
    focusNode?.requestFocus();
  }

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      spacing: Space.s2,
      children: [
        // ── Quick-reply chips ───────────────────────────────────────────
        // One line per chip in a horizontal scroller with no fixed height:
        // text is never truncated (a long reply just scrolls), and the end
        // fades out so a chip cut by the edge reads as "more this way".
        if (quickReplies.isNotEmpty)
          ThFadeEnd(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsetsDirectional.only(
                top: Space.s1,
                bottom: Space.s1,
                end: Space.s6,
              ),
              child: Row(
                spacing: Space.s2,
                children: [
                  for (final reply in quickReplies)
                    Semantics(
                      button: true,
                      label: reply,
                      excludeSemantics: true,
                      child: InkWell(
                        onTap: () => _applyQuickReply(reply),
                        borderRadius: BorderRadius.circular(Radii.control),
                        child: Container(
                          constraints: const BoxConstraints(
                            minHeight: Sizes.tapMin,
                          ),
                          padding: const EdgeInsets.symmetric(
                            horizontal: Space.s4,
                            vertical: Space.s1,
                          ),
                          alignment: Alignment.center,
                          decoration: BoxDecoration(
                            color: c.surface,
                            borderRadius: BorderRadius.circular(Radii.control),
                            border: Border.all(color: c.line),
                          ),
                          child: Text(
                            reply,
                            maxLines: 1,
                            softWrap: false,
                            style: THType.button.copyWith(
                              fontSize: THType.meta.fontSize,
                              fontWeight: FW.medium,
                              color: c.text,
                            ),
                          ),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),

        // ── Input row ───────────────────────────────────────────────────
        Row(
          spacing: Space.s2_5,
          crossAxisAlignment: CrossAxisAlignment.center,
          children: [
            // Text field — rounded rectangle (mockup), not a pill
            Expanded(
              child: Container(
                constraints: const BoxConstraints(minHeight: Sizes.input),
                decoration: BoxDecoration(
                  color: c.surface,
                  borderRadius: BorderRadius.circular(Radii.control),
                  border: Border.all(color: c.line),
                ),
                padding: const EdgeInsets.symmetric(horizontal: Space.s4),
                alignment: Alignment.center,
                child: TextField(
                  controller: controller,
                  focusNode: focusNode,
                  minLines: 1,
                  maxLines: 4,
                  style: THType.body.copyWith(color: c.text),
                  decoration: InputDecoration(
                    hintText: hintText ?? 'Message…',
                    hintStyle: THType.body.copyWith(color: c.textSoft),
                    border: InputBorder.none,
                    enabledBorder: InputBorder.none,
                    focusedBorder: InputBorder.none,
                    isCollapsed: true,
                  ),
                  textInputAction: TextInputAction.send,
                  onSubmitted: (_) => onSend(),
                ),
              ),
            ),

            // Send button — navy rounded square with the outlined send icon
            // (mockup). Matches the input's height and corner radius.
            Tooltip(
              message: 'Send message',
              child: GestureDetector(
                key: const Key('send_message_button'),
                onTap: onSend,
                child: Container(
                  width: Sizes.input,
                  height: Sizes.input,
                  decoration: BoxDecoration(
                    borderRadius: BorderRadius.circular(Radii.control),
                    color: c.brand,
                  ),
                  child: Icon(
                    Icons.send_rounded,
                    color: c.onBrand,
                    size: Sizes.icon,
                  ),
                ),
              ),
            ),
          ],
        ),
      ],
    );
  }
}
