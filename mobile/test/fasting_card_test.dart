import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/fasting.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

Map<String, dynamic> overview({required bool active, DateTime? startedAt}) => {
  'eligibility': 'Eligible',
  'plan': {'protocol': 'SixteenEight', 'fastingHours': 16, 'eatingHours': 8, 'eatingWindowStart': '12:00', 'active': true},
  'current': {'active': active, if (startedAt != null) 'startedAt': startedAt.toUtc().toIso8601String()},
  'recent': [],
};

Future<void> pump(WidgetTester tester, Map<String, dynamic> o) => tester.pumpWidget(
  ChangeNotifierProvider.value(
    value: Session(Api()),
    child: MaterialApp(
      home: Scaffold(
        body: FastingCard(overview: o, onChanged: () {}),
      ),
    ),
  ),
);

void main() {
  testWidgets('running fast shows elapsed time, remaining time and a way to end it', (tester) async {
    await pump(tester, overview(active: true, startedAt: DateTime.now().subtract(const Duration(hours: 2, minutes: 30))));
    expect(find.text('Fasting'), findsOneWidget);
    expect(find.text('2 h 30 min'), findsOneWidget);
    expect(find.text('13 h 30 min to your goal'), findsOneWidget);
    expect(find.text('End fast'), findsOneWidget);
    expect(find.textContaining('Ending early is completely fine'), findsOneWidget);
  });

  testWidgets('past the goal says it is fine to eat, never counts beyond the goal', (tester) async {
    await pump(tester, overview(active: true, startedAt: DateTime.now().subtract(const Duration(hours: 17))));
    expect(find.textContaining('Goal reached'), findsOneWidget);
  });

  testWidgets('not fasting shows the eating window and start options', (tester) async {
    await pump(tester, overview(active: false));
    expect(find.textContaining('Eating window 12:00–20:00'), findsOneWidget);
    expect(find.text('Start fast'), findsOneWidget);
    expect(find.text('I started earlier'), findsOneWidget);
  });
}
