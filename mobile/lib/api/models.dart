double? _d(Object? v) => v == null ? null : (v as num).toDouble();
int? _i(Object? v) => v == null ? null : (v as num).toInt();
List<String> _strings(Object? v) => [for (final s in (v as List? ?? const [])) s as String];

class Target {
  Target.fromJson(Map<String, dynamic> j)
    : safetyStatus = j['safetyStatus'] as String,
      dailyCalories = _i(j['dailyCalories']),
      minCalories = _i(j['minimumCaloriesInRange']),
      maxCalories = _i(j['maximumCaloriesInRange']),
      protein = _i(j['proteinGrams']),
      carbohydrate = _i(j['carbohydrateGrams']),
      fat = _i(j['fatGrams']),
      fibre = _i(j['fibreGrams']),
      clinicallyReviewed = j['ruleSetClinicallyReviewed'] as bool? ?? false,
      macrosPrescriptive = (j['macros'] as Map<String, dynamic>?)?['isPrescriptive'] as bool? ?? true,
      explanation = _strings(j['explanation']);

  final String safetyStatus;
  final int? dailyCalories, minCalories, maxCalories, protein, carbohydrate, fat, fibre;
  final bool clinicallyReviewed;

  /// False when the engine could not fit protein, fat and carbohydrate inside the validated reference ranges:
  /// the grams are then references, not targets.
  final bool macrosPrescriptive;
  final List<String> explanation;
  bool get approved => safetyStatus == 'Approved' && dailyCalories != null;
}

class Totals {
  const Totals(this.calories, this.protein, this.carbohydrate, this.fat, this.fibre);
  Totals.fromJson(Map<String, dynamic> j)
    : calories = _d(j['calories']) ?? 0,
      protein = _d(j['proteinGrams']) ?? 0,
      carbohydrate = _d(j['carbohydrateGrams']) ?? 0,
      fat = _d(j['fatGrams']) ?? 0,
      fibre = _d(j['fibreGrams']) ?? 0;
  static const zero = Totals(0, 0, 0, 0, 0);
  final double calories, protein, carbohydrate, fat, fibre;
  Totals operator +(Totals o) => Totals(calories + o.calories, protein + o.protein, carbohydrate + o.carbohydrate, fat + o.fat, fibre + o.fibre);
}

class Portion {
  Portion.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      description = j['description'] as String,
      amount = _d(j['amountInBaseUnit'])!,
      isEstimate = j['isEstimate'] as bool? ?? false,
      isDefault = j['isDefault'] as bool? ?? false;
  final String id;
  final String description;
  final double amount;

  /// A household measure (spoon, ladle, unit…): a typical weight, shown with "≈".
  final bool isEstimate;
  final bool isDefault;
}

class Food {
  Food.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      name = j['name'] as String,
      brand = j['brand'] as String?,
      source = j['source'] as String,
      sourceCode = j['sourceCode'] as String? ?? '',
      alternateName = j['alternateName'] as String?,
      isVerified = j['isVerifiedSource'] as bool? ?? false,
      baseUnit = j['baseUnit'] as String? ?? 'Gram',
      kcal = _d(j['per100g']['energyKcal']),
      protein = _d(j['per100g']['protein']),
      carbohydrate = _d(j['per100g']['carbohydrate']),
      fat = _d(j['per100g']['fat']),
      fibre = _d(j['per100g']['fibre']),
      portions = [for (final p in (j['portions'] as List? ?? const [])) Portion.fromJson(p as Map<String, dynamic>)];

  final String id, name, source, sourceCode, baseUnit;
  final String? brand, alternateName;
  final bool isVerified;
  final double? kcal, protein, carbohydrate, fat, fibre;
  final List<Portion> portions;
  bool get isLiquid => baseUnit == 'Millilitre';
  String get baseSymbol => isLiquid ? 'ml' : 'g';
  String get displayName => brand == null ? name : '$name ($brand)';

  /// The portion to suggest first: the database's serving, else the usual household measure ("1 concha").
  Portion? get defaultPortion => portions.where((p) => p.isDefault).firstOrNull ?? portions.firstOrNull;

  /// Nutrition for an amount in the base unit, from the database's per-100 values.
  Totals forAmount(double base) {
    double s(double? per100) => (per100 ?? 0) * base / 100;
    return Totals(s(kcal), s(protein), s(carbohydrate), s(fat), s(fibre));
  }
}

