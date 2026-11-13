import 'api.dart';
import 'models.dart';

double? _d(Object? v) => (v as num?)?.toDouble();

// ------------------------------------------------------------------- portion guide

class HandGuide {
  HandGuide.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      name = j['name'] as String,
      foodGroup = j['foodGroup'] as String,
      roughly = j['roughly'] as String,
      examples = j['examples'] as String;
  final String id, name, foodGroup, roughly, examples;
}

class PortionMeasure {
  PortionMeasure.fromJson(Map<String, dynamic> j)
    : measure = j['measure'] as String,
      name = j['name'] as String,
      amount = _d(j['amount']) ?? 0,
      isDefault = j['isDefault'] as bool? ?? false;
  final String measure, name;
  final double amount;
  final bool isDefault;
}

class PortionItem {
  PortionItem.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      food = j['food'] as String,
      unit = j['unit'] as String? ?? 'Gram',
      measures = [for (final m in j['measures'] as List? ?? const []) PortionMeasure.fromJson(m as Map<String, dynamic>)];
  final String id, food, unit;
  final List<PortionMeasure> measures;
  String get symbol => unit == 'Millilitre' ? 'ml' : 'g';
}

class PortionGroup {
  PortionGroup.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      items = [for (final i in j['items'] as List? ?? const []) PortionItem.fromJson(i as Map<String, dynamic>)];
  final String id, title;
  final List<PortionItem> items;
}

class PortionGuideData {
  PortionGuideData.fromJson(Map<String, dynamic> j)
    : hands = [for (final h in j['hands'] as List? ?? const []) HandGuide.fromJson(h as Map<String, dynamic>)],
      groups = [for (final g in j['groups'] as List? ?? const []) PortionGroup.fromJson(g as Map<String, dynamic>)],
      note = j['note'] as String? ?? '',
      lessonId = j['lessonId'] as String?,
      reviewed = j['reviewed'] as bool? ?? false;
  final List<HandGuide> hands;
  final List<PortionGroup> groups;
  final String note;
  final String? lessonId;
  final bool reviewed;
}

// ------------------------------------------------------------------- food comparison

/// Values for the compared amount. Null means the source has no value, never zero.
class CompareValues {
  CompareValues.fromJson(Map<String, dynamic> j)
    : kcal = (j['energyKcal'] as num?)?.toInt(),
      protein = _d(j['protein']),
      carbohydrate = _d(j['carbohydrate']),
      fat = _d(j['fat']),
      fibre = _d(j['fibre']);
  final int? kcal;
  final double? protein, carbohydrate, fat, fibre;
}

class CompareSide {
  CompareSide.fromJson(Map<String, dynamic> j)
    : food = Food.fromJson(j['food'] as Map<String, dynamic>),
      values = CompareValues.fromJson(j['values'] as Map<String, dynamic>);
  final Food food;
  final CompareValues values;
}

class FoodComparisonData {
  FoodComparisonData.fromJson(Map<String, dynamic> j)
    : amount = _d(j['amount']) ?? 100,
      sameUnit = j['sameUnit'] as bool? ?? true,
      a = CompareSide.fromJson(j['a'] as Map<String, dynamic>),
      b = CompareSide.fromJson(j['b'] as Map<String, dynamic>),
      sentences = [for (final s in j['sentences'] as List? ?? const []) (s as Map<String, dynamic>)['text'] as String];
  final double amount;
  final bool sameUnit;
  final CompareSide a, b;
  final List<String> sentences;
}

extension GuideApi on Api {
  Future<PortionGuideData> portionGuide() async => PortionGuideData.fromJson(await get('/api/learn/portion-guide') as Map<String, dynamic>);

  Future<FoodComparisonData> compareFoods(String a, String b, double amount) async => FoodComparisonData.fromJson(
    await get('/api/foods/compare?a=${Uri.encodeQueryComponent(a)}&b=${Uri.encodeQueryComponent(b)}&amount=${amount.toStringAsFixed(amount % 1 == 0 ? 0 : 1)}')
        as Map<String, dynamic>,
  );
}
