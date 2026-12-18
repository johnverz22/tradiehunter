import 'package:decimal/decimal.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:fixo/models/direct_payment.dart';
import 'package:fixo/utils/money_input.dart';

void main() {
  group('parseMoneyInput', () {
    test('accepts plain, symbol and comma forms', () {
      expect(parseMoneyInput('120.5'), Decimal.parse('120.5'));
      expect(parseMoneyInput(r'$1,200'), Decimal.parse('1200'));
    });
    test('rejects empty, zero, negative, 3dp and text', () {
      for (final v in [null, '', '0', '-5', '1.234', 'abc', '1.2.3']) {
        expect(parseMoneyInput(v), isNull, reason: '$v');
      }
    });
    test('wire string has two decimals', () {
      expect(moneyWireString(Decimal.parse('12.5')), '12.50');
    });
  });

  group('DirectPaymentSummary', () {
    final json = <String, dynamic>{
      'jobId': '7',
      'jobStatus': 'AwaitingPayment',
      'amountDue': '115.00',
      'finalAmount': '100.00',
      'homeownerFee': '15.00',
      'confirmedTotal': '40.00',
      'canSubmitReceipt': true,
      'receipts': [
        {'id': 1, 'amount': '40.00', 'status': 'Confirmed'},
        {'id': 2, 'amount': '10.00', 'status': 'Submitted'},
        {'bad': true},
      ],
    };
    test('parses, skips bad receipts, balance excludes pending', () {
      final s = DirectPaymentSummary.tryFromJson(json)!;
      expect(s.receipts.length, 2);
      expect(s.pending.single.id, 2);
      expect(s.balance, Decimal.parse('75'));
    });
    test('missing amounts are unavailable, not zero', () {
      expect(DirectPaymentSummary.tryFromJson({'jobId': '7'}), isNull);
    });
  });

  group('FeeStatementSummary.isPastDue', () {
    final s = FeeStatementSummary.tryFromJson({
      'id': 1,
      'periodStartUtc': '2026-01-01T00:00:00Z',
      'periodEndUtc': '2026-01-08T00:00:00Z',
      'dueAtUtc': '2026-01-10T00:00:00Z',
      'status': 'Issued',
      'totalDue': '10',
      'netDue': '10',
      'balance': '10',
    })!;
    test('past due only with a balance after the due date', () {
      expect(s.isPastDue(DateTime.utc(2026, 1, 11)), isTrue);
      expect(s.isPastDue(DateTime.utc(2026, 1, 9)), isFalse);
    });
  });
}
