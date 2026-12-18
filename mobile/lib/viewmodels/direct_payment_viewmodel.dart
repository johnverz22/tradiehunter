import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/direct_payment.dart';
import '../repositories/direct_payments_repository.dart';
import 'auth_viewmodel.dart' show dioProvider;

final directPaymentsRepositoryProvider = Provider<DirectPaymentsRepository>(
  (ref) => DirectPaymentsRepository(ref.watch(dioProvider)),
);

/// State of one Direct job's receipts, for either party.
class DirectPaymentState {
  const DirectPaymentState({
    this.isLoading = false,
    this.isBusy = false,
    this.summary,
    this.error,
  });

  final bool isLoading;

  /// A receipt action (upload, confirm, reject, escalate) is in flight.
  final bool isBusy;
  final DirectPaymentSummary? summary;
  final String? error;

  DirectPaymentState copyWith({
    bool? isLoading,
    bool? isBusy,
    DirectPaymentSummary? summary,
    String? error,
    bool clearError = false,
  }) => DirectPaymentState(
    isLoading: isLoading ?? this.isLoading,
    isBusy: isBusy ?? this.isBusy,
    summary: summary ?? this.summary,
    error: clearError ? null : (error ?? this.error),
  );
}

/// Drives the receipt flow for one Direct job. Every action replaces the
/// summary with the server's reply: the app never guesses what a receipt
/// becomes.
class DirectPaymentNotifier extends StateNotifier<DirectPaymentState> {
  DirectPaymentNotifier(this._repo, this.jobId)
    : super(const DirectPaymentState());

  final DirectPaymentsRepository _repo;
  final String jobId;

  Future<void> load() async {
    state = state.copyWith(isLoading: true, clearError: true);
    try {
      final summary = await _repo.getSummary(jobId);
      state = state.copyWith(isLoading: false, summary: summary);
    } on DirectPaymentException catch (e) {
      state = state.copyWith(isLoading: false, error: e.message);
    }
  }

  /// Returns true when the server accepted the action.
  Future<bool> _act(Future<DirectPaymentSummary> Function() action) async {
    state = state.copyWith(isBusy: true, clearError: true);
    try {
      final summary = await action();
      state = state.copyWith(isBusy: false, summary: summary);
      return true;
    } on DirectPaymentException catch (e) {
      state = state.copyWith(isBusy: false, error: e.message);
      return false;
    }
  }

  Future<bool> submitReceipt({
    required String amount,
    required String filePath,
  }) => _act(
    () => _repo.submitReceipt(jobId, amount: amount, filePath: filePath),
  );

  Future<bool> confirm(int receiptId) =>
      _act(() => _repo.confirmReceipt(jobId, receiptId));

  Future<bool> reject(int receiptId, String reason) =>
      _act(() => _repo.rejectReceipt(jobId, receiptId, reason: reason));

  Future<bool> escalate({String? note}) =>
      _act(() => _repo.escalate(jobId, note: note));
}

final directPaymentProvider =
    StateNotifierProvider.family<
      DirectPaymentNotifier,
      DirectPaymentState,
      String
    >(
      (ref, jobId) => DirectPaymentNotifier(
        ref.watch(directPaymentsRepositoryProvider),
        jobId,
      ),
    );

/// `GET /api/tradie/fees`. Invalidate after a receipt is uploaded.
final tradieFeesProvider = FutureProvider.autoDispose<TradieFees>(
  (ref) => ref.watch(directPaymentsRepositoryProvider).getFees(),
);

/// One statement with its jobs and receipts.
final feeStatementProvider = FutureProvider.autoDispose
    .family<FeeStatementDetail, int>(
      (ref, id) => ref.watch(directPaymentsRepositoryProvider).getStatement(id),
    );
