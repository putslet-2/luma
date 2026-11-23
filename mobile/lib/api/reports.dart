import 'dart:typed_data';

import 'api.dart';

int? _i(Object? v) => (v as num?)?.round();
double? _d(Object? v) => (v as num?)?.toDouble();
DateTime _date(Object? v) => DateTime.parse(v as String);
List<T> _list<T>(Object? v, T Function(Map<String, dynamic>) f) => [for (final x in (v as List? ?? const [])) f(x as Map<String, dynamic>)];

/// Water, sleep and steps for one day. Null = not recorded.
class HabitDay {
  const HabitDay({required this.date, this.waterMl, this.sleepMinutes, this.steps});
  HabitDay.fromJson(Map<String, dynamic> j) : date = _date(j['date']), waterMl = _i(j['waterMl']), sleepMinutes = _i(j['sleepMinutes']), steps = _i(j['steps']);
  final DateTime date;
  final int? waterMl, sleepMinutes, steps;
  bool get isEmpty => waterMl == null && sleepMinutes == null && steps == null;
}

const measurementFields = ['waist', 'hips', 'neck', 'chest', 'thigh', 'arm'];

/// Body measurements in cm. Null = not measured.
class MeasurementDay {
  MeasurementDay.fromJson(Map<String, dynamic> j)
    : date = _date(j['date']),
      cm = {for (final f in measurementFields) f: _d(j['${f}Cm'])};
  final DateTime date;
  final Map<String, double?> cm;
}

class Point {
  Point.fromJson(Map<String, dynamic> j) : date = _date(j['date']), value = _d(j['kg'])!;
  const Point(this.date, this.value);
  final DateTime date;
  final double value;
}

class TrendData {
  TrendData.fromJson(Map<String, dynamic> j)
    : from = j['from'] == null ? null : DateTime.parse(j['from'] as String),
      to = j['to'] == null ? null : DateTime.parse(j['to'] as String),
      daily = _list(j['dailyWeights'], Point.fromJson),
      weekly = _list(j['weeklyAverages'], Point.fromJson),
      trendKgPerWeek = _d(j['trendKgPerWeek']),
      measurements = {
        for (final e in (j['measurements'] as Map<String, dynamic>? ?? const {}).entries) e.key: _list(e.value, Point.fromJson),
      };
  /// The period asked for (e.g. the last 90 days), so a chart spans it even when weigh-ins cover only part of it.
  final DateTime? from, to;
  final List<Point> daily, weekly;
  final double? trendKgPerWeek;
  final Map<String, List<Point>> measurements;
}

class Highlight {
  Highlight.fromJson(Map<String, dynamic> j) : code = j['code'] as String, text = j['text'] as String, lessonId = j['lessonId'] as String?;
  final String code, text;
  final String? lessonId;
}

class FoodSummary {
  FoodSummary.fromJson(Map<String, dynamic> j)
    : daysLogged = _i(j['daysLogged']) ?? 0,
      averageCalories = _i(j['averageCalories']),
      averageProtein = _i(j['averageProteinGrams']),
      averageCarbs = _i(j['averageCarbohydrateGrams']),
      averageFat = _i(j['averageFatGrams']),
      averageFibre = _i(j['averageFibreGrams']),
      daysWithinRange = _i(j['daysWithinRange']),
      targetCalories = _i(j['targetCalories']),
      targetProtein = _i(j['targetProteinGrams']),
      targetFibre = _i(j['targetFibreGrams']),
      split = j['energySplit'] == null
          ? null
          : (
              protein: _i(j['energySplit']['proteinPercent'])!,
              carbs: _i(j['energySplit']['carbohydratePercent'])!,
              fat: _i(j['energySplit']['fatPercent'])!,
            );
  final int daysLogged;
  final int? averageCalories, averageProtein, averageCarbs, averageFat, averageFibre, daysWithinRange, targetCalories, targetProtein, targetFibre;
  final ({int protein, int carbs, int fat})? split;
}

