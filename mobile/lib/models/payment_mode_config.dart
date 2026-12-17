import 'package:decimal/decimal.dart';

/// P13 (SPECS §15): the public subset from `GET /api/config/payments`.
/// A job keeps the mode it was posted under, so screens for an existing job
/// must read the job's own mode, not this one.
class PaymentModeConfig {
  final bool isDirect;
  final bool trialActive;
  final Decimal homeownerPercent;
  final Decimal tradiePercent;

  const PaymentModeConfig({
    required this.isDirect,
    required this.trialActive,
    required this.homeownerPercent,
    required this.tradiePercent,
  });

  /// Null when the payload is incomplete: missing data is unavailable, not zero.
  static PaymentModeConfig? fromJson(Map<String, dynamic> json) {
    final mode = json['mode'];
    final trial = json['trialActive'];
    final homeowner = Decimal.tryParse('${json['homeownerPercent']}');
    final tradie = Decimal.tryParse('${json['tradiePercent']}');
    if ((mode != 'Platform' && mode != 'Direct') ||
        trial is! bool ||
        homeowner == null ||
        tradie == null) {
      return null;
    }
    return PaymentModeConfig(
      isDirect: mode == 'Direct',
      trialActive: trial,
      homeownerPercent: homeowner,
      tradiePercent: tradie,
    );
  }
}
