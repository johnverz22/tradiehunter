import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:fixo/models/payment.dart';
import 'package:fixo/repositories/payments_repository.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/homeowner/ho_payment_screen.dart';
import 'package:fixo/viewmodels/payment_viewmodel.dart';

void main() {
  testWidgets(
    'payment details block upload when bank instructions are absent',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_unavailableBankPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text(r'$171.00'), findsNWidgets(2));
      expect(
        find.text(
          'Bank transfer details are unavailable. Do not transfer money until valid instructions are shown.',
        ),
        findsOneWidget,
      );
      expect(find.byKey(const Key('upload_disabled_hint')), findsOneWidget);
      expect(find.byKey(const Key('upload_receipt_button')), findsNothing);
      expect(find.text('Payment status'), findsNothing);
      expect(find.text('Awaiting payment'), findsNothing);
    },
  );

  testWidgets(
    'payment details render transfer instructions, copy reference, and allow receipt upload when bank details are valid',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_validBankPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Mockup ho_payment: bank card is three rows, then the dashed upload
      // box; no titled card, copy buttons, Method row or status sub-screen.
      expect(find.text('Account name'), findsOneWidget);
      expect(find.text('Fixo Ltd Client Funds'), findsOneWidget);
      expect(find.text('12-3456-7890123-00'), findsOneWidget);
      expect(find.byKey(const Key('copy_reference_button')), findsOneWidget);
      expect(find.text('Upload your receipt'), findsOneWidget);
      expect(find.text('Transfer to the tradie'), findsNothing);
      expect(find.text('Copy all payment details'), findsNothing);
      expect(find.text('Method'), findsNothing);
      expect(find.text('Payment status'), findsNothing);
      expect(find.byKey(const Key('upload_receipt_button')), findsOneWidget);
      expect(find.byKey(const Key('upload_disabled_hint')), findsNothing);
    },
  );

  testWidgets(
    'payment status submitted state shows review explanation and amount/reference',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_submittedPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentStatusScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Receipt sent for review'), findsOneWidget);
      expect(
        find.text(
          'Our team is checking your receipt. We usually verify within one business day.',
        ),
        findsOneWidget,
      );
      expect(find.text(r'$171.00 NZD'), findsOneWidget);
      expect(find.text('FX-42'), findsOneWidget);
      expect(find.text('Back to job'), findsOneWidget);
      // No submittedAtUtc in this fixture, so no row is invented.
      expect(find.text('Submitted'), findsNothing);
    },
  );

  testWidgets(
    'payment status verified state shows confirmed badge and back to job',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_verifiedPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentStatusScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Payment confirmed'), findsOneWidget);
      expect(
        find.text(
          'Your payment has been verified and the completed work is settled.',
        ),
        findsOneWidget,
      );
      expect(find.text('Back to job'), findsOneWidget);
    },
  );

  testWidgets(
    'payment status rejected state shows rejection reason and upload again action',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_rejectedPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentStatusScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Receipt needs another look'), findsOneWidget);
      expect(
        find.text('Account number is not visible on the receipt.'),
        findsOneWidget,
      );
      expect(find.text('Upload again'), findsOneWidget);
      expect(find.text('Back to job'), findsOneWidget);
    },
  );

  testWidgets(
    'payment status expired state shows expired notice and contact support action',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_expiredPayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentStatusScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Payment window expired'), findsOneWidget);
      expect(
        find.text(
          'The payment window closed without a receipt. Contact support for help.',
        ),
        findsOneWidget,
      );
      expect(find.text('Contact support'), findsOneWidget);
      expect(find.text('Back to job'), findsOneWidget);
    },
  );

  testWidgets(
    'overdue-but-payable payment reads Overdue (not Expired), keeps bank details and upload',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            paymentsRepositoryProvider.overrideWithValue(
              _PaymentFixture(_overduePayment),
            ),
            paymentJobProvider('42').overrideWith((ref) async => null),
          ],
          child: const MaterialApp(
            home: ThScope(child: HoPaymentScreen(jobId: '42')),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Overdue'), findsOneWidget);
      expect(find.text('Expired'), findsNothing);
      expect(find.text('Was due'), findsOneWidget);
      expect(find.text('Fixo Ltd Client Funds'), findsOneWidget);
      expect(find.byKey(const Key('upload_receipt_button')), findsOneWidget);
    },
  );

  testWidgets('closed (released) payment hides bank details and upload', (
    tester,
  ) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          paymentsRepositoryProvider.overrideWithValue(
            _PaymentFixture(_closedPayment),
          ),
          paymentJobProvider('42').overrideWith((ref) async => null),
        ],
        child: const MaterialApp(
          home: ThScope(child: HoPaymentScreen(jobId: '42')),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Expired'), findsOneWidget);
    expect(find.text('Account name'), findsNothing);
    expect(find.byKey(const Key('upload_receipt_button')), findsNothing);
    expect(find.textContaining('payment window has closed'), findsOneWidget);
  });

  group('hand-off between payment and status', () {
    for (final entry in {
      'under-review': _submittedPayment,
      'verified': _verifiedPayment,
    }.entries) {
      testWidgets('an ${entry.key} payment opens status, not instructions', (
        tester,
      ) async {
        final app = await _pumpFlow(tester, _PaymentFixture(entry.value));
        app.router.push('/jobs/42/payment');
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('payment_status_screen')), findsOneWidget);
        expect(find.byKey(const Key('payment_screen')), findsNothing);
        expect(find.textContaining('Do not transfer'), findsNothing);
        expect(find.text('AMOUNT TO PAY'), findsNothing);
        expect(app.observer.statusOpens, 1);

        // Status replaced the payment screen, so Back skips it.
        app.router.pop();
        await tester.pumpAndSettle();
        expect(find.text('START'), findsOneWidget);
      });
    }

    testWidgets('an upload opens the status screen exactly once', (
      tester,
    ) async {
      final repo = _PaymentFixture(
        _validBankPayment,
        afterUpload: _submittedPayment,
      );
      final app = await _pumpFlow(tester, repo);
      app.router.push('/jobs/42/payment');
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('upload_receipt_button')));
      await tester.pumpAndSettle();

      expect(repo.uploads, ['receipt.jpg']);
      expect(find.byKey(const Key('payment_status_screen')), findsOneWidget);
      expect(app.observer.statusOpens, 1);
    });

    testWidgets(
      'Upload again opens the payment screen, not the screen behind',
      (tester) async {
        final app = await _pumpFlow(tester, _PaymentFixture(_rejectedPayment));
        app.router.push('/jobs/42/payment/status');
        await tester.pumpAndSettle();

        await tester.tap(find.text('Upload again'));
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('payment_screen')), findsOneWidget);
        expect(find.text('START'), findsNothing);
      },
    );
  });
}

