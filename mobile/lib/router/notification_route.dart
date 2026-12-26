final _digits = RegExp(r'^[0-9]{1,10}$');

/// Route destination for an FCM notification type.
///
/// Keep in sync with the API's `chat`, `job_status`, and `match` data values.
String routeForMessageType(String? type) => switch (type) {
  'chat' || 'job_status' => '/messages',
  'match' => '/jobs',
  // Credential approval / rejection: open the notifications inbox so the
  // tradie can see the decision details.
  'credential_decision' => '/notifications',
  // Licence / insurance expiry reminders (13b A12): open the credentials step so
  // the tradie can upload the renewal straight away.
  'licence_expiring' || 'licence_expired' => '/tradie/onboarding?step=2',
  // P14: warnings. Homeowners have no warnings screen, only the inbox.
  'user_warning_issued' || 'user_warning_decided' => '/tradie/warnings',
  'user_warning_notice' => '/notifications',
  _ => '/messages',
};

/// Route for a full FCM data payload. Types that need an id (a quote landing on
/// a specific job) are resolved here; everything else defers to
/// [routeForMessageType].
String routeForMessage(Map<String, dynamic> data) {
  final type = data['type'];
  // Job ids are integers. Anything else never becomes part of a path.
  final rawJobId = data['jobId']?.toString();
  final jobId = rawJobId != null && _digits.hasMatch(rawJobId)
      ? rawJobId
      : null;
  // Incoming job request (QA §3): open the full-screen alert.
  if (data['channel'] == 'incoming_requests') return '/tradie/incoming';
  if (type == 'quote_submitted' && jobId != null && jobId.isNotEmpty) {
    return '/jobs/$jobId/quotes';
  }
  // No tradie was free (13b R3): the job is held open, so go and pick one by hand.
  if (type == 'no_tradie_available' && jobId != null && jobId.isNotEmpty) {
    return '/jobs/$jobId/tradies';
  }
  // P13 fee statements (tradie): open the Fees screen.
  if (type == 'fee_statement_issued' ||
      type == 'fee_receipt_verified' ||
      type == 'fee_receipt_rejected' ||
      type == 'fee_due_soon' ||
      type == 'fee_overdue') {
    return '/tradie/fees';
  }
  // P13 receipts: only the events with one recipient role are routed here.
  // Auto-confirm and overdue go to both parties, so they take the default.
  if (jobId != null && jobId.isNotEmpty) {
    if (type == 'direct_receipt_submitted') return '/tradie/jobs/$jobId';
    if (type == 'direct_receipt_confirmed' ||
        type == 'direct_receipt_rejected') {
      return '/jobs/$jobId/detail';
    }
  }
  return routeForMessageType(type is String ? type : null);
}
