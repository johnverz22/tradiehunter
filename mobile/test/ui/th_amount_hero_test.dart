// THAmountHero: figure beside the details when it fits, under them when it does
// not, and never cut, wrapped or pushed off a small phone.
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/design/th_tokens.dart';
import 'package:fixo/ui/design/th_widgets.dart';
import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter_test/flutter_test.dart';

import 'phase3_test_setup.dart';

const _first = r'Labour · 2 h × $85';
const _last = 'NZD · incl. GST';

Future<void> _pump(
  WidgetTester tester,
  String amount, {
  required double width,
  double scale = 1.0,
}) async {
  tester.view.physicalSize = Size(width, 800);
  tester.view.devicePixelRatio = 1.0;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    MaterialApp(
      builder: (context, app) => MediaQuery(
        data: MediaQuery.of(context)
            .copyWith(textScaler: TextScaler.linear(scale)),
        child: app!,
      ),
      home: ThScope(
        child: Scaffold(
          body: SingleChildScrollView(
            padding: const EdgeInsets.all(Sizes.gutter),
            child: THAmountHero(
              eyebrow: 'AMOUNT TO PAY',
              amount: amount,
              details: const [_first, _last],
            ),
          ),
        ),
      ),
    ),
  );
  await tester.pump();
}

void _expectStacked(WidgetTester tester, String amount) {
  expect(
    tester.getRect(find.text(amount)).top,
    greaterThanOrEqualTo(tester.getRect(find.text(_last)).bottom),
  );
}

void main() {
  setUpAll(loadPhase3Fixtures);

  testWidgets('a short amount sits to the right of the details', (
    tester,
  ) async {
    await _pump(tester, r'$85.00', width: 393);
    final amount = tester.getRect(find.text(r'$85.00'));
    expect(
      amount.left,
      greaterThanOrEqualTo(tester.getRect(find.text(_first)).right),
    );
    expect(tester.takeException(), isNull);
  });

  testWidgets('a long amount moves under the details on a narrow phone', (
    tester,
  ) async {
    await _pump(tester, r'$12,450.00', width: 320);
    _expectStacked(tester, r'$12,450.00');
    expect(tester.takeException(), isNull);
  });

  testWidgets('large text stacks even a short amount', (tester) async {
    await _pump(tester, r'$85.00', width: 393, scale: 2);
    _expectStacked(tester, r'$85.00');
    expect(tester.takeException(), isNull);
  });

  testWidgets(r'$12,450.00 fits whole at 320 px and 2.0 text', (tester) async {
    await _pump(tester, r'$12,450.00', width: 320, scale: 2);
    expect(tester.takeException(), isNull);
    _expectStacked(tester, r'$12,450.00');

    final amount = tester.getRect(find.text(r'$12,450.00'));
    const inset = Sizes.gutter + Space.s5;
    expect(amount.left, greaterThanOrEqualTo(inset - 0.5));
    expect(amount.right, lessThanOrEqualTo(320 - inset + 0.5));

    // One line, at its full natural width before being scaled to fit.
    final text = tester.renderObject<RenderParagraph>(find.text(r'$12,450.00'));
    expect(
      text.size.width,
      greaterThanOrEqualTo(text.getMaxIntrinsicWidth(double.infinity) - 0.5),
    );
  });
}
