import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../api/api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'fasting.dart';
import '../ui/ad_banner.dart';

import 'package:provider/provider.dart';

import 'log_meal.dart';
import 'quick_add.dart';
import 'onboarding.dart';
import 'tabs.dart';

const mealTypes = ['Breakfast', 'Lunch', 'Dinner', 'Snack'];

class HomeShell extends StatefulWidget {
  const HomeShell({super.key});
  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _tab = 0;

  @override
  Widget build(BuildContext context) => Scaffold(
    body: IndexedStack(
      index: _tab,
      children: [
        TodayScreen(active: _tab == 0),
        ProgressScreen(active: _tab == 1),
        CoachScreen(active: _tab == 2),
        SettingsScreen(active: _tab == 3),
      ],
    ),
    bottomNavigationBar: NavigationBar(
      selectedIndex: _tab,
      onDestinationSelected: (i) => setState(() => _tab = i),
      destinations: [
        NavigationDestination(icon: const Icon(Icons.today_outlined), selectedIcon: const Icon(Icons.today), label: context.t('tabToday')),
        NavigationDestination(icon: const Icon(Icons.trending_up), label: context.t('tabProgress')),
        NavigationDestination(icon: const Icon(Icons.auto_awesome_outlined), selectedIcon: const Icon(Icons.auto_awesome), label: context.t('tabCoach')),
        NavigationDestination(icon: const Icon(Icons.settings_outlined), selectedIcon: const Icon(Icons.settings), label: context.t('tabSettings')),
      ],
    ),
  );
}

class TodayScreen extends StatefulWidget {
  const TodayScreen({super.key, required this.active});
  final bool active;
  @override
  State<TodayScreen> createState() => _TodayScreenState();
}

class _TodayScreenState extends State<TodayScreen> {
  final String _date = isoDate(DateTime.now());
  Dashboard? _data;
  Map<String, dynamic>? _fasting;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void didUpdateWidget(TodayScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _load();
  }

