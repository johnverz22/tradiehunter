import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../models/address.dart';
import '../network/api_error.dart';
import '../services/session_storage.dart';
import '../utils/log.dart';
import 'profile_repository.dart';

class AddressRepository {
  final Dio _dio;
  final FlutterSecureStorage _storage;

  AddressRepository(this._dio, this._storage);

  Future<AddressSearchResult> search(String query) async {
    final token = await _storage.read(key: 'jwt_token');
    if (token == null) throw const ProfileApiException('Please sign in again.');
    try {
      final response = await _dio.get(
        '/api/addresses/search',
        queryParameters: {'query': query},
      );
      return AddressSearchResult.fromJson(
        response.data as Map<String, dynamic>,
      );
    } on DioException catch (error) {
      throw ProfileApiException(
        error.response?.statusCode == 503
            ? 'Address search is temporarily unavailable. Please try again.'
            : friendlyDioError(error, tag: 'Address'),
      );
    } on FormatException {
      throw const ProfileApiException(
        'Could not read address results. Please try again.',
      );
    } on TypeError {
      throw const ProfileApiException(
        'Could not read address results. Please try again.',
      );
    }
  }

  /// Persists [address] to local storage so it can be pre-filled on the next
  /// visit to the Post a Job screen.
  Future<void> cacheAddress(AddressCandidate address) async {
    try {
      await _storage.write(
        key: addressKey,
        value: jsonEncode(address.toJson()),
      );
    } catch (e) {
      logDebug('Address cache failed: $e');
    }
  }

  /// Returns the last address the user confirmed, or `null` if nothing is
  /// cached or the stored value cannot be parsed.
  Future<AddressCandidate?> loadCachedAddress() async {
    try {
      final raw = await readMigrated(_storage, addressKey);
      if (raw == null) return null;
      return AddressCandidate.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } catch (_) {
      return null;
    }
  }
}
