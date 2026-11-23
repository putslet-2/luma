import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:provider/provider.dart';

import '../api/academy.dart';
import '../api/api.dart';
import '../api/models.dart';
import '../logic/next_action.dart';
import '../state/data_version.dart';
import '../state/session.dart';
import '../ui/ad_banner.dart';
import '../ui/widgets.dart';
import 'fasting.dart';
import 'learn.dart';
import 'log_meal.dart';
import 'onboarding.dart';
import 'progress.dart';
import 'tabs.dart';
import 'tools.dart';

export '../state/data_version.dart';


// ------------------------------------------------------------------- Shared actions (Home, Add menu)

Future<void> openLogMeal(BuildContext context, LogMode mode, {String? mealType}) async {
  final now = DateTime.now();
  await Navigator.of(context).push<bool>(
    MaterialPageRoute(builder: (_) => LogMealScreen(mealType: mealType ?? mealForHour(now.hour), date: isoDate(now), mode: mode)),
  );
  dataVersion.value++;
}

Future<void> openCoach(BuildContext context) => Navigator.of(context).push(
  MaterialPageRoute(builder: (_) => Scaffold(appBar: AppBar(), body: const CoachScreen())),
);

Future<void> openSettings(BuildContext context) async {
  await Navigator.of(context).push(MaterialPageRoute(builder: (_) => Scaffold(appBar: AppBar(), body: const SettingsScreen())));
  dataVersion.value++; // name or level may have changed
}

Future<void> recordWeight(BuildContext context, String measurementSystem) async {
  final saved = await showDialog<Map<String, dynamic>>(context: context, builder: (_) => RecordWeightDialog(measurementSystem: measurementSystem));
  if (saved == null || !context.mounted) return;
  final session = context.session;
  final previous = (saved['previousWeightKg'] as num?)?.toDouble();
  final date = saved['date'] as String? ?? isoDate(DateTime.now());
  // Undo puts things back as they were: the earlier weight of the day, or no weigh-in at all.
  final message = previous == null
      ? session.t('weightRecorded')
      : session.t('weightUpdated', {'new': fmtWeight((saved['weightKg'] as num).toDouble(), measurementSystem), 'old': fmtWeight(previous, measurementSystem)});
  final messenger = ScaffoldMessenger.maybeOf(context);
  messenger
    ?..hideCurrentSnackBar()
    ..showSnackBar(
      SnackBar(
        content: Text(message),
        duration: const Duration(seconds: 8),
        persist: false,
        action: SnackBarAction(
          label: session.t('undo'),
          onPressed: () async {
            try {
              if (previous == null) {
                await session.api.deleteWeight('${saved['id']}');
              } else {
                await session.api.addWeight(date, previous, 'Metric');
              }
            } catch (_) {
              messenger.showSnackBar(SnackBar(content: Text(session.t('networkError'))));
            }
            dataVersion.value++;
          },
        ),
      ),
    );
  dataVersion.value++;
}

Future<void> recordActivity(BuildContext context) async {
  final saved = await showDialog<bool>(context: context, builder: (_) => const RecordActivityDialog());
  if (saved == true && context.mounted) {
    ScaffoldMessenger.maybeOf(context)?.showSnackBar(SnackBar(content: Text(context.session.t('activityRecorded'))));
    dataVersion.value++;
  }
}

/// The centre "Add" button: everything that can be recorded, in one place.
Future<void> showAddSheet(BuildContext context, {required String measurementSystem}) => showModalBottomSheet<void>(
  context: context,
  showDragHandle: true,
  isScrollControlled: true,
  builder: (sheet) {
    void run(Future<void> Function(BuildContext) action) {
      Navigator.of(sheet).pop();
      action(context);
    }

    Widget item(IconData icon, String key, Future<void> Function(BuildContext) action) =>
        ListTile(leading: Icon(icon), title: Text(sheet.t(key)), minTileHeight: 56, onTap: () => run(action));
    return SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.only(bottom: 8),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
              child: Text(sheet.t('addSheetTitle'), style: Theme.of(sheet).textTheme.titleMedium),
            ),
            item(Icons.restaurant_outlined, 'actAddFood', (c) => openLogMeal(c, LogMode.quick)),
            item(Icons.qr_code_scanner, 'scanBarcode', (c) => openLogMeal(c, LogMode.scan)),
            item(Icons.photo_camera_outlined, 'takePhoto', (c) => openLogMeal(c, LogMode.photo)),
            item(Icons.monitor_weight_outlined, 'actWeight', (c) => recordWeight(c, measurementSystem)),
            item(Icons.directions_walk, 'actActivity', recordActivity),
            item(Icons.water_drop_outlined, 'actHabits', recordHabits),
            item(Icons.straighten, 'actMeasurements', (c) => recordMeasurements(c, measurementSystem)),
            item(Icons.auto_awesome_outlined, 'actCoach', openCoach),
          ],
        ),
      ),
    );
  },
);