  Future<void> _load() async {
    try {
      final api = context.api;
      final d = await api.dashboard(_date);
      Map<String, dynamic>? f;
      try {
        f = await api.fasting();
      } catch (_) {}
      if (mounted) {
        setState(() {
          _data = d;
          _fasting = f;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    }
  }

  Future<void> _logMeal(String mealType) async {
    final saved = await Navigator.of(context).push<bool>(
      MaterialPageRoute(
        builder: (_) => LogMealScreen(mealType: mealType, date: _date),
      ),
    );
    if (saved == true) await _load(); // the dashboard reflects the saved meal immediately
  }

  Future<void> _editItem(MealItem item) async {
    final changed = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (_) => EditItemSheet(item: item),
    );
    if (changed == true) await _load();
  }

  @override
  Widget build(BuildContext context) {
    final data = _data;
    if (data == null) return AppPage(children: [if (_error != null) ErrorLine(_error) else const Center(child: CircularProgressIndicator())]);
    final theme = Theme.of(context);
    final target = data.target;
    final approved = target?.approved ?? false;
    final remaining = (target?.dailyCalories ?? 0) - data.consumed.calories.round();
    final lang = context.session.language == 'pt-BR' ? 'pt_BR' : 'en';

    return RefreshIndicator(
      onRefresh: _load,
      child: AppPage(
        children: [
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Muted(DateFormat.MMMMEEEEd(lang).format(DateTime.parse(_date))),
              Text(context.t('tabToday'), style: theme.textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.w700)),
            ],
          ),
          if (approved)
            Section(
              children: [
                Semantics(
                  container: true,
                  label: context.t(remaining >= 0 ? 'a11yKcalLeft' : 'a11yKcalAbove', {'n': remaining.abs()}),
                  excludeSemantics: true,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        '${remaining.abs()}',
                        style: theme.textTheme.displayMedium?.copyWith(color: theme.colorScheme.primary, fontWeight: FontWeight.w700),
                      ),
                      Muted(context.t(remaining >= 0 ? 'kcalLeft' : 'kcalAbove')),
                    ],
                  ),
                ),
                Wrap(
                  spacing: 24,
                  runSpacing: 8,
                  children: [
                    _stat(context.t('target'), '${target!.dailyCalories} kcal'),
                    _stat(context.t('range'), '${target.minCalories}–${target.maxCalories}'),
                    _stat(context.t('eaten'), '${data.consumed.calories.round()}'),
                  ],
                ),
                if (data.withinRange) Badge2(context.t('inRange')),
                Muted(context.t('rangeNote')),
                NutrientBar(label: context.t('protein'), consumed: data.consumed.protein, target: target.protein),
                NutrientBar(label: context.t('carbohydrate'), consumed: data.consumed.carbohydrate, target: target.carbohydrate),
                NutrientBar(label: context.t('fat'), consumed: data.consumed.fat, target: target.fat),
                NutrientBar(label: context.t('fibre'), consumed: data.consumed.fibre, target: target.fibre),
                if (!target.macrosPrescriptive) Muted(context.t('macrosReferenceOnly')),
              ],
            )
          else if (target != null)
            TargetSummary(target: target),
          if (_fasting case final f? when (f['plan'] as Map?)?['active'] == true) FastingCard(overview: f, onChanged: _load),
          for (final type in mealTypes) _mealCard(type, data.meals.where((m) => m.mealType == type).firstOrNull),
          if (_fasting case final f? when f['eligibility'] == 'Eligible' && (f['plan'] as Map?)?['active'] != true)
            OutlinedButton.icon(
              icon: const Icon(Icons.schedule),
              label: Text(context.t('setUpFasting')),
              onPressed: () async {
                await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const FastingScreen()));
                await _load();
              },
            ),
          CheckboxListTile(
            contentPadding: EdgeInsets.zero,
            controlAffinity: ListTileControlAffinity.leading,
            value: data.markedComplete,
            title: Text(context.t(data.markedComplete ? 'markedComplete' : 'markComplete')),
            onChanged: (v) async {
              await context.api.setDayComplete(_date, v ?? false);
              await _load();
            },
          ),
          if (data.weeklyExplanation.isNotEmpty)
            Section(
              soft: true,
              children: [
                Text(context.t('weeklyProgress'), style: theme.textTheme.titleMedium),
                for (final e in data.weeklyExplanation) Muted(e),
              ],
            ),
          AdBanner(show: context.watch<Session>().showAds),
          Center(child: Muted(context.t('dataSource'))),
        ],
      ),
    );
  }

  Widget _stat(String label, String value) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Muted(label),
      Text(value, style: Theme.of(context).textTheme.titleMedium),
    ],
  );

  Widget _mealCard(String type, Meal? meal) {
    return Section(
      children: [
        Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(context.t('Meal_$type'), style: Theme.of(context).textTheme.titleMedium),
                  if (meal != null) Muted('${meal.totals.calories.round()} kcal'),
                ],
              ),
            ),
            if (meal != null)
              IconButton(tooltip: context.t('saveAsFavourite'), icon: const Icon(Icons.star_border), onPressed: () => saveFavouriteDialog(context, meal)),
            FilledButton.tonalIcon(
              style: FilledButton.styleFrom(minimumSize: const Size(0, 40)),
              onPressed: () => _logMeal(type),
              icon: const Icon(Icons.add),
              label: Text(context.t('addFood')),
            ),
          ],
        ),
        if (meal == null)
          Muted(context.t('nothingLogged'))
        else
          for (final item in meal.items)
            InkWell(
              onTap: () => _editItem(item),
              child: Padding(
                padding: const EdgeInsets.symmetric(vertical: 4),
                child: Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(item.foodName),
                          Muted(
                            [
                              _amount(item),
                              if (item.isUserCorrected) context.t('corrected'),
                              if (item.portionIsEstimate) context.t('estimate'),
                              if (!item.isVerified) context.t(item.source == 'Open Food Facts' ? 'communityData' : 'yourFood'),
                            ].join(' · '),
                          ),
                        ],
                      ),
                    ),
                    Text('${item.totals.calories.round()} kcal'),
                  ],
                ),
              ),
            ),
      ],
    );
  }

  String _amount(MealItem i) {
    final base = i.baseUnit == 'Millilitre' ? 'ml' : 'g';
    String n(double v) => v == v.roundToDouble() ? v.toInt().toString() : v.toStringAsFixed(1);
    return i.unit == 'Portion' ? '${fmtAmount(i.quantity)} × ${i.portionDescription ?? ''} (${n(i.grams)} $base)' : '${n(i.grams)} $base';
  }
}

