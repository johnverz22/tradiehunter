import 'dart:async';

import 'package:flutter/foundation.dart'
    show kIsWeb, defaultTargetPlatform, TargetPlatform;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart' show SystemUiOverlayStyle;
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:google_sign_in/google_sign_in.dart';

import 'firebase_options.dart';
import 'services/local_notifications.dart';
import 'services/session_storage.dart';
import 'ui/feedback/th_notice.dart';
import 'ui/shared/incoming_offer_host.dart';
import 'router/app_router.dart';
import 'router/notification_route.dart';
import 'ui/design/th_tokens.dart' show THDurations, THTheme;
import 'viewmodels/auth_viewmodel.dart'; // authRepositoryProvider
import 'ui/shared/notification_center.dart'; // notificationCenterProvider (H20)
import 'viewmodels/incoming_offer_coordinator.dart';
import 'viewmodels/payment_config_viewmodel.dart';
import 'viewmodels/jobs_viewmodel.dart'; // jobsViewModelProvider, quotesProvider
import 'viewmodels/locale_viewmodel.dart'; // localeConfigProvider
import 'viewmodels/profile_viewmodel.dart'; // profileViewModelProvider
import 'viewmodels/theme_mode_viewmodel.dart'; // themeModeProvider
import 'viewmodels/verification_config_viewmodel.dart';
import 'utils/log.dart';

// ─── FCM background handler ─────────────────────────────────────────────────
// Must be a top-level function — it runs in a separate Dart isolate when the
// app is backgrounded or terminated. Keep it lightweight.
@pragma('vm:entry-point')
Future<void> _firebaseMessagingBackgroundHandler(RemoteMessage message) async {
  // Firebase must be re-initialised in the background isolate.
  await Firebase.initializeApp(options: DefaultFirebaseOptions.currentPlatform);
  logDebug('FCM background message: ${message.messageId}');
  // The OS notification tray handles display.
  // Any local-state updates (badge counts, etc.) can be done here.
}

// ─── Entry point ────────────────────────────────────────────────────────────
void main() async {
  WidgetsFlutterBinding.ensureInitialized();

  // A release build without an https API_BASE_URL stops here, not at first use.
  resolveBaseUrl();

  // Before anything reads a token.
  await clearStorageAfterReinstall(appSecureStorage);

  try {
    await Firebase.initializeApp(
      options: DefaultFirebaseOptions.currentPlatform,
    );
  } on FirebaseException catch (e) {
    // Integration tests re-invoke main() per test — the app is already there.
    if (e.code != 'duplicate-app') rethrow;
  }

  // Register the background handler before runApp so it's in place
  // even if the app was launched from a terminated state by a notification.
  FirebaseMessaging.onBackgroundMessage(_firebaseMessagingBackgroundHandler);

  // google_sign_in 7.x requires exactly one initialize() call before any
  // authenticate() / signOut() calls. serverClientId must match the backend's
  // Authentication:Google:ClientId and the value in mobile/.env.json.
  //
  // On iOS/macOS the native SDK must use the platform client ID from
  // GoogleService-Info.plist, so we pass no clientId there (a runtime clientId
  // would override the plist). The web client is only the ID-token audience.
  const webClientId = String.fromEnvironment('GOOGLE_CLIENT_ID');
  final usePlistClientId =
      !kIsWeb &&
      (defaultTargetPlatform == TargetPlatform.iOS ||
          defaultTargetPlatform == TargetPlatform.macOS);
  try {
    await GoogleSignIn.instance
        .initialize(
          clientId: usePlistClientId || webClientId.isEmpty
              ? null
              : webClientId,
          serverClientId: webClientId.isEmpty ? null : webClientId,
        )
        .timeout(const Duration(seconds: 5));
  } catch (_) {
    // Already initialized (main() re-run by tests/hot restart) or the plugin
    // hung — either way, don't hold runApp hostage for it.
  }

  // Request notification permission (required on iOS; Android 13+ also needs it).
  // Fire-and-forget: awaiting would hold runApp behind the system prompt —
  // nobody answers it in integration tests, so the app would never start.
  // FIXO_DISABLE_PUSH skips it entirely (screenshot/test runs) — the
  // unanswered prompt still photobombs simctl captures.
  if (!const bool.fromEnvironment('FIXO_DISABLE_PUSH')) {
    unawaited(_requestNotificationPermission());
    // Channels + tap handling for OS notifications shown while foregrounded.
    unawaited(
      LocalNotifications.instance
          .init(onTap: (data) => appRouter.go(routeForMessage(data)))
          .catchError((Object e) => logDebug('Local notifications init: $e')),
    );
  }

  // Check if the app was launched by tapping a notification (terminated state).
  // We store it and route after the widget tree is ready.
  final initialMessage = await FirebaseMessaging.instance
      .getInitialMessage()
      .timeout(const Duration(seconds: 3), onTimeout: () => null);

  runApp(ProviderScope(child: ThApp(initialMessage: initialMessage)));
}

