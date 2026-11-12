import 'package:flutter_test/flutter_test.dart';
import 'package:luma/api/models.dart';
import 'package:luma/l10n/strings.dart';

Food food({String baseUnit = 'Gram', List<Map<String, dynamic>> portions = const []}) => Food.fromJson({
  'id': 'f1',
  'name': 'Bananas, raw',
  'brand': null,
  'source': 'USDA FoodData Central',
  'isVerifiedSource': true,
  'baseUnit': baseUnit,
  'per100g': {'energyKcal': 89, 'protein': 1.09, 'carbohydrate': 22.8, 'fat': 0.33, 'fibre': 2.6},
  'portions': portions,
});

void main() {
  group('Target macros', () {
    test('macros are prescriptive unless the engine says otherwise', () {
      final base = {'safetyStatus': 'Approved', 'dailyCalories': 2350, 'proteinGrams': 96, 'fibreGrams': 25};
      expect(Target.fromJson(base).macrosPrescriptive, isTrue); // results stored before calculation 1.1.0
      expect(Target.fromJson({...base, 'macros': {'isPrescriptive': true}}).macrosPrescriptive, isTrue);
      expect(Target.fromJson({...base, 'macros': {'isPrescriptive': false}}).macrosPrescriptive, isFalse);
    });
  });

  group('DraftEntry', () {
    test('grams use database values per 100 g', () {
      final e = DraftEntry(detectedName: 'banana', food: food(), quantity: 120, unit: 'Gram');
      expect(e.baseAmount, 120);
      expect(e.totals!.calories, closeTo(106.8, 0.001));
      expect(e.ready, isTrue);
    });

    test('portions use the database portion weight', () {
      final e = DraftEntry(
        detectedName: 'banana',
        food: food(
          portions: [
            {'id': 'p1', 'description': '1 medium', 'amountInBaseUnit': 118},
          ],
        ),
        quantity: 2,
        unit: 'Portion',
        portionId: 'p1',
      );
      expect(e.baseAmount, 236);
    });

    test('portion without a chosen portion is not ready', () {
      final e = DraftEntry(detectedName: 'banana', food: food(), quantity: 1, unit: 'Portion');
      expect(e.ready, isFalse);
    });

    test('grams and millilitres are never mixed', () {
      expect(
        DraftEntry(
          detectedName: 'juice',
          food: food(baseUnit: 'Millilitre'),
          quantity: 250,
          unit: 'Gram',
        ).ready,
        isFalse,
      );
      expect(
        DraftEntry(
          detectedName: 'juice',
          food: food(baseUnit: 'Millilitre'),
          quantity: 250,
          unit: 'Millilitre',
        ).ready,
        isTrue,
      );
    });

    test('no food chosen means no nutrition (nothing invented)', () {
      final e = DraftEntry(detectedName: 'dragonfruit smoothie', food: null, quantity: 1, unit: 'Portion');
      expect(e.totals, isNull);
    });

    test('zero quantity is not ready', () {
      expect(DraftEntry(detectedName: 'banana', food: food(), quantity: 0, unit: 'Gram').ready, isFalse);
    });

    test('request carries estimate flag and entry method', () {
      final e = DraftEntry(detectedName: 'banana', food: food(), quantity: 120, unit: 'Gram', isEstimate: true, entryMethod: 'Photo');
      expect(e.toRequest(), containsPair('portionIsEstimate', true));
      expect(e.toRequest(), containsPair('entryMethod', 'Photo'));
      expect(e.toRequest().containsKey('portionId'), isFalse);
    });
  });

  test('every English string has a Portuguese translation', () {
    final missing = strings['en']!.keys.where((k) => !strings['pt-BR']!.containsKey(k)).toList();
    expect(missing, isEmpty);
  });
}
