import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:shared_preferences/shared_preferences.dart';

import '../utils/log.dart';

/// The one secure storage instance. Options stay at the plugin defaults:
/// changing them later can leave stored values unreadable.
const appSecureStorage = FlutterSecureStorage();

/// Secure storage keys that belong to the signed-in user.
const notificationsKey = 'fixo.notifications.v1';
const notificationsReadKey = 'fixo.notifications.v1.read';
const addressKey = 'last_selected_address';

/// Goes up when a session ends, so in-memory copies of user data are dropped.
final sessionCleared = ValueNotifier<int>(0);

/// Removes the tokens and everything cached for the user. Call on every
/// sign-out, chosen or forced.
Future<void> clearSessionData(FlutterSecureStorage storage) async {
  sessionCleared.value++;
  for (final key in [
    'jwt_token',
    'refresh_token',
    notificationsKey,
    notificationsReadKey,
    addressKey,
  ]) {
    try {
      await storage.delete(key: key);
    } catch (e) {
      logDebug('Could not clear $key: $e');
    }
  }
  // Copies left by builds that kept these in SharedPreferences.
  try {
    final prefs = await SharedPreferences.getInstance();
    await prefs.remove(notificationsKey);
    await prefs.remove(notificationsReadKey);
    await prefs.remove(addressKey);
  } catch (e) {
    logDebug('Could not clear cached preferences: $e');
  }
}

/// Reads [key] from secure storage, first moving a value an older build left
/// in SharedPreferences. The old copy is removed only after the write worked.
Future<String?> readMigrated(FlutterSecureStorage storage, String key) async {
  final prefs = await SharedPreferences.getInstance();
  final legacy = prefs.getString(key);
  if (legacy == null) return storage.read(key: key);
  await storage.write(key: key, value: legacy);
  await prefs.remove(key);
  return legacy;
}

/// The iOS Keychain survives an uninstall and SharedPreferences does not, so
/// a fresh install starts by clearing whatever the last one left behind.
/// `is_first_launch` marks installs that predate this marker: an update must
/// not sign anyone out.
Future<void> clearStorageAfterReinstall(FlutterSecureStorage storage) async {
  const marker = 'install_marker';
  try {
    final prefs = await SharedPreferences.getInstance();
    if (prefs.containsKey(marker)) return;
    if (!prefs.containsKey('is_first_launch')) await storage.deleteAll();
    await prefs.setBool(marker, true);
  } catch (e) {
    logDebug('Reinstall check failed: $e');
  }
}