// ─── Permission request ──────────────────────────────────────────────────────
Future<void> _requestNotificationPermission() async {
  final settings = await FirebaseMessaging.instance.requestPermission(
    alert: true,
    badge: true,
    sound: true,
  );
  logDebug('FCM permission: ${settings.authorizationStatus}');
}

// ─── Root widget ─────────────────────────────────────────────────────────────
class ThApp extends ConsumerStatefulWidget {
  final RemoteMessage? initialMessage;

  const ThApp({super.key, this.initialMessage});

  @override
  ConsumerState<ThApp> createState() => _ThAppState();
}

class _ThAppState extends ConsumerState<ThApp> {
  @override
  void initState() {
    super.initState();
    _wireFcmListeners();
    unawaited(_registerCurrentToken());

    // Route from the launch notification once the first frame is rendered.
    final launchMessage = widget.initialMessage;
    if (launchMessage != null) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        _recordNotification(launchMessage);
        _applyDataSideEffects(launchMessage);
        _routeFromMessage(launchMessage);
      });
    }
  }

  // Kick FCM registration on every launch: onRegistered only fires when
  // register() runs (post-login) or the FID rotates, and logout wipes backend
  // tokens — so an already logged-in session would otherwise never
  // re-register and pushes would silently stop. onRegistered delivers the
  // Firebase Installation ID the backend sends to (Message.Fid direct-send).
  Future<void> _registerCurrentToken() async {
    try {
      await FirebaseMessaging.instance.register().timeout(
        const Duration(seconds: 10),
      );
    } catch (e) {
      logDebug('FCM registration on launch failed: $e');
    }
  }

  void _wireFcmListeners() {
    // FID registration/rotation — register() (launch + post-login) and FCM
    // itself emit the installation id here. Always sync it to the backend.
    FirebaseMessaging.instance.onRegistered.listen((newToken) async {
      logDebug('FCM token refreshed');
      final repo = ref.read(authRepositoryProvider);
      await repo.registerDeviceToken(newToken);
    });

    // Foreground messages — the app is open and active.
    FirebaseMessaging.onMessage.listen((RemoteMessage message) {
      logDebug('FCM foreground: ${message.notification?.title}');
      _handleForegroundMessage(message);
    });

    // User tapped a notification while the app was backgrounded (not terminated).
    FirebaseMessaging.onMessageOpenedApp.listen((RemoteMessage message) {
      logDebug('FCM tapped (backgrounded): ${message.data}');
      if (!mounted) return;
      _recordNotification(message);
      _applyDataSideEffects(message);
      _routeFromMessage(message);
    });
  }

  // Record a live FCM message in the H20 notifications inbox (H20 mockup).
  void _recordNotification(RemoteMessage message) {
    ref
        .read(notificationCenterProvider.notifier)
        .add(
          ThNotification.fromRemote(
            title: message.notification?.title,
            body: message.notification?.body,
            data: message.data,
          ),
        );
  }

  // Show an in-app banner for foreground messages and offer a navigation action.
  void _handleForegroundMessage(RemoteMessage message) {
    if (!mounted) return;

    _recordNotification(message);
    // Incoming job request (QA §3): the full-screen alert owns it, so no toast.
    if (_applyDataSideEffects(message)) return;

    unawaited(_showForeground(message));
  }

  // Data-payload side effects shared by foreground, tap and cold-start paths:
  // refresh whatever the event affects. Returns true when the message is owned
  // by a dedicated surface (the incoming-offer alert) and needs no further UI.
  bool _applyDataSideEffects(RemoteMessage message) {
    final data = message.data;

    // Plan 10 Q2.7: a new quote refreshes the jobs list badge and quotes screen.
    if (data['type'] == 'quote_submitted') {
      ref.read(jobsViewModelProvider.notifier).loadHomeownerJobs();
      final jobId = data['jobId']?.toString();
      if (jobId != null && jobId.isNotEmpty) {
        ref.invalidate(quotesProvider(jobId));
      }
    }

    // Credential decision (approved / rejected): re-fetch the tradie profile so
    // that isVerified and the verification banner update immediately without
    // requiring a manual pull-to-refresh.
    if (data['type'] == 'credential_decision' ||
        data['type'] == 'licence_expired') {
      ref.read(profileViewModelProvider.notifier).loadProfile();
    }

    // Incoming job request (QA §3): the full-screen alert owns it, so no
    // toast. Refetch so the queue has the offer even if the hub event lags.
    if (data['channel'] == LocalNotifications.incomingRequestsChannel) {
      unawaited(ref.read(incomingOfferCoordinatorProvider.notifier).refresh());
      return true;
    }
    return false;
  }

  bool _warnedNotificationsOff = false;

  // Foreground pushes go to the OS notification shade (QA §6). When the user
  // has notifications off, or posting fails, fall back to the in-app notice
  // and nudge once per session toward Settings.
  Future<void> _showForeground(RemoteMessage message) async {
    final notification = message.notification;
    final title = notification?.title ?? 'TradieHunter';
    final body = notification?.body ?? '';
    final permitted = await LocalNotifications.instance.isPermitted();
    if (!mounted) return;
    final profile = ref.read(profileViewModelProvider).profile;
    final shown =
        permitted &&
        await LocalNotifications.instance.show(
          title: title,
          body: body,
          data: message.data,
          availableTradie: profile?['role'] == 1 && profile?['online'] == true,
        );
    if (shown || !mounted) return;

    THNotice.push(
      context,
      title: title,
      body: body,
      onView: () => _routeFromMessage(message),
    );
    if (!permitted && !_warnedNotificationsOff) {
      _warnedNotificationsOff = true;
      // Wait out the push notice above: only one notice shows at a time.
      unawaited(
        Future<void>.delayed(THDurations.noticePush, () {
          if (mounted) THNotice.info(context, NoticeCopy.notificationsOff);
        }),
      );
    }
  }

  // Map the notification's `type` data field to a named route.
  // Backend should include `"type": "chat" | "job_status" | "match"` in the data payload.
  void _routeFromMessage(RemoteMessage message) {
    // The shell route itself resolves homeowner/tradie destinations by role.
    appRouter.go(routeForMessage(message.data));
  }

  @override
  Widget build(BuildContext context) {
    final themeMode = ref.watch(themeModeProvider);
    // P13: load the payment mode config on start and keep it current.
    ref.listen(paymentConfigProvider, (_, _) {});
    ref.listen(verificationConfigProvider, (_, _) {});
    // P10-24: read app name from brand config; fallback to 'TradieHunter'.
    // The /api/config/locale response nests brand under the 'brand' key.
    final localeData = ref.watch(localeConfigProvider).value;
    final appName =
        (localeData?['brand'] as Map<String, dynamic>?)?['appName']
            as String? ??
        'TradieHunter';

    return MaterialApp.router(
      title: appName,
      theme: THTheme.light,
      darkTheme: THTheme.dark,
      themeMode: themeMode,
      routerConfig: appRouter,
      debugShowCheckedModeBanner: false,
      // Theme-aware status-bar icons for every screen (light theme → dark
      // icons). `context` here sits below MaterialApp's resolved Theme.
      builder: (context, child) => AnnotatedRegion<SystemUiOverlayStyle>(
        value: THTheme.systemOverlayStyle(Theme.of(context).brightness),
        child: THNoticeHost(
          child: IncomingOfferHost(child: child ?? const SizedBox()),
        ),
      ),
    );
  }
}
