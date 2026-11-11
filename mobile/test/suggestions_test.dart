import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/screens/suggestions.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

Map<String, dynamic> _plate(String language) => {
  'id': 'pf-frango',
  'name': language == 'en' ? 'Rice, beans, grilled chicken and salad' : 'Arroz, feijão, frango grelhado e salada',
  'items': [
    {
      'foodId': 'a',
      'name': language == 'en' ? 'White rice' : 'Arroz branco',
      'foodName': 'Arroz, tipo 1, cozido',
      'source': 'TACO',
      'grams': 157.5,
      'calories': 202,
      'quantity': 3.5,
      'measure': language == 'en' ? 'serving spoon' : 'colher de servir',
      'portionId': 'p1',
    },
    {
      'foodId': 'b',
      'name': language == 'en' ? 'Pinto beans (carioca)' : 'Feijão carioca',
      'foodName': 'Feijão, carioca, cozido',
      'source': 'TACO',
      'grams': 120,
      'calories': 92,
    },
    {
      'foodId': 'c',
      'name': language == 'en' ? 'Grilled chicken breast' : 'Peito de frango grelhado',
      'foodName': 'Frango, peito',
      'source': 'TACO',
      'grams': 150,
      'calories': 239,
    },
  ],
  'totals': {'calories': 523.4, 'proteinGrams': 54.6, 'carbohydrateGrams': 60, 'fatGrams': 5, 'fibreGrams': 8},
};

class _Server {
  _Server({this.budget = 823, this.empty = false, this.checkAllergies = false, this.language = 'en'});
  final int? budget;
  final bool empty, checkAllergies;
  final String language;
  final calls = <(String, String, Map<String, dynamic>?)>[];
  Completer<void>? slow;

  late final client = MockClient((req) async {
    final body = req.body.isEmpty ? null : jsonDecode(req.body) as Map<String, dynamic>;
    calls.add((req.method, req.url.path, body));
    if (req.method != 'GET' && slow != null) await slow!.future;
    final Object? json = switch ((req.method, req.url.path)) {
      ('GET', '/api/meals/suggestions') => {
        'mealType': req.url.queryParameters['mealType'],
        'calorieBudget': budget,
        'checkAllergies': checkAllergies,
        'suggestions': empty ? [] : [_plate(language)],
      },
      ('POST', '/api/meals/suggestions/pf-frango/log') => {
        'addedItemIds': ['n1', 'n2', 'n3'],
      },
      ('GET', '/api/meals/recent-foods') || ('GET', '/api/favourites') => [],
      ('GET', '/api/meals/daily') => {'meals': []},
      _ => null,
    };
    return http.Response(json == null ? '' : jsonEncode(json), json == null ? 204 : 200, headers: {'content-type': 'application/json; charset=utf-8'});
  });

  List<(String, String, Map<String, dynamic>?)> writes() => calls.where((c) => c.$1 != 'GET').toList();
}

Future<void> _pump(WidgetTester tester, _Server server, Widget child, {double textScale = 1}) async {
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: Session(Api(client: server.client))..language = server.language,
      child: MaterialApp(
        theme: lumaTheme(Brightness.light),
        builder: (context, w) => MediaQuery(
          data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(textScale)),
          child: w!,
        ),
        home: child,
      ),
    ),
  );
  await tester.pumpAndSettle();
}

Widget _panel({VoidCallback? onChanged}) => Scaffold(
  body: SuggestionsPanel(date: '2026-11-11', mealType: 'Lunch', onChanged: onChanged ?? () {}),
);

