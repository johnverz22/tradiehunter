// ThChoicePills: tappable pill row for v2 screens (migration plan 4.1 #4).
//
// The generated `THPills` in th_widgets.dart is display-only (no onTap, no
// selected semantics). That file stays a copy of the generated design source,
// so the interactive variant lives here in lib/ui/shared/ and reuses the same
// visual tokens. Each pill gets its own Key and a 44px tap target; state is
// exposed to screen readers through Semantics(button/selected/label).
import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart'
    show OverflowBoxFit, RenderAbstractViewport;

import '../design/th_test_id.dart';
import '../design/th_tokens.dart';
import 'th_fade_end.dart';

class ThChoicePillItem {
  const ThChoicePillItem({
    required this.label,
    this.key,
    this.selected = false,
    this.icon,
    this.onSelected,
    this.dividerBefore = false,
  });

  final String label;
  final Key? key;
  final bool selected;
  final IconData? icon;
  final VoidCallback? onSelected;

  /// Draws a thin vertical rule before this pill, separating two groups that
  /// behave differently (e.g. one-of sort and combinable filters). Only used
  /// by the scrollable layout.
  final bool dividerBefore;
}

class ThChoicePills extends StatelessWidget {
  const ThChoicePills({
    super.key,
    required this.items,
    this.singleRow = false,
    this.scrollable = false,
    this.gutter = 0,
    this.bleed = false,
  }) : assert(!(singleRow && scrollable));

  final List<ThChoicePillItem> items;

  /// Lay every pill out on one row, sharing the width equally. Labels scale
  /// down rather than wrap, so a short fixed set (e.g. the post-job timing
  /// choices) never spills onto a second line.
  final bool singleRow;

  /// One row of natural-width pills that scrolls sideways, with a fade on the
  /// trailing edge. Pills are never shrunk or truncated.
  final bool scrollable;

  /// Screen gutter placed inside the scroll view, so pills slide to the edge.
  final double gutter;

  /// Set when the parent already pads by [gutter]: the scroller then paints
  /// out to the screen edge. Touches inside the gutter itself are not hit
  /// tested, because they fall outside the parent's bounds.
  final bool bleed;

  @override
  Widget build(BuildContext context) {
    if (scrollable) {
      final row = _ScrollingPills(items: items, gutter: gutter);
      return thTestIdWrap(
        bleed
            ? LayoutBuilder(
                builder: (context, constraints) {
                  final width = constraints.maxWidth + gutter * 2;
                  return OverflowBox(
                    fit: OverflowBoxFit.deferToChild,
                    minWidth: width,
                    maxWidth: width,
                    child: row,
                  );
                },
              )
            : row,
        key,
      );
    }
    if (singleRow) {
      return thTestIdWrap(
        Row(
          spacing: Space.s2,
          children: [
            for (final item in items)
              Expanded(child: _Pill(item: item, fill: true)),
          ],
        ),
        key,
      );
    }
    return thTestIdWrap(
      Wrap(
        spacing: Space.s2,
        runSpacing: Space.s2,
        children: [for (final item in items) _Pill(item: item)],
      ),
      key,
    );
  }
}

class _ScrollingPills extends StatefulWidget {
  const _ScrollingPills({required this.items, required this.gutter});

  final List<ThChoicePillItem> items;
  final double gutter;

  @override
  State<_ScrollingPills> createState() => _ScrollingPillsState();
}

class _ScrollingPillsState extends State<_ScrollingPills> {
  final _controller = ScrollController();
  final _pillKeys = <GlobalKey>[];

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _revealSelected());
  }

  /// Scrolls just far enough to show the first selected pill clear of the
  /// fade. Moves only this row, never an enclosing vertical scroller.
  void _revealSelected() {
    if (!mounted || !_controller.hasClients) return;
    final index = widget.items.indexWhere((item) => item.selected);
    if (index < 0 || index >= _pillKeys.length) return;
    final box = _pillKeys[index].currentContext?.findRenderObject();
    if (box == null) return;
    final end = RenderAbstractViewport.of(box).getOffsetToReveal(box, 1).offset;
    final position = _controller.position;
    final target = (end + Space.s6).clamp(0.0, position.maxScrollExtent);
    if (target > position.pixels) _controller.jumpTo(target);
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final items = widget.items;
    while (_pillKeys.length < items.length) {
      _pillKeys.add(GlobalKey());
    }
    return ThFadeEnd(
      child: SingleChildScrollView(
        controller: _controller,
        scrollDirection: Axis.horizontal,
        padding: EdgeInsetsDirectional.only(
          start: widget.gutter,
          end: math.max(widget.gutter, Space.s6),
        ),
        child: Row(
          spacing: Space.s2,
          children: [
            for (var i = 0; i < items.length; i++) ...[
              if (items[i].dividerBefore)
                SizedBox(
                  height: Space.s6,
                  child: VerticalDivider(
                    width: Sizes.borderStrong,
                    thickness: Sizes.borderStrong,
                    color: context.th.line,
                  ),
                ),
              KeyedSubtree(
                key: _pillKeys[i],
                child: _Pill(item: items[i]),
              ),
            ],
          ],
        ),
      ),
    );
  }
}

class _Pill extends StatelessWidget {
  const _Pill({required this.item, this.fill = false});

  final ThChoicePillItem item;
  final bool fill;

  @override
  Widget build(BuildContext context) {
    final c = context.th;
    final selected = item.selected;
    final radius = BorderRadius.circular(Radii.pill);
    final foreground = selected ? c.onBrand : c.text;

    return Semantics(
      button: true,
      selected: selected,
      identifier: thTestId(item.key),
      label: item.label,
      excludeSemantics: true,
      child: Material(
        color: selected ? c.brand : c.surface,
        shape: RoundedRectangleBorder(
          borderRadius: radius,
          side: BorderSide(color: selected ? c.brand : c.line),
        ),
        child: InkWell(
          key: item.key,
          onTap: item.onSelected,
          borderRadius: radius,
          child: ConstrainedBox(
            constraints: const BoxConstraints(minHeight: Sizes.buttonSm),
            child: Padding(
              padding: EdgeInsets.symmetric(
                horizontal: fill ? Space.s2 : Space.s3_5,
                vertical: Space.s2,
              ),
              child: fill
                  ? Center(
                      child: FittedBox(
                        fit: BoxFit.scaleDown,
                        child: Text(
                          item.label,
                          maxLines: 1,
                          style: THType.meta.copyWith(
                            fontWeight: FW.medium,
                            color: foreground,
                          ),
                        ),
                      ),
                    )
                  : Row(
                      mainAxisSize: MainAxisSize.min,
                      spacing: Space.s1_5,
                      children: [
                        if (item.icon != null)
                          Icon(
                            item.icon,
                            size: Sizes.iconSm,
                            color: foreground,
                          ),
                        Flexible(
                          child: Text(
                            item.label,
                            style: THType.meta.copyWith(
                              fontWeight: FW.medium,
                              color: foreground,
                            ),
                          ),
                        ),
                      ],
                    ),
            ),
          ),
        ),
      ),
    );
  }
}
