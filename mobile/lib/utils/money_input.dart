import 'package:decimal/decimal.dart';

/// Reads an amount a person typed: digits with an optional decimal point and
/// at most two decimals. A leading `$` or thousands commas are tolerated.
/// Returns null for empty, zero, negative or malformed input, so a field can
/// never submit an amount the server would call invalid.
Decimal? parseMoneyInput(String? raw) {
  if (raw == null) return null;
  final text = raw.trim().replaceAll(r'$', '').replaceAll(',', '');
  if (!RegExp(r'^\d+(\.\d{1,2})?$').hasMatch(text)) return null;
  final value = Decimal.tryParse(text);
  if (value == null || value <= Decimal.zero) return null;
  return value;
}

/// Plain `12.50` text for the wire: never a symbol or separator.
String moneyWireString(Decimal value) => value.toStringAsFixed(2);
