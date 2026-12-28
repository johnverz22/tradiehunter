// The one status-to-progress mapping for both roles. Web mirrors it in
// web/src/utils/jobProgress.ts: change them together.
import '../../models/marketplace.dart';

/// Segmented progress for a job, or null when the status has no progress
/// (cancelled / expired / disputed / unknown).
///
/// The highlighted segment is the step the job is on: `done` counts the steps
/// before it. A completed job has every step done.
///
/// v2: Requested, Booked, In progress, Review & approve, Pay, Completed.
/// v1: Requested, Booked, In progress, Done.
({int steps, int done, bool current})? thJobProgress(Job job) {
  final v2 = job.usesV2Flow;
  final steps = v2 ? 6 : 4;
  if (job.status == 'Completed') {
    return (steps: steps, done: steps, current: false);
  }
  final step = switch (job.status) {
    'Requested' || 'Matching' => 0,
    'Booked' => 1,
    'InProgress' => 2,
    'AwaitingConfirmation' => v2 ? 3 : 2,
    'AwaitingPayment' || 'PaymentReview' => v2 ? 4 : 0,
    _ => null,
  };
  if (step == null) return null;
  return (steps: steps, done: step, current: true);
}
