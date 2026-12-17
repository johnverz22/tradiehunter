import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../models/payment_mode_config.dart';
import 'auth_viewmodel.dart';

/// `GET /api/config/payments`, read on app start and again after each sign-in.
/// Null when signed out or unavailable.
final paymentConfigProvider = FutureProvider<PaymentModeConfig?>((ref) async {
  ref.watch(signInCountProvider);
  try {
    // The endpoint needs a session; calling it signed out would make the auth
    // interceptor report an expired session.
    final token = await ref.watch(secureStorageProvider).read(key: 'jwt_token');
    if (token == null) return null;
    final res = await ref.watch(dioProvider).get('/api/config/payments');
    return PaymentModeConfig.fromJson(
      (res.data as Map).cast<String, dynamic>(),
    );
  } catch (_) {
    return null;
  }
});
