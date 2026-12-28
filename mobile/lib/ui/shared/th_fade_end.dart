import 'package:flutter/material.dart';

import '../design/th_tokens.dart';

/// Fades the trailing edge of a horizontal scroller to transparent over
/// [Space.s6]. The scroller's end padding is the same width, so the last item
/// is fully visible once scrolled to the end. Direction-aware (RTL fades left).
class ThFadeEnd extends StatelessWidget {
  final Widget child;

  const ThFadeEnd({super.key, required this.child});

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(
      builder: (context, constraints) {
        final width = constraints.maxWidth;
        if (!width.isFinite || width <= Space.s6) return child;
        final start = 1 - Space.s6 / width;
        // Only alpha matters for dstIn; an opaque theme token supplies it.
        final opaque = context.th.paper;
        return ShaderMask(
          blendMode: BlendMode.dstIn,
          shaderCallback: (bounds) => LinearGradient(
            begin: AlignmentDirectional.centerStart,
            end: AlignmentDirectional.centerEnd,
            colors: [opaque, opaque, opaque.withValues(alpha: 0)],
            stops: [0, start, 1],
          ).createShader(bounds, textDirection: Directionality.of(context)),
          child: child,
        );
      },
    );
  }
}
