import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:provider/provider.dart';

import '../api/api.dart';
import '../api/reports.dart';
import '../state/session.dart';
import '../ui/ad_banner.dart';
import '../ui/charts.dart';
import '../ui/widgets.dart';
import 'home_dashboard.dart';
import 'learn.dart';
import 'paywall.dart';
import 'report_screens.dart';

// ------------------------------------------------------------------- formatting

const _kgPerLb = 0.45359237;

String fmtWeight(double kg, String system, {bool signed = false}) {
  final v = system == 'Imperial' ? kg / _kgPerLb : kg;
  final unit = system == 'Imperial' ? 'lb' : 'kg';
  final sign = !signed ? '' : (v > 0.05 ? '+' : (v < -0.05 ? '−' : ''));
  return '$sign${(signed ? v.abs() : v).toStringAsFixed(1)} $unit';
}

String fmtLength(double cm, String system, {bool signed = false}) {
  final v = system == 'Imperial' ? cm / 2.54 : cm;
  final unit = system == 'Imperial' ? 'in' : 'cm';
  final sign = !signed ? '' : (v > 0.05 ? '+' : (v < -0.05 ? '−' : ''));
  return '$sign${(signed ? v.abs() : v).toStringAsFixed(1)} $unit';
}

String fmtSleep(BuildContext context, int minutes) =>
    minutes % 60 == 0 ? context.t('sleepH', {'h': minutes ~/ 60}) : context.t('sleepHm', {'h': minutes ~/ 60, 'm': minutes % 60});

String fmtInt(BuildContext context, int v) => NumberFormat.decimalPattern(context.session.language == 'pt-BR' ? 'pt_BR' : 'en').format(v);

String dateLang(BuildContext context) => context.session.language == 'pt-BR' ? 'pt_BR' : 'en_GB';

// ------------------------------------------------------------------- record dialogs

Future<void> recordHabits(BuildContext context) async {
  final saved = await showDialog<bool>(context: context, builder: (_) => const HabitsDialog());
  if (saved == true && context.mounted) {
    ScaffoldMessenger.maybeOf(context)?.showSnackBar(SnackBar(content: Text(context.session.t('habitsSaved'))));
    dataVersion.value++;
  }
}

Future<void> recordMeasurements(BuildContext context, String measurementSystem) async {
  final saved = await showDialog<bool>(context: context, builder: (_) => MeasurementsDialog(measurementSystem: measurementSystem));
  if (saved == true && context.mounted) {
    ScaffoldMessenger.maybeOf(context)?.showSnackBar(SnackBar(content: Text(context.session.t('measurementsSaved'))));
    dataVersion.value++;
  }
}

/// Today's water, sleep and steps. Every field is optional; empty means "not recorded".
class HabitsDialog extends StatefulWidget {
  const HabitsDialog({super.key, this.date});
  final DateTime? date;
  @override
  State<HabitsDialog> createState() => _HabitsDialogState();
}

class _HabitsDialogState extends State<HabitsDialog> {
  final _water = TextEditingController();
  final _sleepH = TextEditingController();
  final _sleepM = TextEditingController();
  final _steps = TextEditingController();
  bool _busy = true;
  String? _error;