/// Records every time the status route lands on the navigator.
class _StatusObserver extends NavigatorObserver {
  int statusOpens = 0;

  void _record(Route<dynamic>? route) {
    if (route?.settings.name == '/jobs/:id/payment/status') statusOpens++;
  }

  @override
  void didPush(Route<dynamic> route, Route<dynamic>? previousRoute) =>
      _record(route);

  @override
  void didReplace({Route<dynamic>? newRoute, Route<dynamic>? oldRoute}) =>
      _record(newRoute);
}

Future<({GoRouter router, _StatusObserver observer})> _pumpFlow(
  WidgetTester tester,
  _PaymentFixture repo,
) async {
  final observer = _StatusObserver();
  final router = GoRouter(
    observers: [observer],
    routes: [
      GoRoute(path: '/', builder: (_, _) => const Text('START')),
      GoRoute(
        path: '/jobs/:id/payment',
        builder: (_, state) => ThScope(
          child: HoPaymentScreen(
            jobId: state.pathParameters['id']!,
            pickReceipt: () async => 'receipt.jpg',
          ),
        ),
      ),
      GoRoute(
        path: '/jobs/:id/payment/status',
        builder: (_, state) => ThScope(
          child: HoPaymentStatusScreen(jobId: state.pathParameters['id']!),
        ),
      ),
    ],
  );
  addTearDown(router.dispose);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        paymentsRepositoryProvider.overrideWithValue(repo),
        paymentJobProvider('42').overrideWith((ref) async => null),
      ],
      child: MaterialApp.router(routerConfig: router),
    ),
  );
  await tester.pumpAndSettle();
  return (router: router, observer: observer);
}

final _unavailableBankPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'AwaitingPayment',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Pending',
  'bankDetails': {'accountName': 'Not configured', 'accountNumber': '0000000'},
  'dueAtUtc': '2099-01-01T00:00:00Z',
  'createdAtUtc': '2026-01-01T00:00:00Z',
  'canUploadReceipt': true,
});

final _validBankPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'AwaitingPayment',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Pending',
  'bankDetails': {
    'accountName': 'Fixo Ltd Client Funds',
    'accountNumber': '12-3456-7890123-00',
  },
  'dueAtUtc': '2099-01-01T00:00:00Z',
  'createdAtUtc': '2026-01-01T00:00:00Z',
  'canUploadReceipt': true,
});

final _submittedPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'PaymentReview',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Submitted',
  'canUploadReceipt': false,
});

final _verifiedPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'Completed',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Verified',
  'canUploadReceipt': false,
});

final _rejectedPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'AwaitingPayment',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Rejected',
  'rejectReason': 'Account number is not visible on the receipt.',
  'canUploadReceipt': true,
});

final _expiredPayment = PaymentStatus.fromJson({
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': 'Expired',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Expired',
  'canUploadReceipt': false,
});

class _PaymentFixture extends PaymentsRepository {
  _PaymentFixture(this.payment, {this.afterUpload})
    : super(Dio(), const FlutterSecureStorage());

  PaymentStatus payment;

  /// What the server holds once a receipt is in.
  final PaymentStatus? afterUpload;
  final List<String> uploads = [];

  @override
  Future<PaymentStatus> getPayment(String jobId) async => payment;

  @override
  Future<PaymentStatus> uploadReceipt(String jobId, String filePath) async {
    uploads.add(filePath);
    return payment = afterUpload!;
  }
}

Map<String, dynamic> _expiredJson({required bool canUpload}) => {
  'paymentId': 1,
  'jobId': 42,
  'jobTitle': 'Leaking kitchen tap',
  'jobStatus': canUpload ? 'AwaitingPayment' : 'Expired',
  'amount': '171.00',
  'currency': 'NZD',
  'method': 'BankTransfer',
  'provider': 'Manual',
  'reference': 'FX-42',
  'status': 'Expired',
  'bankDetails': {
    'accountName': 'Fixo Ltd Client Funds',
    'accountNumber': '12-3456-7890123-00',
  },
  'dueAtUtc': '2026-01-01T00:00:00Z',
  'createdAtUtc': '2025-12-30T00:00:00Z',
  'canUploadReceipt': canUpload,
};

final _overduePayment = PaymentStatus.fromJson(_expiredJson(canUpload: true));
final _closedPayment = PaymentStatus.fromJson(_expiredJson(canUpload: false));
