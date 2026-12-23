/// P14 (SPECS §16): GET /api/tradie/warnings.
class UserWarning {
  const UserWarning({
    required this.id,
    required this.reason,
    required this.deadline,
    required this.canDispute,
    this.jobTitle,
    this.reportText,
    this.disputeText,
    this.outcome,
    this.decisionNote,
  });

  final int id;
  final String reason;
  final DateTime deadline;
  final bool canDispute;
  final String? jobTitle;
  final String? reportText;
  final String? disputeText;
  final String? outcome;
  final String? decisionNote;

  String get statusLabel =>
      outcome ?? (disputeText != null ? 'Disputed' : 'Open');

  factory UserWarning.fromJson(Map<String, dynamic> json) => UserWarning(
    id: json['id'] as int,
    reason: json['reason'] as String? ?? '',
    deadline: DateTime.parse(json['disputeDeadlineUtc'] as String),
    canDispute: json['canDispute'] == true,
    jobTitle: json['jobTitle'] as String?,
    reportText: json['reportText'] as String?,
    disputeText: json['disputeText'] as String?,
    outcome: json['outcome'] as String?,
    decisionNote: json['decisionNote'] as String?,
  );
}