  DateTime get _date => widget.date ?? DateTime.now();

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final h = await context.api.habits(_date);
      if (!mounted) return;
      setState(() {
        if (h.waterMl != null) _water.text = '${h.waterMl}';
        if (h.sleepMinutes != null) {
          _sleepH.text = '${h.sleepMinutes! ~/ 60}';
          _sleepM.text = '${h.sleepMinutes! % 60}';
        }
        if (h.steps != null) _steps.text = '${h.steps}';
      });
    } catch (_) {
      // Starting empty is fine: saving replaces the day.
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  int? _int(TextEditingController c) => c.text.trim().isEmpty ? null : int.tryParse(c.text.trim().replaceAll('.', '').replaceAll(',', ''));

  Future<void> _save() async {
    final s = context.session;
    final water = _int(_water), hours = _int(_sleepH), mins = _int(_sleepM), steps = _int(_steps);
    final bad = [
      if (_water.text.trim().isNotEmpty && (water == null || water > 10000)) 'water',
      if ((_sleepH.text.trim().isNotEmpty && (hours == null || hours > 24)) || (_sleepM.text.trim().isNotEmpty && (mins == null || mins > 59))) 'sleep',
      if (_steps.text.trim().isNotEmpty && (steps == null || steps > 100000)) 'steps',
    ];
    final sleep = hours == null && mins == null ? null : (hours ?? 0) * 60 + (mins ?? 0);
    if (sleep != null && sleep > 1440) bad.add('sleep');
    if (bad.isNotEmpty) return setState(() => _error = s.t('checkHabits'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await s.api.setHabits(_date, waterMl: water, sleepMinutes: sleep, steps: steps);
      if (mounted) Navigator.of(context).pop(true);
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = s.t(e.code == Api.networkError ? 'networkError' : (e.code == 'habit_out_of_range' ? 'checkHabits' : 'genericError'));
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: Text(context.t('actHabits')),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 12,
      children: [
        Muted(context.t('habitsHelp')),
        TextField(
          controller: _water,
          keyboardType: TextInputType.number,
          decoration: InputDecoration(labelText: context.t('waterMl'), helperText: context.t('waterHint'), helperMaxLines: 2),
        ),
        Text(context.t('sleep'), style: Theme.of(context).textTheme.labelLarge),
        Row(
          children: [
            Expanded(
              child: TextField(controller: _sleepH, keyboardType: TextInputType.number, decoration: InputDecoration(hintText: context.t('sleepHours'), suffixText: 'h')),
            ),
            const SizedBox(width: 12),
            Expanded(
              child: TextField(controller: _sleepM, keyboardType: TextInputType.number, decoration: InputDecoration(hintText: context.t('sleepMinutes'), suffixText: 'min')),
            ),
          ],
        ),
        TextField(controller: _steps, keyboardType: TextInputType.number, decoration: InputDecoration(labelText: context.t('steps'))),
        ErrorLine(_error),
      ],
    ),
    actions: [
      TextButton(onPressed: () => Navigator.of(context).pop(false), child: Text(context.t('cancel'))),
      FilledButton(style: dialogAction, onPressed: _busy ? null : _save, child: Text(context.t('save'))),
    ],
  );
}

/// Body measurements for today, in cm or inches. Record only what you want; each field is optional.
class MeasurementsDialog extends StatefulWidget {
  const MeasurementsDialog({super.key, required this.measurementSystem});
  final String measurementSystem;
  @override
  State<MeasurementsDialog> createState() => _MeasurementsDialogState();
}

class _MeasurementsDialogState extends State<MeasurementsDialog> {
  final _fields = {for (final f in measurementFields) f: TextEditingController()};
  bool _busy = false;
  String? _error;

  String get _unit => widget.measurementSystem == 'Imperial' ? 'in' : 'cm';

  Future<void> _save() async {
    final s = context.session;
    final values = <String, double?>{};
    for (final e in _fields.entries) {
      final text = e.value.text.trim();
      if (text.isEmpty) continue;
      final v = parseNum(text);
      if (v == null || v <= 0) return setState(() => _error = s.t('checkMeasurements'));
      values[e.key] = v.toDouble();
    }
    if (values.isEmpty) return setState(() => _error = s.t('measurementEmpty'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await s.api.setMeasurements(DateTime.now(), widget.measurementSystem, values);
      if (mounted) Navigator.of(context).pop(true);
    } on ApiException catch (e) {
      if (mounted) {
        final fields = (e.details['fields'] as List?)?.map((f) => s.t('m_$f')).join(', ');
        setState(() {
          _busy = false;
          _error = e.code == 'measurement_out_of_range' && fields != null
              ? s.t('measurementOutOfRange', {'fields': fields})
              : s.t(e.code == Api.networkError ? 'networkError' : 'genericError');
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: Text(context.t('actMeasurements')),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 12,
      children: [
        Muted(context.t('measurementsHelp')),
        for (final f in measurementFields)
          TextField(
            controller: _fields[f],
            keyboardType: const TextInputType.numberWithOptions(decimal: true),
            decoration: InputDecoration(labelText: '${context.t('m_$f')} ($_unit)'),
          ),
        ErrorLine(_error),
      ],
    ),
    actions: [
      TextButton(onPressed: () => Navigator.of(context).pop(false), child: Text(context.t('cancel'))),
      FilledButton(style: dialogAction, onPressed: _busy ? null : _save, child: Text(context.t('save'))),
    ],
  );
}

// ------------------------------------------------------------------- Progress tab

class ProgressScreen extends StatefulWidget {
  const ProgressScreen({super.key, required this.active});
  final bool active;
  @override
  State<ProgressScreen> createState() => _ProgressScreenState();
}

class _ProgressScreenState extends State<ProgressScreen> {
  String _unit = 'Metric';
  WeeklyReport? _week;
  TrendData? _trend;
  int _days = 90;
  List<MeasurementDay> _measurements = [];
  HabitDay? _today;
  List<Map<String, dynamic>> _weights = [];
  Map<String, dynamic>? _review;
  /// Empty until the person picks: a check-in is never pre-filled, so nothing is saved by accident.
  int? _energy, _hunger, _mood;
  String? _checkInMessage;
  String? _message, _error;
  bool _loaded = false;

  @override
  void initState() {
    super.initState();
    dataVersion.addListener(_load);
    _load();
  }

  @override
  void dispose() {
    dataVersion.removeListener(_load);
    super.dispose();
  }

  @override
  void didUpdateWidget(ProgressScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _load();
  }

  Future<void> _load() async {
    final s = context.session;
    final api = s.api;
    try {
      final results = await Future.wait([
        api.profile(),
        api.weeklyReport(),
        api.trends(_days),
        api.measurements(),
        api.habits(DateTime.now()),
        api.weights(),
        api.weeklyReview().catchError((_) => null), // no target yet: no review section
      ]);
      if (!mounted) return;
      setState(() {
        _unit = (results[0] as Map<String, dynamic>)['measurementSystem'] as String? ?? 'Metric';
        _week = results[1] as WeeklyReport;
        _trend = results[2] as TrendData;
        _measurements = results[3] as List<MeasurementDay>;
        _today = results[4] as HabitDay;
        _weights = results[5] as List<Map<String, dynamic>>;
        _review = results[6] as Map<String, dynamic>?;
        _error = null;
        _loaded = true;
      });
    } catch (_) {
      if (mounted) setState(() => _error = s.t('networkError'));
    }
  }

  Future<void> _setDays(int days) async {
    final s = context.session;
    if (days > 90 && !s.entitled('advancedReports')) {
      await openPaywall(context);
      return;
    }
    try {
      final t = await s.api.trends(days);
      if (mounted) {
        setState(() {
          _days = days;
          _trend = t;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = s.t('networkError'));
    }
  }

  Future<void> _decide(bool accept) async {
    final s = context.session;
    final id = _review?['id'] as String?;
    if (id == null) return;
    try {
      accept ? await s.api.acceptReview(id) : await s.api.rejectReview(id);
      if (accept && mounted) setState(() => _message = s.t('changeApplied'));
      await _load();
    } catch (_) {
      if (mounted) setState(() => _error = s.t('genericError'));
    }
  }

  /// Deletes a weigh-in straight away (a mistake shouldn't need a confirmation step) and offers Undo.
  Future<void> _deleteWeight(Map<String, dynamic> w) async {
    final s = context.session;
    final messenger = ScaffoldMessenger.maybeOf(context);
    try {
      await s.api.deleteWeight('${w['id']}');
    } catch (_) {
      if (mounted) setState(() => _error = s.t('networkError'));
      return;
    }
    messenger
      ?..hideCurrentSnackBar()
      ..showSnackBar(
        SnackBar(
          content: Text(s.t('weighInDeleted')),
          duration: const Duration(seconds: 8),
          persist: false,
          action: SnackBarAction(
            label: s.t('undo'),
            onPressed: () async {
              try {
                await s.api.addWeight(w['date'] as String, (w['weightKg'] as num).toDouble(), 'Metric');
              } catch (_) {
                messenger.showSnackBar(SnackBar(content: Text(s.t('networkError'))));
              }
              dataVersion.value++;
            },
          ),
        ),
      );
    dataVersion.value++;
  }

  Future<void> _open(Widget screen) async {
    await Navigator.of(context).push(MaterialPageRoute(builder: (_) => screen));
    await _load();
  }

  @override
  Widget build(BuildContext context) {
    if (!_loaded) {
      return AppPage(
        title: context.t('tabProgress'),
        children: [
          LoadState(error: _error, onRetry: _load),
        ],
      );
    }
    final theme = Theme.of(context);
    final premium = context.watch<Session>().entitled('advancedReports');
    final now = DateTime.now();
    return RefreshIndicator(
      onRefresh: _load,
      child: AppPage(
        title: context.t('tabProgress'),
        children: [
          if (_week case final w?) _WeekCard(week: w, unit: _unit, onOpen: () => _open(const WeeklyReportScreen())),
          Section(
            children: [
              Text(context.t('reports'), style: theme.textTheme.titleMedium),
              _LinkTile(icon: Icons.calendar_month_outlined, title: context.t('thisMonth'), onTap: () => _open(MonthlyReportScreen(month: DateTime(now.year, now.month)))),
              _LinkTile(icon: Icons.history, title: context.t('lastMonth'), onTap: () => _open(MonthlyReportScreen(month: DateTime(now.year, now.month - 1)))),
              _LinkTile(
                icon: premium ? Icons.compare_arrows : Icons.lock_outline,
                title: context.t('compareMonths'),
                subtitle: premium ? null : context.t('premiumOnly'),
                onTap: () => premium ? _open(const CompareMonthsScreen()) : openPaywall(context),
              ),
            ],
          ),
          _WeightCard(trend: _trend, unit: _unit, days: _days, premium: premium, onDays: _setDays),
          _MeasurementsCard(measurements: _measurements, trend: _trend, unit: _unit),
          _HabitsCard(today: _today, week: _week?.report.habits),
          // The review only speaks once there is enough to go on; before that, one calm line instead of statistics.
          if (_review case final review? when review['proposal'] != null || ((review['consistentWeeks'] as num?) ?? 0) >= 2)
            _ReviewCard(review: review, message: _message, onDecide: _decide)
          else if (_review != null)
            Section(children: [Text(context.t('review'), style: theme.textTheme.titleMedium), Muted(context.t('reviewNotYet'))]),
          Section(
            children: [
              Text(context.t('checkIn'), style: theme.textTheme.titleMedium),
              Muted(context.t('checkInHelp')),
              for (final (key, value, set) in [
                ('energy', _energy, (int v) => _energy = v),
                ('hunger', _hunger, (int v) => _hunger = v),
                ('mood', _mood, (int v) => _mood = v),
              ])
                Choice<int>(label: context.t(key), options: {for (var i = 1; i <= 5; i++) i: '$i'}, value: value, onChanged: (v) => setState(() => set(v))),
              OutlinedButton(
                onPressed: _energy == null || _hunger == null || _mood == null
                    ? null
                    : () async {
                        final s = context.session;
                        try {
                          await s.api.addWellbeing(isoDate(DateTime.now()), _energy!, _hunger!, _mood!);
                          if (mounted) {
                            setState(() {
                              _energy = _hunger = _mood = null;
                              _checkInMessage = s.t('checkInSaved');
                            });
                          }
                        } catch (_) {
                          if (mounted) setState(() => _error = s.t('networkError'));
                        }
                      },
                child: Text(context.t('saveCheckIn')),
              ),
              if (_checkInMessage case final m?)
                Semantics(
                  liveRegion: true,
                  child: Row(
                    children: [
                      Icon(Icons.check_circle_outline, color: theme.colorScheme.primary),
                      const SizedBox(width: LumaSpace.s),
                      Expanded(child: Text(m)),
                    ],
                  ),
                ),
            ],
          ),
          Section(
            children: [
              Text(context.t('recentWeighIns'), style: theme.textTheme.titleMedium),
              if (_weights.isEmpty) Muted(context.t('noWeighIns')),
              for (final w in _weights.reversed.take(5))
                Builder(
                  builder: (context) {
                    final day = DateFormat.MMMEd(dateLang(context)).format(DateTime.parse(w['date'] as String));
                    final value = fmtWeight((w['weightKg'] as num).toDouble(), _unit);
                    return Row(
                      children: [
                        Expanded(flex: 3, child: Text(day)),
                        const SizedBox(width: LumaSpace.s),
                        Expanded(flex: 2, child: Text(value, textAlign: TextAlign.end, style: theme.textTheme.titleSmall)),
                        IconButton(
                          tooltip: context.t('deleteWeighIn', {'day': day, 'value': value}),
                          icon: const Icon(Icons.delete_outline),
                          onPressed: () => _deleteWeight(w),
                        ),
                      ],
                    );
                  },
                ),
              if (_weights.isNotEmpty) Muted(context.t('weighInFixHint')),
            ],
          ),
          ErrorLine(_error),
          AdBanner(show: context.watch<Session>().showAds),
        ],
      ),
    );
  }
}

class _LinkTile extends StatelessWidget {
  const _LinkTile({required this.icon, required this.title, this.subtitle, required this.onTap});
  final IconData icon;
  final String title;
  final String? subtitle;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => ListTile(
    contentPadding: EdgeInsets.zero,
    minTileHeight: 52,
    leading: Icon(icon),
    title: Text(title),
    subtitle: subtitle == null ? null : Text(subtitle!),
    trailing: const Icon(Icons.chevron_right),
    onTap: onTap,
  );
}

/// This week at a glance, with the first highlights and a link to the full report.
class _WeekCard extends StatelessWidget {
  const _WeekCard({required this.week, required this.unit, required this.onOpen});
  final WeeklyReport week;
  final String unit;
  final VoidCallback onOpen;

  @override
  Widget build(BuildContext context) {
    final r = week.report;
    final theme = Theme.of(context);
    Widget stat(String value, String label) => Expanded(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(value, style: theme.textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w700, color: theme.colorScheme.primary)),
          Text(label, style: theme.textTheme.bodySmall),
        ],
      ),
    );
    return Section(
      soft: true,
      children: [
        Label(context.t('thisWeek')),
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            stat(context.t('nOfM', {'n': r.food.daysLogged, 'm': r.daysElapsed}), context.t('daysLoggedThisWeek')),
            stat(r.food.averageCalories == null ? '—' : fmtInt(context, r.food.averageCalories!), context.t('avgKcalShort')),
            stat(r.weight.changeKg == null ? '—' : fmtWeight(r.weight.changeKg!, unit, signed: true), context.t('weightChangeShort')),
          ],
        ),
        for (final h in r.highlights.take(2)) Text('• ${h.text}'),
        Align(
          alignment: Alignment.centerLeft,
          child: FilledButton(onPressed: onOpen, style: FilledButton.styleFrom(minimumSize: const Size(0, 48)), child: Text(context.t('seeWeeklyReport'))),
        ),
      ],
    );
  }
}

class _WeightCard extends StatelessWidget {
  const _WeightCard({required this.trend, required this.unit, required this.days, required this.premium, required this.onDays});
  final TrendData? trend;
  final String unit;
  final int days;
  final bool premium;
  final ValueChanged<int> onDays;

  @override
  Widget build(BuildContext context) {
    final t = trend;
    final theme = Theme.of(context);
    final toUnit = unit == 'Imperial' ? 1 / _kgPerLb : 1.0;
    List<Point> conv(List<Point> ps) => [for (final p in ps) Point(p.date, p.value * toUnit)];
    final daily = conv(t?.daily ?? const []);
    String summary() {
      if (daily.isEmpty) return context.t('noWeighInsInRange');
      final first = t!.daily.first, last = t.daily.last;
      return context.t('weightChartSummary', {
        'n': daily.length,
        'first': fmtWeight(first.value, unit),
        'last': fmtWeight(last.value, unit),
      });
    }

    return Section(
      children: [
        Row(
          children: [
            Expanded(child: Text(context.t('weightChart'), style: theme.textTheme.titleMedium)),
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(minimumSize: const Size(0, 44)),
              icon: const Icon(Icons.add, size: 18),
              label: Text(context.t('add')),
              onPressed: () => recordWeight(context, unit),
            ),
          ],
        ),
        Wrap(
          spacing: 8,
          runSpacing: 4,
          children: [
            for (final d in const [30, 90, 180, 365])
              ChoiceChip(
                label: ChipText(context.t('daysN', {'n': d})),
                avatar: d > 90 && !premium ? const Icon(Icons.lock_outline, size: 16) : null,
                selected: days == d,
                onSelected: (_) => onDays(d),
              ),
          ],
        ),
        if (daily.isEmpty)
          Muted(context.t('noWeighInsInRange'))
        else
          LineChart(points: daily, line: conv(t!.weekly), summary: summary(), from: t.from, to: t.to),
        if (t?.trendKgPerWeek case final trend?)
          Text(context.t('trendPerWeek', {'v': fmtWeight(trend, unit, signed: true)}))
        else
          Muted(context.t('trendNeedsData')),
        Muted(context.t('chartLegend')),
        TextButton(
          onPressed: () => openLesson(context, 'progress-fluctuation'),
          child: Text(context.t('whyWeightChanges')),
        ),
      ],
    );
  }
}

class _MeasurementsCard extends StatelessWidget {
  const _MeasurementsCard({required this.measurements, required this.trend, required this.unit});
  final List<MeasurementDay> measurements;
  final TrendData? trend;
  final String unit;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final latest = measurements.isEmpty ? null : measurements.last;
    double? previous(String f) {
      for (final m in measurements.reversed.skip(1)) {
        if (m.cm[f] != null) return m.cm[f];
      }
      return null;
    }

    final waist = trend?.measurements['waist'] ?? const <Point>[];
    final toUnit = unit == 'Imperial' ? 1 / 2.54 : 1.0;
    return Section(
      children: [
        Row(
          children: [
            Expanded(child: Text(context.t('measurements'), style: theme.textTheme.titleMedium)),
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(minimumSize: const Size(0, 44)),
              icon: const Icon(Icons.add, size: 18),
              label: Text(context.t('add')),
              onPressed: () => recordMeasurements(context, unit),
            ),
          ],
        ),
        if (latest == null)
          Muted(context.t('noMeasurements'))
        else ...[
          Muted(context.t('latestOn', {'date': DateFormat.yMMMd(dateLang(context)).format(latest.date)})),
          for (final f in measurementFields)
            if (latest.cm[f] case final v?)
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(child: Text(context.t('m_$f'))),
                  const SizedBox(width: 8),
                  Flexible(
                    child: Text(
                      previous(f) == null ? fmtLength(v, unit) : '${fmtLength(v, unit)} (${fmtLength(v - previous(f)!, unit, signed: true)})',
                      textAlign: TextAlign.end,
                    ),
                  ),
                ],
              ),
          if (waist.length >= 2)
            LineChart(
              points: [for (final p in waist) Point(p.date, p.value * toUnit)],
              line: [for (final p in waist) Point(p.date, p.value * toUnit)],
              height: 110,
              summary: context.t('waistChartSummary', {'n': waist.length, 'first': fmtLength(waist.first.value, unit), 'last': fmtLength(waist.last.value, unit)}),
            ),
        ],
        Muted(context.t('measurementsWhy')),
      ],
    );
  }
}

