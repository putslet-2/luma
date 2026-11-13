import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:provider/provider.dart';
import 'package:share_plus/share_plus.dart';

import '../api/api.dart';
import '../api/reports.dart';
import '../state/session.dart';
import '../ui/charts.dart';
import '../ui/widgets.dart';
import 'learn.dart';
import 'paywall.dart';
import 'progress.dart';

Future<String> _unit(BuildContext context) async {
  try {
    return (await context.api.profile())['measurementSystem'] as String? ?? 'Metric';
  } catch (_) {
    return 'Metric';
  }
}

String _err(Session s, Object e) => s.t(e is ApiException && e.code == Api.networkError ? 'networkError' : 'genericError');

// ------------------------------------------------------------------- weekly

class WeeklyReportScreen extends StatefulWidget {
  const WeeklyReportScreen({super.key, this.weekStart});
  final DateTime? weekStart;
  @override
  State<WeeklyReportScreen> createState() => _WeeklyReportScreenState();
}

class _WeeklyReportScreenState extends State<WeeklyReportScreen> {
  WeeklyReport? _data;
  String _unitName = 'Metric';
  String? _error;
  DateTime? _weekStart;

  @override
  void initState() {
    super.initState();
    _weekStart = widget.weekStart;
    _load();
  }

  Future<void> _load() async {
    final s = context.session;
    try {
      final results = await Future.wait([s.api.weeklyReport(_weekStart), _unit(context)]);
      if (mounted) {
        setState(() {
          _data = results[0] as WeeklyReport;
          _unitName = results[1] as String;
          _error = null;
        });
      }
    } catch (e) {
      if (mounted) setState(() => _error = _err(s, e));
    }
  }

  void _go(DateTime? week) {
    if (week == null) return;
    setState(() {
      _weekStart = week;
      _data = null;
    });
    _load();
  }

  @override
  Widget build(BuildContext context) {
    final d = _data;
    final lang = dateLang(context);
    return Scaffold(
      appBar: AppBar(title: Text(context.t('weeklyReport'))),
      body: d == null
          ? AppPage(children: [if (_error != null) ...[ErrorLine(_error), OutlinedButton(onPressed: _load, child: Text(context.t('retry')))] else const Center(child: CircularProgressIndicator())])
          : AppPage(
              children: [
                Row(
                  children: [
                    IconButton(
                      tooltip: context.t('previousWeek'),
                      onPressed: d.previousWeekStart == null ? null : () => _go(d.previousWeekStart),
                      icon: const Icon(Icons.chevron_left),
                    ),
                    Expanded(
                      child: Text(
                        '${DateFormat.MMMd(lang).format(d.report.from)} – ${DateFormat.MMMd(lang).format(d.report.to)}',
                        textAlign: TextAlign.center,
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                    ),
                    IconButton(
                      tooltip: context.t('nextWeek'),
                      onPressed: d.nextWeekStart == null ? null : () => _go(d.nextWeekStart),
                      icon: const Icon(Icons.chevron_right),
                    ),
                  ],
                ),
                if (d.report.isPartial) Muted(context.t('weekSoFar', {'n': d.report.daysElapsed})),
                _Highlights(highlights: d.report.highlights),
                _FoodSection(report: d.report, locked: d.macroDetailLocked, days: d.days),
                _WeightSection(report: d.report, unit: _unitName),
                _ActivityHabitsSection(report: d.report),
                _MeasurementSection(report: d.report, unit: _unitName),
                Muted(context.t('reportFootnote')),
              ],
            ),
    );
  }
}

// ------------------------------------------------------------------- monthly

class MonthlyReportScreen extends StatefulWidget {
  const MonthlyReportScreen({super.key, required this.month});
  final DateTime month;
  @override
  State<MonthlyReportScreen> createState() => _MonthlyReportScreenState();
}

class _MonthlyReportScreenState extends State<MonthlyReportScreen> {
  MonthlyReport? _data;
  String _unitName = 'Metric';
  String? _error, _message;
  bool _locked = false, _busy = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final s = context.session;
    try {
      final results = await Future.wait([s.api.monthlyReport(widget.month), _unit(context)]);
      if (mounted) {
        setState(() {
          _data = results[0] as MonthlyReport;
          _unitName = results[1] as String;
          _error = null;
        });
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => e.code == 'premium_required' ? _locked = true : _error = _err(s, e));
    } catch (e) {
      if (mounted) setState(() => _error = _err(s, e));
    }
  }

