import 'package:flutter/foundation.dart';

/// Developer diagnostics, silent in release builds: exception text and server
/// bodies can carry personal data into the device log.
void logDebug(String message) {
  if (!kReleaseMode) debugPrint(message);
}
