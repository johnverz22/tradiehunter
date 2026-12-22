import 'package:fixo/models/verification_config.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('reads the flag', () {
    expect(
      VerificationConfig.fromJson({'adminEnabled': false})?.adminEnabled,
      isFalse,
    );
    expect(
      VerificationConfig.fromJson({'adminEnabled': true})?.adminEnabled,
      isTrue,
    );
  });

  test('is unavailable when the flag is missing or not a boolean', () {
    expect(VerificationConfig.fromJson({}), isNull);
    expect(VerificationConfig.fromJson({'adminEnabled': 'false'}), isNull);
  });
}