class MealItem {
  MealItem.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      foodName = j['foodName'] as String,
      source = j['source'] as String? ?? '',
      isVerified = j['isVerifiedSource'] as bool? ?? false,
      quantity = _d(j['quantity']) ?? 0,
      unit = j['unit'] as String? ?? 'Gram',
      portionDescription = j['portionDescription'] as String?,
      grams = _d(j['grams']) ?? 0,
      baseUnit = j['baseUnit'] as String? ?? 'Gram',
      totals = Totals(_d(j['calories']) ?? 0, _d(j['proteinGrams']) ?? 0, _d(j['carbohydrateGrams']) ?? 0, _d(j['fatGrams']) ?? 0, _d(j['fibreGrams']) ?? 0),
      isUserCorrected = j['isUserCorrected'] as bool? ?? false,
      entryMethod = j['entryMethod'] as String? ?? 'Search',
      portionIsEstimate = j['portionIsEstimate'] as bool? ?? false;

  final String id, foodName, source, unit, baseUnit, entryMethod;
  final String? portionDescription;
  final bool isVerified, isUserCorrected, portionIsEstimate;
  final double quantity, grams;
  final Totals totals;
}

class Meal {
  Meal.fromJson(Map<String, dynamic> j)
    : date = j['date'] as String? ?? '',
      mealType = j['mealType'] as String,
      items = [for (final i in j['items'] as List) MealItem.fromJson(i as Map<String, dynamic>)],
      totals = Totals.fromJson(j['totals'] as Map<String, dynamic>);
  final String date, mealType;
  final List<MealItem> items;
  final Totals totals;
}

class Dashboard {
  Dashboard.fromJson(Map<String, dynamic> j)
    : target = j['target'] == null ? null : Target.fromJson(j['target'] as Map<String, dynamic>),
      consumed = Totals.fromJson(j['consumed'] as Map<String, dynamic>),
      withinRange = j['withinFlexibleRange'] as bool? ?? false,
      meals = [for (final m in j['meals']['meals'] as List) Meal.fromJson(m as Map<String, dynamic>)],
      markedComplete = j['meals']['markedComplete'] as bool? ?? false,
      weeklyExplanation = _strings(j['weeklyProgress']?['explanation']),
      home = j['home'] == null ? null : HomeContext.fromJson(j['home'] as Map<String, dynamic>);
  final Target? target;
  final HomeContext? home;
  final Totals consumed;
  final bool withinRange, markedComplete;
  final List<Meal> meals;
  final List<String> weeklyExplanation;
}

/// One item in the meal being reviewed before saving. Nutrition shown here is computed from the
/// database values of the chosen food; the server recomputes it when the meal is saved.
class DraftEntry {
  DraftEntry({
    required this.detectedName,
    required this.food,
    required this.quantity,
    required this.unit,
    this.portionId,
    this.isEstimate = false,
    this.quantityMin,
    this.quantityMax,
    this.confidence,
    this.cookingMethod = 'Unknown',
    this.candidates = const [],
    this.entryMethod = 'Search',
    this.separateDish = false,
  });

  factory DraftEntry.fromDraftJson(Map<String, dynamic> j, String entryMethod) => DraftEntry(
    detectedName: j['detectedName'] as String,
    food: j['food'] == null ? null : Food.fromJson(j['food'] as Map<String, dynamic>),
    quantity: _d(j['quantity'])!,
    unit: j['unit'] as String,
    portionId: j['portionId'] as String?,
    isEstimate: j['isEstimate'] as bool? ?? false,
    quantityMin: _d(j['quantityMin']),
    quantityMax: _d(j['quantityMax']),
    confidence: j['confidence'] as String?,
    cookingMethod: j['cookingMethod'] as String? ?? 'Unknown',
    candidates: [for (final c in (j['candidates'] as List? ?? const [])) Food.fromJson(c as Map<String, dynamic>)],
    entryMethod: entryMethod,
    separateDish: j['separateDish'] as bool? ?? false,
  );

  final String detectedName;
  Food? food;
  double quantity;
  String unit; // Gram | Millilitre | Portion
  String? portionId;
  bool isEstimate;
  final double? quantityMin, quantityMax;
  final String? confidence;
  final String cookingMethod;
  final List<Food> candidates;
  final String entryMethod;

  /// Photo only: on another plate or in the background — may not be the user's food.
  final bool separateDish;

  Portion? get portion => food?.portions.where((p) => p.id == portionId).firstOrNull;

  /// Amount in the food's base unit, or null when it can't be resolved (needs a portion, or g/ml mismatch).
  double? get baseAmount {
    final f = food;
    if (f == null || quantity <= 0) return null;
    if (unit == 'Portion') return portion == null ? null : quantity * portion!.amount;
    if ((unit == 'Gram' && f.isLiquid) || (unit == 'Millilitre' && !f.isLiquid)) return null;
    return quantity;
  }

  Totals? get totals => baseAmount == null ? null : food!.forAmount(baseAmount!);
  bool get ready => totals != null;

  Map<String, dynamic> toRequest() => {
    'foodId': food!.id,
    'quantity': quantity,
    'unit': unit,
    if (portionId != null && unit == 'Portion') 'portionId': portionId,
    'entryMethod': entryMethod,
    'cookingMethod': cookingMethod,
    'portionIsEstimate': isEstimate,
  };
}

