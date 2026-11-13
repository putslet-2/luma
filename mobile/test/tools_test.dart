import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/tabs.dart';
import 'package:luma/screens/tools.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

import 'academy_fixture.dart';
import 'tools_fixture.dart';

void main() {
  setUpAll(() => initializeDateFormatting());

  final requests = <http.Request>[];
  late FakeTools tools;
  late FakeAcademy academy;

  Session session() => Session(Api(client: MockClient((req) async {
      requests.add(req);
      return tools.handle(req) ?? academy.handle(req) ?? http.Response('{}', 200, headers: {'content-type': 'application/json'});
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

  Future<void> scrollTo(WidgetTester tester, Finder f) async {
    await tester.scrollUntilVisible(f, 200, scrollable: find.byType(Scrollable).first);
    await tester.ensureVisible(f);
    await tester.pumpAndSettle();
  }

  Future<void> pickFood(WidgetTester tester, String slot, String name) async {
    await scrollTo(tester, find.text(slot));
    await tester.tap(find.text(slot));
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField), 'ri');
    await tester.pump(const Duration(milliseconds: 500));
    await tester.pumpAndSettle();
    await tester.tap(find.text(name).last);
    await tester.pumpAndSettle();
  }

  setUp(() {
    requests.clear();
    tools = FakeTools();
    academy = FakeAcademy();
  });

  testWidgets('portion guide: four hand guides, household measures with ≈ grams, the lesson and the review note', (tester) async {
    await pump(tester, const PortionGuideScreen());
    expect(find.text('Palm · Protein foods'), findsOneWidget);
    expect(find.text('Thumb · Fats'), findsOneWidget);
    expect(find.text('Roughly 100–120 g of cooked meat.'), findsOneWidget);
    expect(find.text('These are rough guides, not rules.'), findsOneWidget);

    await scrollTo(tester, find.text('Beans'));
    await tester.tap(find.text('Beans'));
    await tester.pumpAndSettle();
    expect(find.text('1 ladle ≈ 100 g · 1 tablespoon ≈ 20 g'), findsOneWidget);
    await scrollTo(tester, find.text('Milk, yoghurt and cheese'));
    await tester.tap(find.text('Milk, yoghurt and cheese'));
    await tester.pumpAndSettle();
    expect(find.text('1 glass ≈ 200 ml'), findsOneWidget, reason: 'drinks are shown in ml');

    await scrollTo(tester, find.text('Lesson: portions without a scale'));
    expect(find.textContaining('Not yet reviewed by a registered dietitian'), findsOneWidget);
    await tester.tap(find.text('Lesson: portions without a scale'));
    await tester.pumpAndSettle();
    expect(requests.any((r) => r.url.path == '/api/learn/lessons/basics-calories'), isTrue);
  });

  testWidgets('compare: pick two foods, see both at the same amount, missing values as "no value", and the neutral sentences', (tester) async {
    await pump(tester, const CompareFoodsScreen());
    expect(find.text('Choose two foods to compare.'), findsOneWidget);
    await pickFood(tester, 'First food', 'Rice, cooked');
    expect(requests.where((r) => r.url.path == '/api/foods/compare'), isEmpty, reason: 'nothing to compare yet');
    await pickFood(tester, 'Second food', 'Beans, cooked');

    final call = requests.lastWhere((r) => r.url.path == '/api/foods/compare');
    expect(call.url.queryParameters, {'a': 'rice', 'b': 'beans', 'amount': '100'});
    await scrollTo(tester, find.text('In 100 g'));
    expect(find.text('In 100 g'), findsOneWidget);
    expect(find.text('128 kcal'), findsOneWidget);
    expect(find.text('76 kcal'), findsOneWidget);
    expect(find.text('no value'), findsOneWidget); // rice has no fibre in its source
    expect(find.text('8.5 g'), findsOneWidget);
    await scrollTo(tester, find.textContaining('No food is good or bad'));
    expect(find.text('• Rice, cooked has about 52 kcal more than Beans, cooked in 100 g.'), findsOneWidget);

    await scrollTo(tester, find.text('200 g'));
    await tester.tap(find.text('200 g'));
    await tester.pumpAndSettle();
    expect(requests.lastWhere((r) => r.url.path == '/api/foods/compare').url.queryParameters['amount'], '200');
    await scrollTo(tester, find.text('256 kcal'));
    expect(find.text('256 kcal'), findsOneWidget);
  });

  testWidgets('compare: the same food twice asks for two different foods without calling the server', (tester) async {
    await pump(tester, const CompareFoodsScreen());
    await pickFood(tester, 'First food', 'Rice, cooked');
    await pickFood(tester, 'Second food', 'Rice, cooked');
    expect(find.text('Choose two different foods.'), findsOneWidget);
    expect(requests.where((r) => r.url.path == '/api/foods/compare'), isEmpty);
  });

  testWidgets('compare and guide fit at 3× text', (tester) async {
    await pump(tester, const CompareFoodsScreen(), scale: 3);
    await pickFood(tester, 'First food', 'Rice, cooked');
    await pickFood(tester, 'Second food', 'Beans, cooked');
    expect(tester.takeException(), isNull);
    await pump(tester, const PortionGuideScreen(), scale: 3);
    expect(tester.takeException(), isNull);
  });

  testWidgets('coach: suggested lessons appear under the reply and open; only text goes back to the server', (tester) async {
    tools.coachReply = {
      'reply': 'Add beans to lunch.',
      'lessons': [
        {'id': 'basics-calories', 'title': 'What is a calorie?', 'minutes': 3},
      ],
    };
    await pump(tester, const Scaffold(body: CoachScreen()));
    await tester.enterText(find.byType(TextField), 'How do I eat more fibre?');
    await tester.pump();
    await tester.tap(find.byType(FilledButton).last);
    await tester.pumpAndSettle();
    expect(find.text('Add beans to lunch.'), findsOneWidget);
    expect(find.text('What is a calorie? · 3 min'), findsOneWidget);

    tools.coachReply = {'reply': 'Lentils work too.', 'lessons': []};
    await tester.enterText(find.byType(TextField), 'Anything else?');
    await tester.pump();
    await tester.tap(find.byType(FilledButton).last);
    await tester.pumpAndSettle();
    final sent = jsonDecode(requests.lastWhere((r) => r.url.path == '/api/coach/messages').body) as Map<String, dynamic>;
    expect(sent['messages'], [
      {'fromUser': true, 'text': 'How do I eat more fibre?'},
      {'fromUser': false, 'text': 'Add beans to lunch.'},
      {'fromUser': true, 'text': 'Anything else?'},
    ]);
    expect(find.byType(ActionChip), findsOneWidget, reason: 'a reply without lessons shows no chips');

    await scrollTo(tester, find.text('What is a calorie? · 3 min'));
    await tester.tap(find.text('What is a calorie? · 3 min'));
    await tester.pumpAndSettle();
    expect(requests.any((r) => r.url.path == '/api/learn/lessons/basics-calories'), isTrue);
  });
}