/// Correct a saved item: change the amount, override the values (e.g. from a label), or remove it.
class EditItemSheet extends StatefulWidget {
  const EditItemSheet({super.key, required this.item});
  final MealItem item;
  @override
  State<EditItemSheet> createState() => _EditItemSheetState();
}

class _EditItemSheetState extends State<EditItemSheet> {
  late final _amount = TextEditingController(text: widget.item.unit == 'Portion' ? fmtAmount(widget.item.quantity) : fmtNum(widget.item.grams));
  bool _correct = false;
  late final _values = {
    'calories': TextEditingController(text: widget.item.totals.calories.round().toString()),
    'protein': TextEditingController(text: widget.item.totals.protein.toString()),
    'carbs': TextEditingController(text: widget.item.totals.carbohydrate.toString()),
    'fat': TextEditingController(text: widget.item.totals.fat.toString()),
    'fibre': TextEditingController(text: widget.item.totals.fibre.toString()),
  };
  String? _error;

  Future<void> _save() async {
    double v(String k) => parseNum(_values[k]!.text) ?? 0;
    final amount = parseNum(_amount.text);
    final isPortion = widget.item.unit == 'Portion';
    try {
      await context.api.updateItem(widget.item.id, {
        if (amount != null && isPortion) 'quantity': amount,
        if (amount != null && !isPortion) 'grams': amount,
        if (_correct)
          'correctedValues': {
            'calories': v('calories'),
            'proteinGrams': v('protein'),
            'carbohydrateGrams': v('carbs'),
            'fatGrams': v('fat'),
            'fibreGrams': v('fibre'),
          },
      });
      if (mounted) Navigator.of(context).pop(true);
    } catch (_) {
      setState(() => _error = context.session.t('genericError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    final unitLabel = item.unit == 'Portion' ? '× ${item.portionDescription ?? context.t('unitPortion')}' : (item.baseUnit == 'Millilitre' ? 'ml' : 'g');
    TextField num(String key, String label) => TextField(
      controller: _values[key],
      keyboardType: const TextInputType.numberWithOptions(decimal: true),
      decoration: InputDecoration(labelText: label),
    );
    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.of(context).viewInsets.bottom),
      child: AppPage(
        children: [
          Text(item.foodName, style: Theme.of(context).textTheme.titleLarge),
          Muted(item.source),
          AmountStepper(controller: _amount, step: item.unit == 'Portion' ? 0.5 : 10, label: context.t('editItem'), suffix: unitLabel, onChanged: (_) {}),
          CheckboxListTile(
            contentPadding: EdgeInsets.zero,
            controlAffinity: ListTileControlAffinity.leading,
            value: _correct,
            title: Text(context.t('correctValues')),
            onChanged: (v) => setState(() => _correct = v ?? false),
          ),
          if (_correct) ...[
            num('calories', '${context.t('calories')} (kcal)'),
            num('protein', '${context.t('protein')} (g)'),
            num('carbs', '${context.t('carbohydrate')} (g)'),
            num('fat', '${context.t('fat')} (g)'),
            num('fibre', '${context.t('fibre')} (g)'),
          ],
          ErrorLine(_error),
          FilledButton(onPressed: _save, child: Text(context.t('save'))),
          TextButton(
            onPressed: () async {
              await context.api.deleteItem(item.id);
              if (context.mounted) Navigator.of(context).pop(true);
            },
            child: Text(context.t('remove')),
          ),
        ],
      ),
    );
  }
}
