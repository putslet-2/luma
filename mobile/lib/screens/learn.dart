import 'package:flutter/material.dart';

import '../api/academy.dart';
import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'tools.dart';

const _moduleIcons = <String, IconData>{
  'bolt': Icons.bolt,
  'nutrients': Icons.egg_alt_outlined,
  'meals': Icons.restaurant_outlined,
  'edit_note': Icons.edit_note,
  'habits': Icons.self_improvement,
  'show_chart': Icons.show_chart,
};

IconData moduleIcon(String name) => _moduleIcons[name] ?? Icons.menu_book_outlined;

Future<void> openLesson(BuildContext context, String lessonId) =>
    Navigator.of(context).push(MaterialPageRoute(builder: (_) => LessonScreen(lessonId: lessonId)));

/// The Learn tab: Luma Academy. Free on every plan.
class LearnScreen extends StatefulWidget {
  const LearnScreen({super.key, this.active = true});
  final bool active;
  @override
  State<LearnScreen> createState() => _LearnScreenState();
}

class _LearnScreenState extends State<LearnScreen> {
  AcademyOverview? _data;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void didUpdateWidget(LearnScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _load();
  }

  Future<void> _load() async {
    final session = context.session;
    try {
      final d = await session.api.academy();
      if (mounted) {
        setState(() {
          _data = d;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    }
  }

  Future<void> _open(Widget screen) async {
    await Navigator.of(context).push(MaterialPageRoute(builder: (_) => screen));
    await _load(); // progress changed
  }

  @override
  Widget build(BuildContext context) {
    final data = _data;
    if (data == null) {
      return AppPage(
        title: context.t('academyTitle'),
        children: [
          if (_error != null) ...[ErrorLine(_error), OutlinedButton(onPressed: _load, child: Text(context.t('retry')))] else const Center(child: CircularProgressIndicator()),
        ],
      );
    }
    final theme = Theme.of(context);
    final next = data.nextLessonId == null ? null : data.lesson(data.nextLessonId!);
    final nextModule = next == null ? null : data.moduleOf(next.id);
    return RefreshIndicator(
      onRefresh: _load,
      child: AppPage(
        title: context.t('academyTitle'),
        children: [
          Muted(context.t('academyIntro')),
          Semantics(
            container: true,
            label: context.t('lessonsDone', {'n': data.completedLessons, 'total': data.totalLessons}),
            excludeSemantics: true,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(context.t('lessonsDone', {'n': data.completedLessons, 'total': data.totalLessons}), style: theme.textTheme.titleSmall),
                const SizedBox(height: 6),
                ClipRRect(
                  borderRadius: BorderRadius.circular(8),
                  child: LinearProgressIndicator(
                    value: data.totalLessons == 0 ? 0 : data.completedLessons / data.totalLessons,
                    minHeight: 8,
                    backgroundColor: theme.colorScheme.surfaceContainerHighest,
                  ),
                ),
              ],
            ),
          ),
          if (next != null)
            Section(
              soft: true,
              children: [
                Label(context.t(data.completedLessons == 0 ? 'startHere' : 'continueLearning')),
                Text(next.title, style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w600)),
                Muted([if (nextModule != null) nextModule.title, context.t('minutesShort', {'n': next.minutes})].join(' · ')),
                Align(
                  alignment: Alignment.centerLeft,
                  child: FilledButton(onPressed: () => _open(LessonScreen(lessonId: next.id)), child: Text(context.t('continueLearning'))),
                ),
              ],
            )
          else
            Section(soft: true, children: [Text(context.t('allLessonsDone'))]),
          const ToolLinks(),
          for (final m in data.modules)
            Card(
              child: ListTile(
                minTileHeight: 72,
                leading: Icon(moduleIcon(m.icon), color: theme.colorScheme.primary),
                title: Text(m.title),
                subtitle: Text('${m.summary}\n${context.t('moduleProgress', {'n': m.completedLessons, 'total': m.totalLessons})}'),
                isThreeLine: true,
                trailing: m.completedLessons == m.totalLessons && m.totalLessons > 0
                    ? Icon(Icons.check_circle, color: theme.colorScheme.primary)
                    : const Icon(Icons.chevron_right),
                onTap: () => _open(ModuleScreen(moduleId: m.id)),
              ),
            ),
          Muted(context.t('notReviewed')),
        ],
      ),
    );
  }
}