void main() {
  testWidgets('shows Brazilian ideas sized for the meal, with each food and its amount', (tester) async {
    final semantics = tester.ensureSemantics();
    final server = _Server();
    await _pump(tester, server, _panel());
    expect(server.calls.first.$2, '/api/meals/suggestions');
    expect(find.textContaining('sized for your lunch — about 823 kcal'), findsOneWidget);
    expect(find.text('Rice, beans, grilled chicken and salad'), findsOneWidget);
    expect(find.text('3½ × serving spoon · White rice (≈157.5 g)'), findsOneWidget); // no scale needed
    expect(find.text('120 g · Pinto beans (carioca)'), findsOneWidget);
    expect(find.text('523 kcal · 55 g protein'), findsOneWidget);
    await tester.ensureVisible(find.text('Add this meal'));
    await tester.pumpAndSettle();
    expect(find.bySemanticsLabel('Add this meal: Rice, beans, grilled chicken and salad'), findsOneWidget);
    expect(find.textContaining('TACO'), findsOneWidget); // where the numbers come from
    expect(find.textContaining("can't check automatically"), findsNothing);
    semantics.dispose();
  });

  testWidgets('"Add this meal" adds it as shown, then Undo removes it', (tester) async {
    final server = _Server();
    var changed = 0;
    await _pump(tester, server, _panel(onChanged: () => changed++));
    await tester.tap(find.text('Add this meal'));
    await tester.pumpAndSettle();

    final log = server.writes().single;
    expect(log.$2, '/api/meals/suggestions/pf-frango/log');
    expect(log.$3!['date'], '2026-11-11');
    expect(log.$3!['mealType'], 'Lunch');
    expect((log.$3!['idempotencyKey'] as String).length, greaterThanOrEqualTo(8));
    expect(find.text('Added to Lunch: Rice, beans, grilled chicken and salad'), findsOneWidget);
    expect(changed, 1);

    await tester.tap(find.text('Undo'));
    await tester.pumpAndSettle();
    expect(server.writes().skip(1).map((c) => '${c.$1} ${c.$2}'), ['DELETE /api/meals/items/n1', 'DELETE /api/meals/items/n2', 'DELETE /api/meals/items/n3']);
    expect(changed, 2);
  });

  testWidgets('a double tap adds the meal only once', (tester) async {
    final server = _Server()..slow = Completer<void>();
    await _pump(tester, server, _panel());
    await tester.tap(find.text('Add this meal'));
    await tester.pump();
    await tester.tap(find.text('Add this meal'), warnIfMissed: false);
    server.slow!.complete();
    await tester.pumpAndSettle();
    expect(server.writes().length, 1);
  });

  testWidgets('asks to check ingredients for allergies Luma cannot check', (tester) async {
    await _pump(tester, _Server(checkAllergies: true), _panel());
    expect(find.textContaining("can't check automatically"), findsOneWidget);
  });

  testWidgets('explains when nothing fits, and when there is no target yet', (tester) async {
    await _pump(tester, _Server(empty: true, budget: null), _panel());
    expect(find.textContaining('No ideas fit your eating style'), findsOneWidget);
    expect(find.textContaining('Set up your profile'), findsOneWidget);
    expect(find.text('Add this meal'), findsNothing);
  });

  testWidgets('in Portuguese', (tester) async {
    await _pump(tester, _Server(language: 'pt-BR'), _panel());
    expect(find.textContaining('no tamanho do seu almoço'), findsOneWidget);
    expect(find.text('3½ × colher de servir · Arroz branco (≈157.5 g)'), findsOneWidget);
    expect(find.text('523 kcal · 55 g de proteína'), findsOneWidget);
    expect(find.text('Adicionar esta refeição'), findsOneWidget);
  });

  for (final scale in [1.0, 2.0, 3.0]) {
    testWidgets('the Ideas tab fits on a small phone at ${scale}x text', (tester) async {
      tester.view.physicalSize = const Size(375 * 3, 812 * 3);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      await _pump(
        tester,
        _Server(checkAllergies: true),
        const LogMealScreen(mealType: 'Lunch', date: '2026-11-11'),
        textScale: scale,
      );
      final tab = find.text('Ideas');
      await tester.ensureVisible(tab);
      await tester.pumpAndSettle();
      await tester.tap(tab);
      await tester.pumpAndSettle();
      expect(find.byType(SuggestionsPanel), findsOneWidget);
      await tester.ensureVisible(find.text('Add this meal'));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
    });
  }
}
