import 'dart:io' show Platform;

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:dio/dio.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../repositories/auth_repository.dart';
import '../repositories/profile_repository.dart';
import '../network/auth_interceptor.dart';
import '../router/app_router.dart';

// Re-export result types so screens only need one import.
export '../repositories/auth_repository.dart'
    show
        AuthOutcome,
        AuthSignedIn,
        AuthNeedsEmailVerification,
        GoogleLoginResult,
        GoogleLoginSuccess,
        GoogleLoginCancelled,
        GoogleLoginRequiresRegistration,
        GoogleLoginRequiresVerification;

// ─── Helpers ──────────────────────────────────────────────────────────────────

/// Returns the API base URL, rewriting localhost → 10.0.2.2 on Android
/// emulators so a single .env.json works everywhere.
///
/// Use this anywhere you need a raw URL string (e.g. SignalR hub connections).
/// Dio already applies the same rewrite internally via [dioProvider].
String resolveBaseUrl() {
  const configured = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://localhost:5000',
  );
  if (!kIsWeb && Platform.isAndroid) {
    return configured
        .replaceFirst('localhost', '10.0.2.2')
        .replaceFirst('127.0.0.1', '10.0.2.2');
  }
  return configured;
}

// ─── Providers ────────────────────────────────────────────────────────────────

final dioProvider = Provider<Dio>((ref) {
  // API_BASE_URL is injected via --dart-define-from-file=.env.json.
  // Use http://localhost:5000 in .env.json for all platforms:
  //   iOS Simulator  → localhost resolves to the Mac host directly.
  //   Android Emul.  → localhost is auto-rewritten to 10.0.2.2 below.
  //   Physical device → set API_BASE_URL to your LAN IP (e.g. http://192.168.1.x:5000).
  const configuredUrl = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://localhost:5000',
  );

  // Android emulator uses 10.0.2.2 as the loopback alias for the host machine.
  // Transparently rewrite so a single .env.json works for both simulators.
  final baseUrl = (!kIsWeb && Platform.isAndroid)
      ? configuredUrl
            .replaceFirst('localhost', '10.0.2.2')
            .replaceFirst('127.0.0.1', '10.0.2.2')
      : configuredUrl;

  debugPrint('[Dio] baseUrl: $baseUrl');

  final dio = Dio(
    BaseOptions(
      baseUrl: baseUrl,
      connectTimeout: const Duration(seconds: 30),
      receiveTimeout: const Duration(seconds: 30),
    ),
  );
  final storage = ref.watch(secureStorageProvider);
  dio.interceptors.add(AuthInterceptor(dio, storage, appRouter));
  return dio;
});

final secureStorageProvider = Provider<FlutterSecureStorage>((ref) {
  return const FlutterSecureStorage();
});

final authRepositoryProvider = Provider<AuthRepository>((ref) {
  final dio = ref.watch(dioProvider);
  final storage = ref.watch(secureStorageProvider);
  return AuthRepository(dio, storage);
});

/// Shared ProfileRepository provider (also used by ProfileViewModel).
/// Declared here so SplashScreen and auth screens can read role without
/// importing profile_viewmodel — avoids circular imports.
final sharedProfileRepositoryProvider = Provider<ProfileRepository>((ref) {
  final dio = ref.watch(dioProvider);
  final storage = ref.watch(secureStorageProvider);
  return ProfileRepository(dio, storage);
});

/// Fetches the current user's role from the API and returns the
/// destination route string: '/tradie' for role==1 (Tradie), '/home' otherwise.
/// UserRole enum: Homeowner=0, Tradie=1, Staff=2, Superadmin=3.
/// Mobile users are always Homeowner or Tradie; Staff/Superadmin log into the web admin.
/// Call this after every successful login / registration / splash check.
Future<String> getRoleRoute(ProfileRepository profileRepo) async {
  try {
    final profile = await profileRepo.getCurrentProfile();
    final role = profile['role'];
    if (role != 1) return '/home';
    return await _tradieDestination(profileRepo);
  } catch (e) {
    debugPrint(
      '[getRoleRoute] Could not fetch profile, defaulting to /home: $e',
    );
    return '/home';
  }
}

/// 13b S2: every tradie who is not yet set up lands on the setup checklist,
/// whatever the sign-up method. Waiting-for-review and live tradies go home.
/// A failed readiness read must never block sign-in, so it falls back to home.
Future<String> _tradieDestination(ProfileRepository profileRepo) async {
  try {
    final readiness = await profileRepo.getReadiness();
    return readiness.state.needsSetup ? '/tradie/setup' : '/tradie';
  } catch (e) {
    debugPrint('[getRoleRoute] Readiness unavailable, going to /tradie: $e');
    return '/tradie';
  }
}

// ─── State ────────────────────────────────────────────────────────────────────

class AuthState {
  final bool isLoading;
  final String? error;