/// One module's lessons, with what's finished and the best quiz score.
class ModuleScreen extends StatefulWidget {
  const ModuleScreen({super.key, required this.moduleId});
  final String moduleId;
  @override
  State<ModuleScreen> createState() => _ModuleScreenState();
}

class _ModuleScreenState extends State<ModuleScreen> {
  ModuleSummary? _module;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final session = context.session;
    try {
      final d = await session.api.academy();
      if (mounted) setState(() => _module = d.modules.where((m) => m.id == widget.moduleId).firstOrNull);
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final m = _module;
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(),
      body: m == null
          ? AppPage(children: [if (_error != null) ErrorLine(_error) else const Center(child: CircularProgressIndicator())])
          : AppPage(
              title: m.title,
              children: [
                Muted(m.summary),
                for (final (i, l) in m.lessons.indexed)
                  Card(
                    child: ListTile(
                      minTileHeight: 64,
                      leading: CircleAvatar(
                        backgroundColor: l.completed ? theme.colorScheme.primary : theme.colorScheme.surfaceContainerHighest,
                        foregroundColor: l.completed ? theme.colorScheme.onPrimary : theme.colorScheme.onSurface,
                        child: l.completed ? Icon(Icons.check, semanticLabel: context.t('lessonFinished')) : Text('${i + 1}'),
                      ),
                      title: Text(l.title),
                      subtitle: Text([
                        context.t('minutesShort', {'n': l.minutes}),
                        if (l.completed && l.bestScore != null && l.questionCount > 0) context.t('bestScore', {'score': l.bestScore!, 'total': l.questionCount}),
                      ].join(' · ')),
                      trailing: const Icon(Icons.chevron_right),
                      onTap: () async {
                        await openLesson(context, l.id);
                        await _load();
                      },
                    ),
                  ),
              ],
            ),
    );
  }
}

/// A lesson: text, key points and a practice quiz scored on the server. Every answer gets its explanation.
class LessonScreen extends StatefulWidget {
  const LessonScreen({super.key, required this.lessonId});
  final String lessonId;
  @override
  State<LessonScreen> createState() => _LessonScreenState();
}

