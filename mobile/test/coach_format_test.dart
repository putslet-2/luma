import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:luma/screens/tabs.dart';

String plain(List<InlineSpan> spans) => spans.map((s) => (s as TextSpan).text).join();
List<String> boldParts(List<InlineSpan> spans) =>
    [for (final s in spans.cast<TextSpan>()) if (s.style?.fontWeight == FontWeight.w700) s.text!];

void main() {
  test('coach Markdown is shown as formatting, not symbols', () {
    final spans = coachReplySpans('A simple way is a **balanced plate**:\n\n- **Half the plate:** vegetables\n* Protein\n## Tip\nDrink water.');
    expect(plain(spans), 'A simple way is a balanced plate:\n\n• Half the plate: vegetables\n• Protein\nTip\nDrink water.');
    expect(boldParts(spans), ['balanced plate', 'Half the plate:', 'Tip']);
  });

  test('plain text and an unmatched ** stay as written', () {
    expect(plain(coachReplySpans('Hello there.')), 'Hello there.');
    expect(boldParts(coachReplySpans('5 ** 2 is odd')), isEmpty);
    expect(plain(coachReplySpans('5 ** 2 is odd')), '5 ** 2 is odd');
  });

  test('*italic* loses its asterisks; a multiplication sign stays', () {
    final spans = coachReplySpans('About 120 g salmon. *Roughly 450 kcal.*');
    expect(plain(spans), 'About 120 g salmon. Roughly 450 kcal.');
    expect(spans.cast<TextSpan>().last.style?.fontStyle, FontStyle.italic);
    expect(plain(coachReplySpans('3 * 4 = 12')), '3 * 4 = 12');
  });
}