class WeightSummary {
  WeightSummary.fromJson(Map<String, dynamic> j)
    : weighInDays = _i(j['weighInDays']) ?? 0,
      averageKg = _d(j['averageKg']),
      changeKg = _d(j['changeKg']),
      previousAverageKg = _d(j['previousAverageKg']),
      points = _list(j['points'], Point.fromJson);
  final int weighInDays;
  final double? averageKg, changeKg, previousAverageKg;
  final List<Point> points;
}

class HabitSummary {
  HabitSummary.fromJson(Map<String, dynamic> j)
    : daysRecorded = _i(j['daysRecorded']) ?? 0,
      averageWaterMl = _i(j['averageWaterMl']),
      averageSleepMinutes = _i(j['averageSleepMinutes']),
      averageSteps = _i(j['averageSteps']);
  final int daysRecorded;
  final int? averageWaterMl, averageSleepMinutes, averageSteps;
}

class MeasurementSummary {
  MeasurementSummary.fromJson(Map<String, dynamic> j)
    : end = j['end'] == null ? null : MeasurementDay.fromJson(j['end'] as Map<String, dynamic>),
      changeCm = {for (final e in (j['changeCm'] as Map<String, dynamic>? ?? const {}).entries) e.key: _d(e.value)!};
  final MeasurementDay? end;
  final Map<String, double> changeCm;
}

class PeriodReport {
  PeriodReport.fromJson(Map<String, dynamic> j)
    : from = _date(j['from']),
      to = _date(j['to']),
      daysElapsed = _i(j['daysElapsed']) ?? 0,
      isPartial = j['isPartial'] as bool? ?? false,
      food = FoodSummary.fromJson(j['food'] as Map<String, dynamic>),
      weight = WeightSummary.fromJson(j['weight'] as Map<String, dynamic>),
      activityMinutes = _i(j['activity']?['totalMinutes']) ?? 0,
      activeDays = _i(j['activity']?['activeDays']) ?? 0,
      habits = HabitSummary.fromJson(j['habits'] as Map<String, dynamic>),
      measurements = MeasurementSummary.fromJson(j['measurements'] as Map<String, dynamic>),
      lessonsFinished = _i(j['lessonsFinished']) ?? 0,
      highlights = _list(j['highlights'], Highlight.fromJson);
  final DateTime from, to;
  final int daysElapsed, activityMinutes, activeDays, lessonsFinished;
  final bool isPartial;
  final FoodSummary food;
  final WeightSummary weight;
  final HabitSummary habits;
  final MeasurementSummary measurements;
  final List<Highlight> highlights;
}

class DayRow {
  DayRow.fromJson(Map<String, dynamic> j)
    : date = _date(j['date']),
      calories = _i(j['calories']),
      protein = _i(j['proteinGrams']),
      carbs = _i(j['carbohydrateGrams']),
      fat = _i(j['fatGrams']),
      fibre = _i(j['fibreGrams']),
      weightKg = _d(j['weightKg']),
      activityMinutes = _i(j['activityMinutes']) ?? 0;
  final DateTime date;
  final int? calories, protein, carbs, fat, fibre;
  final double? weightKg;
  final int activityMinutes;
}

class WeeklyReport {
  WeeklyReport.fromJson(Map<String, dynamic> j)
    : report = PeriodReport.fromJson(j['report'] as Map<String, dynamic>),
      days = _list(j['days'], DayRow.fromJson),
      macroDetailLocked = j['macroDetailLocked'] as bool? ?? true,
      previousWeekStart = j['previousWeekStart'] == null ? null : _date(j['previousWeekStart']),
      nextWeekStart = j['nextWeekStart'] == null ? null : _date(j['nextWeekStart']);
  final PeriodReport report;
  final List<DayRow> days;
  final bool macroDetailLocked;
  final DateTime? previousWeekStart, nextWeekStart;
}

class WeekRow {
  WeekRow.fromJson(Map<String, dynamic> j)
    : from = _date(j['from']),
      to = _date(j['to']),
      daysLogged = _i(j['daysLogged']) ?? 0,
      averageCalories = _i(j['averageCalories']),
      averageKg = _d(j['averageKg']),
      activityMinutes = _i(j['activityMinutes']) ?? 0;
  final DateTime from, to;
  final int daysLogged, activityMinutes;
  final int? averageCalories;
  final double? averageKg;
}

