// TradieHunter design v2: component library (hand-written, token-driven).
// The generated screens in screens/ only ever call widgets from this file.
// Rule: no hex colours and no raw numbers for spacing, radius or type in here
// except where a value is a documented one-off (marked "one-off").
import 'dart:math' as math;
import 'dart:ui' show PathMetric;

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_svg/flutter_svg.dart';

import 'th_test_id.dart';
export 'th_test_id.dart';
import 'th_tokens.dart';

// ───────────────────────────── enums ─────────────────────────────
enum THTextStyle {
  display,
  h1,
  h2,
  title,
  button,
  money,
  moneyLg,
  label,
  body,
  meta,
}

enum THTone { base, soft, brand, accent, ok, danger, onHero, onHeroSoft, gold }

enum THButtonKind { primary, accent, secondary, inverse, ghost, danger }

enum THButtonSize { md, sm }

enum THBadgeKind { brand, ok, accent, danger, glass }

enum THCardTone { defaultTone, accent, danger }

enum THAvatarSize { sm, md, lg }

enum THDockRole { homeowner, tradie }

/// [notifications] is shown to tradies only.
enum THDockTab { home, jobs, chat, notifications, profile }

enum THTimelineState { done, cur, todo }

Color _tone(THColors c, THTone t) => switch (t) {
  THTone.base => c.text,
  THTone.soft => c.textSoft,
  THTone.brand => c.textBrand,
  THTone.accent => c.accentText,
  THTone.ok => c.success,
  THTone.danger => c.danger,
  THTone.onHero => c.onHero,
  THTone.onHeroSoft => c.onHero.withValues(alpha: 0.8),
  THTone.gold => c.heroGold,
};

TextStyle _type(THTextStyle s) => switch (s) {
  THTextStyle.display => THType.display,
  THTextStyle.h1 => THType.h1,
  THTextStyle.h2 => THType.h2,
  THTextStyle.title => THType.title,
  THTextStyle.button => THType.button,
  THTextStyle.money => THType.money,
  THTextStyle.moneyLg => THType.moneyLg,
  THTextStyle.label => THType.label,
  THTextStyle.body => THType.body,
  THTextStyle.meta => THType.meta,
};

bool _isLight(BuildContext context) =>
    Theme.of(context).brightness == Brightness.light;

List<BoxShadow> _cardShadow(BuildContext context) => _isLight(context)
    ? [
        BoxShadow(
          color: const Color(0x0F0F172A),
          blurRadius: 2,
          offset: const Offset(0, 1),
        ), // one-off
        BoxShadow(
          color: const Color(0x101E3A8A),
          blurRadius: 24,
          offset: const Offset(0, 8),
        ), // one-off
      ]
    : const [];

// ───────────────────────────── primitives ─────────────────────────────
class THText extends StatelessWidget {
  const THText(
    this.text, {
    super.key,
    this.style = THTextStyle.body,
    this.tone = THTone.base,
    this.align,
    this.size,
    this.bold = false,
  });
  final String text;
  final THTextStyle style;
  final THTone tone;
  final TextAlign? align;
  final double? size;
  final bool bold;

  @override
  Widget build(BuildContext context) {
    return Text(
      text,
      textAlign: align,
      style: _type(style).copyWith(
        color: _tone(context.th, tone),
        fontSize: size,
        fontWeight: bold ? FW.bold : null,
      ),
    );
  }
}

/// Outline paths copied from the mockup icon table (`ICONS` in
/// `docs/design/mobile/tools/build.mjs`), keyed by the Material icon that the
/// generated screens pass around. `test/ui/th_glyph_test.dart` keeps them equal.
final Map<IconData, String> kThMockupGlyphs = {
  Icons.home_rounded: 'M3 11l9-8 9 8M5 10v10h14V10',
  Icons.work_rounded: 'M3 8h18v12H3zM9 8V5h6v3',
  Icons.chat_bubble_rounded: 'M4 5h16v11H9l-5 4z',
  Icons.notifications_rounded: 'M6 17v-6a6 6 0 1 1 12 0v6l2 2H4zM10 21h4',
  Icons.person_rounded:
      'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c1-4 4-6 8-6s7 2 8 6',
  Icons.water_drop_rounded: 'M12 3s6 6.5 6 11a6 6 0 0 1-12 0c0-4.5 6-11 6-11z',
  Icons.bolt_rounded: 'M13 2L4 14h7l-1 8 9-12h-7z',
  Icons.hardware_rounded: 'M5 4h9c3 0 5 2 6 5-2-1-3-1-5-1v1H5zM9 9h4v12H9z',
  Icons.format_paint_rounded: 'M4 3h13v6H4zM17 6h3v6h-8v3M10.5 15h3v6h-3z',
  Icons.roofing_rounded: 'M2 14l10-9 10 9M6 19l6-5 6 5M16 8.5V5h3v6',
  Icons.eco_rounded: 'M5 19c0-8 5-14 15-14 0 10-6 15-14 15M5 19c3-5 6-8 10-10',
  Icons.auto_awesome_rounded: 'M12 3l2 6 6 2-6 2-2 6-2-6-6-2 6-2z',
  Icons.more_horiz_rounded: 'M6 12h.01M12 12h.01M18 12h.01',
};

/// Solid versions of the tab glyphs, for the selected tab. Home and Jobs need
/// their own shape (their outlines do not close into one); the others close and
/// fill the outline. The bell's clapper stays a stroke.
final Map<IconData, String> _kThFilledGlyphs = {
  Icons.home_rounded: 'M12 3l9 8h-2v9H5v-9H3z',
  Icons.work_rounded: 'M3 8h18v12H3zM8 8V4h8v4h-2V6h-4v2z',
  Icons.chat_bubble_rounded: 'M4 5h16v11H9l-5 4z',
  Icons.notifications_rounded: 'M6 17v-6a6 6 0 1 1 12 0v6l2 2H4zM10 21h4',
  Icons.person_rounded:
      'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4 21c1-4 4-6 8-6s7 2 8 6z',
};

/// Draws the mockup outline glyph for [icon], or the Material icon if the
/// mockup has none. [filled] draws the solid version where there is one.
class THGlyph extends StatelessWidget {
  const THGlyph(
    this.icon, {
    super.key,
    required this.size,
    required this.color,
    this.strokeWidth = 1.9,
    this.filled = false,
  });
  final bool filled;
  final double strokeWidth;
  final IconData icon;
  final double size;
  final Color color;

  @override
  Widget build(BuildContext context) {
    final solid = filled ? _kThFilledGlyphs[icon] : null;
    final path = solid ?? kThMockupGlyphs[icon];
    if (path == null) return Icon(icon, size: size, color: color);
    return SvgPicture.string(
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" '
      'fill="${solid == null ? 'none' : 'black'}" stroke="black" '
      'stroke-width="$strokeWidth" '
      'stroke-linecap="round" '
      'stroke-linejoin="round"><path d="$path"/></svg>',
      width: size,
      height: size,
      colorFilter: ColorFilter.mode(color, BlendMode.srcIn),
      excludeFromSemantics: true,
    );
  }
}

class THIcon extends StatelessWidget {
  const THIcon(
    this.icon, {
    super.key,
    this.size = Sizes.icon,
    this.tone = THTone.base,
  });
  final IconData icon;
  final double size;
  final THTone tone;

  @override
  Widget build(BuildContext context) =>
      Icon(icon, size: size, color: _tone(context.th, tone));
}

class THButton extends StatelessWidget {
  const THButton({
    super.key,
    required this.label,
    this.kind = THButtonKind.primary,
    this.size = THButtonSize.md,
    this.icon,
    this.leading,
    this.fullWidth = true,
    this.onPressed,
    this.loading = false,
  });
  final String label;
  final THButtonKind kind;
  final THButtonSize size;
  final IconData? icon;

  /// Custom leading widget (e.g. a multicolour brand mark that must not be
  /// tinted). Takes precedence over [icon]; sized by the caller to 18.
  final Widget? leading;
  final bool fullWidth;
  final VoidCallback? onPressed;

