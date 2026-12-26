import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';

/// Release builds load photos over https only. Dart's HTTP client ignores the
/// Android network security config, so the check has to be here.
bool isAllowedMediaUrl(String url, {bool release = kReleaseMode}) {
  if (!release) return true;
  final uri = Uri.tryParse(url);
  return uri != null && uri.scheme == 'https' && uri.host.isNotEmpty;
}

/// A network image behind a short-lived signed URL. On a 403 (the URL has
/// expired) it asks [onExpired] once for fresh data; the URL is never stored.
class ThSignedImage extends StatelessWidget {
  const ThSignedImage(
    this.url, {
    super.key,
    required this.errorBuilder,
    this.onExpired,
    this.width,
    this.height,
    this.fit,
  });

  final String url;
  final WidgetBuilder errorBuilder;
  final VoidCallback? onExpired;
  final double? width;
  final double? height;
  final BoxFit? fit;

  // Keyed by path, so a replacement URL that also fails cannot loop.
  static final _asked = <String, DateTime>{};
  static const _retryAfter = Duration(minutes: 1);

  void _askForFreshUrl() {
    final path = url.split('?').first;
    final last = _asked[path];
    final now = DateTime.now();
    if (last != null && now.difference(last) < _retryAfter) return;
    _asked[path] = now;
    WidgetsBinding.instance.addPostFrameCallback((_) => onExpired?.call());
  }

  @override
  Widget build(BuildContext context) {
    if (!isAllowedMediaUrl(url)) return errorBuilder(context);
    return Image.network(
      url,
      width: width,
      height: height,
      fit: fit,
      errorBuilder: (context, error, _) {
        if (onExpired != null &&
            error is NetworkImageLoadException &&
            error.statusCode == 403) {
          _askForFreshUrl();
        }
        return errorBuilder(context);
      },
    );
  }
}
