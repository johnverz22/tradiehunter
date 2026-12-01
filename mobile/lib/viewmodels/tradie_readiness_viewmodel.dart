import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/tradie_readiness.dart';
import 'profile_viewmodel.dart';

/// The signed-in tradie's setup state (13b S1/S2). Auto-disposed so each
/// visit to the checklist re-reads it; screens `ref.invalidate` it after an
/// edit.
final tradieReadinessProvider = FutureProvider.autoDispose<TradieReadiness>(
  (ref) => ref.watch(profileRepositoryProvider).getReadiness(),
);
