import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import '../utils/log.dart';

/// On in release builds only, so screenshot sweeps and QA captures still work.
/// `--dart-define=FIXO_SECURE_SCREENS=true` turns it on elsewhere for testing.
const _enabled = kReleaseMode || bool.fromEnvironment('FIXO_SECURE_SCREENS');

/// Marks a payment or credential screen. While one is mounted, Android blocks
/// screenshots and hides the app-switcher preview (`FLAG_SECURE`), and iOS
/// blurs the preview. iOS screenshots cannot be blocked.
class SecureScreen extends StatefulWidget {
  const SecureScreen({super.key, required this.child, this.enabled = _enabled});

  final Widget child;
  final bool enabled;

  static const channel = MethodChannel('com.tradiehunter.app/secure_screen');

  @override
  State<SecureScreen> createState() => _SecureScreenState();
}

class _SecureScreenState extends State<SecureScreen> {
  // Screens stack (a sheet over a payment page), so count them.
  static int _count = 0;
  late final bool _counted = widget.enabled;

  @override
  void initState() {
    super.initState();
    if (_counted && _count++ == 0) unawaited(_set(true));
  }

  @override
  void dispose() {
    if (_counted && --_count == 0) unawaited(_set(false));
    super.dispose();
  }

  static Future<void> _set(bool secure) async {
    try {
      await SecureScreen.channel.invokeMethod<void>('setSecure', secure);
    } catch (e) {
      logDebug('Secure screen unavailable: $e');
    }
  }

  @override
  Widget build(BuildContext context) => widget.child;
}