class MealDraft {
  MealDraft.fromJson(Map<String, dynamic> j)
    : source = j['source'] as String,
      photoId = j['photoId'] as String?,
      mealType = j['mealType'] as String?,
      items = [for (final i in j['items'] as List) DraftEntry.fromDraftJson(i as Map<String, dynamic>, j['source'] as String)],
      unrecognised = _strings(j['unrecognised']),
      notices = _strings(j['notices']);
  final String source;
  final String? photoId, mealType;
  final List<DraftEntry> items;
  final List<String> unrecognised, notices;
}

/// How much detail the app shows. Presentation only: it never changes a calculation.
enum ExperienceLevel {
  beginner('Beginner'),
  intermediate('Intermediate'),
  advanced('Advanced');

  const ExperienceLevel(this.api);
  final String api;
  static ExperienceLevel parse(Object? v) => values.where((e) => e.api == v).firstOrNull ?? intermediate;
}

/// Start, latest and target weight in kg, from recorded weigh-ins (never invented: `latestKg` is null until one exists).
class WeightOverview {
  const WeightOverview({this.startKg, this.startDate, this.latestKg, this.latestDate, this.targetKg, this.trendKgPerWeek, this.weighedToday = false, this.healthyRange});
  WeightOverview.fromJson(Map<String, dynamic> j)
    : startKg = _d(j['startKg']),
      startDate = j['startDate'] as String?,
      latestKg = _d(j['latestKg']),
      latestDate = j['latestDate'] as String?,
      targetKg = _d(j['targetKg']),
      trendKgPerWeek = _d(j['trendKgPerWeek']),
      weighedToday = j['weighedToday'] as bool? ?? false,
      healthyRange = j['healthyRange'] is Map ? (j['healthyRange'] as Map).cast<String, dynamic>() : null;
  final double? startKg, latestKg, targetKg, trendKgPerWeek;

  /// The healthy weight range for the person's age and height (`minimumKg`, `maximumKg`, `minimumLb`, `maximumLb`,
  /// `olderAdult`); null without a date of birth and height, or under 18. Guidance only.
  final Map<String, dynamic>? healthyRange;
  final String? startDate, latestDate;
  final bool weighedToday;
}

/// The extra data the Home screen needs, from `GET /api/dashboard`.
class HomeContext {
  const HomeContext({
    this.firstName,
    this.level = ExperienceLevel.intermediate,
    this.measurementSystem = 'Metric',
    this.goal,
    this.weight = const WeightOverview(),
    this.mealsLoggedToday = 0,
    this.activityMinutesToday = 0,
    this.activityLoggedToday = false,
    this.waterMlToday,
    this.sleepMinutesToday,
    this.stepsToday,
    this.lastMealDate,
  });
  HomeContext.fromJson(Map<String, dynamic> j)
    : firstName = j['firstName'] as String?,
      level = ExperienceLevel.parse(j['experienceLevel']),
      measurementSystem = j['measurementSystem'] as String? ?? 'Metric',
      goal = j['goal'] as String?,
      weight = WeightOverview.fromJson(j['weight'] as Map<String, dynamic>? ?? const {}),
      mealsLoggedToday = _i(j['mealsLoggedToday']) ?? 0,
      activityMinutesToday = _i(j['activityMinutesToday']) ?? 0,
      activityLoggedToday = j['activityLoggedToday'] as bool? ?? false,
      waterMlToday = _i(j['habitsToday']?['waterMl']),
      sleepMinutesToday = _i(j['habitsToday']?['sleepMinutes']),
      stepsToday = _i(j['habitsToday']?['steps']),
      lastMealDate = j['lastMealDate'] as String?;
  final String? firstName, goal;

  /// The latest day before today with food logged ("2026-11-10"), for a gentle welcome back.
  final String? lastMealDate;
  final int? waterMlToday, sleepMinutesToday, stepsToday;
  final ExperienceLevel level;
  final String measurementSystem;
  final WeightOverview weight;
  final int mealsLoggedToday, activityMinutesToday;
  final bool activityLoggedToday;
}

/// An Academy lesson the coach suggested (the server only lets real lesson ids through).
class CoachLesson {
  CoachLesson.fromJson(Map<String, dynamic> j) : id = j['id'] as String, title = j['title'] as String, minutes = j['minutes'] as int? ?? 3;
  final String id, title;
  final int minutes;
}

class CoachReply {
  CoachReply.fromJson(Map<String, dynamic> j)
    : text = j['reply'] as String,
      lessons = [for (final l in j['lessons'] as List? ?? const []) CoachLesson.fromJson(l as Map<String, dynamic>)];
  final String text;
  final List<CoachLesson> lessons;
}