class RecordWeightDialog extends StatefulWidget {
  const RecordWeightDialog({super.key, required this.measurementSystem});
  final String measurementSystem;
  @override
  State<RecordWeightDialog> createState() => _RecordWeightDialogState();
}

class _RecordWeightDialogState extends State<RecordWeightDialog> {
  final _weight = TextEditingController();
  bool _busy = false;
  String? _error;

  Future<void> _save() async {
    final w = parseNum(_weight.text);
    if (w == null || w <= 0) return setState(() => _error = context.session.t('checkWeight'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final saved = await context.api.addWeight(isoDate(DateTime.now()), w, widget.measurementSystem);
      if (mounted) Navigator.of(context).pop(saved);
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = context.session.t(e.code == Api.networkError ? 'networkError' : 'genericError');
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true, // large text sizes
    title: Text(context.t('actWeight')),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextField(
          controller: _weight,
          autofocus: true,
          keyboardType: const TextInputType.numberWithOptions(decimal: true),
          decoration: InputDecoration(labelText: '${context.t('weight')} (${widget.measurementSystem == 'Metric' ? 'kg' : 'lb'})'),
          onChanged: (_) => _error == null ? null : setState(() => _error = null),
          onSubmitted: (_) => _save(),
        ),
        const SizedBox(height: 8),
        Muted(context.t('trendNote')),
        Muted(context.t('weightOncePerDay')),
        ErrorLine(_error),
      ],
    ),
    actions: [
      TextButton(onPressed: () => Navigator.of(context).pop(), child: Text(context.t('cancel'))),
      FilledButton(style: dialogAction, onPressed: _busy ? null : _save, child: Text(context.t('save'))),
    ],
  );
}

class RecordActivityDialog extends StatefulWidget {
  const RecordActivityDialog({super.key});
  @override
  State<RecordActivityDialog> createState() => _RecordActivityDialogState();
}

class _RecordActivityDialogState extends State<RecordActivityDialog> {
  final _type = TextEditingController();
  final _minutes = TextEditingController();
  bool _busy = false;
  String? _error;

  Future<void> _save() async {
    final m = int.tryParse(_minutes.text.trim());
    if (_type.text.trim().isEmpty || m == null || m < 1 || m > 1440) return setState(() => _error = context.session.t('checkActivity'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await context.api.addActivity(isoDate(DateTime.now()), _type.text.trim(), m);
      if (mounted) Navigator.of(context).pop(true);
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = context.session.t(e.code == Api.networkError ? 'networkError' : 'genericError');
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true, // large text sizes
    title: Text(context.t('actActivity')),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextField(controller: _type, autofocus: true, decoration: InputDecoration(labelText: context.t('activityType'))),
        TextField(controller: _minutes, keyboardType: TextInputType.number, decoration: InputDecoration(labelText: context.t('minutes'))),
        ErrorLine(_error),
      ],
    ),
    actions: [
      TextButton(onPressed: () => Navigator.of(context).pop(false), child: Text(context.t('cancel'))),
      FilledButton(style: dialogAction, onPressed: _busy ? null : _save, child: Text(context.t('save'))),
    ],
  );
}

