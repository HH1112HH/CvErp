// Định dạng kiểu Việt Nam (dấu chấm ngăn nghìn, dấu phẩy thập phân) không cần gói intl.

String _groupThousands(String digits) {
  final buffer = StringBuffer();
  for (var i = 0; i < digits.length; i++) {
    if (i > 0 && (digits.length - i) % 3 == 0) buffer.write('.');
    buffer.write(digits[i]);
  }
  return buffer.toString();
}

/// 131716825359.4 → "131.716.825.359 ₫"
String formatMoney(double value) {
  final rounded = value.round();
  final sign = rounded < 0 ? '-' : '';
  return '$sign${_groupThousands(rounded.abs().toString())} ₫';
}

/// 1234.5 → "1.234,5"; tối đa [decimals] chữ số thập phân, bỏ số 0 thừa.
String formatQuantity(double value, {int decimals = 3}) {
  final fixed = value.abs().toStringAsFixed(decimals);
  final parts = fixed.split('.');
  var fraction = parts.length > 1 ? parts[1] : '';
  fraction = fraction.replaceFirst(RegExp(r'0+$'), '');
  final sign = value < 0 && fixed != (0).toStringAsFixed(decimals) ? '-' : '';
  final integer = _groupThousands(parts[0]);
  return fraction.isEmpty ? '$sign$integer' : '$sign$integer,$fraction';
}

String _two(int n) => n.toString().padLeft(2, '0');

/// dd/MM/yyyy, hoặc "—" nếu không có ngày.
String formatDate(DateTime? value) =>
    value == null ? '—' : '${_two(value.day)}/${_two(value.month)}/${value.year}';

/// dd/MM/yyyy HH:mm theo giờ máy.
String formatDateTime(DateTime? value) {
  if (value == null) return '—';
  final local = value.isUtc ? value.toLocal() : value;
  return '${formatDate(local)} ${_two(local.hour)}:${_two(local.minute)}';
}
