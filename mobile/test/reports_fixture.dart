import 'dart:convert';

import 'package:http/http.dart' as http;

/// A stand-in for the reports, habits and measurements API, shaped like the server's responses.
class FakeReports {
  bool premium = false;
  Map<String, dynamic>? habitsToday = {'date': '2026-11-11', 'waterMl': 1500, 'sleepMinutes': null, 'steps': 6200};
  List<Map<String, dynamic>> measurements = [
    {'date': '2026-10-20', 'waistCm': 92.0, 'hipsCm': 104.0, 'neckCm': null, 'chestCm': null, 'thighCm': null, 'armCm': null},
    {'date': '2026-11-10', 'waistCm': 90.5, 'hipsCm': 103.0, 'neckCm': null, 'chestCm': null, 'thighCm': null, 'armCm': null},
  ];

  /// When set, PUT /api/body-measurements answers with this 400 problem.
  Map<String, dynamic>? measurementError;

  static Map<String, dynamic> period({
    String from = '2026-11-09',
    String to = '2026-11-15',
    int days = 3,
    bool partial = true,
    int logged = 2,
    int? avgKcal = 1850,
    double? changeKg = -0.4,
    bool premium = false,
  }) => {
    'from': from,
    'to': to,
    'daysElapsed': days,
    'isPartial': partial,
    'food': {
      'daysLogged': logged,
      'averageCalories': avgKcal,
      'averageProteinGrams': 82,
      'averageCarbohydrateGrams': premium ? 210 : null,
      'averageFatGrams': premium ? 61 : null,
      'averageFibreGrams': 19,
      'daysWithinRange': 1,
      'targetCalories': 1980,
      'targetProteinGrams': 94,
      'targetFibreGrams': 25,
      'energySplit': premium ? {'proteinPercent': 18, 'carbohydratePercent': 52, 'fatPercent': 30} : null,
    },
    'weight': {
      'weighInDays': 2,
      'firstKg': 80.0,
      'lastKg': 79.6,
      'changeKg': changeKg,
      'averageKg': 79.8,
      'previousAverageKg': 80.3,
      'points': [
        {'date': '2026-11-09', 'kg': 80.0},
        {'date': '2026-11-11', 'kg': 79.6},
      ],
    },
    'activity': {'totalMinutes': 30, 'activeDays': 1},
    'habits': {'daysRecorded': 2, 'averageWaterMl': 1750, 'waterDays': 2, 'averageSleepMinutes': 425, 'sleepDays': 2, 'averageSteps': null, 'stepsDays': 0},
    'measurements': {
      'start': null,
      'end': {'date': '2026-11-10', 'waistCm': 90.5, 'hipsCm': null, 'neckCm': null, 'chestCm': null, 'thighCm': null, 'armCm': null},
      'changeCm': {'waist': -1.5},
    },
    'lessonsFinished': 1,
    'highlights': [
      {'code': 'report_days_logged', 'text': 'You logged food on $logged of $days days.', 'lessonId': null},
      {'code': 'report_weight_is_a_trend', 'text': 'Day-to-day weight goes up and down, mostly with water. Look at the trend, not one number.', 'lessonId': 'progress-fluctuation'},
    ],
  };

  Map<String, dynamic> weekly(String? weekStart) {
    final last = weekStart == '2026-11-02';
    return {
      'report': last ? period(from: '2026-11-02', to: '2026-11-08', days: 7, partial: false, premium: premium) : period(premium: premium),
      'days': [
        for (var i = 0; i < 7; i++)
          {
            'date': '2026-11-${((last ? 2 : 9) + i).toString().padLeft(2, '0')}',
            'calories': i < 2 ? 1800 + i * 100 : null,
            'proteinGrams': i < 2 ? 80 : null,
            'carbohydrateGrams': premium && i < 2 ? 200 : null,
            'fatGrams': premium && i < 2 ? 60 : null,
            'fibreGrams': i < 2 ? 18 : null,
            'weightKg': null,
            'activityMinutes': 0,
            'waterMl': null,
            'sleepMinutes': null,
            'steps': null,
          },
      ],
      'macroDetailLocked': !premium,
      'previousWeekStart': last ? null : '2026-11-02',
      'nextWeekStart': last ? '2026-11-09' : null,
    };
  }

