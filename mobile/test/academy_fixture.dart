import 'dart:convert';

import 'package:http/http.dart' as http;

/// A small stand-in for the Academy API: two modules with the lessons the app links to. Like the server, it never
/// sends the answers with a lesson; they only come back after the quiz is posted.
class FakeAcademy {
  final completed = <String, int?>{}; // lesson id -> best score

  static const _modules = [
    (
      id: 'basics',
      icon: 'bolt',
      title: 'Energy basics',
      summary: 'Calories, energy balance and how your target is set.',
      lessons: ['basics-calories', 'basics-balance'],
    ),
    (
      id: 'nutrients',
      icon: 'nutrients',
      title: 'Nutrients',
      summary: 'Protein, carbohydrates, fat, fibre and water.',
      lessons: ['nutrients-protein', 'nutrients-fibre', 'tracking-how', 'progress-fluctuation'],
    ),
  ];

  static const _titles = {
    'basics-calories': ('What is a calorie?', 'The energy in food, and why the number is an estimate.'),
    'basics-balance': ('Energy in, energy out', "Where your body's energy goes each day."),
    'nutrients-protein': ('Protein', 'Keeps you full and helps protect your muscles.'),
    'nutrients-fibre': ('Fibre', 'Helps digestion and keeps you full.'),
    'tracking-how': ('How to log food without stress', 'Roughly right is good enough.'),
    'progress-fluctuation': ('Why your weight goes up and down', 'Day-to-day changes are mostly water. Watch the trend.'),
  };

  /// Questions with their answers (index 0 of each record is the question). 'basics-balance' has no quiz.
  static const _quiz = <String, List<(String, List<String>, int, String)>>{
    'basics-calories': [
      ('Which gives the most energy per gram?', ['Fat', 'Protein', 'Carbohydrate'], 0, 'Fat gives about 9 kcal per gram; protein and carbohydrate about 4.'),
      ('What matters most for your progress?', ['Hitting the exact number every day', 'Being roughly right most days', 'Never going over the target'], 1, 'Targets and food values are estimates.'),
    ],
  };

  static List<String> get order => [for (final m in _modules) ...m.lessons];

  String? _nextUnfinished([String? after]) {
    final start = after == null ? 0 : order.indexOf(after) + 1;
    for (var i = 0; i < order.length; i++) {
      final id = order[(start + i) % order.length];
      if (!completed.containsKey(id)) return id;
    }
    return null;
  }

  Map<String, dynamic> overview() => {
    'completedLessons': completed.length,
    'totalLessons': order.length,
    'nextLessonId': _nextUnfinished(),
    'modules': [
      for (final m in _modules)
        {
          'id': m.id,
          'icon': m.icon,
          'title': m.title,
          'summary': m.summary,
          'completedLessons': m.lessons.where(completed.containsKey).length,
          'totalLessons': m.lessons.length,
          'lessons': [
            for (final id in m.lessons)
              {
                'id': id,
                'title': _titles[id]!.$1,
                'summary': _titles[id]!.$2,
                'minutes': 3,
                'questionCount': (_quiz[id] ?? const []).length,
                'completed': completed.containsKey(id),
                'bestScore': completed[id],
                'reviewed': false,
              },
          ],
        },
    ],
  };

  Map<String, dynamic> lesson(String id) {
    final i = order.indexOf(id);
    final module = _modules.firstWhere((m) => m.lessons.contains(id));
    return {
      'id': id,
      'moduleId': module.id,
      'moduleTitle': module.title,
      'title': _titles[id]!.$1,
      'summary': _titles[id]!.$2,
      'minutes': 3,
      'body': ['A calorie (kcal) is a unit of energy.', 'Roughly right, most days, is enough.'],
      'keyPoints': ['A calorie is a unit of energy.'],
      'quiz': [
        for (final q in _quiz[id] ?? const <(String, List<String>, int, String)>[]) {'question': q.$1, 'options': q.$2},
      ],
      'reviewed': false,
      'progress': completed.containsKey(id) ? {'completedAt': '2026-11-13T10:00:00Z', 'bestScore': completed[id], 'lastScore': completed[id], 'quizTotal': 2, 'attempts': 1} : null,
      'previousLessonId': i > 0 ? order[i - 1] : null,
      'nextLessonId': i < order.length - 1 ? order[i + 1] : null,
    };
  }

  /// Returns (status, body).
  (int, Map<String, dynamic>) complete(String id, List<int> answers) {
    final quiz = _quiz[id] ?? const [];
    if (answers.length != quiz.length) return (400, {'code': 'quiz_answers_invalid'});
    final results = [
      for (final (i, q) in quiz.indexed) {'correct': answers[i] == q.$3, 'yourOption': answers[i], 'correctOption': q.$3, 'explanation': q.$4},
    ];
    final score = results.where((r) => r['correct'] == true).length;
    final best = completed[id];
    completed[id] = quiz.isEmpty ? null : (best == null || score > best ? score : best);
    return (
      200,
      {
        'lessonId': id,
        'score': quiz.isEmpty ? null : score,
        'total': quiz.isEmpty ? null : quiz.length,
        'answers': results,
        'progress': {'completedAt': '2026-11-13T10:00:00Z', 'bestScore': completed[id], 'lastScore': quiz.isEmpty ? null : score, 'quizTotal': quiz.isEmpty ? null : quiz.length, 'attempts': 1},
        'nextLessonId': _nextUnfinished(id),
      },
    );
  }

  /// Answers Academy requests; null for any other path.
  http.Response? handle(http.Request req) {
    final path = req.url.path;
    (int, Object)? r;
    if (path == '/api/learn/modules') {
      r = (200, overview());
    } else if (path.startsWith('/api/learn/lessons/')) {
      final rest = path.substring('/api/learn/lessons/'.length);
      if (req.method == 'POST' && rest.endsWith('/complete')) {
        final id = rest.substring(0, rest.length - '/complete'.length);
        final answers = [for (final a in (jsonDecode(req.body)['answers'] as List? ?? const [])) a as int];
        r = _titles.containsKey(id) ? complete(id, answers) : (404, {'code': 'lesson_not_found'});
      } else {
        r = _titles.containsKey(rest) ? (200, lesson(rest)) : (404, {'code': 'lesson_not_found'});
      }
    }
    if (r == null) return null;
    return http.Response(jsonEncode(r.$2), r.$1, headers: {'content-type': 'application/json; charset=utf-8'});
  }
}
