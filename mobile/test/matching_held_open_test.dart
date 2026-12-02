// 13b R3: when quick match runs out of eligible tradies the server holds the job
// open and says so over the hub, instead of cancelling it straight away.
import 'package:fixo/repositories/job_hub_client.dart';
import 'package:fixo/router/notification_route.dart';
import 'package:fixo/viewmodels/jobs_viewmodel.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('MatchingExhausted parses to its own event type', () {
    expect(
      OfferEventType.parse('MatchingExhausted'),
      OfferEventType.exhausted,
    );
  });

  test('an exhausted event ends the search but says the job is still open', () {
    final notifier = MatchingProgressNotifier('7');
    notifier.applyOfferEvent(
      const OfferLifecycleEvent(
        eventType: OfferEventType.created,
        jobId: '7',
        offerId: '1',
        tradieId: 't',
        offerIndex: 1,
      ),
    );
    notifier.applyOfferEvent(
      const OfferLifecycleEvent(
        eventType: OfferEventType.exhausted,
        jobId: '7',
        offerId: '',
        tradieId: '',
        offerIndex: 1,
      ),
    );

    expect(notifier.state.phase, MatchingPhase.noTradieFound);
    expect(notifier.state.subhead, contains('keeping your job open'));
  });

  test('an exhausted event for another job is ignored', () {
    final notifier = MatchingProgressNotifier('7');
    notifier.applyOfferEvent(
      const OfferLifecycleEvent(
        eventType: OfferEventType.exhausted,
        jobId: '8',
        offerId: '',
        tradieId: '',
      ),
    );
    expect(notifier.state.phase, MatchingPhase.starting);
  });

  test('the push opens the choose-a-tradie list for that job', () {
    expect(
      routeForMessage({'type': 'no_tradie_available', 'jobId': '42'}),
      '/jobs/42/tradies',
    );
  });
}
