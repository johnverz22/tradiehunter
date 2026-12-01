/// `GET /api/tradie/readiness` (13b S1): the account state and the setup
/// items still missing. The server owns the rule; the app only displays it.
library;

/// Account state, in the order a tradie moves through it.
enum TradieSetupState {
  incomplete,
  waitingForReview,
  actionNeeded,
  live;

  static TradieSetupState fromWire(String? value) => switch (value) {
    'live' => TradieSetupState.live,
    'waiting_for_review' => TradieSetupState.waitingForReview,
    'action_needed' => TradieSetupState.actionNeeded,
    _ => TradieSetupState.incomplete,
  };

  /// Whether the tradie should be sent to the setup checklist after sign-in.
  bool get needsSetup =>
      this == TradieSetupState.incomplete ||
      this == TradieSetupState.actionNeeded;
}

class ReadinessItem {
  /// work_area, hours, trades_rates, credentials, payout, business_profile.
  final String code;
  final bool done;
  final bool required;

  /// `missing`, `pending` or `rejected` when not done; null otherwise.
  final String? detail;

  const ReadinessItem({
    required this.code,
    required this.done,
    required this.required,
    this.detail,
  });

  factory ReadinessItem.fromJson(Map<String, dynamic> json) => ReadinessItem(
    code: (json['code'] as String?) ?? '',
    done: json['done'] == true,
    required: json['required'] == true,
    detail: json['detail'] as String?,
  );
}

class TradieReadiness {
  final TradieSetupState state;
  final List<ReadinessItem> items;
  final List<String> missing;

  const TradieReadiness({
    required this.state,
    required this.items,
    required this.missing,
  });

  factory TradieReadiness.fromJson(Map<String, dynamic> json) {
    final rawItems = json['items'];
    final rawMissing = json['missing'];
    return TradieReadiness(
      state: TradieSetupState.fromWire(json['state'] as String?),
      items: rawItems is List
          ? [
              for (final i in rawItems)
                if (i is Map<String, dynamic>) ReadinessItem.fromJson(i),
            ]
          : const [],
      missing: rawMissing is List
          ? [for (final m in rawMissing) m.toString()]
          : const [],
    );
  }
}