  const AuthState({this.isLoading = false, this.error});

  AuthState copyWith({bool? isLoading, String? error}) =>
      AuthState(isLoading: isLoading ?? this.isLoading, error: error);
}

// ─── Notifier ─────────────────────────────────────────────────────────────────

class AuthNotifier extends StateNotifier<AuthState> {
  final AuthRepository _repository;

  final void Function()? _onSignedIn;

  AuthNotifier(this._repository, {void Function()? onSignedIn})
    : _onSignedIn = onSignedIn,
      super(const AuthState());

  /// P1-03: returns [AuthSignedIn] for a verified account, or
  /// [AuthNeedsEmailVerification] when the backend withholds the JWT until
  /// the emailed code is entered. Returns null on failure, with the reason
  /// in [AuthState.error].
  Future<AuthOutcome?> login(String email, String password) async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      final outcome = await _repository.login(email, password);
      if (outcome is AuthSignedIn) await _postLoginHook();
      state = state.copyWith(isLoading: false);
      return outcome;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return null;
    }
  }

  /// Returns a [GoogleLoginResult]:
  /// - [GoogleLoginSuccess]              → navigate to /home
  /// - [GoogleLoginRequiresRegistration] → navigate to /role-select?userId=...
  /// - [GoogleLoginRequiresVerification] → navigate to the OTP screen
  /// - [GoogleLoginCancelled]            → do nothing
  Future<GoogleLoginResult> loginWithGoogle() async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      final result = await _repository.loginWithGoogle();
      if (result is GoogleLoginSuccess) await _postLoginHook();
      state = state.copyWith(isLoading: false);
      return result;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return const GoogleLoginCancelled();
    }
  }

  /// P1-03: registration never signs the user in — the backend emails an OTP
  /// and returns no tokens, so this yields [AuthNeedsEmailVerification] on
  /// success and null on failure (reason in [AuthState.error]).
  Future<AuthOutcome?> register(
    String firstName,
    String lastName,
    String email,
    String password,
    int role,
  ) async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      final outcome = await _repository.register(
        firstName,
        lastName,
        email,
        password,
        role,
      );
      state = state.copyWith(isLoading: false);
      return outcome;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return null;
    }
  }

  /// P1-03: submit the emailed 6-digit code. On success the JWT is stored and
  /// the caller navigates to the role landing page.
  Future<bool> verifyEmail(String email, String code) async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      await _repository.verifyEmail(email, code);
      await _postLoginHook();
      state = state.copyWith(isLoading: false);
      return true;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return false;
    }
  }

  /// P1-03: request a fresh code. Throws are caught into [AuthState.error] —
  /// a 429 cooldown response leaves the countdown running and shows the
  /// server's "please wait" message instead.
  Future<bool> resendOtp(String email) async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      await _repository.resendOtp(email);
      state = state.copyWith(isLoading: false);
      return true;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return false;
    }
  }

  /// Called from RoleSelectScreen. Sends role + P9-02 registration token to
  /// backend, stores JWT.
  Future<bool> completeRegistration(
    String userId,
    String registrationToken,
    int role,
  ) async {
    state = state.copyWith(isLoading: true, error: null);
    try {
      await _repository.completeRegistration(userId, registrationToken, role);
      await _postLoginHook();
      state = state.copyWith(isLoading: false);
      return true;
    } catch (e) {
      state = state.copyWith(isLoading: false, error: _stripException(e));
      return false;
    }
  }

  void clearError() => state = state.copyWith(error: null);

  Future<void> logout() async {
    await _repository.logout();
  }

  Future<void> _postLoginHook() async {
    _onSignedIn?.call();
    const disablePush = bool.fromEnvironment(
      'FIXO_DISABLE_PUSH',
      defaultValue: false,
    );
    if (disablePush) return;
    try {
      // register() triggers FCM registration and emits the token via onRegistered.
      // The onRegistered listener wired in ThApp._wireFcmListeners() will push
      // the token to the backend, so we only need to trigger registration here.
      await FirebaseMessaging.instance.register();
    } catch (e) {
      debugPrint('[AuthNotifier] Post-login FCM registration failed: $e');
    }
  }

  /// Strips the "Exception: " prefix that Dart adds when calling toString()
  /// on an [Exception], so the UI shows just the human-readable message.
  String _stripException(Object e) {
    final raw = e.toString();
    const prefix = 'Exception: ';
    return raw.startsWith(prefix) ? raw.substring(prefix.length) : raw;
  }
}

final authViewModelProvider = StateNotifierProvider<AuthNotifier, AuthState>((
  ref,
) {
  return AuthNotifier(
    ref.watch(authRepositoryProvider),
    onSignedIn: () => ref.read(signInCountProvider.notifier).state++,
  );
});

/// Goes up on every successful sign-in, so per-session reads can refetch.
final signInCountProvider = StateProvider<int>((ref) => 0);
