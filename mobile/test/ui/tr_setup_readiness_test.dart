// 13b S1/S2 mobile: readiness parsing and setup-checklist copy.

import 'package:fixo/models/tradie_readiness.dart';
import 'package:fixo/ui/tradie/tr_setup_mapper.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('TradieReadiness.fromJson', () {
    test('parses state, items and missing codes', () {
      final r = TradieReadiness.fromJson({
        'state': 'waiting_for_review',
        'items': [
          {'code': 'work_area', 'done': true, 'required': true},
          {
            'code': 'credentials',
            'done': false,
            'required': true,
            'detail': 'rejected',
          },
        ],
        'missing': ['credentials'],
      });
      expect(r.state, TradieSetupState.waitingForReview);
      expect(r.items, hasLength(2));
      expect(r.items.last.detail, 'rejected');
      expect(r.missing, ['credentials']);
    });

    test('unknown or missing state reads as incomplete', () {
      expect(TradieSetupState.fromWire(null), TradieSetupState.incomplete);
      expect(TradieSetupState.fromWire('???'), TradieSetupState.incomplete);
    });

    test('only incomplete and action needed send the tradie to setup', () {
      expect(TradieSetupState.incomplete.needsSetup, isTrue);
      expect(TradieSetupState.actionNeeded.needsSetup, isTrue);
      expect(TradieSetupState.waitingForReview.needsSetup, isFalse);
      expect(TradieSetupState.live.needsSetup, isFalse);
    });
  });

  group('setup copy', () {
    test('every server item code maps to a wizard step 0-3', () {
      for (final code in [
        'work_area',
        'hours',
        'trades_rates',
        'credentials',
        'payout',
        'business_profile',
      ]) {
        final copy = trSetupCopyFor(code);
        expect(copy.title, isNotEmpty, reason: code);
        expect(copy.step, inInclusiveRange(0, 3), reason: code);
      }
    });

    test('an unknown code still opens the first step', () {
      expect(trSetupCopyFor('brand_new').step, 0);
    });

    test('badge text separates rejected, pending, to-do and optional', () {
      const rejected = ReadinessItem(
        code: 'credentials',
        done: false,
        required: true,
        detail: 'rejected',
      );
      const pending = ReadinessItem(
        code: 'credentials',
        done: false,
        required: true,
        detail: 'pending',
      );
      const todo = ReadinessItem(code: 'hours', done: false, required: true);
      const optional = ReadinessItem(
        code: 'business_profile',
        done: false,
        required: false,
      );
      const done = ReadinessItem(code: 'hours', done: true, required: true);
      expect(trSetupBadge(rejected), 'Needs attention');
      expect(trSetupBadge(pending), 'In review');
      expect(trSetupBadge(todo), 'To do');
      expect(trSetupBadge(optional), 'Optional');
      expect(trSetupBadge(done), 'Done');
    });
  });
}