class _HabitsCard extends StatelessWidget {
  const _HabitsCard({required this.today, required this.week});
  final HabitDay? today;
  final HabitSummary? week;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final t = today;
    String value(int? v, String Function(int) f) => v == null ? context.t('notRecorded') : f(v);
    Widget row(IconData icon, String label, String today, String? avg) => Padding(
      padding: const EdgeInsets.symmetric(vertical: 2),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, size: 20, color: theme.colorScheme.primary),
          const SizedBox(width: 8),
          Expanded(child: Text(label)),
          Flexible(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.end,
              children: [Text(today, textAlign: TextAlign.end), if (avg != null) Muted(avg)],
            ),
          ),
        ],
      ),
    );
    final w = week;
    return Section(
      children: [
        Row(
          children: [
            Expanded(child: Text(context.t('habitsTitle'), style: theme.textTheme.titleMedium)),
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(minimumSize: const Size(0, 44)),
              icon: const Icon(Icons.edit_outlined, size: 18),
              label: Text(context.t('record')),
              onPressed: () => recordHabits(context),
            ),
          ],
        ),
        Muted(context.t('todayAndWeekAvg')),
        row(Icons.water_drop_outlined, context.t('water'), value(t?.waterMl, (v) => '${fmtInt(context, v)} ml'),
            w?.averageWaterMl == null ? null : context.t('avgValue', {'value': '${fmtInt(context, w!.averageWaterMl!)} ml'})),
        row(Icons.bedtime_outlined, context.t('sleep'), value(t?.sleepMinutes, (v) => fmtSleep(context, v)),
            w?.averageSleepMinutes == null ? null : context.t('avgValue', {'value': fmtSleep(context, w!.averageSleepMinutes!)})),
        row(Icons.directions_walk, context.t('steps'), value(t?.steps, (v) => fmtInt(context, v)),
            w?.averageSteps == null ? null : context.t('avgValue', {'value': fmtInt(context, w!.averageSteps!)})),
      ],
    );
  }
}

