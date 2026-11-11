import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/api/models.dart';
import 'package:luma/screens/home.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

/// TACO cooked beans: 76 kcal per 100 g, with the household measures the API adds.
final _beans = Food.fromJson({
  'id': 'beans',
  'name': 'Feijão, carioca, cozido',
  'source': 'TACO (NEPA/UNICAMP, Brasil)',
  'sourceCode': 'taco',
  'isVerifiedSource': true,
  'baseUnit': 'Gram',
  'per100g': {'energyKcal': 76, 'protein': 4.8, 'carbohydrate': 13.6, 'fat': 0.5, 'fibre': 8.5},
  'portions': [
    {'id': 'ladle', 'description': 'concha', 'amountInBaseUnit': 100, 'isEstimate': true, 'isDefault': true},
    {'id': 'tbsp', 'description': 'colher de sopa', 'amountInBaseUnit': 20, 'isEstimate': true, 'isDefault': false},
  ],
});

class _Server {
  final writes = <(String, String, Map<String, dynamic>)>[];
  late final client = MockClient((req) async {
    if (req.method != 'GET') writes.add((req.method, req.url.path, jsonDecode(req.body) as Map<String, dynamic>));
    final Object json = switch (req.url.path) {
      '/api/meals' => {
        'meal': {
          'id': 'm',
          'date': '2026-11-11',
          'mealType': 'Lunch',
          'items': [],
          'totals': {'calories': 0, 'proteinGrams': 0, 'carbohydrateGrams': 0, 'fatGrams': 0, 'fibreGrams': 0},
        },
        'addedItemIds': ['i1'],
        'replayed': false,
      },
      _ => <String, dynamic>{},
    };
    return http.Response(jsonEncode(json), 200, headers: {'content-type': 'application/json; charset=utf-8'});
  });
}

Future<void> _pump(WidgetTester tester, _Server server, Widget home, {double textScale = 1, String language = 'pt-BR'}) async {
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: Session(Api(client: server.client))..language = language,
      child: MaterialApp(
        theme: lumaTheme(Brightness.light),
        builder: (context, w) => MediaQuery(
          data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(textScale)),
          child: w!,
        ),
        home: home,
      ),
    ),
  );
  await tester.pumpAndSettle();
}

Widget _review() => ConfirmMealScreen(mealType: 'Lunch', date: '2026-11-11', initial: [draftForFood(_beans)]);

void main() {
  test('amounts are written as people say them', () {
    expect(fmtAmount(0.5), '½');
    expect(fmtAmount(1.5), '1½');
    expect(fmtAmount(2), '2');
    expect(fmtAmount(1.25), '1.25');
    expect(parseNum('1½'), 1.5);
    expect(parseNum('½'), 0.5);
    expect(parseNum('2,5'), 2.5);
  });

  testWidgets('a food starts with its usual kitchen measure, marked as approximate', (tester) async {
    await _pump(tester, _Server(), _review());
    expect(find.text('concha (≈100 g)'), findsOneWidget);
    expect(find.textContaining('76 kcal'), findsWidgets); // 1 ladle of beans
  });

  testWidgets('− and + change the amount by half a measure, and saving sends the measure', (tester) async {
    final server = _Server();
    await _pump(tester, server, _review());
    await tester.tap(find.byTooltip('Mais'));
    await tester.pump();
    expect(find.widgetWithText(TextField, '1½'), findsOneWidget);
    expect(find.textContaining('114 kcal'), findsWidgets); // 150 g
    await tester.tap(find.byTooltip('Menos'));
    await tester.tap(find.byTooltip('Menos'));
    await tester.tap(find.byTooltip('Menos')); // never below half a measure
    await tester.pump();
    expect(find.widgetWithText(TextField, '½'), findsOneWidget);

    await tester.ensureVisible(find.text('Salvar refeição'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Salvar refeição'));
    await tester.pumpAndSettle();
    final item = (server.writes.single.$3['items'] as List).single as Map<String, dynamic>;
    expect(item['foodId'], 'beans');
    expect(item['quantity'], 0.5);
    expect(item['unit'], 'Portion');
    expect(item['portionId'], 'ladle');
  });

  testWidgets('switching from a ladle to spoons or grams in one list', (tester) async {
    await _pump(tester, _Server(), _review());
    await tester.tap(find.text('concha (≈100 g)'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('colher de sopa (≈20 g)').last);
    await tester.pumpAndSettle();
    expect(find.textContaining('15 kcal'), findsWidgets); // 1 tablespoon = 20 g

    await tester.tap(find.text('colher de sopa (≈20 g)'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('g').last);
    await tester.pumpAndSettle();
    expect(find.widgetWithText(TextField, '20'), findsOneWidget); // the same amount of food, now in grams
  });

  testWidgets('the Today edit sheet changes the number of spoons with − and +', (tester) async {
    final server = _Server();
    final item = MealItem.fromJson({
      'id': 'i1',
      'foodName': 'Arroz, tipo 1, cozido',
      'quantity': 2,
      'unit': 'Portion',
      'portionDescription': 'colher de sopa',
      'grams': 50,
      'calories': 64,
    });
    await _pump(tester, server, Scaffold(body: EditItemSheet(item: item)));
    expect(find.text('× colher de sopa'), findsOneWidget);
    await tester.tap(find.byTooltip('Mais'));
    await tester.pump();
    await tester.ensureVisible(find.text('Salvar'));
    await tester.tap(find.text('Salvar'));
    await tester.pumpAndSettle();
    expect(server.writes.single.$2, '/api/meals/items/i1');
    expect(server.writes.single.$3['quantity'], 2.5);
  });

  for (final scale in [2.0, 3.0]) {
    testWidgets('the amount picker fits on a small phone at ${scale}x text', (tester) async {
      tester.view.physicalSize = const Size(375 * 3, 812 * 3);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      await _pump(tester, _Server(), _review(), textScale: scale);
      await tester.ensureVisible(find.byTooltip('Mais'));
      await tester.pumpAndSettle();
      await tester.tap(find.byTooltip('Mais'));
      await tester.pump();
      expect(tester.takeException(), isNull);
    });
  }
}
