import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/api/models.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/screens/quick_add.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

Map<String, dynamic> _item(String id, String name, double kcal, {double grams = 100}) => {
  'id': id,
  'foodName': name,
  'source': 'TACO (NEPA/UNICAMP, Brasil)',
  'isVerifiedSource': true,
  'quantity': grams,
  'unit': 'Gram',
  'grams': grams,
  'baseUnit': 'Gram',
  'calories': kcal,
  'proteinGrams': 1,
  'carbohydrateGrams': 1,
  'fatGrams': 1,
  'fibreGrams': 0,
};

class _Server {
  _Server({this.empty = false});
  final bool empty;
  final calls = <(String, String, Map<String, dynamic>?)>[];

  /// When set, saves wait for it, like a slow network.
  Completer<void>? slow;

  late final client = MockClient((req) async {
    final body = req.body.isEmpty ? null : jsonDecode(req.body) as Map<String, dynamic>;
    calls.add((req.method, req.url.path, body));
    if (req.method != 'GET' && slow != null) await slow!.future;
    Object? json = switch ((req.method, req.url.path)) {
      ('GET', '/api/meals/recent-foods') =>
        empty
            ? []
            : [
                {
                  'itemId': 'r1',
                  'foodName': 'Pão francês',
                  'source': 'TACO',
                  'isVerifiedSource': true,
                  'quantity': 1,
                  'unit': 'Portion',
                  'portionDescription': '1 unidade',
                  'grams': 50,
                  'baseUnit': 'Gram',
                  'calories': 150,
                  'timesLogged': 9,
                  'lastLoggedOn': '2026-11-10',
                },
              ],
      ('GET', '/api/favourites') =>
        empty
            ? []
            : [
                {
                  'id': 'f1',
                  'name': 'Café da manhã de sempre',
                  'items': [
                    {'foodName': 'Pão francês'},
                    {'foodName': 'Café com leite'},
                  ],
                  'totals': {'calories': 230, 'proteinGrams': 8, 'carbohydrateGrams': 35, 'fatGrams': 5, 'fibreGrams': 1},
                },
              ],
      ('GET', '/api/meals/daily') => {
        'meals': empty || req.url.queryParameters['date'] != '2026-11-10'
            ? []
            : [
                {
                  'date': '2026-11-10',
                  'mealType': 'Breakfast',
                  'items': [_item('y1', 'Papaya', 40, grams: 100), _item('y2', 'Granola', 200, grams: 45)],
                  'totals': {'calories': 240, 'proteinGrams': 2, 'carbohydrateGrams': 2, 'fatGrams': 2, 'fibreGrams': 0},
                },
              ],
      },
      ('POST', '/api/meals/repeat') => {
        'addedItemIds': ['n1', 'n2'],
      },
      ('POST', '/api/favourites/f1/log') => {
        'addedItemIds': ['n3'],
      },
      ('POST', '/api/favourites') => {'id': 'f2'},
      _ => null,
    };
    return http.Response(json == null ? '' : jsonEncode(json), json == null ? 204 : 200, headers: {'content-type': 'application/json; charset=utf-8'});
  });

  List<(String, String, Map<String, dynamic>?)> writes() => calls.where((c) => c.$1 != 'GET').toList();
}