  (int, Object) monthly(String? month) {
    if (!premium && month != null && month.compareTo('2026-10') < 0) return (403, {'code': 'premium_required'});
    return (
      200,
      {
        'month': month ?? '2026-11',
        'report': period(from: '2026-11-01', to: '2026-11-30', days: 11, premium: premium),
        'weeks': [
          {'from': '2026-11-01', 'to': '2026-11-01', 'daysLogged': 0, 'averageCalories': null, 'averageKg': null, 'weighInDays': 0, 'activityMinutes': 0},
          {'from': '2026-11-02', 'to': '2026-11-08', 'daysLogged': 4, 'averageCalories': 1900, 'averageKg': 80.2, 'weighInDays': 2, 'activityMinutes': 60},
        ],
        'previous': period(from: '2026-10-01', to: '2026-10-31', days: 31, partial: false, logged: 12),
        'comparison': {'averageCaloriesChange': -50, 'averageKgChange': -0.8, 'daysLoggedChange': 2, 'activityMinutesChange': 10},
        'macroDetailLocked': !premium,
        'pdfAvailable': premium,
      },
    );
  }

  Map<String, dynamic> trends(int days) => {
    'from': '2026-08-14',
    'to': '2026-11-11',
    'dailyWeights': [
      {'date': '2026-10-21', 'kg': 81.2},
      {'date': '2026-10-28', 'kg': 80.8},
      {'date': '2026-11-04', 'kg': 80.3},
      {'date': '2026-11-11', 'kg': 79.6},
    ],
    'weeklyAverages': [
      {'date': '2026-10-19', 'kg': 81.2},
      {'date': '2026-10-26', 'kg': 80.8},
      {'date': '2026-11-02', 'kg': 80.3},
      {'date': '2026-11-09', 'kg': 79.6},
    ],
    'trendKgPerWeek': -0.52,
    'measurements': {
      'waist': [
        {'date': '2026-10-20', 'kg': 92.0},
        {'date': '2026-11-10', 'kg': 90.5},
      ],
    },
  };

  Map<String, dynamic> compare(int months) => {
    'months': months,
    'rows': [
      for (var i = months - 1; i >= 0; i--)
        {
          'year': DateTime(2026, 11 - i).year,
          'month': DateTime(2026, 11 - i).month,
          'daysLogged': i == 1 ? 0 : 10,
          'averageCalories': i == 1 ? null : 1900,
          'averageProteinGrams': i == 1 ? null : 85,
          'averageCarbohydrateGrams': i == 1 ? null : 210,
          'averageFatGrams': i == 1 ? null : 62,
          'averageFibreGrams': null,
          'averageKg': i == 1 ? null : 80.0 + i * 0.5,
          'weighInDays': i == 1 ? 0 : 4,
          'activityMinutes': 120,
          'averageSteps': null,
          'averageSleepMinutes': 420,
          'waistCm': null,
        },
    ],
  };

  http.Response? handle(http.Request req) {
    final path = req.url.path;
    final q = req.url.queryParameters;
    (int, Object?)? r;
    if (path == '/api/reports/weekly') {
      r = (200, weekly(q['weekStart']));
    } else if (path == '/api/reports/monthly') {
      r = monthly(q['month']);
    } else if (path == '/api/reports/trends') {
      final days = int.parse(q['days'] ?? '90');
      r = days > 90 && !premium ? (403, {'code': 'premium_required'}) : (200, trends(days));
    } else if (path == '/api/reports/compare') {
      r = premium ? (200, compare(int.parse(q['months'] ?? '3'))) : (403, {'code': 'premium_required'});
    } else if (path.startsWith('/api/habits/')) {
      final date = path.substring('/api/habits/'.length);
      if (req.method == 'PUT') {
        final b = jsonDecode(req.body) as Map<String, dynamic>;
        habitsToday = {'date': date, ...b};
        r = (200, habitsToday);
      } else {
        r = (200, habitsToday ?? {'date': date, 'waterMl': null, 'sleepMinutes': null, 'steps': null});
      }
    } else if (path == '/api/body-measurements') {
      r = (200, measurements);
    } else if (path.startsWith('/api/body-measurements/') && req.method == 'PUT') {
      r = measurementError != null ? (400, measurementError) : (200, {'date': path.split('/').last});
    }
    if (r == null) return null;
    return http.Response(jsonEncode(r.$2), r.$1, headers: {'content-type': 'application/json; charset=utf-8'});
  }
}
