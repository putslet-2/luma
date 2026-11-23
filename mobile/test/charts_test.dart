import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:luma/api/reports.dart';
import 'package:luma/ui/charts.dart';

void main() {
  test('trend data keeps the period asked for, so the chart can span all of it', () {
    final t = TrendData.fromJson({
      'from': '2026-08-20',
      'to': '2026-11-17',
      'dailyWeights': [{'date': '2026-11-17', 'kg': 83.4}],
      'weeklyAverages': [{'date': '2026-11-16', 'kg': 83.4}],
      'trendKgPerWeek': null,
      'measurements': <String, dynamic>{},
    });
    expect(t.from, DateTime(2026, 8, 20));
    expect(t.to, DateTime(2026, 11, 17));
    expect(t.daily.single.value, 83.4);
  });

  testWidgets('a chart with one weigh-in and a fixed 90-day axis paints without errors', (tester) async {
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(
        body: LineChart(
          points: [Point(DateTime(2026, 11, 17), 83.4)],
          line: [Point(DateTime(2026, 11, 16), 83.4)],
          summary: 'One weigh-in',
          from: DateTime(2026, 8, 20),
          to: DateTime(2026, 11, 17),
        ),
      ),
    ));
    expect(tester.takeException(), isNull);
    expect(find.bySemanticsLabel('One weigh-in'), findsOneWidget);
  });
}
