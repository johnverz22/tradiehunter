import 'package:fixo/models/payment_mode_config.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('reads the public payment config', () {
    final config = PaymentModeConfig.fromJson({
      'mode': 'Direct',
      'trialActive': false,
      'homeownerPercent': 1.5,
      'tradiePercent': 1,
    })!;

    expect(config.isDirect, isTrue);
    expect(config.trialActive, isFalse);
    expect(config.homeownerPercent.toString(), '1.5');
    expect(config.tradiePercent.toString(), '1');
  });

  test('an incomplete or unknown payload is unavailable', () {
    expect(PaymentModeConfig.fromJson({'mode': 'Direct'}), isNull);
    expect(
      PaymentModeConfig.fromJson({
        'mode': 'Other',
        'trialActive': true,
        'homeownerPercent': 1,
        'tradiePercent': 1,
      }),
      isNull,
    );
  });
}
