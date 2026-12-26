import 'package:fixo/viewmodels/auth_viewmodel.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('release builds accept only https and are not rewritten', () {
    expect(
      baseUrlFor('https://api.example.test', release: true, android: true),
      'https://api.example.test',
    );
    for (final url in ['http://api.example.test', 'localhost:5000', '']) {
      expect(
        () => baseUrlFor(url, release: true, android: false),
        throwsStateError,
      );
    }
  });

  test('other builds rewrite localhost on Android only', () {
    expect(
      baseUrlFor('http://localhost:5000', release: false, android: true),
      'http://10.0.2.2:5000',
    );
    expect(
      baseUrlFor('http://localhost:5000', release: false, android: false),
      'http://localhost:5000',
    );
  });
}
