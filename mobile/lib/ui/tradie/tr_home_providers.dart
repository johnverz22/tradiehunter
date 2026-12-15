// Read-only data for the extra blocks on the tradie home (`tr_home`):
// recent completed jobs, related job postings and latest messages. Services
// offered come from the existing `trProfileRatesProvider`
// (tr_profile_summary.dart).
//
// All are best-effort: a failure hides its block instead of breaking the
// screen, so the home never shows an error for secondary content.
library;

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../models/marketplace.dart';
import '../../viewmodels/jobs_viewmodel.dart';

/// How many recent jobs / related postings the home previews.
const int kTrHomePreviewCount = 3;

/// `GET /api/jobs?status=Completed&sort=recent&pageSize=3`.
final trHomeRecentJobsProvider = FutureProvider.autoDispose<List<Job>>(
  (ref) => ref
      .watch(jobsRepositoryProvider)
      .getRecentCompletedJobs(limit: kTrHomePreviewCount),
);

/// `GET /api/tradie/available-jobs?pageSize=3`. The server already filters by
/// the tradie's offered services, radius and licence, so every row is related.
final trHomeRelatedJobsProvider =
    FutureProvider.autoDispose<List<AvailableJob>>(
      (ref) => ref
          .watch(jobsRepositoryProvider)
          .getAvailableJobs(pageSize: kTrHomePreviewCount),
    );

/// The newest conversations that have a message, latest first.
final trHomeMessagesProvider =
    FutureProvider.autoDispose<List<ConversationSummary>>((ref) async {
      final all = await ref.watch(chatRepositoryProvider).getConversations();
      final epoch = DateTime.utc(1970);
      final withMessage =
          all.where((c) => (c.lastMessage ?? '').isNotEmpty).toList()..sort(
            (a, b) => (b.lastMessageAtUtc ?? epoch).compareTo(
              a.lastMessageAtUtc ?? epoch,
            ),
          );
      return withMessage.take(kTrHomePreviewCount).toList();
    });
