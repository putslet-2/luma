/// Reading a typed date of birth. People write dates the way they're used to: Luma's English is British and its
/// Portuguese is Brazilian, and both put the day first ("13/05/1990"). The ISO form ("1990-05-13") is accepted too.
/// Anything that can't be read as a real past date returns null, so the form can say so instead of dropping it.
library;

final _dayFirst = RegExp(r'^(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})$');
final _iso = RegExp(r'^(\d{4})-(\d{1,2})-(\d{1,2})$');

/// "13/05/1990", "13.05.1990", "13-05-1990", "1/5/1990" or "1990-05-13" → DateTime(1990, 5, 13). [today] is for tests.
DateTime? parseBirthDate(String input, {DateTime? today}) {
  final s = input.trim();
  int y, m, d;
  if (_iso.firstMatch(s) case final x?) {
    (y, m, d) = (int.parse(x[1]!), int.parse(x[2]!), int.parse(x[3]!));
  } else if (_dayFirst.firstMatch(s) case final x?) {
    (d, m, y) = (int.parse(x[1]!), int.parse(x[2]!), int.parse(x[3]!));
  } else {
    return null;
  }
  final date = DateTime(y, m, d);
  if (date.year != y || date.month != m || date.day != d) return null; // 31/02 rolls over to March: not a real date
  final now = today ?? DateTime.now();
  if (y < 1900 || !date.isBefore(DateTime(now.year, now.month, now.day))) return null;
  return date;
}

/// How the field shows a saved date: "13/05/1990". Unreadable values are shown as they are.
String showBirthDate(String? iso) {
  if (iso == null || iso.isEmpty) return '';
  final d = parseBirthDate(iso, today: DateTime(9999));
  return d == null ? iso : '${_two(d.day)}/${_two(d.month)}/${d.year}';
}

String _two(int n) => n.toString().padLeft(2, '0');