  /// While true the button renders a spinner instead of its icon and ignores
  /// taps, regardless of [onPressed].
  final bool loading;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final (bg, fg, side) = switch (kind) {
      THButtonKind.primary => (c.brand, c.onBrand, BorderSide.none),
      THButtonKind.accent => (c.accent, c.onAccent, BorderSide.none),
      THButtonKind.secondary => (
        c.surface,
        c.text,
        BorderSide(color: c.line, width: Sizes.borderStrong),
      ),
      THButtonKind.inverse => (
        Colors.white,
        const Color(0xFF1E3A8A),
        BorderSide.none,
      ), // one-off: on-hero button
      THButtonKind.ghost => (Colors.transparent, c.textBrand, BorderSide.none),
      THButtonKind.danger => (c.danger, c.onAccent, BorderSide.none),
    };
    final sm = size == THButtonSize.sm;
    final radius = BorderRadius.circular(
      sm ? Radii.control - 2 : Radii.control,
    );
    final disabled = onPressed == null || loading;
    return Opacity(
      opacity: disabled ? 0.5 : 1,
      child: Semantics(
        button: true,
        label: label,
        identifier: thTestId(key),
        child: Material(
          color: bg,
          shape: RoundedRectangleBorder(borderRadius: radius, side: side),
          child: InkWell(
            onTap: disabled ? null : onPressed,
            borderRadius: radius,
            child: SizedBox(
              height: sm ? Sizes.buttonSm : Sizes.button,
              width: fullWidth ? double.infinity : null,
              child: Padding(
                padding: EdgeInsets.symmetric(
                  horizontal: fullWidth ? 0 : Space.s5,
                ),
                child: Center(
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    spacing: Space.s2,
                    children: [
                      if (loading)
                        SizedBox.square(
                          dimension: 18,
                          child: CircularProgressIndicator(
                            strokeWidth: 2,
                            color: fg,
                          ),
                        )
                      else if (leading != null)
                        leading!
                      else if (icon != null)
                        Icon(icon, size: 18, color: fg),
                      Flexible(
                        child: Text(
                          label,
                          overflow: TextOverflow.ellipsis,
                          style: THType.button.copyWith(
                            color: fg,
                            fontSize: sm ? 14 : 15,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class THIconButton extends StatelessWidget {
  const THIconButton({
    super.key,
    required this.icon,
    this.kind = THButtonKind.secondary,
    this.dot = false,
    this.semanticLabel,
    this.onPressed,
  });
  final IconData icon;
  final THButtonKind kind;
  final bool dot;
  final String? semanticLabel;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final primary = kind == THButtonKind.primary;
    return Semantics(
      button: true,
      label: semanticLabel,
      identifier: thTestId(key),
      child: Material(
        color: primary ? c.brand : c.surface,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(Radii.control - 2),
          side: primary ? BorderSide.none : BorderSide(color: c.line),
        ),
        child: InkWell(
          onTap: onPressed,
          borderRadius: BorderRadius.circular(Radii.control - 2),
          child: SizedBox(
            width: Sizes.buttonSm,
            height: Sizes.buttonSm,
            child: Stack(
              alignment: Alignment.center,
              children: [
                THGlyph(
                  icon,
                  size: Sizes.icon,
                  color: primary ? c.onBrand : c.text,
                ),
                if (dot)
                  Positioned(
                    top: 9,
                    right: 10,
                    child: Container(
                      width: 9,
                      height: 9,
                      decoration: BoxDecoration(
                        color: c.accent,
                        shape: BoxShape.circle,
                        border: Border.all(color: c.surface, width: 2),
                      ),
                    ),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class THBadge extends StatelessWidget {
  const THBadge(
    this.label, {
    super.key,
    this.kind = THBadgeKind.brand,
    this.icon,
    this.dot = false,
  });
  final String label;
  final THBadgeKind kind;
  final IconData? icon;
  final bool dot;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final (bg, fg) = switch (kind) {
      THBadgeKind.brand => (c.tintBrand, c.textBrand),
      THBadgeKind.ok => (c.successTint, c.success),
      THBadgeKind.accent => (c.accentTint, c.accentText),
      THBadgeKind.danger => (c.dangerTint, c.danger),
      THBadgeKind.glass => (Colors.white.withValues(alpha: 0.18), Colors.white),
    };
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 9, vertical: Space.s1),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(Radii.pill),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        spacing: Space.s1,
        children: [
          if (dot)
            Container(
              width: 7,
              height: 7,
              decoration: BoxDecoration(color: fg, shape: BoxShape.circle),
            ),
          if (icon != null) Icon(icon, size: 12, color: fg),
          Flexible(
            child: Text(
              label,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: THType.meta.copyWith(
                color: fg,
                fontSize: 11.5,
                fontWeight: FW.semibold,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class THAvatar extends StatelessWidget {
  const THAvatar(
    this.initials, {
    super.key,
    this.size = THAvatarSize.md,
    this.inverse = false,
  });
  final String initials;
  final THAvatarSize size;
  final bool inverse;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final (dim, radius, fs) = switch (size) {
      THAvatarSize.sm => (Sizes.avatarSm, 14.0, 15.0),
      THAvatarSize.md => (Sizes.avatar, 18.0, 18.0),
      THAvatarSize.lg => (Sizes.avatarLg, 22.0, 22.0),
    };
    return Container(
      width: dim,
      height: dim,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: inverse ? Colors.white : c.avTradie,
        borderRadius: BorderRadius.circular(radius),
      ),
      child: Text(
        initials,
        style: THType.title.copyWith(
          fontSize: fs,
          color: inverse ? const Color(0xFF1E3A8A) : c.onAvTradie,
        ),
      ),
    );
  }
}

// ───────────────────────────── surfaces ─────────────────────────────
class THCard extends StatelessWidget {
  const THCard({
    super.key,
    this.tone = THCardTone.defaultTone,
    this.padding = Space.s4,
    required this.children,
  });
  final THCardTone tone;
  final double padding;
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final border = switch (tone) {
      THCardTone.accent => Border.all(
        color: c.accent,
        width: Sizes.borderStrong,
      ),
      THCardTone.danger => Border.all(
        color: c.danger,
        width: Sizes.borderStrong,
      ),
      THCardTone.defaultTone => Border.all(color: c.line),
    };
    return thTestIdWrap(
      Container(
        padding: EdgeInsets.all(padding),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(Radii.card),
          border: border,
          boxShadow: _cardShadow(context),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: children,
        ),
      ),
      key,
    );
  }
}

class THHero extends StatelessWidget {
  const THHero({super.key, required this.children});
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return ClipRRect(
      borderRadius: BorderRadius.circular(Radii.hero),
      child: Container(
        decoration: BoxDecoration(
          gradient: LinearGradient(
            begin: Alignment.topLeft,
            end: Alignment.bottomRight,
            colors: [c.heroStart, c.heroEnd],
          ),
        ),
        child: Stack(
          children: [
            Positioned(
              right: -44,
              top: -44,
              child: Container(
                width: 150,
                height: 150,
                decoration: BoxDecoration(
                  color: c.heroGlow,
                  shape: BoxShape.circle,
                ),
              ),
            ),
            Padding(
              padding: const EdgeInsets.all(Space.s5),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: children,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Summary hero for one large figure: details on the left, figure on the right.
/// The figure moves under the details on large text or when it would take more
/// than half the width (narrow screen, long amount), and is scaled down rather
/// than cut if even the full width is too small.
class THAmountHero extends StatelessWidget {
  const THAmountHero({
    super.key,
    required this.eyebrow,
    required this.amount,
    this.details = const <String>[],
    this.trailing,
  });

  /// Gold label above, e.g. `AMOUNT TO PAY`.
  final String eyebrow;
  final String amount;

  /// Short lines that explain the figure.
  final List<String> details;

  /// Optional widget at the end of the eyebrow row, e.g. a badge.
  final Widget? trailing;

  static const double _maxSideShare = 0.5;
  static const double _stackAtScale = 1.3;

  @override
  Widget build(BuildContext context) {
    final label = THText(eyebrow, style: THTextStyle.label, tone: THTone.gold);
    return THHero(
      children: [
        if (trailing == null)
          label
        else
          Row(
            children: [
              Expanded(child: label),
              trailing!,
            ],
          ),
        const SizedBox(height: Space.s2),
        LayoutBuilder(builder: _body),
      ],
    );
  }

  Widget _body(BuildContext context, BoxConstraints box) {
    final scaler = MediaQuery.textScalerOf(context);
    final painter = TextPainter(
      text: TextSpan(text: amount, style: THType.moneyLg),
      textDirection: Directionality.of(context),
      textScaler: scaler,
      maxLines: 1,
    )..layout();
    final amountWidth = painter.width;
    painter.dispose();

    final stacked =
        scaler.scale(1) >= _stackAtScale ||
        amountWidth > box.maxWidth * _maxSideShare;
    final figure = THText(
      amount,
      style: THTextStyle.moneyLg,
      tone: THTone.onHero,
    );
    final lines = Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        for (final line in details)
          THText(line, style: THTextStyle.meta, tone: THTone.onHeroSoft),
      ],
    );

    if (details.isEmpty || stacked) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: Space.s1,
        children: [
          if (details.isNotEmpty) lines,
          FittedBox(
            fit: BoxFit.scaleDown,
            alignment: AlignmentDirectional.centerStart,
            child: figure,
          ),
        ],
      );
    }
    return Row(
      crossAxisAlignment: CrossAxisAlignment.end,
      spacing: Space.s3,
      children: [
        Expanded(child: lines),
        figure,
      ],
    );
  }
}

class THGrid extends StatelessWidget {
  const THGrid({
    super.key,
    required this.columns,
    required this.spacing,
    required this.children,
  });
  final int columns;
  final double spacing;
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final labelSize = MediaQuery.textScalerOf(context).scale(Sizes.tileLabel);
    return Center(
      heightFactor: 1,
      child: ConstrainedBox(
        // Keeps tiles from ballooning on tablets.
        constraints: const BoxConstraints(maxWidth: Sizes.dockMaxContent),
        child: LayoutBuilder(
          builder: (context, constraints) {
            // Each cell is a tile plus its label, with no spare height.
            final cell =
                (constraints.maxWidth - spacing * (columns - 1)) / columns;
            final lines = labelSize * 6 > cell ? 2 : 1;
            final extent =
                math.min(cell, Sizes.tileHeight) +
                Space.s1_5 +
                (lines * labelSize * 1.35).ceilToDouble();
            // Ink surface that scrolls with the tiles.
            return Material(
              type: MaterialType.transparency,
              child: GridView(
                padding: EdgeInsets.zero,
                gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
                  crossAxisCount: columns,
                  mainAxisSpacing: spacing,
                  crossAxisSpacing: spacing,
                  mainAxisExtent: extent,
                ),
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                children: children,
              ),
            );
          },
        ),
      ),
    );
  }
}

class THTile extends StatelessWidget {
  const THTile(
    this.icon, {
    super.key,
    this.label,
    this.big = false,
    this.tone = THBadgeKind.brand,
    this.outlined = false,
  });
  final IconData icon;
  final String? label;
  final bool big;
  final THBadgeKind tone;

  /// An unfilled, outlined tile for an action that is not a trade ("More").
  final bool outlined;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final ok = tone == THBadgeKind.ok;
    final box = Container(
      width: big ? (ok ? 84 : Sizes.avatar) : null,
      height: big ? (ok ? 84 : Sizes.avatar) : null,
      alignment: Alignment.center,
      decoration: BoxDecoration(
        color: ok ? c.successTint : c.tintBrand,
        borderRadius: BorderRadius.circular(ok && big ? 30 : Radii.tile),
      ),
      child: Icon(
        icon,
        size: big ? 26 : 22,
        color: ok ? c.success : c.textBrand,
      ),
    );
    if (big) return box;
    final decoration = BoxDecoration(
      color: outlined ? null : (ok ? c.successTint : c.tintBrand),
      border: outlined ? Border.all(color: c.line, width: 1.5) : null,
      borderRadius: BorderRadius.circular(Radii.tile),
    );
    final color = ok ? c.success : c.textBrand;
    final glyph = Center(
      child: THGlyph(
        icon,
        size: label == null ? 22 : Sizes.tileGlyph,
        color: color,
        // Labelled glyphs are larger, so the line is thinner; the dots of
        // "More" need more weight to be seen.
        strokeWidth: outlined ? 2.6 : (label == null ? 1.9 : 1.6),
      ),
    );
    // Unlabelled: a fixed 44×44 box that can sit inline in a Row.
    if (label == null) {
      return Container(
        width: 44,
        height: 44,
        decoration: decoration,
        child: glyph,
      );
    }
    // Labelled (grid cell): as wide as the cell, at most tileHeight tall.
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        LayoutBuilder(
          builder: (context, box) => SizedBox(
            height: math.min(box.maxWidth, Sizes.tileHeight),
            child: Ink(decoration: decoration, child: glyph),
          ),
        ),
        const SizedBox(height: Space.s1_5),
        Text(
          label!,
          maxLines: 2,
          textAlign: TextAlign.center,
          style: THType.meta.copyWith(
            fontFamily: THFonts.display,
            fontSize: Sizes.tileLabel,
            height: 1.35,
            fontWeight: FW.medium,
            color: c.text,
          ),
        ),
      ],
    );
  }
}

// ───────────────────────────── inputs & selectors ─────────────────────────────
class THField extends StatelessWidget {
  const THField({
    super.key,
    this.label,
    required this.value,
    this.icon,
    this.trailing,
    this.height,
    this.placeholder = false,
  });
  final String? label;
  final String value;
  final IconData? icon;
  final IconData? trailing;
  final double? height;
  final bool placeholder;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return thTestIdWrap(
      Container(
        constraints: BoxConstraints(
          minHeight: math.max(Sizes.input, height ?? 0),
        ),
        // Label-less fields (e.g. the home search) centre their text
        // vertically in the min-height box; labelled fields stay top-aligned.
        alignment: label == null || label!.isEmpty
            ? Alignment.centerLeft
            : null,
        padding: const EdgeInsets.symmetric(
          horizontal: Space.s3_5,
          vertical: Space.s2_5,
        ),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(Radii.control),
          border: Border.all(color: c.line),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisAlignment: MainAxisAlignment.start,
          children: [
            if (label != null && label!.isNotEmpty)
              Padding(
                padding: const EdgeInsets.only(bottom: 3),
                child: Text(
                  label!,
                  style: THType.label.copyWith(
                    fontSize: 10.5,
                    letterSpacing: 0.6,
                    color: c.textSoft,
                  ),
                ),
              ),
            Row(
              spacing: Space.s2_5,
              children: [
                if (icon != null)
                  Icon(
                    icon,
                    size: 18,
                    color: placeholder ? c.textSoft : c.text,
                  ),
                Expanded(
                  child: Text(
                    value,
                    style: THType.body.copyWith(
                      color: placeholder ? c.textSoft : c.text,
                    ),
                  ),
                ),
                if (trailing != null)
                  Icon(trailing, size: 18, color: c.textSoft),
              ],
            ),
          ],
        ),
      ),
      key,
    );
  }
}

/// Real text input styled with TH tokens (plan 3.2 — THField is display-only,
/// so auth/profile screens compose on this). Its small-caps label and input
/// share the same bordered surface as [THField] and the design mockups.
class THTextField extends StatelessWidget {
  const THTextField({
    super.key,
    this.label,
    this.hint,
    this.controller,
    this.focusNode,
    this.obscure = false,
    this.keyboardType,
    this.textInputAction,
    this.validator,
    this.onChanged,
    this.onFieldSubmitted,
    this.enabled = true,
    this.autofocus = false,
    this.autofillHints,
    this.inputFormatters,
    this.maxLength,
    this.icon,
    this.trailing,
    this.autocorrect = true,
    this.enableSuggestions = true,
    this.textCapitalization = TextCapitalization.none,
    this.minLines = 1,
    this.maxLines = 1,
    this.errorMaxLines = 4,
    this.errorText,
  });
  final String? label;
  final String? hint;

  /// Externally supplied error (e.g. from a view-model). Use [validator] for
  /// Form-driven validation; this is for state that lives outside a Form.
  final String? errorText;
  final TextEditingController? controller;
  final FocusNode? focusNode;
  final bool obscure;
  final TextInputType? keyboardType;
  final TextInputAction? textInputAction;
  final String? Function(String?)? validator;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onFieldSubmitted;
  final bool enabled;
  final bool autofocus;
  final List<String>? autofillHints;
  final List<TextInputFormatter>? inputFormatters;
  final int? maxLength;
  final IconData? icon;

  /// Widget-based suffix (e.g. the password visibility toggle button).
  final Widget? trailing;
  final bool autocorrect;
  final bool enableSuggestions;
  final TextCapitalization textCapitalization;
  final int minLines;
  final int maxLines;
  final int errorMaxLines;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final hasLabel = label != null && label!.isNotEmpty;
    final inputStyle = THType.input.copyWith(
      color: enabled ? c.text : c.textSoft,
    );
    // One text line. The icon sits in a box this tall so it centres on the
    // value line (mockup `.fv`: icon + value on one row, gap 10), even when an
    // error message grows the column below it.
    final lineHeight = inputStyle.fontSize! * inputStyle.height!;
    final hasTrailing = trailing != null;

    // Mirrors the mockup `.fld`: a bordered surface, min-height 56, 10/14
    // padding, small-caps label above, then ONE row (icon, value, trailing).
    return thTestIdWrap(
      Container(
        constraints: const BoxConstraints(minHeight: Sizes.input),
        decoration: BoxDecoration(
          color: c.surface,
          borderRadius: BorderRadius.circular(Radii.control),
          border: Border.all(color: c.line),
        ),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            Expanded(
              child: Padding(
                padding: EdgeInsetsDirectional.only(
                  start: Space.s3_5,
                  end: hasTrailing ? 0 : Space.s3_5,
                  top: Space.s2,
                  bottom: Space.s2,
                ),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    if (hasLabel)
                      Padding(
                        padding: const EdgeInsets.only(bottom: 3),
                        child: Text(
                          label!.toUpperCase(),
                          style: THType.label.copyWith(
                            fontSize: 10.5,
                            letterSpacing: 0.6,
                            color: c.textSoft,
                          ),
                        ),
                      ),
                    Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        if (icon != null) ...[
                          SizedBox(
                            height: lineHeight,
                            child: Center(
                              child: Icon(icon, size: 18, color: c.textSoft),
                            ),
                          ),
                          const SizedBox(width: Space.s2_5),
                        ],
                        Expanded(
                          child: TextFormField(
                            controller: controller,
                            focusNode: focusNode,
                            enabled: enabled,
                            autofocus: autofocus,
                            obscureText: obscure,
                            keyboardType: keyboardType,
                            textInputAction: textInputAction,
                            validator: validator,
                            onChanged: onChanged,
                            onFieldSubmitted: onFieldSubmitted,
                            autofillHints: autofillHints,
                            inputFormatters: inputFormatters,
                            maxLength: maxLength,
                            autocorrect: autocorrect,
                            enableSuggestions: enableSuggestions,
                            textCapitalization: textCapitalization,
                            minLines: minLines,
                            maxLines: obscure ? 1 : maxLines,
                            style: inputStyle,
                            decoration: InputDecoration(
                              hintText: hint,
                              errorText: errorText,
                              hintStyle: THType.input.copyWith(
                                color: c.textSoft,
                              ),
                              errorMaxLines: errorMaxLines,
                              errorStyle: THType.meta.copyWith(
                                color: c.danger,
                                height: 1.3,
                              ),
                              isDense: true,
                              isCollapsed: true,
                              contentPadding: EdgeInsets.zero,
                              border: InputBorder.none,
                              enabledBorder: InputBorder.none,
                              disabledBorder: InputBorder.none,
                              focusedBorder: InputBorder.none,
                              errorBorder: InputBorder.none,
                              focusedErrorBorder: InputBorder.none,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
            // The trailing control (password eye) keeps its 44px tap target but
            // is bottom-aligned so it lines up with the value row, not the label.
            if (hasTrailing)
              SizedBox(
                width: Sizes.buttonSm,
                height: Sizes.buttonSm,
                child: Center(child: trailing),
              ),
            if (hasTrailing) const SizedBox(width: Space.s1),
          ],
        ),
      ),
      key,
    );
  }
}

class THPillItem {
  const THPillItem(this.label, {this.selected = false, this.icon});
  final String label;
  final bool selected;
  final IconData? icon;
}

class THPills extends StatelessWidget {
  const THPills({super.key, required this.items});
  final List<THPillItem> items;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return thTestIdWrap(
      Wrap(
        spacing: Space.s2,
        runSpacing: Space.s2,
        children: [
          for (final p in items)
            Container(
              padding: const EdgeInsets.symmetric(
                horizontal: Space.s3_5,
                vertical: 9,
              ),
              decoration: BoxDecoration(
                color: p.selected ? c.brand : c.surface,
                borderRadius: BorderRadius.circular(Radii.pill),
                border: Border.all(color: p.selected ? c.brand : c.line),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                spacing: Space.s1_5,
                children: [
                  if (p.icon != null)
                    Icon(
                      p.icon,
                      size: 14,
                      color: p.selected ? c.onBrand : c.text,
                    ),
                  Text(
                    p.label,
                    style: THType.button.copyWith(
                      fontSize: 13,
                      fontWeight: FW.medium,
                      color: p.selected ? c.onBrand : c.text,
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
      key,
    );
  }
}

class THSegmented extends StatelessWidget {
  const THSegmented({
    super.key,
    required this.items,
    required this.selected,
    this.onSelected,
  });
  final List<String> items;
  final int selected;

  /// When provided each segment becomes tappable (index callback). Without
  /// it the control stays visual-only, matching the generated mockups.
  final ValueChanged<int>? onSelected;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return thTestIdWrap(
      Container(
        padding: const EdgeInsets.all(Space.s1),
        decoration: BoxDecoration(
          color: c.surfaceAlt,
          borderRadius: BorderRadius.circular(Radii.control),
        ),
        child: Row(
          children: [
            for (var i = 0; i < items.length; i++)
              Expanded(
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: onSelected == null ? null : () => onSelected!(i),
                  child: Container(
                    padding: const EdgeInsets.symmetric(vertical: Space.s2_5),
                    alignment: Alignment.center,
                    decoration: BoxDecoration(
                      color: i == selected ? c.surface : null,
                      borderRadius: BorderRadius.circular(Radii.control - 4),
                    ),
                    child: Text(
                      items[i],
                      style: THType.button.copyWith(
                        fontSize: 13,
                        fontWeight: FW.medium,
                        color: i == selected ? c.text : c.textSoft,
                      ),
                    ),
                  ),
                ),
              ),
          ],
        ),
      ),
      key,
    );
  }
}

class THSwitch extends StatelessWidget {
  const THSwitch({super.key, required this.on, this.onChanged});
  final bool on;
  final ValueChanged<bool>? onChanged;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return thTestIdWrap(
      Semantics(
        toggled: on,
        child: GestureDetector(
          onTap: onChanged == null ? null : () => onChanged!(!on),
          child: AnimatedContainer(
            duration: THDurations.fast,
            width: 52,
            height: 30,
            padding: const EdgeInsets.all(3),
            alignment: on ? Alignment.centerRight : Alignment.centerLeft,
            decoration: BoxDecoration(
              color: on ? c.success : c.track,
              borderRadius: BorderRadius.circular(Radii.pill),
            ),
            child: Container(
              width: 24,
              height: 24,
              decoration: const BoxDecoration(
                color: Colors.white,
                shape: BoxShape.circle,
              ),
            ),
          ),
        ),
      ),
      key,
    );
  }
}

class THOtp extends StatelessWidget {
  const THOtp({super.key, required this.count, required this.value});
  final int count;
  final String value;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Row(
      mainAxisAlignment: MainAxisAlignment.center,
      spacing: Space.s2_5,
      children: [
        for (var i = 0; i < count; i++)
          Container(
            width: 48,
            height: 60,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: c.surface,
              borderRadius: BorderRadius.circular(Radii.control - 2),
              border: Border.all(
                color: i == value.length
                    ? c.brand
                    : (i < value.length ? c.textBrand : c.line),
                width: Sizes.borderStrong,
              ),
            ),
            child: Text(i < value.length ? value[i] : '', style: THType.h1),
          ),
      ],
    );
  }
}

/// Six-box one-time-code input (plan 3.2). A hidden [TextField] holds the
/// value so keyboard, autofill (AutofillHints.oneTimeCode) and paste behave
/// like a normal field; the boxes are a visual mirror, v1-OtpCodeField style
/// but painted with TH tokens. [onCompleted] fires once when the last box is
/// filled and [enabled].
class THOtpInput extends StatefulWidget {
  const THOtpInput({
    super.key,
    this.controller,
    this.length = 6,
    this.enabled = true,
    this.autofocus = true,
    this.autofillHints = const [AutofillHints.oneTimeCode],
    this.onChanged,
    this.onCompleted,
  });

  /// Fixed length — the backend issues 6-digit codes.
  final int length;

  /// Optional external controller; one is created when null.
  final TextEditingController? controller;
  final bool enabled;
  final bool autofocus;
  final List<String>? autofillHints;
  final ValueChanged<String>? onChanged;
  final ValueChanged<String>? onCompleted;

  @override
  State<THOtpInput> createState() => _THOtpInputState();
}

class _THOtpInputState extends State<THOtpInput> {
  late final TextEditingController _controller =
      widget.controller ?? TextEditingController();
  late final FocusNode _focusNode = FocusNode();
  bool get _ownsController => widget.controller == null;

  @override
  void initState() {
    super.initState();
    _controller.addListener(_onValueChanged);
    _focusNode.addListener(_onFocusChanged);
  }

  @override
  void dispose() {
    _controller.removeListener(_onValueChanged);
    _focusNode.dispose();
    if (_ownsController) _controller.dispose();
    super.dispose();
  }

  void _onFocusChanged() {
    if (mounted) setState(() {});
  }

  String _previousCode = '';

  void _onValueChanged() {
    final code = _controller.text;
    if (code == _previousCode) return;
    _previousCode = code;
    if (mounted) setState(() {});
    widget.onChanged?.call(code);
    if (code.length == widget.length && widget.enabled) {
      widget.onCompleted?.call(code);
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final code = _controller.text;
    return Semantics(
      label: 'One-time code, ${widget.length} digits',
      textField: true,
      identifier: thTestId(widget.key),
      child: Stack(
        children: [
          // Real input, painted transparent, on top so the caret and
          // selection stay alive. The boxes below are IgnorePointer.
          Positioned.fill(
            child: Opacity(
              opacity: 0,
              alwaysIncludeSemantics: true,
              child: TextField(
                controller: _controller,
                focusNode: _focusNode,
                enabled: widget.enabled,
                autofocus: widget.autofocus,
                keyboardType: TextInputType.number,
                autofillHints: widget.autofillHints,
                textInputAction: TextInputAction.done,
                autocorrect: false,
                enableSuggestions: false,
                showCursor: false,
                maxLength: widget.length,
                inputFormatters: [FilteringTextInputFormatter.digitsOnly],
                decoration: const InputDecoration(
                  counterText: '',
                  border: InputBorder.none,
                  enabledBorder: InputBorder.none,
                  focusedBorder: InputBorder.none,
                  contentPadding: EdgeInsets.zero,
                ),
              ),
            ),
          ),
          ExcludeSemantics(
            child: IgnorePointer(
              child: Row(
                children: [
                  for (var i = 0; i < widget.length; i++)
                    Expanded(
                      child: Padding(
                        padding: EdgeInsets.only(
                          right: i == widget.length - 1 ? 0 : Space.s1,
                        ),
                        child: Container(
                          height: 60, // one-off: matches THOtp box height
                          alignment: Alignment.center,
                          decoration: BoxDecoration(
                            color: c.surface,
                            borderRadius: BorderRadius.circular(
                              Radii.control - 2,
                            ),
                            border: Border.all(
                              color:
                                  (i < code.length ||
                                      (_focusNode.hasFocus && i == code.length))
                                  ? (i < code.length ? c.textBrand : c.brand)
                                  : c.line,
                              width:
                                  i < code.length ||
                                      (_focusNode.hasFocus && i == code.length)
                                  ? 1.5
                                  : 1,
                            ),
                          ),
                          child: Text(
                            i < code.length ? code[i] : '',
                            style: THType.h1,
                          ),
                        ),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

// ───────────────────────────── data display ─────────────────────────────
class THKeyValue extends StatelessWidget {
  const THKeyValue(
    this.label,
    this.value, {
    super.key,
    this.bold = false,
    this.strong = false,
    this.tone = THTone.base,
    this.badge,
    this.copy = false,
    this.divider = false,
  });
  final String label;
  final String value;
  final bool bold;
  final bool strong;
  final THTone tone;
  final THBadgeKind? badge;
  final bool copy;

  /// Draws a hairline above the row. Prefer [THKeyValueGroup], which places
  /// the lines for you; keep this for rows that sit inside a hand-built list.
  final bool divider;

  /// Largest share of the row the label may take before it wraps. The value
  /// gets everything left, so long values (emails, addresses) stay readable.
  static const double _labelMaxShare = 0.42;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final labelStyle = (strong ? THType.title : THType.body).copyWith(
      fontSize: strong ? 16 : 14.5,
      color: strong ? c.text : c.textSoft,
    );
    final valueStyle = (strong ? THType.title : THType.body).copyWith(
      fontSize: strong ? 16 : 14.5,
      fontWeight: bold || strong ? FW.bold : null,
      color: _tone(c, tone),
    );
    return Container(
      padding: const EdgeInsets.symmetric(vertical: Space.s2),
      decoration: BoxDecoration(
        border: divider ? Border(top: BorderSide(color: c.line)) : null,
      ),
      child: LayoutBuilder(
        builder: (context, box) => Row(
          crossAxisAlignment: CrossAxisAlignment.center,
          spacing: Space.s3,
          children: [
            ConstrainedBox(
              constraints: BoxConstraints(
                maxWidth: box.maxWidth.isFinite
                    ? box.maxWidth * _labelMaxShare
                    : double.infinity,
              ),
              child: Text(label, style: labelStyle),
            ),
            if (badge != null)
              Expanded(
                child: Align(
                  alignment: AlignmentDirectional.centerEnd,
                  child: THBadge(value, kind: badge!),
                ),
              )
            else
              Expanded(
                child: Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  spacing: Space.s1_5,
                  children: [
                    Flexible(
                      child: Text(
                        value,
                        textAlign: TextAlign.end,
                        style: valueStyle,
                      ),
                    ),
                    if (copy)
                      Icon(
                        Icons.content_copy_rounded,
                        size: 15,
                        color: c.textBrand,
                      ),
                  ],
                ),
              ),
          ],
        ),
      ),
    );
  }
}

/// A run of [THKeyValue] rows with one hairline between each pair, so every
/// card reads the same. Put conditional rows straight in [children]; lines are
/// only drawn between rows that are actually shown. Rows inside must not set
/// `divider` themselves.
class THKeyValueGroup extends StatelessWidget {
  const THKeyValueGroup({super.key, required this.children});
  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        for (var i = 0; i < children.length; i++) ...[
          if (i > 0) Container(height: Radii.hairline, color: c.line),
          children[i],
        ],
      ],
    );
  }
}

class THProgress extends StatelessWidget {
  const THProgress({
    super.key,
    required this.steps,
    required this.done,
    this.current = false,
  });
  final int steps;
  final int done;
  final bool current;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Row(
      spacing: 5,
      children: [
        for (var i = 0; i < steps; i++)
          Expanded(
            child: Container(
              height: 6,
              decoration: BoxDecoration(
                color: i < done
                    ? c.success
                    : (i == done && current ? c.accent : c.track),
                borderRadius: BorderRadius.circular(3),
              ),
            ),
          ),
      ],
    );
  }
}

class THDots extends StatelessWidget {
  const THDots({super.key, required this.count, required this.on});
  final int count;
  final int on;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Row(
      mainAxisAlignment: MainAxisAlignment.center,
      spacing: Space.s2,
      children: [
        for (var i = 0; i < count; i++)
          AnimatedContainer(
            duration: THDurations.base,
            width: i == on ? 32 : 10,
            height: 10,
            decoration: BoxDecoration(
              color: i == on ? c.accent : c.track,
              borderRadius: BorderRadius.circular(5),
            ),
          ),
      ],
    );
  }
}

class THTimelineItem {
  const THTimelineItem(
    this.title, {
    this.subtitle,
    this.state = THTimelineState.todo,
  });
  final String title;
  final String? subtitle;
  final THTimelineState state;
}

class THTimeline extends StatelessWidget {
  const THTimeline({super.key, required this.items});
  final List<THTimelineItem> items;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Column(
      children: [
        for (var i = 0; i < items.length; i++)
          IntrinsicHeight(
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: Space.s3,
              children: [
                SizedBox(
                  width: 24,
                  child: Column(
                    children: [
                      Container(
                        width: 24,
                        height: 24,
                        alignment: Alignment.center,
                        decoration: BoxDecoration(
                          shape: BoxShape.circle,
                          color: switch (items[i].state) {
                            THTimelineState.done => c.success,
                            THTimelineState.cur => c.accentTint,
                            THTimelineState.todo => c.surface,
                          },
                          border: Border.all(
                            color: switch (items[i].state) {
                              THTimelineState.done => c.success,
                              THTimelineState.cur => c.accent,
                              THTimelineState.todo => c.line,
                            },
                            width: 2,
                          ),
                        ),
                        child: switch (items[i].state) {
                          THTimelineState.done => Icon(
                            Icons.check_rounded,
                            size: 12,
                            color: c.paper,
                          ),
                          THTimelineState.cur => Container(
                            width: 8,
                            height: 8,
                            decoration: BoxDecoration(
                              color: c.accent,
                              shape: BoxShape.circle,
                            ),
                          ),
                          THTimelineState.todo => null,
                        },
                      ),
                      if (i < items.length - 1)
                        Expanded(
                          child: Container(
                            width: 2,
                            color: items[i].state == THTimelineState.done
                                ? c.success
                                : c.line,
                          ),
                        ),
                    ],
                  ),
                ),
                Expanded(
                  child: Padding(
                    padding: EdgeInsets.only(
                      bottom: i < items.length - 1 ? Space.s4 : 0,
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          items[i].title,
                          style: THType.title.copyWith(fontSize: 14.5),
                        ),
                        if (items[i].subtitle != null)
                          Text(
                            items[i].subtitle!,
                            style: THType.meta.copyWith(color: c.textSoft),
                          ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
      ],
    );
  }
}

class THListRow extends StatelessWidget {
  const THListRow({
    super.key,
    required this.icon,
    required this.title,
    this.subtitle,
    this.badge,
    this.unread = false,
    this.flat = false,
    this.divider = false,
  });
  final IconData icon;
  final String title;
  final String? subtitle;
  final String? badge;
  final bool unread;
  final bool flat;
  final bool divider;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return thTestIdWrap(
      Container(
        padding: const EdgeInsets.all(Space.s3),
        decoration: BoxDecoration(
          color: flat ? null : c.surface,
          borderRadius: flat ? null : BorderRadius.circular(Radii.card),
          border: flat
              ? (divider ? Border(top: BorderSide(color: c.line)) : null)
              : Border.all(color: c.line),
        ),
        child: Row(
          spacing: Space.s3,
          children: [
            Container(
              width: Sizes.buttonSm,
              height: Sizes.buttonSm,
              decoration: BoxDecoration(
                color: c.tintBrand,
                borderRadius: BorderRadius.circular(Radii.control - 2),
              ),
              child: Icon(icon, size: 20, color: c.textBrand),
            ),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(title, style: THType.title.copyWith(fontSize: 15)),
                  if (subtitle != null)
                    Text(
                      subtitle!,
                      style: THType.meta.copyWith(color: c.textSoft),
                    ),
                ],
              ),
            ),
            if (badge != null)
              THBadge(
                badge!,
                kind: badge == 'Verified' ? THBadgeKind.ok : THBadgeKind.accent,
              )
            else if (unread)
              Container(
                width: 9,
                height: 9,
                decoration: BoxDecoration(
                  color: c.accent,
                  shape: BoxShape.circle,
                ),
              )
            else
              Icon(Icons.chevron_right_rounded, size: 18, color: c.textSoft),
          ],
        ),
      ),
      key,
    );
  }
}

class THBubble extends StatelessWidget {
  const THBubble(this.text, {super.key, this.mine = false, this.time = ''});
  final String text;
  final bool mine;
  final String time;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Align(
      alignment: mine ? Alignment.centerRight : Alignment.centerLeft,
      child: ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: MediaQuery.sizeOf(context).width * 0.8,
        ),
        child: Column(
          crossAxisAlignment: mine
              ? CrossAxisAlignment.end
              : CrossAxisAlignment.start,
          children: [
            Container(
              padding: const EdgeInsets.symmetric(
                horizontal: Space.s3_5,
                vertical: Space.s2_5,
              ),
              decoration: BoxDecoration(
                color: mine ? c.brand : c.surface,
                border: mine ? null : Border.all(color: c.line),
                borderRadius: BorderRadius.only(
                  topLeft: const Radius.circular(18),
                  topRight: const Radius.circular(18),
                  bottomLeft: Radius.circular(mine ? 18 : 6),
                  bottomRight: Radius.circular(mine ? 6 : 18),
                ),
              ),
              child: Text(
                text,
                style: THType.body.copyWith(color: mine ? c.onBrand : c.text),
              ),
            ),
            if (time.isNotEmpty)
              Padding(
                padding: const EdgeInsets.fromLTRB(6, 3, 6, 0),
                child: Text(
                  time,
                  style: THType.meta.copyWith(fontSize: 11, color: c.textSoft),
                ),
              ),
          ],
        ),
      ),
    );
  }
}

class THStars extends StatelessWidget {
  const THStars(this.value, {super.key, this.size = 16});
  final int value;
  final double size;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Row(
      mainAxisAlignment: MainAxisAlignment.center,
      spacing: Space.s1,
      children: [
        for (var i = 0; i < 5; i++)
          Icon(
            Icons.star_rounded,
            size: size,
            color: i < value ? c.accent : c.track,
          ),
      ],
    );
  }
}

class THBars extends StatelessWidget {
  const THBars({super.key, required this.values, required this.labels});
  final List<double> values;
  final List<String> labels;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return SizedBox(
      height: 110,
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.end,
        spacing: Space.s2_5,
        children: [
          for (var i = 0; i < values.length; i++)
            Expanded(
              child: Column(
                mainAxisAlignment: MainAxisAlignment.end,
                spacing: Space.s1_5,
                children: [
                  Flexible(
                    child: FractionallySizedBox(
                      heightFactor: values[i] / 100,
                      child: Container(
                        decoration: BoxDecoration(
                          color: i == 5 ? c.accent : c.tintBrand,
                          borderRadius: BorderRadius.circular(8),
                        ),
                      ),
                    ),
                  ),
                  Text(
                    labels[i],
                    style: THType.label.copyWith(
                      fontSize: 11,
                      letterSpacing: 0,
                      fontWeight: FW.medium,
                      color: c.textSoft,
                    ),
                  ),
                ],
              ),
            ),
        ],
      ),
    );
  }
}

class THDivider extends StatelessWidget {
  const THDivider({super.key, this.label});
  final String? label;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final line = Expanded(child: Container(height: 1, color: c.line));
    return Row(
      spacing: Space.s3,
      children: [
        line,
        if (label != null) ...[
          Text(label!, style: THType.meta.copyWith(color: c.textSoft)),
          line,
        ],
      ],
    );
  }
}

// ───────────────────────────── media & custom paint ─────────────────────────────
class THPhotoStrip extends StatelessWidget {
  const THPhotoStrip({super.key, this.count = 3});
  final int count;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final fills = [c.tintBrand, c.accentTint, c.surfaceAlt];
    return Row(
      spacing: Space.s2_5,
      children: [
        for (var i = 0; i < count; i++)
          Expanded(
            child: AspectRatio(
              aspectRatio: 1,
              child: Container(
                decoration: BoxDecoration(
                  color: fills[i % fills.length],
                  borderRadius: BorderRadius.circular(Radii.control),
                  border: Border.all(color: c.line),
                ),
                child: Icon(
                  Icons.photo_camera_rounded,
                  size: 22,
                  color: c.textBrand,
                ), // replace with Image.network in the app
              ),
            ),
          ),
      ],
    );
  }
}

class THIllustration extends StatelessWidget {
  const THIllustration(this.icon, {super.key});
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Container(
      height: 300,
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        borderRadius: BorderRadius.circular(Radii.sheet),
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [c.tintBrand, c.surfaceAlt],
        ),
      ),
      child: Stack(
        alignment: Alignment.center,
        children: [
          Positioned(
            top: -60,
            right: -70,
            child: Container(
              width: 220,
              height: 220,
              decoration: BoxDecoration(
                color: c.heroGlow,
                shape: BoxShape.circle,
              ),
            ),
          ),
          Positioned(
            bottom: 30,
            left: 20,
            child: Container(
              width: 160,
              height: 160,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                border: Border.all(
                  color: c.brand.withValues(alpha: 0.35),
                  width: 2,
                ),
              ),
            ),
          ),
          Container(
            width: 112,
            height: 112,
            decoration: BoxDecoration(
              color: c.brand,
              borderRadius: BorderRadius.circular(36),
            ),
            child: Icon(icon, size: 54, color: c.onBrand),
          ),
        ],
      ),
    );
  }
}

class THMapPlaceholder extends StatelessWidget {
  const THMapPlaceholder({super.key});

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Container(
      height: 120,
      clipBehavior: Clip.antiAlias,
      decoration: BoxDecoration(
        color: c.surfaceAlt,
        borderRadius: BorderRadius.circular(Radii.card),
        border: Border.all(color: c.line),
      ),
      child: CustomPaint(
        painter: _GridPainter(c.line),
        child: Center(
          child: Container(
            width: 46,
            height: 46,
            decoration: BoxDecoration(
              color: c.accent,
              borderRadius: BorderRadius.circular(Radii.control),
            ),
            child: Icon(Icons.place_rounded, size: 28, color: c.onAccent),
          ),
        ),
      ),
    );
  }
}

class _GridPainter extends CustomPainter {
  _GridPainter(this.color);
  final Color color;
  @override
  void paint(Canvas canvas, Size size) {
    final p = Paint()
      ..color = color
      ..strokeWidth = 1;
    for (double x = 24; x < size.width; x += 24) {
      canvas.drawLine(Offset(x, 0), Offset(x, size.height), p);
    }
    for (double y = 24; y < size.height; y += 24) {
      canvas.drawLine(Offset(0, y), Offset(size.width, y), p);
    }
  }

  @override
  bool shouldRepaint(_GridPainter old) => old.color != color;
}

class THDashBox extends StatelessWidget {
  const THDashBox({
    super.key,
    required this.icon,
    required this.title,
    this.subtitle,
  });
  final IconData icon;
  final String title;
  final String? subtitle;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return CustomPaint(
      painter: _DashedRRect(color: c.brand, radius: Radii.tile),
      child: Container(
        padding: const EdgeInsets.symmetric(
          horizontal: Space.s4,
          vertical: Space.s3_5,
        ),
        decoration: BoxDecoration(
          color: c.tintBrand,
          borderRadius: BorderRadius.circular(Radii.tile),
        ),
        child: Row(
          spacing: Space.s3,
          children: [
            Icon(icon, size: 22, color: c.textBrand),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    style: THType.body.copyWith(
                      fontWeight: FW.semibold,
                      fontSize: 14.5,
                      color: c.textBrand,
                    ),
                  ),
                  if (subtitle != null)
                    Text(
                      subtitle!,
                      style: THType.meta.copyWith(
                        fontSize: 12.5,
                        color: c.textBrand,
                      ),
                    ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _DashedRRect extends CustomPainter {
  _DashedRRect({required this.color, required this.radius});
  final Color color;
  final double radius;
  @override
  void paint(Canvas canvas, Size size) {
    final path = Path()
      ..addRRect(
        RRect.fromRectAndRadius(Offset.zero & size, Radius.circular(radius)),
      );
    final paint = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1.5;
    for (final PathMetric m in path.computeMetrics()) {
      for (double d = 0; d < m.length; d += 10) {
        canvas.drawPath(m.extractPath(d, math.min(d + 6, m.length)), paint);
      }
    }
  }

  @override
  bool shouldRepaint(_DashedRRect old) => old.color != color;
}

class THRing extends StatelessWidget {
  const THRing({
    super.key,
    required this.value,
    required this.caption,
    required this.percent,
  });
  final String value;
  final String caption;
  final double percent;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Center(
      child: SizedBox(
        width: 164,
        height: 164,
        child: CustomPaint(
          painter: _RingPainter(
            track: c.track,
            arc: c.accent,
            percent: percent,
          ),
          child: Center(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                THText(value, style: THTextStyle.moneyLg),
                THText(
                  caption,
                  style: THTextStyle.meta,
                  tone: THTone.soft,
                  size: 12,
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _RingPainter extends CustomPainter {
  _RingPainter({required this.track, required this.arc, required this.percent});
  final Color track;
  final Color arc;
  final double percent;
  @override
  void paint(Canvas canvas, Size size) {
    const w = 12.0;
    final rect = Rect.fromLTWH(w / 2, w / 2, size.width - w, size.height - w);
    final p = Paint()
      ..style = PaintingStyle.stroke
      ..strokeWidth = w
      ..strokeCap = StrokeCap.round;
    canvas.drawArc(rect, 0, math.pi * 2, false, p..color = track);
    canvas.drawArc(
      rect,
      -math.pi / 2,
      math.pi * 2 * percent,
      false,
      p..color = arc,
    );
  }

  @override
  bool shouldRepaint(_RingPainter old) =>
      old.percent != percent || old.arc != arc || old.track != track;
}

/// Brand glyph for the "new request" action: a hunter's crosshair with a plus at its centre.
/// 24-unit grid, stroke style matches the Material rounded set.
class THHuntGlyph extends StatelessWidget {
  const THHuntGlyph({super.key, this.size = 30, required this.color});
  final double size;
  final Color color;

  @override
  Widget build(BuildContext context) =>
      CustomPaint(size: Size.square(size), painter: _HuntPainter(color));
}

class _HuntPainter extends CustomPainter {
  _HuntPainter(this.color);
  final Color color;
  @override
  void paint(Canvas canvas, Size size) {
    final s = size.width / 24;
    final p = Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1.9 * s
      ..strokeCap = StrokeCap.round;
    canvas.drawCircle(Offset(12 * s, 12 * s), 7 * s, p);
    for (final seg in const [
      [12.0, 1.5, 12.0, 4.5],
      [12.0, 19.5, 12.0, 22.5],
      [1.5, 12.0, 4.5, 12.0],
      [19.5, 12.0, 22.5, 12.0],
      [12.0, 9.0, 12.0, 15.0],
      [9.0, 12.0, 15.0, 12.0],
    ]) {
      canvas.drawLine(
        Offset(seg[0] * s, seg[1] * s),
        Offset(seg[2] * s, seg[3] * s),
        p,
      );
    }
  }

  @override
  bool shouldRepaint(_HuntPainter old) => old.color != color;
}

/// The mark on the Post job tile: the brand logo, tinted to [color].
class THPostJobMark extends StatelessWidget {
  const THPostJobMark({super.key, required this.size, required this.color});
  final double size;
  final Color color;

  @override
  Widget build(BuildContext context) => SvgPicture.asset(
    'assets/brand/logo/logo-white.svg',
    width: size,
    height: size,
    colorFilter: ColorFilter.mode(color, BlendMode.srcIn),
    excludeFromSemantics: true,
  );
}

class ThBrandMark extends StatelessWidget {
  const ThBrandMark({
    super.key,
    this.size = Sizes.brandMark,
    this.onDark = false,
  });

  final double size;
  final bool onDark;

  @override
  Widget build(BuildContext context) {
    final isDark = onDark || Theme.of(context).brightness == Brightness.dark;
    final asset = isDark
        ? 'assets/brand/logo/logo-white.svg'
        : 'assets/brand/logo/logo.svg';
    return SvgPicture.asset(
      asset,
      width: size,
      height: size,
      excludeFromSemantics: true,
    );
  }
}

class THWordmark extends StatelessWidget {
  const THWordmark({super.key, this.large = false});
  final bool large;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    return Text.rich(
      TextSpan(
        children: [
          TextSpan(
            text: 'Tradie',
            style: TextStyle(color: large ? c.onHero : c.textBrand),
          ),
          TextSpan(
            text: 'Hunter',
            style: TextStyle(color: large ? c.heroGold : c.accentText),
          ),
        ],
      ),
      textAlign: large ? TextAlign.center : TextAlign.start,
      style: TextStyle(
        fontFamily: THFonts.display,
        fontWeight: FW.extrabold,
        fontSize: large ? 40 : 22,
        letterSpacing: large ? -1 : -0.3,
      ),
    );
  }
}

// ───────────────────────────── chrome ─────────────────────────────
class THAppBar extends StatelessWidget implements PreferredSizeWidget {
  const THAppBar({
    super.key,
    required this.title,
    this.subtitle,
    this.actions = const <Widget>[],
    this.showBack = true,
    this.leading,
  });
  final String title;
  final String? subtitle;

  /// Trailing widgets (icon buttons, text actions) rendered after the title.
  final List<Widget> actions;

  /// Whether the default back button is shown when [leading] is null.
  final bool showBack;

  /// Overrides the default back button entirely (e.g. an avatar).
  final Widget? leading;

  @override
  Size get preferredSize => const Size.fromHeight(64);

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final Widget? start =
        leading ??
        (showBack
            ? THIconButton(
                icon: Icons.arrow_back_rounded,
                semanticLabel: 'Back',
                onPressed: () => Navigator.maybePop(context),
              )
            : null);
    return thTestIdWrap(
      Material(
        color: c.paper,
        child: SafeArea(
          bottom: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(
              Sizes.gutter,
              Space.s1_5,
              Sizes.gutter,
              Space.s2_5,
            ),
            child: Row(
              spacing: Space.s3,
              children: [
                ?start,
                Expanded(
                  // FittedBox keeps large accessibility text scales inside the
                  // fixed 64dp bar (identity at 1.0x — content always fits and
                  // stays left-aligned exactly as before).
                  child: FittedBox(
                    fit: BoxFit.scaleDown,
                    alignment: Alignment.centerLeft,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Text(
                          title,
                          style: THType.title.copyWith(color: c.text),
                        ),
                        if (subtitle != null)
                          Text(
                            subtitle!,
                            style: THType.meta.copyWith(color: c.textSoft),
                          ),
                      ],
                    ),
                  ),
                ),
                ...actions,
              ],
            ),
          ),
        ),
      ),
      key,
    );
  }
}

class THStickyBar extends StatelessWidget {
  const THStickyBar({
    super.key,
    required this.children,
    this.stackAtScale = 1.3,
  });
  final List<Widget> children;
  final double stackAtScale;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final barColor = Color.alphaBlend(c.glass, c.paper);
    final textScale = MediaQuery.textScalerOf(context).scale(1.0);
    final shouldStack = children.length > 1 && textScale >= stackAtScale;

    Widget content;
    if (shouldStack) {
      content = Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: Space.s2,
        children: children.map((child) {
          if (child is Expanded) return child.child;
          if (child is Flexible) return child.child;
          return child;
        }).toList(),
      );
    } else {
      content = Row(
        spacing: Space.s2_5,
        children: children.map((child) {
          // Wrap bare (non-flex) children in Expanded so full-width
          // THButtons don't overflow. Callers that already pass Expanded
          // or Flexible are left as-is.
          if (child is Expanded || child is Flexible) return child;
          return Expanded(child: child);
        }).toList(),
      );
    }

    return Material(
      color: barColor,
      child: DecoratedBox(
        decoration: BoxDecoration(
          border: Border(top: BorderSide(color: c.line)),
        ),
        child: Padding(
          padding: EdgeInsets.fromLTRB(
            Sizes.gutter,
            Space.s3_5,
            Sizes.gutter,
            Space.s3 + MediaQuery.paddingOf(context).bottom,
          ),
          child: content,
        ),
      ),
    );
  }
}

/// Bottom padding a scrolling list needs above the end of its content so the
/// last item is not flush with the [THDock]. The dock is a full-bleed bar laid
/// out *below* the routed content (see [ThShell] and [THScaffold]), so content
/// already ends where the bar begins: this is breathing room only
/// ([Sizes.dockClearance]), with no dock height and no home-indicator inset.
double thDockClearance(BuildContext context) => Sizes.dockClearance;

/// The icon of a dock or rail tab. The selected one sits on a brand-tint pill;
/// the pill's space is kept when unselected, so nothing moves on a tab change.
class THNavIcon extends StatelessWidget {
  const THNavIcon({
    super.key,
    required this.selected,
    required this.horizontalPadding,
    required this.child,
  });
  final bool selected;
  final double horizontalPadding;
  final Widget child;

  @override
  Widget build(BuildContext context) => Container(
    padding: EdgeInsets.symmetric(
      horizontal: horizontalPadding,
      vertical: Space.s1,
    ),
    decoration: selected
        ? BoxDecoration(
            color: context.th.tintBrand,
            borderRadius: BorderRadius.circular(Radii.pill),
          )
        : null,
    child: child,
  );
}

/// The bottom navigation bar (S-01, revised): full-bleed, flush with the
/// bottom edge, opaque, one 1 px top hairline. Homeowner has five equal slots
/// (Home, Jobs, Post job, Chat, Profile) with Post job as the centre slot;
/// tradie has four. It pads itself by the home-indicator inset, so callers must
/// not wrap it in a SafeArea. Between 744 and 1023 px the bar stays full width
/// but its slots are centred in a [Sizes.dockMaxContent] column.
class THDock extends StatelessWidget {
  const THDock({
    super.key,
    required this.role,
    this.active,
    this.onSelected,
    this.onNewRequest,
    this.badges = const <THDockTab, int>{},
  });
  final THDockRole role;
  final THDockTab? active;
  final ValueChanged<THDockTab>? onSelected;
  final VoidCallback? onNewRequest;

  /// Unread counts per tab (e.g. chat badge from GET /api/chat/conversations).
  /// Counts > 99 render as "99+". Empty map = no badges (mockup default).
  final Map<THDockTab, int> badges;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    // Opaque (S-01): `glass` is 82-86% alpha, so list rows showed through the
    // bar. Composite it over the page colour instead of blurring.
    final barColor = Color.alphaBlend(c.glass, c.paper);

    // Only the label is clamped (audit P4-13d); the Semantics label and every
    // other text on screen keep the user's full text scale.
    Widget label(String text, Color color, {bool selected = false}) =>
        MediaQuery.withClampedTextScaling(
          maxScaleFactor: Sizes.dockLabelMaxScale,
          child: Text(
            text,
            maxLines: 1,
            softWrap: false,
            textAlign: TextAlign.center,
            style: THType.label.copyWith(
              fontSize: 10.5,
              letterSpacing: 0,
              fontWeight: selected ? FW.bold : FW.medium,
              color: color,
            ),
          ),
        );

    // Every slot shares one layout: a Sizes.dockPost-high icon area (icon or
    // Post job tile centred in it) and a label below, so icons and labels sit
    // on common baselines.
    Widget slot({required Widget icon, required Widget text}) => Column(
      mainAxisSize: MainAxisSize.min,
      mainAxisAlignment: MainAxisAlignment.center,
      spacing: 2,
      children: [
        SizedBox(
          height: Sizes.dockPost,
          child: Center(child: icon),
        ),
        text,
      ],
    );

    // [name] is the spoken name when the visible label is a shorter form.
    Widget item(THDockTab t, IconData icon, String text, {String? name}) {
      final on = t == active;
      final count = badges[t] ?? 0;
      final badge = count > 0 ? (count > 99 ? '99+' : '$count') : null;
      final (dockKey, dockId) = switch (t) {
        THDockTab.home => (const Key('dock_home'), 'dock_home'),
        THDockTab.jobs => (const Key('dock_jobs'), 'dock_jobs'),
        THDockTab.chat => (const Key('dock_chat'), 'dock_chat'),
        THDockTab.profile => (const Key('dock_profile'), 'dock_profile'),
        THDockTab.notifications => (
          const Key('dock_notifications'),
          'dock_notifications',
        ),
      };
      final color = on ? c.textBrand : c.textSoft;
      return Expanded(
        child: Semantics(
          button: true,
          selected: on,
          identifier: dockId,
          label: count > 0 ? '${name ?? text}, $count unread' : name ?? text,
          excludeSemantics: name != null,
          onTap: name == null || onSelected == null
              ? null
              : () => onSelected!(t),
          child: InkWell(
            key: dockKey,
            onTap: onSelected == null ? null : () => onSelected!(t),
            borderRadius: BorderRadius.circular(Radii.control),
            child: slot(
              icon: THNavIcon(
                selected: on,
                horizontalPadding: Space.s4,
                child: Stack(
                  clipBehavior: Clip.none,
                  children: [
                    THGlyph(icon, size: 22, color: color, filled: on),
                    if (badge != null)
                      Positioned(
                        top: -4,
                        right: -8,
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: Space.s1,
                            vertical: 1,
                          ),
                          decoration: BoxDecoration(
                            color: c.accent,
                            borderRadius: BorderRadius.circular(Radii.pill),
                            // Same colour as the bar so the badge reads as cut out.
                            border: Border.all(
                              color: barColor,
                              width: Sizes.borderStrong,
                            ),
                          ),
                          child: Text(
                            badge,
                            style: THType.label.copyWith(
                              fontSize: 9.5,
                              letterSpacing: 0,
                              color: c.onAccent,
                            ),
                          ),
                        ),
                      ),
                  ],
                ),
              ),
              text: label(text, color, selected: on),
            ),
          ),
        ),
      );
    }

    // The one gold action. In the row like the other items: no translate, no
    // overflow past the bar, no ring. Icon-only (no title) and centred
    // vertically in the dock; the semantics label keeps it accessible.
    final post = Expanded(
      child: Semantics(
        button: true,
        identifier: 'post_job_fab',
        label: 'New request',
        excludeSemantics: true,
        child: InkWell(
          // Same key as the v1 FAB (Key('post_job_fab')) so integration
          // helpers survive the shell swap.
          key: const Key('post_job_fab'),
          onTap: onNewRequest,
          borderRadius: BorderRadius.circular(Radii.control),
          child: Center(
            child: Container(
              width: Sizes.fab,
              height: Sizes.fab,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                color: c.accent,
                borderRadius: BorderRadius.circular(Radii.control),
              ),
              child: THPostJobMark(size: Sizes.dockPostMark, color: c.onAccent),
            ),
          ),
        ),
      ),
    );

    return Material(
      color: barColor,
      child: DecoratedBox(
        decoration: BoxDecoration(
          border: Border(top: BorderSide(color: c.line)),
        ),
        child: Padding(
          padding: EdgeInsets.only(
            bottom: MediaQuery.viewPaddingOf(context).bottom,
          ),
          child: Center(
            heightFactor: 1,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: Sizes.dockMaxContent),
              child: SizedBox(
                height: Sizes.dock,
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    item(THDockTab.home, Icons.home_rounded, 'Home'),
                    item(THDockTab.jobs, Icons.work_rounded, 'Jobs'),
                    if (role == THDockRole.homeowner) post,
                    item(THDockTab.chat, Icons.chat_bubble_rounded, 'Chat'),
                    if (role == THDockRole.tradie)
                      item(
                        THDockTab.notifications,
                        Icons.notifications_rounded,
                        'Alerts',
                        name: 'Notifications',
                      ),
                    item(THDockTab.profile, Icons.person_rounded, 'Profile'),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Marks a subtree as a pane embedded in a larger screen (wide master-detail,
/// plan 5.10). [THScaffold] drops its own [THScaffold.dock] inside it.
class ThEmbeddedPane extends InheritedWidget {
  const ThEmbeddedPane({super.key, required super.child});

  static bool isEmbedded(BuildContext context) =>
      context.getInheritedWidgetOfExactType<ThEmbeddedPane>() != null;

  @override
  bool updateShouldNotify(ThEmbeddedPane oldWidget) => false;
}

class THScaffold extends StatelessWidget {
  const THScaffold({
    super.key,
    required this.body,
    this.appBar,
    this.dock,
    this.stickyBar,
    this.scrollable = true,
    this.heroBackground = false,
    this.bottomClearance,
  });
  final Widget body;
  final PreferredSizeWidget? appBar;
  final Widget? dock;
  final Widget? stickyBar;
  final bool scrollable;
  final bool heroBackground;

  /// Overrides the default bottom body clearance — used by screens hosted in
  /// the v2 shell, whose dock comes from [ThShell] instead of [dock].
  final double? bottomClearance;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    // A detail screen hosted in a master-detail pane must not draw its own
    // dock: the shell already owns navigation (plan 5.10).
    final dock = ThEmbeddedPane.isEmbedded(context) ? null : this.dock;
    final clearance = dock != null
        ? Sizes.dockClearance
        : (bottomClearance ??
              (stickyBar != null
                  ? Sizes.stickyClearance + Space.s3
                  : Space.s6));
    final padded = Padding(
      padding: EdgeInsets.fromLTRB(
        Sizes.gutter,
        Space.s1_5,
        Sizes.gutter,
        clearance,
      ),
      child: body,
    );
    final content = SafeArea(
      bottom: false,
      child: scrollable ? SingleChildScrollView(child: padded) : padded,
    );
    final scaffold = thTestIdWrap(
      Scaffold(
        backgroundColor: heroBackground ? Colors.transparent : c.paper,
        appBar: appBar,
        body: dock != null
            // Dock below the content (not overlaid) so the scroll area ends
            // where the bar begins and nothing renders behind it.
            ? Column(
                children: [
                  Expanded(
                    child: Stack(
                      children: [
                        Positioned.fill(child: content),
                        if (stickyBar != null)
                          Positioned(
                            left: 0,
                            right: 0,
                            bottom: 0,
                            child: stickyBar!,
                          ),
                      ],
                    ),
                  ),
                  dock,
                ],
              )
            : Stack(
                children: [
                  Positioned.fill(child: content),
                  if (stickyBar != null)
                    Positioned(left: 0, right: 0, bottom: 0, child: stickyBar!),
                ],
              ),
      ),
      key,
    );
    if (!heroBackground) return scaffold;
    return Container(
      decoration: BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [c.heroStart, c.heroEnd],
        ),
      ),
      child: scaffold,
    );
  }
}
