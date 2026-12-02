// 13b R2 follow-up: the homeowner's tradie card shows the server's "why this
// tradie" lines, at most two, and draws nothing when there are none.
import 'package:fixo/models/marketplace.dart';
import 'package:fixo/ui/design/th_scope.dart';
import 'package:fixo/ui/homeowner/ho_tradie_card.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

TradieListEntry _entry({List<Map<String, String>>? reasons}) =>
    TradieListEntry.fromJson({
      'tradieId': 't1',
      'name': 'Aroha Plumbing',
      'initials': 'AP',
      'distanceKm': 2.4,
      if (reasons != null) 'reasons': reasons,
    });

Future<void> _pump(WidgetTester tester, TradieListEntry entry) =>
    tester.pumpWidget(
      MaterialApp(
        home: ThScope(
          child: Scaffold(
            body: SingleChildScrollView(
              child: HoTradieCard(entry: entry, onTap: () {}),
            ),
          ),
        ),
      ),
    );

void main() {
  const reasonsKey = ValueKey('tradie-card-reasons');

  testWidgets('shows the first two reasons on one line', (tester) async {
    await _pump(
      tester,
      _entry(
        reasons: [
          {'code': 'close', 'text': '2.4 km from the job'},
          {'code': 'insured', 'text': 'Insured'},
          {'code': 'quick', 'text': 'Replies quickly to requests'},
        ],
      ),
    );

    final text = tester.widget<Text>(find.byKey(reasonsKey));
    expect(text.data, '2.4 km from the job · Insured');
  });

  testWidgets('draws nothing when the server sent no reasons', (tester) async {
    await _pump(tester, _entry());

    expect(find.byKey(reasonsKey), findsNothing);
  });

  testWidgets('reasons are part of the spoken label', (tester) async {
    final handle = tester.ensureSemantics();
    await _pump(
      tester,
      _entry(
        reasons: [
          {'code': 'close', 'text': '2.4 km from the job'},
        ],
      ),
    );

    expect(
      find.bySemanticsLabel(RegExp('Aroha Plumbing.*2.4 km from the job')),
      findsOneWidget,
    );
    handle.dispose();
  });
}
