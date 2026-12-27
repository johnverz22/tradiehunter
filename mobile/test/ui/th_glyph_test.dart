// The Flutter outline glyphs must stay identical to the mockup's icon table.
import 'dart:io';

import 'package:fixo/ui/design/th_widgets.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('every THGlyph path exists in the mockup icon table', () {
    final build = File('../docs/design/mobile/tools/build.mjs')
        .readAsStringSync();
    for (final path in kThMockupGlyphs.values) {
      expect(build.contains("['$path'"), isTrue, reason: path);
    }
  });
}
