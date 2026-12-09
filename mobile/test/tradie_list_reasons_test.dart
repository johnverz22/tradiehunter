// 13b R2: the "why this tradie" lines on the homeowner's tradie list. Parsing
// and the display rule only; the card is covered by ho_tradie_card_reasons_test.
import 'package:fixo/models/marketplace.dart';
import 'package:fixo/ui/homeowner/ho_choose_tradie_mapper.dart';
import 'package:flutter_test/flutter_test.dart';

Map<String, dynamic> _json({Object? reasons}) => {
  'tradieId': 't1',
  'name': 'Aroha',
  'initials': 'A',
  'distanceKm': 2.4,
  'reasons': ?reasons,
};

void main() {
  group('TradieListEntry reasons', () {
    test('reads the text of each reason in order', () {
      final e = TradieListEntry.fromJson(
        _json(
          reasons: [
            {'code': 'close', 'text': '2.4 km from the job'},
            {'code': 'insured', 'text': 'Insured'},
          ],
        ),
      );
      expect(e.reasons, ['2.4 km from the job', 'Insured']);
    });

    test('an older server without the field gives no reasons', () {
      expect(TradieListEntry.fromJson(_json()).reasons, isEmpty);
    });

    test('blank or malformed entries are dropped, not shown', () {
      final e = TradieListEntry.fromJson(
        _json(
          reasons: [
            {'code': 'x', 'text': '   '},
            {'code': 'y'},
            'not a map',
            {'code': 'z', 'text': ' Replies quickly to requests '},
          ],
        ),
      );
      expect(e.reasons, ['Replies quickly to requests']);
    });
  });

  group('thTradieReasons', () {
    final entry = TradieListEntry.fromJson(
      _json(
        reasons: [
          {'code': 'a', 'text': 'One'},
          {'code': 'b', 'text': 'Two'},
          {'code': 'c', 'text': 'Three'},
        ],
      ),
    );

    test('shows at most two by default', () {
      expect(thTradieReasons(entry), ['One', 'Two']);
    });

    test('the cap can be changed', () {
      expect(thTradieReasons(entry, max: 3), ['One', 'Two', 'Three']);
    });

    test('is empty when the server sent none', () {
      expect(thTradieReasons(TradieListEntry.fromJson(_json())), isEmpty);
    });
  });
}
