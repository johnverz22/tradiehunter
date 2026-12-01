import '../../models/tradie_readiness.dart';

/// Copy and routing for the setup checklist (13b S2). Pure, so it is unit
/// tested without pumping a widget.
class TrSetupItemCopy {
  final String title;
  final String subtitle;

  /// Wizard step (0-3) that edits this item.
  final int step;

  const TrSetupItemCopy(this.title, this.subtitle, this.step);
}

const Map<String, TrSetupItemCopy> trSetupItemCopy = {
  'work_area': TrSetupItemCopy(
    'Work area',
    'Where you are based and how far you travel',
    0,
  ),
  'hours': TrSetupItemCopy('Working hours', 'The days you take jobs', 0),
  'trades_rates': TrSetupItemCopy(
    'Trades and rates',
    'Your trade, the services you offer and your hourly rates',
    1,
  ),
  'credentials': TrSetupItemCopy(
    'Credentials',
    'Licence or insurance documents for review',
    2,
  ),
  'payout': TrSetupItemCopy(
    'Payout details',
    'Where we pay you when a job completes',
    3,
  ),
  'business_profile': TrSetupItemCopy(
    'Business profile',
    'Business name and GST status',
    3,
  ),
};

/// Shown for an item the app does not know yet (a newer API). Falls back to
/// the first wizard step so the row is never a dead end.
TrSetupItemCopy trSetupCopyFor(String code) =>
    trSetupItemCopy[code] ?? TrSetupItemCopy(code, '', 0);

String trSetupStateTitle(TradieSetupState state) => switch (state) {
  TradieSetupState.incomplete => 'Finish setting up',
  TradieSetupState.waitingForReview => 'Waiting for review',
  TradieSetupState.actionNeeded => 'Action needed',
  TradieSetupState.live => 'You are live',
};

String trSetupStateBody(TradieSetupState state) => switch (state) {
  TradieSetupState.incomplete =>
    'Complete the items below so we can check your account and start '
        'sending you jobs.',
  TradieSetupState.waitingForReview =>
    'Everything is in. We are checking your documents and will let you '
        'know as soon as you can take jobs.',
  TradieSetupState.actionNeeded =>
    'One of your documents was not accepted. Open Credentials to see why '
        'and upload a new one.',
  TradieSetupState.live => 'Your account is verified and you can take jobs.',
};

/// Row badge text. Rejected and pending read differently from plain missing.
String trSetupBadge(ReadinessItem item) {
  if (item.done) return 'Done';
  return switch (item.detail) {
    'rejected' => 'Needs attention',
    'pending' => 'In review',
    _ => item.required ? 'To do' : 'Optional',
  };
}