// ------------------------------------------------------------------- Home

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.active, required this.onOpenFood, this.now});
  final bool active;
  final VoidCallback onOpenFood;

  /// For tests; the phone's clock otherwise.
  final DateTime Function()? now;
  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  Dashboard? _data;
  Map<String, dynamic>? _fasting;
  String? _error;

  DateTime get _now => widget.now?.call() ?? DateTime.now();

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
  void didUpdateWidget(HomeScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _load();
  }

  Future<void> _load() async {
    final api = context.api;
    final session = context.session;
    try {
      final d = await api.dashboard(isoDate(_now));
      Map<String, dynamic>? f;
      try {
        f = await api.fasting();
      } catch (_) {}
      if (mounted) {
        setState(() {
          _data = d;
          if (d.home case final h?) session.level = h.level;
          _fasting = f;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final data = _data;
    if (data == null) {
      return AppPage(
        children: [
          _TopBar(greeting: context.t(greetingKey(_now)), date: _now),
          LoadState(error: _error, onRetry: _load),
        ],
      );
    }
    final home = data.home ?? const HomeContext();
    final name = home.firstName;
    final greeting = context.t(greetingKey(_now));
    final action = nextAction(data: data, now: _now);

    return RefreshIndicator(
      onRefresh: _load,
      child: AppPage(
        children: [
          _TopBar(greeting: name == null || name.isEmpty ? greeting : '$greeting, $name', date: _now),
          // How am I doing → what next → where's my progress. Beginners get no extra shortcut grid: the Add button
          // and the next step already cover it, and fewer buttons means fewer decisions.
          _TodayCard(data: data, level: home.level),
          _NextStepCard(action: action, data: data, onOpenFood: widget.onOpenFood),
          _HabitsStrip(home: home),
          _ProgressCard(data: data, home: home),
          if (home.level != ExperienceLevel.beginner) _QuickActions(measurementSystem: home.measurementSystem),
          if (_fasting case final f? when (f['plan'] as Map?)?['active'] == true) FastingCard(overview: f, onChanged: _load),
          AdBanner(show: context.watch<Session>().showAds),
        ],
      ),
    );
  }
}

class _TopBar extends StatelessWidget {
  const _TopBar({required this.greeting, required this.date});
  final String greeting;
  final DateTime date;

  @override
  Widget build(BuildContext context) {
    final lang = context.watch<Session>().language == 'pt-BR' ? 'pt_BR' : 'en_GB';
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Semantics(
                header: true,
                child: Text(greeting, style: Theme.of(context).textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w700)),
              ),
              Muted(DateFormat.MMMMEEEEd(lang).format(date)),
            ],
          ),
        ),
        IconButton(
          tooltip: context.t('profileButton'),
          iconSize: 30,
          icon: const Icon(Icons.account_circle_outlined),
          onPressed: () => openSettings(context),
        ),
      ],
    );
  }
}

class _NextStepCard extends StatelessWidget {
  const _NextStepCard({required this.action, required this.data, required this.onOpenFood});
  final NextAction action;
  final Dashboard data;
  final VoidCallback onOpenFood;

  @override
  Widget build(BuildContext context) {
    final name = action.name;
    final why = context.t('next_${name}_why', {
      'eaten': data.consumed.protein.round(),
      'target': data.target?.protein ?? 0,
    });
    final system = data.home?.measurementSystem ?? 'Metric';
    final (String label, VoidCallback? onPressed) = switch (action) {
      NextAction.logBreakfast => (context.t('actAddFood'), () => openLogMeal(context, LogMode.quick, mealType: 'Breakfast')),
      NextAction.logLunch => (context.t('actAddFood'), () => openLogMeal(context, LogMode.quick, mealType: 'Lunch')),
      NextAction.logDinner => (context.t('actAddFood'), () => openLogMeal(context, LogMode.quick, mealType: 'Dinner')),
      NextAction.logFirstMeal || NextAction.addProtein || NextAction.welcomeBack => (context.t('actAddFood'), () => openLogMeal(context, LogMode.quick)),
      NextAction.weighIn => (context.t('actWeight'), () => recordWeight(context, system)),
      NextAction.moveABit => (context.t('actActivity'), () => recordActivity(context)),
      NextAction.reviewDay => (context.t('openDiary'), onOpenFood),
      NextAction.checkTargets => (context.t('editProfile'), () async {
        await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const EditProfileScreen()));
        dataVersion.value++;
      }),
      NextAction.onTrack => ('', null),
    };
    return Section(
      soft: true,
      children: [
        Label(context.t('nextStep')),
        Text(context.t('next_$name'), style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w600)),
        Muted(why),
        if (onPressed != null) Align(alignment: Alignment.centerLeft, child: FilledButton(onPressed: onPressed, child: Text(label))),
      ],
    );
  }
}

/// Today's numbers, explained according to the experience level. The numbers are the same at every level.
class _TodayCard extends StatelessWidget {
  const _TodayCard({required this.data, required this.level});
  final Dashboard data;
  final ExperienceLevel level;

