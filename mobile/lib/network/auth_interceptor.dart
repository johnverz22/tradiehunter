import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:go_router/go_router.dart';

import '../services/session_storage.dart';
import '../ui/feedback/th_notice.dart';

class AuthInterceptor extends Interceptor {
  final Dio dio;
  final FlutterSecureStorage storage;
  final GoRouter router;
  bool _isRefreshing = false;

  // Requests that arrived while a refresh was in-flight are queued here.
  // Each entry holds the pending handler; on success they are completed with
  // the new token, on failure they are rejected so the caller gets the error.
  final _pendingQueue =
      <
        ({
          RequestInterceptorHandler? reqHandler,
          ErrorInterceptorHandler? errHandler,
          RequestOptions options,
        })
      >[];

  AuthInterceptor(this.dio, this.storage, this.router);

  @override
  void onRequest(
    RequestOptions options,
    RequestInterceptorHandler handler,
  ) async {
    final token = await storage.read(key: 'jwt_token');
    if (token != null) {
      options.headers['Authorization'] = 'Bearer $token';
    }
    return handler.next(options);
  }

  @override
  void onError(DioException err, ErrorInterceptorHandler handler) async {
    if (err.response?.statusCode != 401) {
      return handler.next(err);
    }

    // A 401 from an unauthenticated auth endpoint (wrong password, bad OTP,
    // rejected Google token) is a credential error, not an expired session.
    // Pass it to the caller, which shows its own inline message; do not try
    // to refresh, toast "Session expired" or bounce back to /auth.
    if (_isCredentialEndpoint(err.requestOptions.path)) {
      return handler.next(err);
    }

    final isRefreshEndpoint = err.requestOptions.path.contains('/auth/refresh');

    // P9-06: A 401 from the refresh endpoint means the token is invalid/
    // expired/revoked. Clear credentials and show a user-visible error.
    if (isRefreshEndpoint) {
      await _signOutAndRedirect(
        message: 'Session expired — please sign in again.',
      );
      return handler.reject(err); // propagate so queued requests get rejected
    }

    // Already retried — avoid an infinite loop.
    if (err.requestOptions.extra['auth_retried'] == true) {
      await _signOutAndRedirect();
      return handler.reject(err);
    }

    // While a refresh is already in-flight, queue the failing request.
    if (_isRefreshing) {
      _pendingQueue.add((
        reqHandler: null,
        errHandler: handler,
        options: err.requestOptions,
      ));
      return; // do NOT call handler.next/reject yet
    }

    _isRefreshing = true;
    try {
      final refreshToken = await storage.read(key: 'refresh_token');
      if (refreshToken == null) {
        for (final pending in _pendingQueue) {
          pending.errHandler?.reject(err);
        }
        _pendingQueue.clear();
        await _signOutAndRedirect(
          message: 'Session expired — please sign in again.',
        );
        return handler.reject(err);
      }

      final Response<dynamic> response;
      try {
        response = await Dio()
            .post(
              '${dio.options.baseUrl}/api/auth/refresh',
              data: {'refreshToken': refreshToken},
            )
            .timeout(const Duration(seconds: 10));
      } catch (e) {
        for (final pending in _pendingQueue) {
          final dioErr = e is DioException
              ? e
              : DioException(requestOptions: pending.options, error: e);
          pending.errHandler?.reject(dioErr);
        }
        _pendingQueue.clear();

        final status = e is DioException ? e.response?.statusCode : null;
        if (status == 401 || status == 403) {
          await _signOutAndRedirect(
            message: 'Session expired — please sign in again.',
          );
        }
        return handler.reject(e is DioException ? e : err);
      }

      final newToken = response.data['token'] as String?;
      final newRefreshToken = response.data['refreshToken'] as String?;

      if (newToken == null || newToken.isEmpty) {
        for (final pending in _pendingQueue) {
          pending.errHandler?.reject(err);
        }
        _pendingQueue.clear();
        return handler.reject(err);
      }

      await storage.write(key: 'jwt_token', value: newToken);
      if (newRefreshToken != null && newRefreshToken.isNotEmpty) {
        await storage.write(key: 'refresh_token', value: newRefreshToken);
      }

      // P9-06: Drain the queue — reject each pending request with the error,
      // not silently drop it, so callers get a proper error and can react.
      for (final pending in _pendingQueue) {
        pending.options.headers['Authorization'] = 'Bearer $newToken';
        pending.options.extra['auth_retried'] = true;
        dio
            .fetch(pending.options)
            .then((r) => pending.errHandler?.resolve(r))
            .catchError(
              (e) => pending.errHandler?.reject(
                e is DioException
                    ? e
                    : DioException(requestOptions: pending.options),
              ),
            );
      }
      _pendingQueue.clear();

      // Retry the original request.
      err.requestOptions.headers['Authorization'] = 'Bearer $newToken';
      err.requestOptions.extra['auth_retried'] = true;
      final retryResponse = await dio.fetch(err.requestOptions);
      return handler.resolve(retryResponse);
    } on DioException catch (e) {
      return handler.reject(e);
    } catch (_) {
      return handler.reject(err);
    } finally {
      _isRefreshing = false;
    }
  }

  static const _credentialPaths = [
    '/auth/login',
    '/auth/register',
    '/auth/google',
    '/auth/verify-email',
    '/auth/resend-otp',
  ];

  static bool _isCredentialEndpoint(String path) =>
      _credentialPaths.any(path.contains);

  /// Clears the session's stored data and navigates to the login screen.
  /// Optionally shows a snackbar [message] via the root scaffold messenger.
  Future<void> _signOutAndRedirect({String? message}) async {
    await clearSessionData(storage);
    if (message != null) {
      // Use a post-frame callback so we don't trigger notice display during a build.
      WidgetsBinding.instance.addPostFrameCallback((_) {
        final context = router.routerDelegate.navigatorKey.currentContext;
        if (context != null && context.mounted) {
          THNotice.error(context, message);
        }
      });
    }
    router.go('/auth');
  }
}
