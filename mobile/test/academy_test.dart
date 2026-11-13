import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/learn.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

import 'academy_fixture.dart';

void main() {
  setUpAll(() => initializeDateFormatting());

  final requests = <http.Request>[];
  late FakeAcademy academy;
  var offline = false;

  Session session() => Session(Api(client: MockClient((req) async {
      requests.add(req);
      if (offline) throw http.ClientException('offline');
      return academy.handle(req) ?? http.Response('{}', 200, headers: {'content-type': 'application/json'});
    })))..membership = {'plan': 'Free', 'showAds': false};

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

  Finder scrollable() => find.byType(Scrollable).first;

  Future<void> scrollTo(WidgetTester tester, Finder f) async {
    await tester.scrollUntilVisible(f, 200, scrollable: scrollable());
    await tester.ensureVisible(f); // fully on screen, so taps land
    await tester.pumpAndSettle();
  }

  setUp(() {
    requests.clear();
    academy = FakeAcademy();
    offline = false;
  });

  testWidgets('Academy shows progress, where to start, and every module', (tester) async {
    await pump(tester, const Scaffold(body: LearnScreen()));
    expect(find.text('Luma Academy'), findsOneWidget);
    expect(find.text('0 of 6 lessons finished'), findsOneWidget);
    expect(find.text('Start here'.toUpperCase()), findsOneWidget);
    expect(find.text('What is a calorie?'), findsOneWidget);
    await scrollTo(tester, find.text('Nutrients'));
    expect(find.text('Energy basics'), findsOneWidget);
    expect(find.textContaining('0 of 4 done'), findsOneWidget);
  });

  testWidgets('a lesson shows the questions but never the answers before checking', (tester) async {
    await pump(tester, const LessonScreen(lessonId: 'basics-calories'));
    expect(find.text('What is a calorie?'), findsOneWidget);
    expect(find.text('Key points'.toUpperCase()), findsOneWidget);
    await scrollTo(tester, find.text('Check answers'));
    expect(find.text('Question 1 of 2'), findsOneWidget);
    expect(find.text('Correct'), findsNothing);
    expect(find.textContaining('9 kcal per gram'), findsNothing); // explanation only after answering
    final lessonGet = requests.firstWhere((r) => r.url.path == '/api/learn/lessons/basics-calories');
    expect(lessonGet.method, 'GET');
  });

  testWidgets('checking asks for every answer first, then posts them and explains each one', (tester) async {
    await pump(tester, const LessonScreen(lessonId: 'basics-calories'));
    await scrollTo(tester, find.text('Fat'));
    await tester.tap(find.text('Fat'));
    await tester.pump();
    await scrollTo(tester, find.text('Check answers'));
    await tester.tap(find.text('Check answers'));
    await tester.pumpAndSettle();
    expect(find.text('Answer every question to check.'), findsOneWidget);
    expect(requests.where((r) => r.method == 'POST'), isEmpty);

    await scrollTo(tester, find.text('Never going over the target'));
    await tester.tap(find.text('Never going over the target')); // wrong
    await tester.pump();
    await scrollTo(tester, find.text('Check answers'));
    await tester.tap(find.text('Check answers'));
    await tester.pumpAndSettle();

    final post = requests.singleWhere((r) => r.method == 'POST');
    expect(post.url.path, '/api/learn/lessons/basics-calories/complete');
    expect(jsonDecode(post.body), {
      'answers': [0, 2],
    });
    await scrollTo(tester, find.text('1 of 2 correct'));
    expect(find.text('Correct'), findsOneWidget);
    expect(find.text('Not quite'), findsOneWidget);
    expect(find.text('Answer: Being roughly right most days'), findsOneWidget);
    expect(find.textContaining('9 kcal per gram'), findsOneWidget);
    expect(academy.completed['basics-calories'], 1);
  });

  testWidgets('try again clears the answers; next lesson opens the following one', (tester) async {
    await pump(tester, const LessonScreen(lessonId: 'basics-calories'));
    for (final option in ['Fat', 'Being roughly right most days']) {
      await scrollTo(tester, find.text(option));
      await tester.tap(find.text(option));
      await tester.pump();
    }
    await scrollTo(tester, find.text('Check answers'));
    await tester.tap(find.text('Check answers'));
    await tester.pumpAndSettle();
    await scrollTo(tester, find.text('2 of 2 correct'));

    await scrollTo(tester, find.text('Try again'));
    await tester.tap(find.text('Try again'));
    await tester.pumpAndSettle();
    expect(find.text('2 of 2 correct'), findsNothing);
    expect(find.text('Correct'), findsNothing);

    // Answer again and move on.
    for (final option in ['Fat', 'Being roughly right most days']) {
      await scrollTo(tester, find.text(option));
      await tester.tap(find.text(option));
      await tester.pump();
    }
    await scrollTo(tester, find.text('Check answers'));
    await tester.tap(find.text('Check answers'));
    await tester.pumpAndSettle();
    await scrollTo(tester, find.text('Next lesson'));
    await tester.tap(find.text('Next lesson'));
    await tester.pumpAndSettle();
    expect(find.text('Energy in, energy out'), findsOneWidget);
  });

  testWidgets('a lesson without a quiz is finished with one tap', (tester) async {
    await pump(tester, const LessonScreen(lessonId: 'basics-balance'));
    await scrollTo(tester, find.text('Mark as finished'));
    expect(find.text('Check answers'), findsNothing);
    await tester.tap(find.text('Mark as finished'));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.singleWhere((r) => r.method == 'POST').body), {'answers': <int>[]});
    expect(academy.completed.containsKey('basics-balance'), isTrue);
    expect(find.textContaining('correct'), findsNothing); // no score for a quiz that isn't there
  });

  testWidgets('finished lessons show a check and the best score; the overview moves on', (tester) async {
    academy.complete('basics-calories', [0, 2]);
    await pump(tester, const ModuleScreen(moduleId: 'basics'));
    expect(find.text('3 min · Best: 1 of 2'), findsOneWidget);
    expect(find.bySemanticsLabel(RegExp('Finished')), findsOneWidget);

    await pump(tester, const Scaffold(body: LearnScreen()));
    expect(find.text('1 of 6 lessons finished'), findsOneWidget);
    expect(find.text('Continue learning'.toUpperCase()), findsOneWidget);
    expect(find.text('Energy in, energy out'), findsOneWidget);
  });

  testWidgets('everything finished says so instead of suggesting a lesson', (tester) async {
    for (final id in FakeAcademy.order) {
      academy.complete(id, id == 'basics-calories' ? [0, 1] : []);
    }
    await pump(tester, const Scaffold(body: LearnScreen()));
    expect(find.textContaining("You've finished every lesson."), findsOneWidget);
  });

  testWidgets('offline: an error with a retry, not an empty page', (tester) async {
    offline = true;
    await pump(tester, const LessonScreen(lessonId: 'basics-calories'));
    expect(find.text("Can't reach Luma right now. Check your connection."), findsOneWidget);
    offline = false;
    await tester.tap(find.text('Try again'));
    await tester.pumpAndSettle();
    expect(find.text('What is a calorie?'), findsOneWidget);
  });

  testWidgets('results fit at 3x text', (tester) async {
    await pump(tester, const LessonScreen(lessonId: 'basics-calories'), scale: 3);
    for (final option in ['Fat', 'Never going over the target']) {
      await scrollTo(tester, find.text(option));
      await tester.tap(find.text(option));
      await tester.pump();
    }
    await scrollTo(tester, find.text('Check answers'));
    await tester.tap(find.text('Check answers'));
    await tester.pumpAndSettle();
    await scrollTo(tester, find.text('Back to Academy'));
    expect(tester.takeException(), isNull);
  });
}