class MonthlyReport {
  MonthlyReport.fromJson(Map<String, dynamic> j)
    : month = j['month'] as String,
      report = PeriodReport.fromJson(j['report'] as Map<String, dynamic>),
      weeks = _list(j['weeks'], WeekRow.fromJson),
      previous = j['previous'] == null ? null : PeriodReport.fromJson(j['previous'] as Map<String, dynamic>),
      averageKgChange = _d(j['comparison']?['averageKgChange']),
      averageCaloriesChange = _i(j['comparison']?['averageCaloriesChange']),
      macroDetailLocked = j['macroDetailLocked'] as bool? ?? true,
      pdfAvailable = j['pdfAvailable'] as bool? ?? false;
  final String month;
  final PeriodReport report;
  final List<WeekRow> weeks;
  final PeriodReport? previous;
  final double? averageKgChange;
  final int? averageCaloriesChange;
  final bool macroDetailLocked, pdfAvailable;
}

class MonthRow {
  MonthRow.fromJson(Map<String, dynamic> j)
    : month = DateTime(_i(j['year'])!, _i(j['month'])!),
      daysLogged = _i(j['daysLogged']) ?? 0,
      averageCalories = _i(j['averageCalories']),
      averageProtein = _i(j['averageProteinGrams']),
      averageCarbs = _i(j['averageCarbohydrateGrams']),
      averageFat = _i(j['averageFatGrams']),
      averageKg = _d(j['averageKg']),
      activityMinutes = _i(j['activityMinutes']) ?? 0,
      averageSteps = _i(j['averageSteps']),
      averageSleepMinutes = _i(j['averageSleepMinutes']),
      waistCm = _d(j['waistCm']);
  final DateTime month;
  final int daysLogged, activityMinutes;
  final int? averageCalories, averageProtein, averageCarbs, averageFat, averageSteps, averageSleepMinutes;
  final double? averageKg, waistCm;
}

String _ymd(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
String monthKey(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}';

extension ReportsApi on Api {
  Future<HabitDay> habits(DateTime date) async => HabitDay.fromJson(await get('/api/habits/${_ymd(date)}') as Map<String, dynamic>);
  Future<HabitDay> setHabits(DateTime date, {int? waterMl, int? sleepMinutes, int? steps}) async =>
      HabitDay.fromJson(await put('/api/habits/${_ymd(date)}', {'waterMl': waterMl, 'sleepMinutes': sleepMinutes, 'steps': steps}) as Map<String, dynamic>);

  Future<List<MeasurementDay>> measurements() async => _list(await get('/api/body-measurements'), MeasurementDay.fromJson);

  /// `values` by field name (waist, hips…), in cm or inches as `unit` says.
  Future<void> setMeasurements(DateTime date, String unit, Map<String, double?> values) =>
      put('/api/body-measurements/${_ymd(date)}', {'unit': unit, ...values});

  Future<WeeklyReport> weeklyReport([DateTime? weekStart]) async =>
      WeeklyReport.fromJson(await get('/api/reports/weekly${weekStart == null ? '' : '?weekStart=${_ymd(weekStart)}'}') as Map<String, dynamic>);
  Future<MonthlyReport> monthlyReport([DateTime? month]) async =>
      MonthlyReport.fromJson(await get('/api/reports/monthly${month == null ? '' : '?month=${monthKey(month)}'}') as Map<String, dynamic>);
  Future<TrendData> trends(int days) async => TrendData.fromJson(await get('/api/reports/trends?days=$days') as Map<String, dynamic>);
  Future<List<MonthRow>> compareMonths(int months) async => _list((await get('/api/reports/compare?months=$months'))['rows'], MonthRow.fromJson);
  Future<Uint8List> monthlyPdf(DateTime month) => getBytes('/api/reports/monthly/pdf?month=${monthKey(month)}');
}
