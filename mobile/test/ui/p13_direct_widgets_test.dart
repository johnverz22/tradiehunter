// P13 M8.6: widget checks for the shared Direct payment pieces, in both
// themes and at 200% text scale. No golden baselines: these assert content,
// tap targets and that nothing overflows.
import 'package:decimal/decimal.dart';
import 'package:fixo/models/direct_payment.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/design/th_tokens.dart';
import 'package:fixo/ui/shared/th_direct_receipt_tile.dart';
import 'package:fixo/ui/tradie/tr_fee_parts.dart';
import 'package:fixo/utils/money.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

const _modes = [ThemeMode.light, ThemeMode.dark];
const _scales = [1.0, 2.0];

Future<void> _pump(
  WidgetTester tester,
  Widget child, {
  ThemeMode mode = ThemeMode.light,
  double scale = 1.0,
}) async {
  tester.view.physicalSize = const Size(393, 852);
  tester.view.devicePixelRatio = 1.0;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    MaterialApp(
      builder: (context, app) => MediaQuery(
        data: MediaQuery.of(context)
            .copyWith(textScaler: TextScaler.linear(scale)),
        child: app!,
      ),
      home: ThScope(
        themeMode: mode,
        child: Scaffold(
          body: SingleChildScrollView(
            padding: const EdgeInsets.all(Sizes.gutter),
            child: child,
          ),
        ),
      ),
    ),
  );
  await tester.pump();
}

DirectReceipt _receipt(
  DirectReceiptStage stage, {
  String? reason,
  bool auto = false,
  DateTime? autoAt,
}) => DirectReceipt(
  id: 1,
  amount: Decimal.parse('115.50'),
  stage: stage,
  autoConfirmed: auto,
  rejectReason: reason,
  autoConfirmAtUtc: autoAt,
  submittedAtUtc: DateTime.utc(2026, 12, 18, 3),
);

