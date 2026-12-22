import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/verification_config.dart';
import 'auth_viewmodel.dart';

/// `GET /api/config/verification`, read on app start and again after each
/// sign-in. Null when signed out or unavailable.
final verificationConfigProvider = FutureProvider<VerificationConfig?>((
  ref,
) async {
  ref.watch(signInCountProvider);
  try {
    // The endpoint needs a session; calling it signed out would make the auth
    // interceptor report an expired session.
    final token = await ref.watch(secureStorageProvider).read(key: 'jwt_token');
    if (token == null) return null;
    final res = await ref.watch(dioProvider).get('/api/config/verification');
    return VerificationConfig.fromJson(
      (res.data as Map).cast<String, dynamic>(),
    );
  } catch (_) {
    return null;
  }
});
