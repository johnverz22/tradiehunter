/// Route destination for an FCM notification type.
///
/// Keep in sync with the API's `chat`, `job_status`, and `match` data values.
String routeForMessageType(String? type) => switch (type) {
  'chat' || 'job_status' => '/messages',
  'match' => '/jobs',
  // Credential approval / rejection: open the notifications inbox so the
  // tradie can see the decision details.
  'credential_decision' => '/notifications',
  _ => '/messages',
};

/// Route for a full FCM data payload. Types that need an id (a quote landing on
/// a specific job) are resolved here; everything else defers to
/// [routeForMessageType].
String routeForMessage(Map<String, dynamic> data) {
  final type = data['type'];
  final jobId = data['jobId']?.toString();
  // Incoming job request (QA §3): open the full-screen alert.
  if (data['channel'] == 'incoming_requests') return '/tradie/incoming';
  if (type == 'quote_submitted' && jobId != null && jobId.isNotEmpty) {
    return '/jobs/$jobId/quotes';
  }
  return routeForMessageType(type is String ? type : null);
}
