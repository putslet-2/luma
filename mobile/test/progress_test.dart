import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/learn.dart';
import 'package:luma/screens/paywall.dart';
import 'package:luma/screens/progress.dart';
import 'package:luma/screens/report_screens.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

import 'academy_fixture.dart';
import 'reports_fixture.dart';

void main() {
  setUpAll(() => initializeDateFormatting());

  final requests = <http.Request>[];
  late FakeReports reports;
  late FakeAcademy academy;
  var unit = 'Metric';

  Session session() {
    final s = Session(Api(client: MockClient((req) async {
      requests.add(req);
      if (reports.handle(req) case final r?) return r;
      if (academy.handle(req) case final r?) return r;
      final (status, body) = switch (req.url.path) {
        '/api/weight-entries' when req.method == 'POST' => (200, <String, dynamic>{'id': 'w2', 'date': '2026-11-11', 'weightKg': 79.6, 'weightLb': 175.5}),
        '/api/profile' => (200, <String, dynamic>{'measurementSystem': unit, 'safetyFlags': [], 'allergies': [], 'dietaryPreferences': []}),
        '/api/weight-entries' => (200, [
          {'id': 'w1', 'date': '2026-11-11', 'weightKg': 79.6, 'weightLb': 175.5},
        ]),
        '/api/nutrition/weekly-review' => (404, <String, dynamic>{'code': 'no_target'}),
        _ => (200, <String, dynamic>{}),
      };
      return http.Response(jsonEncode(body), status, headers: {'content-type': 'application/json; charset=utf-8'});
    })));
    s.membership = {
      'plan': reports.premium ? 'Premium' : 'Free',
      'showAds': false,
      'entitlements': {'advancedReports': reports.premium},
    };
    return s;
  }

  Future<void> pump(WidgetTester tester, Widget child, {double scale = 1}) async {
    tester.view.physicalSize = const Size(375 * 3, 812 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session(),
        child: MaterialApp(
          builder: (context, w) => MediaQuery(data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(scale)), child: w!),
          home: child,
        ),
      ),
    );
    await tester.pumpAndSettle();
  }

  Future<void> scrollTo(WidgetTester tester, Finder f) async {
    await tester.scrollUntilVisible(f, 200, scrollable: find.byType(Scrollable).first);
    await tester.ensureVisible(f);
    await tester.pumpAndSettle();
  }

  Iterable<http.Request> calls(String path, [String method = 'GET']) => requests.where((r) => r.url.path == path && r.method == method);

  setUp(() {
    requests.clear();
    reports = FakeReports();
    academy = FakeAcademy();
    unit = 'Metric';
  });

  Widget progress() => const Scaffold(body: ProgressScreen(active: true));

  // ------------------------------------------------------------ Progress tab

  testWidgets('Progress shows this week, the weight chart, measurements and habits from the server', (tester) async {
    await pump(tester, progress());
    expect(find.text('THIS WEEK'), findsOneWidget);
    expect(find.text('2 of 3'), findsOneWidget); // days logged so far
    expect(find.text('1,850'), findsOneWidget);
    expect(find.text('−0.4 kg'), findsOneWidget);
    expect(find.text('• You logged food on 2 of 3 days.'), findsOneWidget);

    await scrollTo(tester, find.text('Trend: −0.5 kg per week'));
    expect(find.bySemanticsLabel(RegExp(r'Weight chart with 4 weigh-in days, from 81\.2 kg to 79\.6 kg\.')), findsOneWidget);

    await scrollTo(tester, find.text('Waist'));
    expect(find.text('90.5 cm (−1.5 cm)'), findsOneWidget); // vs the measurement before
    expect(find.text('103.0 cm (−1.0 cm)'), findsOneWidget); // hips

    await scrollTo(tester, find.text('Steps'));
    expect(find.text('1,500 ml'), findsOneWidget);
    expect(find.text('avg 1,750 ml'), findsOneWidget);
    expect(find.text('not recorded'), findsWidgets); // sleep today: missing, not zero
    expect(find.text('6,200'), findsOneWidget);
  });

  testWidgets('imperial units show lb and inches', (tester) async {
    unit = 'Imperial';
    await pump(tester, progress());
    expect(find.text('−0.9 lb'), findsOneWidget);
    await scrollTo(tester, find.text('Waist'));
    expect(find.text('35.6 in (−0.6 in)'), findsOneWidget);
  });

  testWidgets('Free: longer charts and month comparison open the paywall without asking the server', (tester) async {
    await pump(tester, progress());
    await scrollTo(tester, find.text('180 days'));
    await tester.tap(find.text('180 days'));
    await tester.pumpAndSettle();
    expect(find.byType(PaywallScreen), findsOneWidget);
    expect(requests.where((r) => r.url.path == '/api/reports/trends' && r.url.queryParameters['days'] == '180'), isEmpty);
    await tester.pageBack();
    await tester.pumpAndSettle();

    await scrollTo(tester, find.text('Compare months'));
    await tester.tap(find.text('Compare months'));
    await tester.pumpAndSettle();
    expect(find.byType(PaywallScreen), findsOneWidget);
    expect(calls('/api/reports/compare'), isEmpty);
  });

  testWidgets('Premium: a year of weight loads from the server', (tester) async {
    reports.premium = true;
    await pump(tester, progress());
    await scrollTo(tester, find.text('365 days'));
    await tester.tap(find.text('365 days'));
    await tester.pumpAndSettle();
    expect(requests.where((r) => r.url.path == '/api/reports/trends' && r.url.queryParameters['days'] == '365'), hasLength(1));
    expect(find.byType(PaywallScreen), findsNothing);
  });

  testWidgets('"Why does my weight go up and down?" opens the Academy lesson', (tester) async {
    await pump(tester, progress());
    await scrollTo(tester, find.text('Why does my weight go up and down?'));
    await tester.tap(find.text('Why does my weight go up and down?'));
    await tester.pumpAndSettle();
    expect(find.byType(LessonScreen), findsOneWidget);
    expect(calls('/api/learn/lessons/progress-fluctuation'), hasLength(1));
  });

  // ------------------------------------------------------------ dialogs

  testWidgets('habits: hours and minutes become minutes of sleep; empty fields are sent as not recorded', (tester) async {
    reports.habitsToday = null;
    await pump(tester, const Scaffold(body: HabitsDialog()));
    final fields = find.byType(TextField);
    await tester.enterText(fields.at(0), '2000');
    await tester.enterText(fields.at(1), '7');
    await tester.enterText(fields.at(2), '30');
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    final put = calls('/api/habits/${DateTime.now().toIso8601String().substring(0, 10)}', 'PUT').single;
    expect(jsonDecode(put.body), {'waterMl': 2000, 'sleepMinutes': 450, 'steps': null});
  });

  testWidgets('habits: impossible numbers are explained and nothing is sent', (tester) async {
    reports.habitsToday = null;
    await pump(tester, const Scaffold(body: HabitsDialog()));
    await tester.enterText(find.byType(TextField).at(1), '30'); // 30 hours
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    expect(find.textContaining('sleep up to 24 hours'), findsOneWidget);
    expect(requests.where((r) => r.method == 'PUT'), isEmpty);
  });

  testWidgets('habits: the dialog opens with what was already saved today', (tester) async {
    await pump(tester, const Scaffold(body: HabitsDialog()));
    expect(find.text('1500'), findsOneWidget);
    expect(find.text('6200'), findsOneWidget);
  });

  testWidgets('measurements: sends only what was filled in, in the person\'s unit', (tester) async {
    await pump(tester, const Scaffold(body: MeasurementsDialog(measurementSystem: 'Imperial')));
    expect(find.text('Waist (in)'), findsOneWidget);
    await tester.enterText(find.byType(TextField).at(0), '35,5');
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    final put = requests.singleWhere((r) => r.method == 'PUT');
    expect(jsonDecode(put.body), {'unit': 'Imperial', 'waist': 35.5});
  });

  testWidgets('measurements: empty is refused; an implausible value names the body part', (tester) async {
    await pump(tester, const Scaffold(body: MeasurementsDialog(measurementSystem: 'Metric')));
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    expect(find.text('Enter at least one measurement.'), findsOneWidget);
    expect(requests.where((r) => r.method == 'PUT'), isEmpty);

    reports.measurementError = {
      'code': 'measurement_out_of_range',
      'fields': ['waist'],
    };
    await tester.enterText(find.byType(TextField).at(0), '800');
    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();
    expect(find.text('Please check: Waist. That looks unusually large or small.'), findsOneWidget);
  });

  // ------------------------------------------------------------ reports

  testWidgets('weekly report: highlights link to lessons; macro detail is locked on Free', (tester) async {
    await pump(tester, const WeeklyReportScreen());
    expect(find.text('Weekly report'), findsOneWidget);
    expect(find.text('This week so far (3 days).'), findsOneWidget);
    expect(find.text('Read the lesson'), findsOneWidget);
    await scrollTo(tester, find.text('Carbohydrate, fat and energy split'));
    expect(find.text('Average carbohydrate'), findsNothing);
    expect(find.bySemanticsLabel(RegExp('Calories by day: 2 days logged this week')), findsOneWidget);
    await tester.tap(find.text('Carbohydrate, fat and energy split'));
    await tester.pumpAndSettle();
    expect(find.byType(PaywallScreen), findsOneWidget);
  });

  testWidgets('weekly report on Premium shows carbohydrate, fat and the energy split', (tester) async {
    reports.premium = true;
    await pump(tester, const WeeklyReportScreen());
    await scrollTo(tester, find.text('Energy: protein · carbs · fat'));
    expect(find.text('18% · 52% · 30%'), findsOneWidget);
    expect(find.text('210 g'), findsOneWidget);
    expect(find.text('Carbohydrate, fat and energy split'), findsNothing);
  });

  testWidgets('weekly report: the previous week loads from the server, then there is no earlier week', (tester) async {
    await pump(tester, const WeeklyReportScreen());
    await tester.tap(find.byTooltip('Previous week'));
    await tester.pumpAndSettle();
    expect(requests.lastWhere((r) => r.url.path == '/api/reports/weekly').url.queryParameters['weekStart'], '2026-11-02');
    expect(find.text('This week so far (3 days).'), findsNothing);
    expect(tester.widget<IconButton>(find.widgetWithIcon(IconButton, Icons.chevron_left)).onPressed, isNull);
  });

  testWidgets('monthly report compares with last month; the PDF opens the paywall on Free', (tester) async {
    await pump(tester, MonthlyReportScreen(month: DateTime(2026, 11)));
    expect(find.text('November 2026'), findsOneWidget);
    await scrollTo(tester, find.text('Compared with last month'));
    expect(find.text('−0.8 kg'), findsOneWidget);
    expect(find.text('−50 kcal'), findsOneWidget);
    await scrollTo(tester, find.text('Download PDF (Premium)'));
    await tester.tap(find.text('Download PDF (Premium)'));
    await tester.pumpAndSettle();
    expect(find.byType(PaywallScreen), findsOneWidget);
    expect(calls('/api/reports/monthly/pdf'), isEmpty);
  });

  testWidgets('a weigh-in can be deleted from Progress, and Undo puts it back', (tester) async {
    await pump(tester, progress());
    await scrollTo(tester, find.text('Recent weigh-ins'));
    expect(find.textContaining('Typed a wrong number?'), findsOneWidget);
    // The button names the day and the value for screen readers (British date order).
    final delete = find.byWidgetPredicate((w) => w is IconButton && w.tooltip == 'Delete weigh-in, Wed 11 Nov, 79.6 kg');
    await scrollTo(tester, delete);
    await tester.tap(delete);
    await tester.pumpAndSettle();
    expect(calls('/api/weight-entries/w1', 'DELETE'), hasLength(1));
    expect(find.text('Weigh-in deleted'), findsOneWidget);
    await tester.tap(find.text('Undo'));
    await tester.pumpAndSettle();
    expect(jsonDecode(calls('/api/weight-entries', 'POST').single.body), {'date': '2026-11-11', 'weight': 79.6, 'unit': 'Metric'});
  });

  testWidgets('the check-in starts empty and saves only once all three are chosen', (tester) async {
    await pump(tester, progress());
    final save = find.widgetWithText(OutlinedButton, 'Save check-in');
    await scrollTo(tester, save);
    expect(tester.widget<OutlinedButton>(save).onPressed, isNull);
    for (final label in ['ENERGY', 'HUNGER (5 = COMFORTABLE)', 'MOOD']) {
      final chip = find.descendant(of: find.ancestor(of: find.text(label), matching: find.byType(Column)).first, matching: find.widgetWithText(ChoiceChip, '4'));
      await scrollTo(tester, chip);
      expect(tester.widget<ChoiceChip>(chip).selected, isFalse);
      await tester.tap(chip);
      await tester.pumpAndSettle();
    }
    await scrollTo(tester, save);
    await tester.tap(save);
    await tester.pumpAndSettle();
    expect(calls('/api/wellbeing-entries', 'POST'), hasLength(1));
    expect(find.text('Check-in saved. Thank you.'), findsOneWidget);
  });

  testWidgets('older months are Premium: a clear locked message, not an error', (tester) async {
    await pump(tester, MonthlyReportScreen(month: DateTime(2026, 8)));
    expect(find.textContaining('Older months are part of advanced reports.'), findsOneWidget);
    expect(find.text('Advanced reports'), findsOneWidget);
  });

  testWidgets('month comparison (Premium) lists each month, missing values as not recorded', (tester) async {
    reports.premium = true;
    await pump(tester, const CompareMonthsScreen());
    expect(find.text('November 2026'), findsOneWidget);
    expect(find.text('not recorded'), findsWidgets);
    await tester.tap(find.text('6 months'));
    await tester.pumpAndSettle();
    expect(requests.lastWhere((r) => r.url.path == '/api/reports/compare').url.queryParameters['months'], '6');
    await scrollTo(tester, find.text('June 2026'));
  });

  testWidgets('reports fit at 3x text', (tester) async {
    reports.premium = true;
    for (final screen in [const WeeklyReportScreen(), MonthlyReportScreen(month: DateTime(2026, 11)), const CompareMonthsScreen(), progress()]) {
      await pump(tester, screen, scale: 3);
      expect(tester.takeException(), isNull);
    }
  });
}