class _LessonScreenState extends State<LessonScreen> {
  LessonContent? _lesson;
  List<int?> _answers = [];
  LessonResult? _result;
  bool _busy = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final session = context.session;
    try {
      final l = await session.api.lesson(widget.lessonId);
      if (mounted) {
        setState(() {
          _lesson = l;
          _answers = List.filled(l.quiz.length, null);
          _result = null;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    }
  }

  Future<void> _submit() async {
    final session = context.session;
    if (_answers.any((a) => a == null)) return setState(() => _error = session.t('answerEveryQuestion'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final r = await session.api.completeLesson(widget.lessonId, [for (final a in _answers) a!]);
      if (mounted) setState(() => _result = r);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = session.t(e.code == Api.networkError ? 'networkError' : 'genericError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  void _retry() => setState(() {
    _answers = List.filled(_lesson!.quiz.length, null);
    _result = null;
  });

  @override
  Widget build(BuildContext context) {
    final l = _lesson;
    if (l == null) {
      return Scaffold(
        appBar: AppBar(),
        body: AppPage(
          children: [
            if (_error != null) ...[ErrorLine(_error), OutlinedButton(onPressed: _load, child: Text(context.t('retry')))] else const Center(child: CircularProgressIndicator()),
          ],
        ),
      );
    }
    final theme = Theme.of(context);
    final result = _result;
    final next = result?.nextLessonId ?? l.nextLessonId;
    return Scaffold(
      appBar: AppBar(),
      body: AppPage(
        children: [
          Muted('${l.moduleTitle} · ${context.t('minutesShort', {'n': l.minutes})}'),
          Semantics(header: true, child: Text(l.title, style: theme.textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w700))),
          Text(l.summary, style: theme.textTheme.titleMedium?.copyWith(color: theme.colorScheme.primary)),
          for (final p in l.body) Text(p, style: theme.textTheme.bodyLarge?.copyWith(height: 1.45)),
          Section(
            soft: true,
            children: [
              Label(context.t('keyPoints')),
              for (final k in l.keyPoints)
                Row(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Padding(padding: const EdgeInsets.only(top: 2, right: 8), child: Icon(Icons.check, size: 18, color: theme.colorScheme.primary)),
                    Expanded(child: Text(k)),
                  ],
                ),
            ],
          ),
          if (l.quiz.isNotEmpty) ...[
            Text(context.t('quizTitle'), style: theme.textTheme.titleLarge),
            Muted(context.t('quizHelp')),
            for (final (i, q) in l.quiz.indexed)
              _QuestionCard(
                index: i,
                total: l.quiz.length,
                question: q,
                selected: _answers[i],
                result: result?.answers.elementAtOrNull(i),
                onSelect: result == null ? (o) => setState(() => _answers[i] = o) : null,
              ),
          ],
          ErrorLine(_error),
          if (result == null)
            FilledButton(
              onPressed: _busy ? null : _submit,
              child: Text(context.t(l.quiz.isEmpty ? 'markFinished' : 'checkAnswers')),
            )
          else ...[
            if (result.total != null)
              Semantics(
                liveRegion: true,
                child: Text(
                  context.t('scoreLine', {'score': result.score ?? 0, 'total': result.total!}),
                  style: theme.textTheme.titleLarge?.copyWith(color: theme.colorScheme.primary, fontWeight: FontWeight.w700),
                ),
              ),
            Muted(context.t('lessonDoneNote')),
            if (next != null)
              FilledButton(
                onPressed: () => Navigator.of(context).pushReplacement(MaterialPageRoute(builder: (_) => LessonScreen(lessonId: next))),
                child: Text(context.t('nextLesson')),
              ),
            if (l.quiz.isNotEmpty) OutlinedButton(onPressed: _retry, child: Text(context.t('tryAgain'))),
            TextButton(onPressed: () => Navigator.of(context).pop(), child: Text(context.t('backToAcademy'))),
          ],
          if (!l.reviewed) Muted(context.t('notReviewed')),
        ],
      ),
    );
  }
}

class _QuestionCard extends StatelessWidget {
  const _QuestionCard({required this.index, required this.total, required this.question, required this.selected, required this.result, required this.onSelect});
  final int index, total;
  final QuizQuestion question;
  final int? selected;
  final QuizAnswerResult? result;
  final ValueChanged<int>? onSelect;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final r = result;
    return Section(
      children: [
        Muted(context.t('questionN', {'n': index + 1, 'total': total})),
        Text(question.question, style: theme.textTheme.titleMedium),
        for (final (o, text) in question.options.indexed)
          _Option(
            text: text,
            selected: (r?.yourOption ?? selected) == o,
            state: r == null ? null : (o == r.correctOption ? true : (o == r.yourOption ? false : null)),
            onTap: onSelect == null ? null : () => onSelect!(o),
          ),
        if (r != null) ...[
          Row(
            children: [
              Icon(r.correct ? Icons.check_circle : Icons.info_outline, color: r.correct ? theme.colorScheme.primary : theme.colorScheme.tertiary),
              const SizedBox(width: 8),
              Expanded(child: Text(context.t(r.correct ? 'answerCorrect' : 'answerNotQuite'), style: theme.textTheme.titleSmall)),
            ],
          ),
          if (!r.correct) Text(context.t('correctAnswerIs', {'answer': question.options[r.correctOption]})),
          Muted(r.explanation),
        ],
      ],
    );
  }
}

/// One answer option. `state`: true = the correct answer, false = the person's wrong answer, null = neutral.
class _Option extends StatelessWidget {
  const _Option({required this.text, required this.selected, required this.state, required this.onTap});
  final String text;
  final bool selected;
  final bool? state;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    final color = switch (state) {
      true => scheme.primary,
      false => scheme.tertiary,
      null => selected ? scheme.primary : scheme.outlineVariant,
    };
    final icon = switch (state) {
      true => Icons.check_circle,
      false => Icons.cancel_outlined,
      null => selected ? Icons.radio_button_checked : Icons.radio_button_unchecked,
    };
    return Semantics(
      inMutuallyExclusiveGroup: true,
      selected: selected,
      button: onTap != null,
      child: InkWell(
        borderRadius: BorderRadius.circular(12),
        onTap: onTap,
        child: Container(
          constraints: const BoxConstraints(minHeight: 48),
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: color, width: selected || state != null ? 2 : 1),
          ),
          child: Row(
            children: [
              Icon(icon, color: color),
              const SizedBox(width: 12),
              Expanded(child: Text(text)),
            ],
          ),
        ),
      ),
    );
  }
}
