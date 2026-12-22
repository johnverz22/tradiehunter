/// P14 (SPECS §16): the public subset from `GET /api/config/verification`.
class VerificationConfig {
  /// True when staff verify tradie credentials.
  final bool adminEnabled;

  const VerificationConfig({required this.adminEnabled});

  /// Null when the payload is incomplete: missing data is unavailable, not off.
  static VerificationConfig? fromJson(Map<String, dynamic> json) {
    final adminEnabled = json['adminEnabled'];
    if (adminEnabled is! bool) return null;
    return VerificationConfig(adminEnabled: adminEnabled);
  }
}
