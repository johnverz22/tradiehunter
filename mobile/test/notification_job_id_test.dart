import 'package:fixo/router/notification_route.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('a job id that is not digits never reaches a path', () {
    for (final bad in ['../profile', '12/payment', '12?x=1', '', ' 12']) {
      expect(
        routeForMessage({'type': 'quote_submitted', 'jobId': bad}),
        '/messages',
        reason: bad,
      );
    }
    expect(
      routeForMessage({'type': 'quote_submitted', 'jobId': '12'}),
      '/jobs/12/quotes',
    );
  });
}