  Future<void> _pdf(BuildContext buttonContext) async {
    final s = context.session;
    if (!s.entitled('advancedReports')) {
      await openPaywall(context);
      return;
    }
    final box = buttonContext.findRenderObject() as RenderBox?;
    setState(() {
      _busy = true;
      _message = null;
    });
    try {
      final bytes = await s.api.monthlyPdf(widget.month);
      final name = 'luma-report-${monthKey(widget.month)}.pdf';
      await SharePlus.instance.share(ShareParams(
        files: [XFile.fromData(bytes, mimeType: 'application/pdf', name: name)],
        fileNameOverrides: [name],
        subject: s.t('monthlyReport'),
        sharePositionOrigin: box == null ? null : box.localToGlobal(Offset.zero) & box.size,
      ));
    } catch (e) {
      if (mounted) setState(() => _message = _err(s, e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final d = _data;
    final title = toBeginningOfSentenceCase(DateFormat.yMMMM(dateLang(context)).format(widget.month));
    final premium = context.watch<Session>().entitled('advancedReports');
    return Scaffold(
      appBar: AppBar(title: Text(title)),
      body: _locked
          ? AppPage(children: [Muted(context.t('olderMonthsPremium')), const LockedPremium(titleKey: 'featureAdvancedReports')])
          : d == null
          ? AppPage(children: [if (_error != null) ...[ErrorLine(_error), OutlinedButton(onPressed: _load, child: Text(context.t('retry')))] else const Center(child: CircularProgressIndicator())])
          : AppPage(
              children: [
                if (d.report.isPartial) Muted(context.t('monthSoFar', {'n': d.report.daysElapsed})),
                _Highlights(highlights: d.report.highlights),
                if (d.previous != null) _ComparisonSection(report: d, unit: _unitName),
                _FoodSection(report: d.report, locked: d.macroDetailLocked),
                _WeightSection(report: d.report, unit: _unitName),
                _WeeksSection(weeks: d.weeks, unit: _unitName),
                _ActivityHabitsSection(report: d.report),
                _MeasurementSection(report: d.report, unit: _unitName),
                Builder(
                  builder: (b) => OutlinedButton.icon(
                    icon: Icon(premium ? Icons.picture_as_pdf_outlined : Icons.lock_outline),
                    label: Text(context.t(premium ? 'downloadPdf' : 'downloadPdfPremium')),
                    onPressed: _busy ? null : () => _pdf(b),
                  ),
                ),
                if (_message != null) ErrorLine(_message),
                Muted(context.t('reportFootnote')),
              ],
            ),
    );
  }
}

// ------------------------------------------------------------------- compare (Premium)

class CompareMonthsScreen extends StatefulWidget {
  const CompareMonthsScreen({super.key});
  @override
  State<CompareMonthsScreen> createState() => _CompareMonthsScreenState();
}

class _CompareMonthsScreenState extends State<CompareMonthsScreen> {
  int _months = 3;
  List<MonthRow>? _rows;
  String _unitName = 'Metric';
  String? _error;
  bool _locked = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final s = context.session;
    try {
      final results = await Future.wait([s.api.compareMonths(_months), _unit(context)]);
      if (mounted) {
        setState(() {
          _rows = results[0] as List<MonthRow>;
          _unitName = results[1] as String;
          _error = null;
        });
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => e.code == 'premium_required' ? _locked = true : _error = _err(s, e));
    } catch (e) {
      if (mounted) setState(() => _error = _err(s, e));
    }
  }

  @override
  Widget build(BuildContext context) {
    final rows = _rows;
    final lang = dateLang(context);
    final notRecorded = context.t('notRecorded');
    String n(int? v, String unit) => v == null ? notRecorded : '${fmtInt(context, v)}$unit';
    return Scaffold(
      appBar: AppBar(title: Text(context.t('compareMonths'))),
      body: _locked
          ? AppPage(children: [const LockedPremium(titleKey: 'featureAdvancedReports')])
          : AppPage(
              children: [
                Wrap(
                  spacing: 8,
                  children: [
                    for (final m in const [3, 6, 12])
                      ChoiceChip(
                        label: Text(context.t('monthsN', {'n': m})),
                        selected: _months == m,
                        onSelected: (_) {
                          setState(() {
                            _months = m;
                            _rows = null;
                          });
                          _load();
                        },
                      ),
                  ],
                ),
                if (_error != null) ErrorLine(_error),
                if (rows == null && _error == null) const Center(child: CircularProgressIndicator()),
                if (rows != null) ...[
                  if (rows.where((r) => r.averageKg != null).length >= 2)
                    Section(
                      children: [
                        Text(context.t('avgWeightByMonth'), style: Theme.of(context).textTheme.titleMedium),
                        LineChart(
                          points: const [],
                          line: [for (final r in rows) if (r.averageKg case final kg?) Point(r.month, _unitName == 'Imperial' ? kg / 0.45359237 : kg)],
                          summary: context.t('avgWeightByMonth'),
                          height: 130,
                        ),
                      ],
                    ),
                  for (final r in rows.reversed)
                    Section(
                      children: [
                        Text(toBeginningOfSentenceCase(DateFormat.yMMMM(lang).format(r.month)), style: Theme.of(context).textTheme.titleMedium),
                        _kv(context, context.t('daysLoggedShort'), '${r.daysLogged}'),
                        _kv(context, context.t('avgEnergy'), n(r.averageCalories, ' kcal')),
                        _kv(context, context.t('avgProtein'), n(r.averageProtein, ' g')),
                        _kv(context, context.t('avgCarbs'), n(r.averageCarbs, ' g')),
                        _kv(context, context.t('avgFat'), n(r.averageFat, ' g')),
                        _kv(context, context.t('avgWeight'), r.averageKg == null ? notRecorded : fmtWeight(r.averageKg!, _unitName)),
                        _kv(context, context.t('activity'), '${fmtInt(context, r.activityMinutes)} min'),
                        _kv(context, context.t('avgSteps'), n(r.averageSteps, '')),
                        _kv(context, context.t('avgSleep'), r.averageSleepMinutes == null ? notRecorded : fmtSleep(context, r.averageSleepMinutes!)),
                        _kv(context, context.t('m_waist'), r.waistCm == null ? notRecorded : fmtLength(r.waistCm!, _unitName)),
                      ],
                    ),
                ],
              ],
            ),
    );
  }
}

// ------------------------------------------------------------------- shared sections

Widget _kv(BuildContext context, String label, String value) => Padding(
  padding: const EdgeInsets.symmetric(vertical: 2),
  child: Row(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Expanded(child: Text(label)),
      const SizedBox(width: 12),
      Flexible(child: Text(value, textAlign: TextAlign.end, style: const TextStyle(fontWeight: FontWeight.w600))),
    ],
  ),
);

class _Highlights extends StatelessWidget {
  const _Highlights({required this.highlights});
  final List<Highlight> highlights;
  @override
  Widget build(BuildContext context) {
    if (highlights.isEmpty) return const SizedBox.shrink();
    final theme = Theme.of(context);
    return Section(
      soft: true,
      children: [
        Label(context.t('highlights')),
        for (final h in highlights)
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(h.text),
              if (h.lessonId != null)
                TextButton.icon(
                  style: TextButton.styleFrom(padding: EdgeInsets.zero, minimumSize: const Size(0, 40), alignment: Alignment.centerLeft),
                  icon: Icon(Icons.menu_book_outlined, size: 18, color: theme.colorScheme.primary),
                  label: Text(context.t('readLesson')),
                  onPressed: () => openLesson(context, h.lessonId!),
                ),
            ],
          ),
      ],
    );
  }
}