  @override
  Widget build(BuildContext context) {
    final target = data.target;
    if (target == null) return const SizedBox.shrink();
    if (!target.approved) return TargetSummary(target: target);
    final theme = Theme.of(context);
    final eaten = data.consumed.calories.round();
    final goal = target.dailyCalories!;
    final remaining = goal - eaten;
    final c = data.consumed;
    int r(double v) => v.round();

    final bars = [
      NutrientBar(label: context.t('protein'), consumed: c.protein, target: target.protein),
      NutrientBar(label: context.t('carbohydrate'), consumed: c.carbohydrate, target: target.carbohydrate),
      NutrientBar(label: context.t('fat'), consumed: c.fat, target: target.fat),
      NutrientBar(label: context.t('fibre'), consumed: c.fibre, target: target.fibre),
    ];

    final beginner = level == ExperienceLevel.beginner;
    return Section(
      children: [
        Label(context.t('todaySoFar')),
        Row(
          children: [
            CalorieRing(eaten: eaten, target: goal),
            const SizedBox(width: LumaSpace.l),
            Expanded(
              child: Semantics(
                container: true,
                label: context.t(remaining >= 0 ? 'a11yKcalLeft' : 'a11yKcalAbove', {'n': remaining.abs()}),
                excludeSemantics: true,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text('${remaining.abs()}', style: theme.textTheme.headlineMedium?.copyWith(color: theme.colorScheme.primary, fontWeight: FontWeight.w700)),
                    Text(context.t(remaining >= 0 ? 'calLeftToday' : 'calAboveToday'), style: theme.textTheme.bodyMedium),
                    Muted(context.t('eatenOfPlan', {'eaten': eaten, 'target': goal})),
                  ],
                ),
              ),
            ),
          ],
        ),
        if (beginner) ...[
          // One plain sentence per idea; the big number above already says what is left.
          Text(context.t('beg_caloriesShort', {'eaten': eaten, 'target': goal})),
          if (remaining < 0) Text(context.t('beg_above', {'n': remaining.abs()})),
          if (target.protein != null) Text(context.t('beg_proteinHand', {'eaten': r(c.protein), 'target': target.protein!})),
          if (target.fibre != null) Text(context.t('beg_fibreShort', {'eaten': r(c.fibre), 'target': target.fibre!})),
          Align(
            alignment: Alignment.centerLeft,
            child: TextButton.icon(
              icon: const Icon(Icons.back_hand_outlined),
              label: Text(context.t('portionGuideLink')),
              onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const PortionGuideScreen())),
            ),
          ),
          // Grams of every nutrient are there for the curious, folded away so they don't crowd the basics.
          _Folded(children: [Muted(context.t('beg_carbsFat')), ...bars]),
        ] else
          ...bars,
        if (level == ExperienceLevel.advanced) ..._advanced(context, target),
        if (data.withinRange) Badge2(context.t('inRange')),
        if (!target.macrosPrescriptive) Muted(context.t('macrosReferenceOnly')),
        Align(
          alignment: Alignment.centerLeft,
          child: TextButton.icon(
            icon: const Icon(Icons.help_outline),
            label: Text(context.t('whyMatters')),
            onPressed: () => showWhySheet(context, whyTodayLessons),
          ),
        ),
      ],
    );
  }

  List<Widget> _advanced(BuildContext context, Target target) {
    final c = data.consumed;
    final energy = c.protein * 4 + c.carbohydrate * 4 + c.fat * 9;
    int pct(double kcal) => energy <= 0 ? 0 : (kcal / energy * 100).round();
    int left(int? t, double v) => t == null ? 0 : (t - v).clamp(0, double.infinity).round();
    return [
      Muted(energy <= 0
          ? context.t('adv_nothingYet')
          : context.t('adv_energy', {'p': pct(c.protein * 4), 'c': pct(c.carbohydrate * 4), 'f': pct(c.fat * 9)})),
      Muted(context.t('adv_remaining', {
        'p': left(target.protein, c.protein),
        'c': left(target.carbohydrate, c.carbohydrate),
        'f': left(target.fat, c.fat),
        'fi': left(target.fibre, c.fibre),
      })),
    ];
  }
}

/// "See all nutrients": hidden content that opens in place. Closed by default.
class _Folded extends StatefulWidget {
  const _Folded({required this.children});
  final List<Widget> children;
  @override
  State<_Folded> createState() => _FoldedState();
}

class _FoldedState extends State<_Folded> {
  bool _open = false;
  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      Align(
        alignment: Alignment.centerLeft,
        child: TextButton.icon(
          icon: Icon(_open ? Icons.expand_less : Icons.expand_more),
          label: Text(context.t(_open ? 'hideDetails' : 'seeDetails')),
          onPressed: () => setState(() => _open = !_open),
        ),
      ),
      AnimatedSize(
        duration: const Duration(milliseconds: 200),
        curve: Curves.easeOut,
        alignment: Alignment.topCenter,
        child: _open
            ? Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [for (final w in widget.children) Padding(padding: const EdgeInsets.only(bottom: LumaSpace.s), child: w)])
            : const SizedBox(width: double.infinity),
      ),
    ],
  );
}

