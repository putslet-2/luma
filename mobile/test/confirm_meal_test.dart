import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/api/models.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

Food banana() => Food.fromJson({
  'id': 'f1',
  'name': 'Bananas, raw',
  'source': 'USDA FoodData Central',
  'isVerifiedSource': true,
  'baseUnit': 'Gram',
  'per100g': {'energyKcal': 89, 'protein': 1.09, 'carbohydrate': 22.8, 'fat': 0.33, 'fibre': 2.6},
  'portions': [],
});

void main() {
  testWidgets('double tap on Save sends one request with one idempotency key and closes one screen', (tester) async {
    final requests = <Map<String, dynamic>>[];
    final client = MockClient((req) async {
      requests.add(jsonDecode(req.body) as Map<String, dynamic>);
      await Future<void>.delayed(const Duration(milliseconds: 50));
      return http.Response(jsonEncode({'meal': {}, 'addedItemIds': [], 'replayed': false}), 200);
    });
    final session = Session(Api(client: client));
    bool? result;

    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session,
        child: MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: Center(
                child: TextButton(
                  onPressed: () async => result = await Navigator.of(context).push<bool>(
                    MaterialPageRoute(
                      builder: (_) => ConfirmMealScreen(
                        mealType: 'Lunch',
                        date: '2026-11-11',
                        initial: [DraftEntry(detectedName: 'banana', food: banana(), quantity: 120, unit: 'Gram')],
                      ),
                    ),
                  ),
                  child: const Text('open'),
                ),
              ),
            ),
          ),
        ),
      ),
    );
    await tester.tap(find.text('open'));
    await tester.pumpAndSettle();
    expect(find.text('107 kcal'), findsOneWidget); // 89 kcal/100 g x 120 g, from database values

    final save = find.ancestor(of: find.text('Save meal'), matching: find.byType(FilledButton));
    await tester.ensureVisible(save);
    await tester.pumpAndSettle();
    await tester.tap(save);
    await tester.tap(save, warnIfMissed: false);
    await tester.pumpAndSettle();

    expect(requests, hasLength(1));
    expect(requests.single['idempotencyKey'], isA<String>());
    expect(requests.single['items'][0]['foodId'], 'f1');
    expect(result, isTrue);
    expect(find.text('open'), findsOneWidget); // back on the first screen, not popped past it
  });

  group('logging a meal, for beginners', () {
    final requests = <http.Request>[];
    Session session({ExperienceLevel? level}) => Session(Api(client: MockClient((req) async {
      requests.add(req);
      final body = switch ((req.method, req.url.path)) {
        ('POST', '/api/meals') => {'meal': {}, 'addedItemIds': ['item-1'], 'replayed': false},
        ('GET', '/api/foods/search') => [
            {'id': 'f1', 'name': 'Bananas, raw', 'source': 'USDA FoodData Central', 'sourceCode': 'usda-fdc', 'isVerifiedSource': true, 'baseUnit': 'Gram', 'per100g': {'energyKcal': 89}},
            {'id': 'f2', 'name': 'Granola bar', 'source': 'Open Food Facts', 'sourceCode': 'openfoodfacts', 'isVerifiedSource': false, 'baseUnit': 'Gram', 'per100g': {'energyKcal': 450}},
          ],
        ('GET', '/api/meals/recent-foods') => <dynamic>[],
        ('GET', '/api/favourites') => <dynamic>[],
        _ => <String, dynamic>{},
      };
      return http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
    })))
      ..level = level;

    Future<void> pump(WidgetTester tester, Session s, Widget child) async {
      tester.view.physicalSize = const Size(375 * 3, 812 * 3);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      await tester.pumpWidget(ChangeNotifierProvider.value(value: s, child: MaterialApp(home: child)));
      await tester.pumpAndSettle();
    }

    setUp(requests.clear);

    testWidgets('saving says what was added, with Undo that removes it', (tester) async {
      await pump(
        tester,
        session(),
        Builder(
          builder: (context) => Scaffold(
            body: TextButton(
              onPressed: () => Navigator.of(context).push(
                MaterialPageRoute(
                  builder: (_) => ConfirmMealScreen(
                    mealType: 'Lunch',
                    date: '2026-11-11',
                    initial: [DraftEntry(detectedName: 'banana', food: banana(), quantity: 120, unit: 'Gram')],
                  ),
                ),
              ),
              child: const Text('open'),
            ),
          ),
        ),
      );
      await tester.tap(find.text('open'));
      await tester.pumpAndSettle();
      final save = find.ancestor(of: find.text('Save meal'), matching: find.byType(FilledButton));
      await tester.ensureVisible(save);
      await tester.pumpAndSettle();
      await tester.tap(save);
      await tester.pumpAndSettle();
      expect(find.text('Added to Lunch: Bananas, raw · 107 kcal'), findsOneWidget);
      await tester.tap(find.text('Undo'));
      await tester.pumpAndSettle();
      expect(requests.where((r) => r.method == 'DELETE').map((r) => r.url.path), ['/api/meals/items/item-1']);
    });

    testWidgets('beginners see calories per food; nutrients are one tap away', (tester) async {
      Widget review() => ConfirmMealScreen(
        mealType: 'Lunch',
        date: '2026-11-11',
        initial: [DraftEntry(detectedName: 'banana', food: banana(), quantity: 120, unit: 'Gram')],
      );
      await pump(tester, session(level: ExperienceLevel.beginner), review());
      expect(find.text('107 kcal'), findsNWidgets(2)); // the food and the total
      expect(find.textContaining('Protein'), findsNothing);
      await tester.ensureVisible(find.text('Nutrients'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Nutrients'));
      await tester.pumpAndSettle();
      expect(find.textContaining('Protein 1.3 g'), findsOneWidget);

      await pump(tester, session(level: ExperienceLevel.advanced), review());
      expect(find.text('Nutrients'), findsNothing);
      expect(find.textContaining('107 kcal · Protein'), findsOneWidget);
    });

    testWidgets('the meal is chosen at the top, every tab label is whole, and search explains "per 100 g"', (tester) async {
      await pump(tester, session(), const LogMealScreen(mealType: 'Dinner', date: '2026-11-11', mode: LogMode.search));
      expect(find.text('Add what you ate'), findsOneWidget);
      expect(tester.widget<TabBar>(find.byType(TabBar)).isScrollable, isTrue);
      expect(tester.widget<ChoiceChip>(find.widgetWithText(ChoiceChip, 'Dinner')).selected, isTrue);
      await tester.tap(find.widgetWithText(ChoiceChip, 'Breakfast'));
      await tester.pumpAndSettle();
      expect(tester.widget<ChoiceChip>(find.widgetWithText(ChoiceChip, 'Breakfast')).selected, isTrue);

      expect(find.text('Barcode number'), findsNothing); // behind a link, not on the first view
      await tester.enterText(find.byType(TextField).first, 'ban');
      await tester.pump(const Duration(milliseconds: 500));
      await tester.pumpAndSettle();
      expect(find.textContaining('about the weight of a medium apple'), findsOneWidget);
      expect(find.text('89 kcal\nper 100 g'), findsOneWidget);
      expect(find.text('USDA'), findsNothing); // official tables need no badge
      expect(find.text('Community data'), findsOneWidget);

      await tester.tap(find.text('Bananas, raw'));
      await tester.pumpAndSettle();
      expect(tester.widget<ChoiceChip>(find.widgetWithText(ChoiceChip, 'Breakfast')).selected, isTrue); // carried to the review
    });
  });
}
