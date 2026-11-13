import 'api.dart';

List<String> _strings(Object? v) => [for (final s in (v as List? ?? const [])) s as String];

class LessonSummary {
  LessonSummary.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      title = j['title'] as String,
      summary = j['summary'] as String? ?? '',
      minutes = j['minutes'] as int? ?? 3,
      questionCount = j['questionCount'] as int? ?? 0,
      completed = j['completed'] as bool? ?? false,
      bestScore = j['bestScore'] as int?,
      reviewed = j['reviewed'] as bool? ?? false;
  final String id, title, summary;
  final int minutes, questionCount;
  final bool completed, reviewed;
  final int? bestScore;
}

class ModuleSummary {
  ModuleSummary.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      icon = j['icon'] as String? ?? '',
      title = j['title'] as String,
      summary = j['summary'] as String? ?? '',
      completedLessons = j['completedLessons'] as int? ?? 0,
      totalLessons = j['totalLessons'] as int? ?? 0,
      lessons = [for (final l in j['lessons'] as List? ?? const []) LessonSummary.fromJson(l as Map<String, dynamic>)];
  final String id, icon, title, summary;
  final int completedLessons, totalLessons;
  final List<LessonSummary> lessons;
}

class AcademyOverview {
  AcademyOverview.fromJson(Map<String, dynamic> j)
    : completedLessons = j['completedLessons'] as int? ?? 0,
      totalLessons = j['totalLessons'] as int? ?? 0,
      nextLessonId = j['nextLessonId'] as String?,
      modules = [for (final m in j['modules'] as List? ?? const []) ModuleSummary.fromJson(m as Map<String, dynamic>)];
  final int completedLessons, totalLessons;
  final String? nextLessonId;
  final List<ModuleSummary> modules;

  LessonSummary? lesson(String id) => modules.expand((m) => m.lessons).where((l) => l.id == id).firstOrNull;
  ModuleSummary? moduleOf(String lessonId) => modules.where((m) => m.lessons.any((l) => l.id == lessonId)).firstOrNull;
}

class LessonProgress {
  LessonProgress.fromJson(Map<String, dynamic> j)
    : bestScore = j['bestScore'] as int?,
      lastScore = j['lastScore'] as int?,
      quizTotal = j['quizTotal'] as int?,
      attempts = j['attempts'] as int? ?? 0;
  final int? bestScore, lastScore, quizTotal;
  final int attempts;
}

class QuizQuestion {
  QuizQuestion.fromJson(Map<String, dynamic> j) : question = j['question'] as String, options = _strings(j['options']);
  final String question;
  final List<String> options;
}

/// A lesson as the app receives it: text and questions, never the answers (the server scores the quiz).
class LessonContent {
  LessonContent.fromJson(Map<String, dynamic> j)
    : id = j['id'] as String,
      moduleId = j['moduleId'] as String? ?? '',
      moduleTitle = j['moduleTitle'] as String? ?? '',
      title = j['title'] as String,
      summary = j['summary'] as String? ?? '',
      minutes = j['minutes'] as int? ?? 3,
      body = _strings(j['body']),
      keyPoints = _strings(j['keyPoints']),
      quiz = [for (final q in j['quiz'] as List? ?? const []) QuizQuestion.fromJson(q as Map<String, dynamic>)],
      reviewed = j['reviewed'] as bool? ?? false,
      progress = j['progress'] == null ? null : LessonProgress.fromJson(j['progress'] as Map<String, dynamic>),
      previousLessonId = j['previousLessonId'] as String?,
      nextLessonId = j['nextLessonId'] as String?;
  final String id, moduleId, moduleTitle, title, summary;
  final int minutes;
  final List<String> body, keyPoints;
  final List<QuizQuestion> quiz;
  final bool reviewed;
  final LessonProgress? progress;
  final String? previousLessonId, nextLessonId;
}

class QuizAnswerResult {
  QuizAnswerResult.fromJson(Map<String, dynamic> j)
    : correct = j['correct'] as bool,
      yourOption = j['yourOption'] as int,
      correctOption = j['correctOption'] as int,
      explanation = j['explanation'] as String? ?? '';
  final bool correct;
  final int yourOption, correctOption;
  final String explanation;
}

class LessonResult {
  LessonResult.fromJson(Map<String, dynamic> j)
    : score = j['score'] as int?,
      total = j['total'] as int?,
      answers = [for (final a in j['answers'] as List? ?? const []) QuizAnswerResult.fromJson(a as Map<String, dynamic>)],
      progress = LessonProgress.fromJson(j['progress'] as Map<String, dynamic>),
      nextLessonId = j['nextLessonId'] as String?;
  final int? score, total;
  final List<QuizAnswerResult> answers;
  final LessonProgress progress;
  final String? nextLessonId;
}

extension AcademyApi on Api {
  Future<AcademyOverview> academy() async => AcademyOverview.fromJson(await get('/api/learn/modules') as Map<String, dynamic>);
  Future<LessonContent> lesson(String id) async => LessonContent.fromJson(await get('/api/learn/lessons/${Uri.encodeComponent(id)}') as Map<String, dynamic>);

  /// Finishes a lesson. `answers` are option indexes, one per question; the server scores them.
  Future<LessonResult> completeLesson(String id, List<int> answers) async =>
      LessonResult.fromJson(await post('/api/learn/lessons/${Uri.encodeComponent(id)}/complete', {'answers': answers}) as Map<String, dynamic>);
}
