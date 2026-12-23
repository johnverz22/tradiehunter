import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../models/warning.dart';
import '../network/api_error.dart';
import 'profile_repository.dart';

/// The server's limits for dispute attachments (same as job dispute evidence).
const kMaxWarningFiles = 5;
const kMaxWarningFileBytes = 10 * 1024 * 1024;

const _types = {
  'jpg': 'image/jpeg',
  'jpeg': 'image/jpeg',
  'png': 'image/png',
  'heic': 'image/heic',
  'pdf': 'application/pdf',
};

/// Extensions the file picker offers.
final kWarningFileExtensions = _types.keys.toList(growable: false);

class WarningsRepository {
  WarningsRepository(this._dio, this._storage);

  final Dio _dio;
  final FlutterSecureStorage _storage;

  Future<Options> _auth() async {
    final token = await _storage.read(key: 'jwt_token');
    if (token == null) {
      throw const ProfileApiException('Please sign in again.');
    }
    return Options(headers: {'Authorization': 'Bearer $token'});
  }

  Future<List<UserWarning>> list() async {
    final options = await _auth();
    try {
      final res = await _dio.get('/api/tradie/warnings', options: options);
      return [
        for (final row in res.data as List)
          UserWarning.fromJson(row as Map<String, dynamic>),
      ];
    } on DioException catch (e) {
      throw ProfileApiException(friendlyDioError(e, tag: 'Warnings'));
    }
  }

  Future<void> dispute(int id, String text, List<String> paths) async {
    final options = await _auth();
    final files = <MultipartFile>[];
    for (final path in paths) {
      final name = path.split(Platform.pathSeparator).last;
      final type = _types[name.split('.').last.toLowerCase()];
      if (type == null || await File(path).length() > kMaxWarningFileBytes) {
        throw const ProfileApiException(
          'Each file must be a JPEG, PNG, HEIC or PDF up to 10 MB.',
        );
      }
      files.add(
        await MultipartFile.fromFile(
          path,
          filename: name,
          contentType: DioMediaType.parse(type),
        ),
      );
    }
    try {
      await _dio.post(
        '/api/tradie/warnings/$id/dispute',
        data: FormData.fromMap({'text': text, 'files': files}),
        options: options,
      );
    } on DioException catch (e) {
      throw ProfileApiException(friendlyDioError(e, tag: 'Warnings'));
    }
  }
}