class _FoodSection extends StatelessWidget {
  const _FoodSection({required this.report, required this.locked, this.days});
  final PeriodReport report;
  final bool locked;
  final List<DayRow>? days;

  @override
  Widget build(BuildContext context) {
    final f = report.food;
    final notRecorded = context.t('notRecorded');
    String n(int? v, String unit) => v == null ? notRecorded : '${fmtInt(context, v)}$unit';
    final d = days;
    final lang = dateLang(context);
    return Section(
      children: [
        Text(context.t('food'), style: Theme.of(context).textTheme.titleMedium),
        _kv(context, context.t('daysLoggedShort'), '${f.daysLogged} / ${report.daysElapsed}'),
        _kv(context, context.t('avgEnergyPerDay'), n(f.averageCalories, ' kcal')),
        if (f.targetCalories != null) _kv(context, context.t('dailyTarget'), n(f.targetCalories, ' kcal')),
        if (f.daysWithinRange != null) _kv(context, context.t('daysInRange'), '${f.daysWithinRange}'),
        _kv(context, context.t('avgProtein'), f.targetProtein == null ? n(f.averageProtein, ' g') : '${n(f.averageProtein, ' g')} / ${f.targetProtein} g'),
        _kv(context, context.t('avgFibre'), f.targetFibre == null ? n(f.averageFibre, ' g') : '${n(f.averageFibre, ' g')} / ${f.targetFibre} g'),
        if (d != null && d.any((x) => x.calories != null))
          DayBars(
            values: [for (final x in d) x.calories],
            labels: [for (final x in d) DateFormat.E(lang).format(x.date).substring(0, 1).toUpperCase()],
            target: f.targetCalories,
            summary: context.t('caloriesByDaySummary', {'n': d.where((x) => x.calories != null).length}),
          ),
        if (locked)
          const LockedPremium(titleKey: 'macroDetail')
        else ...[
          _kv(context, context.t('avgCarbs'), n(f.averageCarbs, ' g')),
          _kv(context, context.t('avgFat'), n(f.averageFat, ' g')),
          if (f.split case final s?) _kv(context, context.t('energySplit'), '${s.protein}% · ${s.carbs}% · ${s.fat}%'),
        ],
      ],
    );
  }
}

