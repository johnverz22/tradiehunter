import 'package:fixo/models/marketplace.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/homeowner/ho_booked_parts.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  Widget wrap(Widget child) => MaterialApp(
    home: ThScope(
      themeMode: ThemeMode.light,
      child: Scaffold(body: child),
    ),
  );

  testWidgets(
    'v2 cancel sheet displays quote breakdown and returns acknowledgedFee',
    (tester) async {
      ({String reason, String? notes, double? acknowledgedFee})? popped;

      await tester.pumpWidget(
        wrap(
          Builder(
            builder: (context) => ElevatedButton(
              onPressed: () async {
                popped =
                    await showModalBottomSheet<
                      ({String reason, String? notes, double? acknowledgedFee})
                    >(
                      context: context,
                      isScrollControlled: true,
                      builder: (_) => ThScope(
                        themeMode: ThemeMode.light,
                        child: HoCancelJobSheet(
                          flowVersion: Job.flowVersionV2,
                          fetchQuote: (reasonCode) async {
                            if (reasonCode == 'emergency') {
                              return const CancellationQuote(
                                fee: 0,
                                waived: true,
                                waiverReason:
                                    "Reason code 'emergency' is waived.",
                              );
                            }
                            return const CancellationQuote(
                              fee: 50,
                              waived: false,
                              breakdown: [
                                FeeBreakdownLine(
                                  label: 'Cancellation fee',
                                  amount: 50,
                                ),
                              ],
                            );
                          },
                        ),
                      ),
                    );
              },
              child: const Text('Open'),
            ),
          ),
        ),
      );

      await tester.tap(find.text('Open'));
      await tester.pumpAndSettle();

      expect(find.text('Cancellation fee: \$50.00'), findsOneWidget);

      // Selecting emergency updates quote to waived
      await tester.tap(find.text('Emergency situation'));
      await tester.pumpAndSettle();
      expect(find.text('No cancellation fee'), findsOneWidget);

      // Selecting Changed my mind restores $50.00 fee
      await tester.tap(find.text('Changed my mind'));
      await tester.pumpAndSettle();
      expect(find.text('Cancellation fee: \$50.00'), findsOneWidget);

      await tester.tap(find.byKey(const Key('cancel_confirm_button')));
      await tester.pumpAndSettle();

      expect(popped, isNotNull);
      expect(popped!.reason, 'homeowner_changed_mind');
      expect(popped!.acknowledgedFee, 50.0);
    },
  );
}
