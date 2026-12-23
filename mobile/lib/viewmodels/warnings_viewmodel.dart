import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/warning.dart';
import '../repositories/warnings_repository.dart';
import 'auth_viewmodel.dart';

final warningsRepositoryProvider = Provider<WarningsRepository>(
  (ref) => WarningsRepository(
    ref.watch(dioProvider),
    ref.watch(secureStorageProvider),
  ),
);

/// P14 (M7.6): the signed-in tradie's warnings.
final trWarningsProvider = FutureProvider.autoDispose<List<UserWarning>>(
  (ref) => ref.watch(warningsRepositoryProvider).list(),
);
