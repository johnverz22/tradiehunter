import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'auth_viewmodel.dart';

/// `GET /api/config/locale` — locale + brand config from the backend.
/// Returns `{ locale: LocaleOptions, commissionPercent, brand: { appName, supportEmail, ... } }`.
/// No auth required. Falls back to `null` so callers can keep their own
/// defaults rather than hardcoding NZD / brand name.
final localeConfigProvider = FutureProvider<Map<String, dynamic>?>((ref) async {
  try {
    final dio = ref.watch(dioProvider);
    final res = await dio.get('/api/config/locale');
    return (res.data as Map).cast<String, dynamic>();
  } on DioException {
    return null;
  } catch (_) {
    return null;
  }
});

/// Currency symbol from locale config, defaulting to `$`.
String currencySymbolOf(Map<String, dynamic>? locale) =>
    (locale?['currencySymbol'] as String?)?.trim().isNotEmpty == true
    ? locale!['currencySymbol'] as String
    : '\$';

/// Human region label, e.g. "New Zealand (NZD)". Never "$ NZD". The country
/// name is shown only when the backend supplies a known country code;
/// otherwise just the currency code is honest.
String regionLabel(Map<String, dynamic>? config) {
  final locale = (config?['locale'] as Map?)?.cast<String, dynamic>() ?? config;
  final code = (locale?['defaultCurrency'] as String?)?.trim();
  final currency = code == null || code.isEmpty ? 'NZD' : code;
  const countries = {'NZ': 'New Zealand', 'AU': 'Australia'};
  final country =
      countries[(locale?['legalEntityCountry'] as String?)?.toUpperCase()];
  return country == null ? currency : '$country ($currency)';
}

/// A URL from GET /api/config/locale, or null when the backend supplies none.
String? localeConfigUrl(Map<String, dynamic>? config, String key) {
  final value = (config?['locale'] as Map?)?[key] ?? config?[key];
  return value is String && value.trim().isNotEmpty ? value : null;
}
