import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:fixo/models/credential_check.dart';
import 'package:fixo/ui/homeowner/ho_credential_check.dart';
import 'package:fixo/viewmodels/theme_mode_viewmodel.dart';

void main() {
  setUp(() => SharedPreferences.setMockInitialValues({}));

  test('only an unconfirmed required check blocks the start', () {
    CredentialCheckSummary summary(bool required, String state) =>
        CredentialCheckSummary.fromJson({
          'required': required,
          'state': state,
        })!;

    expect(summary(true, 'Pending').blocksStart, isTrue);
    expect(summary(true, 'Confirmed').blocksStart, isFalse);
    expect(summary(false, 'Pending').blocksStart, isFalse);
    expect(CredentialCheckSummary.fromJson(null), isNull);
  });

  testWidgets('shows the licence, and reject needs a reason', (tester) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          themeModeProvider.overrideWith((ref) => ThemeModeNotifier()),
          hoCredentialCheckProvider('1').overrideWith(
            (ref) => CredentialCheck.fromJson({
              'state': 'Pending',
              'canRespond': true,
              'requiresLicence': true,
              'tradieName': 'Aroha Ngata',
              'licence': {'number': 'P123', 'selfDeclared': true},
            }),
          ),
        ],
        child: const MaterialApp(home: HoCredentialCheckScreen(jobId: '1')),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('P123'), findsOneWidget);
    expect(find.textContaining('Self-declared'), findsOneWidget);
    expect(find.byKey(const Key('credential_confirm')), findsOneWidget);

    await tester.tap(find.byKey(const Key('credential_reject_start')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('credential_reject_submit')));
    await tester.pumpAndSettle();

    expect(find.text('Tell us what was wrong.'), findsOneWidget);
  });
}
