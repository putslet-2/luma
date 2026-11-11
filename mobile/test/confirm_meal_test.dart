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
}