/// The weekly target review (unchanged from before): a proposal only changes the target if the person accepts it.
class _ReviewCard extends StatelessWidget {
  const _ReviewCard({required this.review, required this.message, required this.onDecide});
  final Map<String, dynamic> review;
  final String? message;
  final ValueChanged<bool> onDecide;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final proposal = review['proposal'] as Map<String, dynamic>?;
    return Section(
      children: [
        Text(context.t('review'), style: theme.textTheme.titleMedium),
        for (final e in (review['explanation'] as List? ?? const [])) Muted('• $e'),
        if (proposal != null && review['requiresUserConfirmation'] == true) ...[
          Badge2(
            '${proposal['proposedTarget']['dailyCalories']} kcal (${(proposal['deltaKcal'] as num) > 0 ? '+' : ''}${proposal['deltaKcal']})',
            accent: true,
          ),
          FilledButton(onPressed: () => onDecide(true), child: Text(context.t('acceptChange'))),
          OutlinedButton(onPressed: () => onDecide(false), child: Text(context.t('keepCurrent'))),
        ],
        if (message != null) Text(message!, style: TextStyle(color: theme.colorScheme.primary)),
      ],
    );
  }
}

/// Used by the report screens for locked Premium parts.
class LockedPremium extends StatelessWidget {
  const LockedPremium({super.key, required this.titleKey});
  final String titleKey;
  @override
  Widget build(BuildContext context) => ListTile(
    contentPadding: EdgeInsets.zero,
    leading: const Icon(Icons.lock_outline),
    title: Text(context.t(titleKey)),
    subtitle: Text(context.t('premiumOnly')),
    trailing: const Icon(Icons.chevron_right),
    onTap: () => openPaywall(context),
  );
}
