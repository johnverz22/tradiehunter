import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../services/session_storage.dart';
import '../../utils/log.dart';

/// Client-side notification centre (H20 mockup).
///
/// The backend has no notifications inbox endpoint yet — device push arrives
/// over Firebase Cloud Messaging and the foreground/background handlers in
/// main.dart already receive every message. This store records those runtime
/// messages (title/body/category) locally so the Notifications screen shows
/// the user's real feed, persisted across launches in secure storage and cleared on sign-out.
///
/// Categories mirror the H20 filter chips: jobs / payments / reminders.
class NotificationCenter extends ChangeNotifier {
  static const _maxEntries = 50;

  NotificationCenter._() {
    sessionCleared.addListener(_forget);
  }

  void _forget() {
    _items.clear();
    _readIds.clear();
    notifyListeners();
  }

  @override
  void dispose() {
    sessionCleared.removeListener(_forget);
    super.dispose();
  }

  final List<ThNotification> _items = [];
  bool _loaded = false;

  /// Most recent first.
  List<ThNotification> get items => List.unmodifiable(_items);

  /// Ids the user has seen (used for unread dots).
  final Set<String> _readIds = {};

  bool isUnread(ThNotification n) => !_readIds.contains(n.id);

  int get unreadCount => _items.where(isUnread).length;

  /// Restore persisted entries + read marks. Safe to call repeatedly.
  Future<void> ensureLoaded() async {
    if (_loaded) return;
    _loaded = true;
    final session = sessionCleared.value;
    try {
      final raw = await readMigrated(appSecureStorage, notificationsKey);
      final readRaw = await readMigrated(
        appSecureStorage,
        notificationsReadKey,
      );
      // Signed out while reading: what was read belongs to the old session.
      if (session != sessionCleared.value) return;
      if (raw != null) {
        final stored = (jsonDecode(raw) as List<dynamic>).map(
          (e) => ThNotification.fromJson(e as Map<String, dynamic>),
        );
        // Merge: a push can arrive while the stored feed is still loading.
        final live = _items.map((n) => n.id).toSet();
        _items.addAll(stored.where((n) => !live.contains(n.id)).toList());
        _trim();
      }
      if (readRaw != null) {
        _readIds.addAll((jsonDecode(readRaw) as List<dynamic>).cast<String>());
      }
      notifyListeners();
    } catch (e) {
      logDebug('NotificationCenter load failed: $e');
    }
  }

  void _trim() {
    if (_items.length > _maxEntries) {
      _items.removeRange(_maxEntries, _items.length);
    }
  }

  Future<void> _persist() async {
    // Read marks for entries that fell off the list are dropped with them.
    _readIds.retainAll(_items.map((n) => n.id).toSet());
    try {
      await appSecureStorage.write(
        key: notificationsKey,
        value: jsonEncode(_items.map((e) => e.toJson()).toList()),
      );
      await appSecureStorage.write(
        key: notificationsReadKey,
        value: jsonEncode(_readIds.toList()),
      );
    } catch (e) {
      logDebug('NotificationCenter persist failed: $e');
    }
  }

  /// Record a live FCM message (title/body/category). Deduplicates by id.
  Future<void> add(ThNotification notification) async {
    if (_items.any((n) => n.id == notification.id)) return;
    _items.insert(0, notification);
    _trim();
    notifyListeners();
    await _persist();
  }

  Future<void> markAllRead() async {
    _readIds.addAll(_items.map((n) => n.id));
    notifyListeners();
    await _persist();
  }

  Future<void> markRead(String id) async {
    _readIds.add(id);
    notifyListeners();
    await _persist();
  }

  Future<void> clear() async {
    _items.clear();
    notifyListeners();
    await _persist();
  }
}

/// One recorded notification. [category] drives the H20 filter chips.
class ThNotification {
  final String id;
  final String title;
  final String? body;
  final String category; // jobs | payments | reminders
  final DateTime receivedAt;

  const ThNotification({
    required this.id,
    required this.title,
    this.body,
    required this.category,
    required this.receivedAt,
  });

  factory ThNotification.fromRemote({
    required String? title,
    required String? body,
    required Map<String, dynamic> data,
  }) {
    // FCM messages carry a category hint in data.category when the backend
    // sends one; fall back to a title keyword match, then 'jobs'.
    final hinted = (data['category'] as String?)?.toLowerCase();
    // The backend sends `type: credential_decision` for approve/reject events —
    // bucket these as 'account' so the filter chips can surface them separately
    // from jobs. Category field takes priority over the type fallback.
    final type = (data['type'] as String?)?.toLowerCase();
    final category = switch (hinted) {
      'payments' || 'payment' => 'payments',
      'reminders' || 'reminder' => 'reminders',
      'jobs' || 'job' => 'jobs',
      'account' => 'account',
      _ =>
        type == 'credential_decision' ||
                type == 'licence_expiring' ||
                type == 'licence_expired' ||
                (type?.startsWith('user_warning') ?? false)
            ? 'account'
            : _categoryFromTitle(title),
    };
    return ThNotification(
      id:
          data['messageId'] as String? ??
          'fcm-${DateTime.now().microsecondsSinceEpoch}',
      title: title ?? 'TradieHunter',
      body: body,
      category: category,
      receivedAt: DateTime.now(),
    );
  }

  static String _categoryFromTitle(String? title) {
    final t = (title ?? '').toLowerCase();
    if (t.contains('payment') || t.contains('invoice')) return 'payments';
    if (t.contains('reminder') || t.contains('schedule')) return 'reminders';
    return 'jobs';
  }

  factory ThNotification.fromJson(Map<String, dynamic> json) => ThNotification(
    id: json['id'] as String,
    title: json['title'] as String? ?? 'TradieHunter',
    body: json['body'] as String?,
    category: json['category'] as String? ?? 'jobs',
    receivedAt:
        DateTime.tryParse(json['receivedAt'] as String? ?? '') ??
        DateTime.now(),
  );

  Map<String, dynamic> toJson() => {
    'id': id,
    'title': title,
    'body': body,
    'category': category,
    'receivedAt': receivedAt.toIso8601String(),
  };
}

final notificationCenterProvider = ChangeNotifierProvider<NotificationCenter>((
  ref,
) {
  final center = NotificationCenter._()..ensureLoaded();
  return center;
});