class _WeightSection extends StatelessWidget {
  const _WeightSection({required this.report, required this.unit});
  final PeriodReport report;
  final String unit;

  @override
  Widget build(BuildContext context) {
    final w = report.weight;
    final notRecorded = context.t('notRecorded');
    final toUnit = unit == 'Imperial' ? 1 / 0.45359237 : 1.0;
    return Section(
      children: [
        Text(context.t('weight'), style: Theme.of(context).textTheme.titleMedium),
        _kv(context, context.t('weighInDays'), '${w.weighInDays}'),
        _kv(context, context.t('average'), w.averageKg == null ? notRecorded : fmtWeight(w.averageKg!, unit)),
        _kv(context, context.t('changeInPeriod'), w.changeKg == null ? context.t('needsTwoWeighIns') : fmtWeight(w.changeKg!, unit, signed: true)),
        if (w.previousAverageKg != null && w.averageKg != null)
          _kv(context, context.t('vsPreviousPeriod'), fmtWeight(w.averageKg! - w.previousAverageKg!, unit, signed: true)),
        if (w.points.length >= 2)
          LineChart(
            points: [for (final p in w.points) Point(p.date, p.value * toUnit)],
            height: 110,
            summary: context.t('weightChartSummary', {'n': w.points.length, 'first': fmtWeight(w.points.first.value, unit), 'last': fmtWeight(w.points.last.value, unit)}),
          ),
      ],
    );
  }
}

class _ActivityHabitsSection extends StatelessWidget {
  const _ActivityHabitsSection({required this.report});
  final PeriodReport report;

