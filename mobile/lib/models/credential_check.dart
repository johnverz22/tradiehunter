/// P14 (SPECS §16): `credentialCheck` on job detail, for both sides of the job.
class CredentialCheckSummary {
  const CredentialCheckSummary({required this.required, required this.state});

  final bool required;
  final String state;

  bool get isConfirmed => state == 'Confirmed';

  /// Licensed work cannot start until the homeowner confirms.
  bool get blocksStart => required && !isConfirmed;

  static CredentialCheckSummary? fromJson(Object? json) => json is Map
      ? CredentialCheckSummary(
          required: json['required'] == true,
          state: json['state'] as String? ?? 'Pending',
        )
      : null;
}

/// GET/POST /api/jobs/{id}/credential-check: the booking homeowner's view.
class CredentialCheck {
  const CredentialCheck({
    required this.state,
    required this.canRespond,
    required this.requiresLicence,
    this.tradieName,
    this.licence,
  });

  final String state;
  final bool canRespond;
  final bool requiresLicence;
  final String? tradieName;
  final CredentialCheckLicence? licence;

  bool get isConfirmed => state == 'Confirmed';

  factory CredentialCheck.fromJson(Map<String, dynamic> json) {
    final licence = json['licence'];
    return CredentialCheck(
      state: json['state'] as String? ?? 'Pending',
      canRespond: json['canRespond'] == true,
      requiresLicence: json['requiresLicence'] == true,
      tradieName: json['tradieName'] as String?,
      licence: licence is Map
          ? CredentialCheckLicence(
              board: licence['board'] as String?,
              licenceClass: licence['licenceClass'] as String?,
              number: licence['number'] as String?,
              expiresOn: DateTime.tryParse('${licence['expiresOn']}'),
              registerUrl: licence['registerUrl'] as String?,
              selfDeclared: licence['selfDeclared'] == true,
            )
          : null,
    );
  }
}

class CredentialCheckLicence {
  const CredentialCheckLicence({
    this.board,
    this.licenceClass,
    this.number,
    this.expiresOn,
    this.registerUrl,
    this.selfDeclared = false,
  });

  final String? board;
  final String? licenceClass;
  final String? number;
  final DateTime? expiresOn;
  final String? registerUrl;
  final bool selfDeclared;
}

/// GET/POST /api/jobs/{id}/completion-feedback.
class CompletionFeedback {
  const CompletionFeedback({required this.canSubmit, required this.sent});

  final bool canSubmit;
  final bool sent;

  factory CompletionFeedback.fromJson(Map<String, dynamic> json) =>
      CompletionFeedback(
        canSubmit: json['canSubmit'] == true,
        sent: json['answeredAtUtc'] != null,
      );
}