void main() {
  group('ThDirectReceiptTile', () {
    for (final mode in _modes) {
      for (final scale in _scales) {
        testWidgets('renders all stages without overflow '
            '($mode, x$scale)', (tester) async {
          final reason = 'The amount does not match my bank statement line.';
          await _pump(
            tester,
            Column(
              children: [
                ThDirectReceiptTile(
                  receipt: _receipt(DirectReceiptStage.submitted),
                  footer:
                      'If the tradie does not respond, it is confirmed '
                      'automatically.',
                ),
                ThDirectReceiptTile(
                  receipt: _receipt(DirectReceiptStage.confirmed, auto: true),
                ),
                ThDirectReceiptTile(
                  receipt: _receipt(
                    DirectReceiptStage.rejected,
                    reason: reason,
                  ),
                ),
              ],
            ),
            mode: mode,
            scale: scale,
          );
          expect(tester.takeException(), isNull);
          expect(
            find.text(formatMoney(Decimal.parse('115.50'))),
            findsNWidgets(3),
          );
          expect(find.text('Waiting for tradie'), findsOneWidget);
          expect(find.text('Confirmed automatically'), findsOneWidget);
          expect(find.text('Not accepted'), findsOneWidget);
          expect(find.text('Reason: $reason'), findsOneWidget);
        });
      }
    }

    testWidgets('hides the reason unless the receipt was rejected', (
      tester,
    ) async {
      await _pump(
        tester,
        ThDirectReceiptTile(
          receipt: _receipt(DirectReceiptStage.confirmed, reason: 'stale'),
        ),
      );
      expect(find.textContaining('Reason:'), findsNothing);
    });
  });

  group('thDirectReceiptBadge and thAutoConfirmLine', () {
    test('labels each stage', () {
      expect(
        thDirectReceiptBadge(_receipt(DirectReceiptStage.submitted)).$1,
        'Waiting for tradie',
      );
      expect(
        thDirectReceiptBadge(_receipt(DirectReceiptStage.confirmed)).$1,
        'Confirmed',
      );
      expect(
        thDirectReceiptBadge(_receipt(DirectReceiptStage.unknown)).$1,
        'Status unavailable',
      );
    });

    test('countdown line only for a Submitted receipt with a time', () {
      final at = DateTime.utc(2026, 12, 21, 3);
      final submitted = _receipt(DirectReceiptStage.submitted, autoAt: at);
      expect(
        thAutoConfirmLine(submitted, forTradie: true),
        startsWith('If you do not respond'),
      );
      expect(
        thAutoConfirmLine(submitted, forTradie: false),
        startsWith('If the tradie does not respond'),
      );
      expect(
        thAutoConfirmLine(
          _receipt(DirectReceiptStage.confirmed, autoAt: at),
          forTradie: true,
        ),
        isNull,
      );
      expect(
        thAutoConfirmLine(
          _receipt(DirectReceiptStage.submitted),
          forTradie: true,
        ),
        isNull,
      );
    });
  });

  group('ThNeedHelpCard', () {
    for (final mode in _modes) {
      testWidgets('shows the help wording with no dollar figure ($mode)', (
        tester,
      ) async {
        await _pump(tester, const ThNeedHelpCard(), mode: mode, scale: 2.0);
        expect(tester.takeException(), isNull);
        expect(find.text('Need help?'), findsOneWidget);
        expect(find.textContaining('Disputes Tribunal'), findsOneWidget);
        expect(find.textContaining(r'$'), findsNothing);
      });
    }
  });

  group('TrFreezeBanner', () {
    for (final mode in _modes) {
      for (final scale in _scales) {
        testWidgets('gives the reason and a 48 dp target '
            '($mode, x$scale)', (tester) async {
          var taps = 0;
          await _pump(
            tester,
            TrFreezeBanner(overdueCount: 1, onTap: () => taps++),
            mode: mode,
            scale: scale,
          );
          expect(tester.takeException(), isNull);
          expect(find.text('New work is paused'), findsOneWidget);
          expect(
            find.textContaining('A fee statement is overdue'),
            findsOneWidget,
          );
          final size = tester.getSize(
            find.byKey(const Key('fees_freeze_banner')),
          );
          expect(size.height, greaterThanOrEqualTo(Sizes.tapMin));
          await tester.tap(find.byKey(const Key('fees_freeze_banner')));
          expect(taps, 1);
        });
      }
    }

    testWidgets('names the count when several are overdue', (tester) async {
      await _pump(tester, const TrFreezeBanner(overdueCount: 3));
      expect(
        find.textContaining('3 fee statements are overdue'),
        findsOneWidget,
      );
    });
  });

  group('trFeePeriodLabel', () {
    // The period closes at midnight UTC, so device-local formatting shifts the
    // last day east or west of UTC. A UTC machine cannot tell the difference:
    // run with TZ=Pacific/Auckland to exercise it.
    test('shows the UTC days of the period, end exclusive', () {
      final statement = FeeStatementSummary.tryFromJson({
        'id': 1,
        'periodStartUtc': '2026-12-21T00:00:00Z',
        'periodEndUtc': '2026-12-28T00:00:00Z',
        'dueAtUtc': '2026-12-31T00:00:00Z',
        'status': 'Issued',
        'totalDue': '10',
        'netDue': '10',
        'balance': '10',
      })!;
      expect(trFeePeriodLabel(statement), 'Dec 21 – Dec 27');
    });
  });

  group('trFeeStatementBadge', () {
    FeeStatementSummary statement(String status, {String balance = '10'}) =>
        FeeStatementSummary.tryFromJson({
          'id': 1,
          'periodStartUtc': '2026-12-01T00:00:00Z',
          'periodEndUtc': '2026-12-08T00:00:00Z',
          'dueAtUtc': '2026-12-11T00:00:00Z',
          'status': status,
          'totalDue': '10',
          'netDue': '10',
          'balance': balance,
        })!;

    test('maps each status', () {
      final early = DateTime.utc(2026, 12, 9);
      expect(trFeeStatementBadge(statement('Issued'), early).$1, 'To pay');
      expect(
        trFeeStatementBadge(statement('Submitted'), early).$1,
        'Receipt sent',
      );
      expect(
        trFeeStatementBadge(statement('Settled', balance: '0'), early).$1,
        'Paid',
      );
      expect(trFeeStatementBadge(statement('Overdue'), early).$1, 'Overdue');
    });

    test(
      'an Issued statement past its due date with a balance reads Overdue',
      () {
        final late = DateTime.utc(2026, 12, 12);
        expect(trFeeStatementBadge(statement('Issued'), late).$1, 'Overdue');
        expect(
          trFeeStatementBadge(statement('Issued', balance: '0'), late).$1,
          'To pay',
        );
      },
    );
  });
}