  @override
  Widget build(BuildContext context) {
    final h = report.habits;
    final notRecorded = context.t('notRecorded');
    return Section(
      children: [
        Text(context.t('activityAndHabits'), style: Theme.of(context).textTheme.titleMedium),
        _kv(context, context.t('activity'), context.t('minutesOnDays', {'minutes': fmtInt(context, report.activityMinutes), 'days': report.activeDays})),
        _kv(context, context.t('avgWater'), h.averageWaterMl == null ? notRecorded : '${fmtInt(context, h.averageWaterMl!)} ml'),
        _kv(context, context.t('avgSleep'), h.averageSleepMinutes == null ? notRecorded : fmtSleep(context, h.averageSleepMinutes!)),
        _kv(context, context.t('avgSteps'), h.averageSteps == null ? notRecorded : fmtInt(context, h.averageSteps!)),
        _kv(context, context.t('lessonsFinished'), '${report.lessonsFinished}'),
      ],
    );
  }
}

class _MeasurementSection extends StatelessWidget {
  const _MeasurementSection({required this.report, required this.unit});
  final PeriodReport report;
  final String unit;

  @override
  Widget build(BuildContext context) {
    final end = report.measurements.end;
    if (end == null) return const SizedBox.shrink();
    return Section(
      children: [
        Text(context.t('measurements'), style: Theme.of(context).textTheme.titleMedium),
        for (final f in measurementFields)
          if (end.cm[f] case final v?)
            _kv(
              context,
              context.t('m_$f'),
              report.measurements.changeCm[f] == null ? fmtLength(v, unit) : '${fmtLength(v, unit)} (${fmtLength(report.measurements.changeCm[f]!, unit, signed: true)})',
            ),
        Muted(context.t('latestOn', {'date': DateFormat.yMMMd(dateLang(context)).format(end.date)})),
      ],
    );
  }
}

class _WeeksSection extends StatelessWidget {
  const _WeeksSection({required this.weeks, required this.unit});
  final List<WeekRow> weeks;
  final String unit;

  @override
  Widget build(BuildContext context) {
    final lang = dateLang(context);
    final notRecorded = context.t('notRecorded');
    return Section(
      children: [
        Text(context.t('weekByWeek'), style: Theme.of(context).textTheme.titleMedium),
        for (final w in weeks)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 4),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text('${DateFormat.MMMd(lang).format(w.from)} – ${DateFormat.MMMd(lang).format(w.to)}', style: const TextStyle(fontWeight: FontWeight.w600)),
                Muted([
                  context.t('daysLoggedN', {'n': w.daysLogged}),
                  w.averageCalories == null ? '${context.t('avgEnergy')}: $notRecorded' : '${fmtInt(context, w.averageCalories!)} kcal',
                  w.averageKg == null ? '${context.t('weight')}: $notRecorded' : fmtWeight(w.averageKg!, unit),
                  '${w.activityMinutes} min',
                ].join(' · ')),
              ],
            ),
          ),
      ],
    );
  }
}

class _ComparisonSection extends StatelessWidget {
  const _ComparisonSection({required this.report, required this.unit});
  final MonthlyReport report;
  final String unit;

  @override
  Widget build(BuildContext context) {
    final p = report.previous!;
    final r = report.report;
    return Section(
      children: [
        Text(context.t('vsLastMonth'), style: Theme.of(context).textTheme.titleMedium),
        _kv(context, context.t('daysLoggedShort'), '${r.food.daysLogged}\n(${context.t('lastMonthValue', {'value': p.food.daysLogged})})'),
        if (report.averageCaloriesChange case final c?)
          _kv(context, context.t('avgEnergyPerDay'), '${c > 0 ? '+' : (c < 0 ? '−' : '')}${fmtInt(context, c.abs())} kcal'),
        if (report.averageKgChange case final kg?) _kv(context, context.t('avgWeight'), fmtWeight(kg, unit, signed: true)),
        _kv(context, context.t('activity'), '${fmtInt(context, r.activityMinutes)} min\n(${context.t('lastMonthValue', {'value': '${fmtInt(context, p.activityMinutes)} min'})})'),
      ],
    );
  }
}