Future<void> _pump(WidgetTester tester, _Server server, Widget child) async {
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: Session(Api(client: server.client)),
      child: MaterialApp(theme: lumaTheme(Brightness.light), home: child),
    ),
  );
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('shows yesterday, favourites and recent foods', (tester) async {
    final server = _Server();
    await _pump(
      tester,
      server,
      Scaffold(
        body: QuickAddPanel(date: '2026-11-11', mealType: 'Breakfast', onChanged: () {}),
      ),
    );
    expect(find.text('Same as yesterday'), findsOneWidget);
    expect(find.text('Papaya, Granola'), findsOneWidget);
    expect(find.text('Add all (240 kcal)'), findsOneWidget);
    expect(find.text('2 foods · 240 kcal'), findsOneWidget);
    expect(find.text('Café da manhã de sempre'), findsOneWidget);
    expect(find.text('Pão francês'), findsOneWidget);
    expect(find.text('1 × 1 unidade (50 g) · 150 kcal'), findsOneWidget);
    expect(find.byTooltip('Add Pão francês'), findsOneWidget); // spoken name for screen readers
  });

  testWidgets('"Add all" copies yesterday\'s items in order, then Undo removes them', (tester) async {
    final server = _Server();
    var changed = 0;
    await _pump(
      tester,
      server,
      Scaffold(
        body: QuickAddPanel(date: '2026-11-11', mealType: 'Breakfast', onChanged: () => changed++),
      ),
    );
    await tester.tap(find.text('Add all (240 kcal)'));
    await tester.pumpAndSettle();

    final repeat = server.writes().single;
    expect(repeat.$2, '/api/meals/repeat');
    expect(repeat.$3!['itemIds'], ['y1', 'y2']);
    expect(repeat.$3!['date'], '2026-11-11');
    expect(repeat.$3!['mealType'], 'Breakfast');
    expect((repeat.$3!['idempotencyKey'] as String).length, greaterThanOrEqualTo(8));
    expect(find.text('Added to Breakfast: same as yesterday'), findsOneWidget);
    expect(tester.widget<SnackBar>(find.byType(SnackBar)).persist, isFalse); // closes by itself
    expect(changed, 1);

    await tester.tap(find.text('Undo'));
    await tester.pumpAndSettle();
    expect(server.writes().skip(1).map((c) => '${c.$1} ${c.$2}'), ['DELETE /api/meals/items/n1', 'DELETE /api/meals/items/n2']);
    expect(changed, 2);
  });

  testWidgets('one tap adds a recent food or a favourite', (tester) async {
    final server = _Server();
    await _pump(
      tester,
      server,
      Scaffold(
        body: QuickAddPanel(date: '2026-11-11', mealType: 'Breakfast', onChanged: () {}),
      ),
    );
    await tester.tap(find.byTooltip('Add Pão francês'));
    await tester.pumpAndSettle();
    expect(server.writes().last.$3!['itemIds'], ['r1']);

    await tester.tap(find.byTooltip('Add Café da manhã de sempre'));
    await tester.pumpAndSettle();
    expect(server.writes().last.$2, '/api/favourites/f1/log');
  });

  testWidgets('a double tap adds only once', (tester) async {
    final server = _Server();
    await _pump(
      tester,
      server,
      Scaffold(
        body: QuickAddPanel(date: '2026-11-11', mealType: 'Breakfast', onChanged: () {}),
      ),
    );
    server.slow = Completer<void>();
    await tester.tap(find.byTooltip('Add Pão francês'));
    await tester.pump();
    expect(find.byTooltip('Add Pão francês'), findsNothing); // a spinner replaces the button while saving
    await tester.tap(find.byType(ListTile).last, warnIfMissed: false); // tapping again does nothing
    server.slow!.complete();
    await tester.pumpAndSettle();
    expect(server.writes().length, 1);
  });

  testWidgets('a new user starts on Search instead of an empty Recent tab', (tester) async {
    final server = _Server(empty: true);
    await _pump(tester, server, const LogMealScreen(mealType: 'Lunch', date: '2026-11-11'));
    expect(find.byType(FoodSearchPanel), findsOneWidget);
    expect(find.byType(QuickAddPanel), findsNothing);
  });

  testWidgets('closing after a quick add tells the Today screen to refresh', (tester) async {
    final server = _Server();
    bool? result;
    await _pump(
      tester,
      server,
      Builder(
        builder: (context) => Scaffold(
          body: TextButton(
            onPressed: () async => result = await Navigator.of(context).push<bool>(
              MaterialPageRoute(
                builder: (_) => const LogMealScreen(mealType: 'Breakfast', date: '2026-11-11'),
              ),
            ),
            child: const Text('open'),
          ),
        ),
      ),
    );
    await tester.tap(find.text('open'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.byTooltip('Add Pão francês'));
    await tester.pumpAndSettle();
    await tester.tap(find.byTooltip('Add Pão francês'));
    await tester.pumpAndSettle();
    await tester.tap(find.byTooltip('Back'));
    await tester.pumpAndSettle();
    expect(result, isTrue);
  });

  testWidgets('saving a meal as a favourite suggests a name', (tester) async {
    final server = _Server();
    final meal = Meal.fromJson({
      'date': '2026-11-11',
      'mealType': 'Lunch',
      'items': [_item('a', 'Arroz', 130), _item('b', 'Feijão', 80)],
      'totals': {'calories': 210, 'proteinGrams': 2, 'carbohydrateGrams': 2, 'fatGrams': 2, 'fibreGrams': 0},
    });
    await _pump(
      tester,
      server,
      Builder(
        builder: (context) => Scaffold(
          body: TextButton(onPressed: () => saveFavouriteDialog(context, meal), child: const Text('save')),
        ),
      ),
    );
    await tester.tap(find.text('save'));
    await tester.pumpAndSettle();
    expect(find.widgetWithText(TextField, 'My usual lunch'), findsOneWidget);
    await tester.tap(find.widgetWithText(FilledButton, 'Save'));
    await tester.pumpAndSettle();
    expect(server.writes().single.$3, {
      'name': 'My usual lunch',
      'itemIds': ['a', 'b'],
    });
    expect(find.text('Saved “My usual lunch” to favourites.'), findsOneWidget);
  });
}
