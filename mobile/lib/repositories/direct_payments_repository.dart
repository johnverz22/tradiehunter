import 'package:dio/dio.dart';

import '../models/direct_payment.dart';
import '../network/api_error.dart';

/// P13 (SPECS §15): Direct payment and fee statement calls.
///
/// The server owns every rule (who may pay, what is left to pay, which
/// receipts were already seen). This repository moves the data and turns
/// failures into copy a screen can show. The Dio instance already attaches
/// the session token.
class DirectPaymentsRepository {
  DirectPaymentsRepository(this._dio);

  final Dio _dio;

  // ── Job receipts ─────────────────────────────────────────────────────────

  /// `GET /api/jobs/{id}/direct-payment`.
  Future<DirectPaymentSummary> getSummary(String jobId) =>
      _summary(() => _dio.get('/api/jobs/$jobId/direct-payment'));

  /// `POST /api/jobs/{id}/direct-receipts` (multipart: amount, receipt).
  Future<DirectPaymentSummary> submitReceipt(
    String jobId, {
    required String amount,
    required String filePath,
  }) async => _summary(
    () async => _dio.post(
      '/api/jobs/$jobId/direct-receipts',
      data: FormData.fromMap({
        'amount': amount,
        'receipt': await MultipartFile.fromFile(filePath),
      }),
    ),
  );

  /// `POST /api/jobs/{id}/direct-receipts/{rid}/confirm` (assigned tradie).
  Future<DirectPaymentSummary> confirmReceipt(String jobId, int receiptId) =>
      _summary(
        () => _dio.post('/api/jobs/$jobId/direct-receipts/$receiptId/confirm'),
      );

  /// `POST /api/jobs/{id}/direct-receipts/{rid}/reject` (assigned tradie).
  Future<DirectPaymentSummary> rejectReceipt(
    String jobId,
    int receiptId, {
    required String reason,
  }) => _summary(
    () => _dio.post(
      '/api/jobs/$jobId/direct-receipts/$receiptId/reject',
      data: {'reason': reason},
    ),
  );

  /// `POST /api/jobs/{id}/direct-payment/escalate` (either party).
  Future<DirectPaymentSummary> escalate(String jobId, {String? note}) =>
      _summary(
        () => _dio.post(
          '/api/jobs/$jobId/direct-payment/escalate',
          data: {if (note != null && note.trim().isNotEmpty) 'note': note},
        ),
      );

  // ── Tradie fees ──────────────────────────────────────────────────────────

  /// `GET /api/tradie/fees`.
  Future<TradieFees> getFees() async {
    final data = await _call(() => _dio.get('/api/tradie/fees'));
    final fees = TradieFees.tryFromJson(data);
    if (fees == null) throw const DirectPaymentException(_unavailable);
    return fees;
  }

  /// `GET /api/tradie/fees/statements/{id}`.
  Future<FeeStatementDetail> getStatement(int statementId) =>
      _statement(() => _dio.get('/api/tradie/fees/statements/$statementId'));

  /// `POST /api/tradie/fees/statements/{id}/receipts` (multipart).
  Future<FeeStatementDetail> submitFeeReceipt(
    int statementId, {
    required String amount,
    required String filePath,
  }) => _statement(
    () async => _dio.post(
      '/api/tradie/fees/statements/$statementId/receipts',
      data: FormData.fromMap({
        'amount': amount,
        'receipt': await MultipartFile.fromFile(filePath),
      }),
    ),
  );

  // ── plumbing ─────────────────────────────────────────────────────────────

  static const _unavailable = 'Payment details are unavailable right now.';

  Future<DirectPaymentSummary> _summary(
    Future<Response<dynamic>> Function() send,
  ) async {
    final data = await _call(send);
    final summary = DirectPaymentSummary.tryFromJson(data);
    if (summary == null) throw const DirectPaymentException(_unavailable);
    return summary;
  }

  Future<FeeStatementDetail> _statement(
    Future<Response<dynamic>> Function() send,
  ) async {
    final data = await _call(send);
    final detail = FeeStatementDetail.tryFromJson(data);
    if (detail == null) throw const DirectPaymentException(_unavailable);
    return detail;
  }

  Future<Map<String, dynamic>> _call(
    Future<Response<dynamic>> Function() send,
  ) async {
    try {
      final res = await send();
      final body = res.data;
      if (body is Map) return body.cast<String, dynamic>();
      throw const DirectPaymentException(_unavailable);
    } on DioException catch (e) {
      throw DirectPaymentException(
        friendlyDioError(
          e,
          tag: 'DirectPayment',
          statusOverrides: const {
            404: 'This job or statement is no longer available.',
          },
        ),
      );
    }
  }
}

/// A Direct payment or fee request the server refused, carrying copy that is
/// safe to show.
class DirectPaymentException implements Exception {
  const DirectPaymentException(this.message);
  final String message;

  @override
  String toString() => message;
}