/// Eaten against the daily target as a ring. Above the target the ring stays full; the number beside it says by how
/// much, without warning colours.
class CalorieRing extends StatelessWidget {
  const CalorieRing({super.key, required this.eaten, required this.target});
  final int eaten, target;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final value = target <= 0 ? 0.0 : (eaten / target).clamp(0.0, 1.0);
    return ExcludeSemantics(
      child: SizedBox(
        width: 84,
        height: 84,
        child: Stack(
          alignment: Alignment.center,
          children: [
            SizedBox.expand(
              child: CircularProgressIndicator(
                value: value,
                strokeWidth: 9,
                strokeCap: StrokeCap.round,
                backgroundColor: theme.colorScheme.surfaceContainerHighest,
              ),
            ),
            Text('${(value * 100).round()}%', style: theme.textTheme.titleSmall),
          ],
        ),
      ),
    );
  }
}

class _HabitsStrip extends StatelessWidget {
  const _HabitsStrip({required this.home});
  final HomeContext home;

  @override
  Widget build(BuildContext context) {
    Widget chip(IconData icon, String text, bool done) => Chip(
      avatar: Icon(done ? Icons.check_circle : icon, size: 18, color: done ? Theme.of(context).colorScheme.primary : null),
      label: ChipText(text),
    );
    final meals = home.mealsLoggedToday;
    return Section(
      children: [
        Label(context.t('habitsToday')),
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            chip(Icons.restaurant_outlined, meals == 1 ? context.t('habitOneMeal') : context.t('habitMeals', {'n': meals}), meals > 0),
            chip(
              Icons.directions_walk,
              home.activityLoggedToday ? context.t('habitActivity', {'n': home.activityMinutesToday}) : context.t('habitNoActivity'),
              home.activityLoggedToday,
            ),
            chip(Icons.monitor_weight_outlined, context.t(home.weight.weighedToday ? 'habitWeighed' : 'habitNotWeighed'), home.weight.weighedToday),
            // Optional habits only appear once recorded: nobody is nagged about water or steps.
            if (home.waterMlToday case final ml?) chip(Icons.water_drop_outlined, context.t('habitWater', {'ml': fmtInt(context, ml)}), true),
            if (home.sleepMinutesToday case final m?) chip(Icons.bedtime_outlined, context.t('habitSleep', {'time': fmtSleep(context, m)}), true),
            if (home.stepsToday case final n?) chip(Icons.directions_walk, context.t('habitSteps', {'n': fmtInt(context, n)}), true),
          ],
        ),
      ],
    );
  }
}

class _ProgressCard extends StatelessWidget {
  const _ProgressCard({required this.data, required this.home});
  final Dashboard data;
  final HomeContext home;

  @override
  Widget build(BuildContext context) {
    final w = home.weight;
    final metric = home.measurementSystem == 'Metric';
    String show(double? kg, {bool signed = false}) {
      if (kg == null) return context.t('notRecorded');
      final v = metric ? kg : kg / 0.45359237;
      final sign = signed && v > 0 ? '+' : (signed && v < 0 ? '−' : '');
      return '$sign${(signed ? v.abs() : v).toStringAsFixed(1)} ${metric ? 'kg' : 'lb'}';
    }

    // A missing value shows a dash, read out as "not recorded".
    Widget stat(String label, String value) => Expanded(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Muted(label),
          Text(value, style: Theme.of(context).textTheme.titleMedium, semanticsLabel: value == '–' ? context.t('notRecorded') : null),
        ],
      ),
    );

    final change = w.latestKg != null && w.startKg != null ? w.latestKg! - w.startKg! : null;
    return Section(
      children: [
        Label(context.t('yourProgress')),
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            stat(context.t('startWeight'), show(w.startKg)),
            // "not recorded" in large bold type next to the start weight read like an error; a dash matches Goal.
            stat(context.t('latestWeight'), w.latestKg == null ? '–' : show(w.latestKg)),
            stat(context.t('goalWeight'), w.targetKg == null ? '–' : show(w.targetKg)),
          ],
        ),
        if (w.healthyRange case final r? when r['minimumKg'] is num) Muted(_healthyRangeText(context, r, metric)),
        if (change != null && change.abs() >= 0.05) Text(context.t('changeSoFar', {'v': show(change, signed: true)})),
        Muted(w.trendKgPerWeek == null ? context.t('trendNotYet') : context.t('trendPerWeek', {'v': show(w.trendKgPerWeek, signed: true)})),
        // The weekly review wording is technical ("1 week(s)… 0% of days"); beginners get the plain trend line only.
        if (home.level != ExperienceLevel.beginner) for (final e in data.weeklyExplanation.take(2)) Muted(e),
      ],
    );
  }
}

