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
import 'progress.dart';
import 'tools.dart';
import 'home_dashboard.dart';
import 'learn.dart';

const mealTypes = ['Breakfast', 'Lunch', 'Dinner', 'Snack'];

/// Home · Food · Add · Progress · Learn. "Add" opens a menu instead of a page; Coach is on Home and in that menu,
/// Settings behind the profile button on Home.
class HomeShell extends StatefulWidget {
  const HomeShell({super.key});
  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  /// Page shown: 0 Home, 1 Food, 2 Progress, 3 Learn. The bar has "Add" in the middle, so bar index != page index.
  int _page = 0;
  String _system = 'Metric';

  @override
  void initState() {
    super.initState();
    context.api.profile().then((p) => mounted ? setState(() => _system = p['measurementSystem'] as String? ?? 'Metric') : null).catchError((_) => null);
  }

  int get _barIndex => _page < 2 ? _page : _page + 1;

  void _select(int barIndex) {
    if (barIndex == 2) {
      showAddSheet(context, measurementSystem: _system);
      return;
    }
    setState(() => _page = barIndex < 2 ? barIndex : barIndex - 1);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    body: IndexedStack(
      index: _page,
      children: [
        HomeScreen(active: _page == 0, onOpenFood: () => setState(() => _page = 1)),
        FoodScreen(active: _page == 1),
        ProgressScreen(active: _page == 2),
        LearnScreen(active: _page == 3),
      ],
    ),
    // Nav labels can't wrap cleanly in a fifth of the width, so they grow only a little; the screens above still use
    // the full text size. Without this, Portuguese at Extra large broke words ("Alimentaç/ão", "Progress/o").
    bottomNavigationBar: MediaQuery(
      data: MediaQuery.of(context).copyWith(textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: navMaxTextScale)),
      child: NavigationBar(
        selectedIndex: _barIndex,
        onDestinationSelected: _select,
        destinations: [
          NavigationDestination(icon: const Icon(Icons.home_outlined), selectedIcon: const Icon(Icons.home), label: context.t('tabHome')),
          NavigationDestination(icon: const Icon(Icons.restaurant_outlined), selectedIcon: const Icon(Icons.restaurant), label: context.t('tabFood')),
          NavigationDestination(
            icon: Container(
              padding: const EdgeInsets.all(6),
              decoration: BoxDecoration(color: Theme.of(context).colorScheme.primary, shape: BoxShape.circle),
              child: Icon(Icons.add, color: Theme.of(context).colorScheme.onPrimary),
            ),
            label: context.t('tabAdd'),
          ),
          NavigationDestination(icon: const Icon(Icons.trending_up), label: context.t('tabProgress')),
          NavigationDestination(icon: const Icon(Icons.menu_book_outlined), selectedIcon: const Icon(Icons.menu_book), label: context.t('tabLearn')),
        ],
      ),
    ),
  );
}

/// How large the bottom-nav labels may grow: enough for "Progresso" to stay on one line in a fifth of a phone. Public for the tests.
const navMaxTextScale = 1.2;

class FoodScreen extends StatefulWidget {
  const FoodScreen({super.key, required this.active});
  final bool active;
  @override
  State<FoodScreen> createState() => _FoodScreenState();
}

class _FoodScreenState extends State<FoodScreen> {
  final String _date = isoDate(DateTime.now());
  Dashboard? _data;
  Map<String, dynamic>? _fasting;
  String? _error;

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
  void didUpdateWidget(FoodScreen old) {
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
    if (saved == true) dataVersion.value++; // Food and Home reflect the saved meal immediately
  }

  Future<void> _editItem(MealItem item) async {
    final changed = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (_) => EditItemSheet(item: item),
    );
    if (changed == true) dataVersion.value++;
  }

  @override
  Widget build(BuildContext context) {
    final data = _data;
    if (data == null) return AppPage(children: [LoadState(error: _error)]);
    final theme = Theme.of(context);
    final target = data.target;
    final approved = target?.approved ?? false;
    final remaining = (target?.dailyCalories ?? 0) - data.consumed.calories.round();
    final lang = context.session.language == 'pt-BR' ? 'pt_BR' : 'en_GB';

    return RefreshIndicator(
      onRefresh: _load,
      child: AppPage(
        children: [
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Muted(DateFormat.MMMMEEEEd(lang).format(DateTime.parse(_date))),
              Text(context.t('foodDiary'), style: theme.textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.w700)),
            ],
          ),
          if (approved)
            Section(
              children: [
                Semantics(
                  container: true,
                  label: context.t(remaining >= 0 ? 'a11yKcalLeft' : 'a11yKcalAbove', {'n': remaining.abs()}),
                  excludeSemantics: true,
                  child: Wrap(
                    spacing: 24,
                    runSpacing: 8,
                    children: [
                      _stat(context.t('eaten'), '${data.consumed.calories.round()} kcal'),
                      _stat(context.t('target'), '${target!.dailyCalories} kcal'),
                      _stat(context.t(remaining >= 0 ? 'kcalLeft' : 'kcalAbove'), '${remaining.abs()}'),
                    ],
                  ),
                ),
                if (data.withinRange) Badge2(context.t('inRange')),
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
                dataVersion.value++;
              },
            ),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              OutlinedButton.icon(
                icon: const Icon(Icons.front_hand_outlined),
                label: Text(context.t('portionGuide')),
                onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const PortionGuideScreen())),
              ),
              OutlinedButton.icon(
                icon: const Icon(Icons.compare_arrows),
                label: Text(context.t('compareFoods')),
                onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const CompareFoodsScreen())),
              ),
            ],
          ),
          CheckboxListTile(
            contentPadding: EdgeInsets.zero,
            controlAffinity: ListTileControlAffinity.leading,
            value: data.markedComplete,
            title: Text(context.t(data.markedComplete ? 'markedComplete' : 'markComplete')),
            onChanged: (v) async {
              await context.api.setDayComplete(_date, v ?? false);
              dataVersion.value++;
            },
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
              final sure = await showDialog<bool>(
                context: context,
                builder: (d) => AlertDialog(
                  scrollable: true,
                  title: Text(d.t('removeItemTitle')),
                  content: Text(d.t('removeItemBody', {'food': item.foodName})),
                  actions: [
                    TextButton(onPressed: () => Navigator.of(d).pop(false), child: Text(d.t('cancel'))),
                    FilledButton(style: dialogAction, onPressed: () => Navigator.of(d).pop(true), child: Text(d.t('remove'))),
                  ],
                ),
              );
              if (sure != true || !context.mounted) return;
              try {
                await context.api.deleteItem(item.id);
                if (context.mounted) Navigator.of(context).pop(true);
              } catch (_) {
                setState(() => _error = context.session.t('genericError'));
              }
            },
            child: Text(context.t('remove')),
          ),
        ],
      ),
    );
  }
}