/// "For your age and height, a healthy weight is about 45–59 kg." Shown under the goal so it can be compared at a glance.
String _healthyRangeText(BuildContext context, Map<String, dynamic> r, bool metric) {
  final min = fmtNum((r[metric ? 'minimumKg' : 'minimumLb'] as num).toDouble());
  final max = fmtNum((r[metric ? 'maximumKg' : 'maximumLb'] as num).toDouble());
  final text = context.t('healthyRange', {'min': min, 'max': max, 'unit': metric ? 'kg' : 'lb'});
  return r['olderAdult'] == true ? '$text ${context.t('healthyRangeOlder')}' : text;
}

class _QuickActions extends StatelessWidget {
  const _QuickActions({required this.measurementSystem});
  final String measurementSystem;

  @override
  Widget build(BuildContext context) {
    Widget b(IconData icon, String key, VoidCallback onPressed) =>
        FilledButton.tonalIcon(
          // The theme makes buttons full width; here they wrap, two or three to a row.
          style: FilledButton.styleFrom(minimumSize: Size(0, context.watch<Session>().largeTargets ? 56 : 48), padding: const EdgeInsets.symmetric(horizontal: 16)),
          onPressed: onPressed,
          icon: Icon(icon),
          label: Text(context.t(key)),
        );
    return Section(
      children: [
        Label(context.t('quickActions')),
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            b(Icons.restaurant_outlined, 'actAddFood', () => openLogMeal(context, LogMode.quick)),
            b(Icons.qr_code_scanner, 'scanBarcode', () => openLogMeal(context, LogMode.scan)),
            b(Icons.photo_camera_outlined, 'takePhoto', () => openLogMeal(context, LogMode.photo)),
            b(Icons.search, 'actSearch', () => openLogMeal(context, LogMode.search)),
            b(Icons.monitor_weight_outlined, 'actWeight', () => recordWeight(context, measurementSystem)),
            b(Icons.directions_walk, 'actActivity', () => recordActivity(context)),
            b(Icons.auto_awesome_outlined, 'actCoach', () => openCoach(context)),
          ],
        ),
      ],
    );
  }
}

/// The Academy lessons behind the numbers on Home.
const whyTodayLessons = ['basics-calories', 'nutrients-protein', 'nutrients-fibre', 'tracking-how'];

/// "Why does this matter?": the relevant Academy lessons with their summaries, each opening the full lesson.
Future<void> showWhySheet(BuildContext context, List<String> lessonIds) {
  final academy = context.api.academy();
  return showModalBottomSheet<void>(
    context: context,
    showDragHandle: true,
    isScrollControlled: true,
    builder: (sheet) => SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
        child: FutureBuilder<AcademyOverview>(
          future: academy,
          builder: (sheet, snap) {
            final data = snap.data;
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(sheet.t('whyMatters'), style: Theme.of(sheet).textTheme.titleLarge),
                const SizedBox(height: 8),
                if (snap.hasError)
                  ErrorLine(sheet.t('networkError'))
                else if (data == null)
                  const Padding(padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator()))
                else
                  for (final id in lessonIds)
                    if (data.lesson(id) case final lesson?)
                      ListTile(
                        contentPadding: EdgeInsets.zero,
                        leading: lesson.completed ? Icon(Icons.check_circle, color: Theme.of(sheet).colorScheme.primary, semanticLabel: sheet.t('lessonFinished')) : null,
                        title: Text(lesson.title),
                        subtitle: Text('${lesson.summary}\n${sheet.t('minutesShort', {'n': lesson.minutes})}'),
                        trailing: const Icon(Icons.chevron_right),
                        onTap: () {
                          Navigator.of(sheet).pop();
                          openLesson(context, lesson.id);
                        },
                      ),
                const SizedBox(height: 8),
                Muted(sheet.t('notReviewed')),
              ],
            );
          },
        ),
      ),
    ),
  );
}
