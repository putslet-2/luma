import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../api/api.dart';
import '../api/guide.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../ui/hands.dart';
import '../ui/widgets.dart';
import 'learn.dart' show openLesson;

String _locale(BuildContext context) => context.session.language == 'pt-BR' ? 'pt_BR' : 'en';
String _num(BuildContext context, double v, [String pattern = '#,##0.#']) => NumberFormat(pattern, _locale(context)).format(v);

/// Two practical tools that sit next to the Academy (Learn tab) and the food diary (Food tab). Both are free.
class ToolLinks extends StatelessWidget {
  const ToolLinks({super.key});

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    Widget tile(IconData icon, String title, String subtitle, Widget screen) => Card(
      child: ListTile(
        minTileHeight: 72,
        leading: Icon(icon, color: theme.colorScheme.primary),
        title: Text(title),
        subtitle: Text(subtitle),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => screen)),
      ),
    );
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Label(context.t('practicalTools')),
        const SizedBox(height: 8),
        tile(Icons.front_hand_outlined, context.t('portionGuide'), context.t('portionGuideSubtitle'), const PortionGuideScreen()),
        tile(Icons.compare_arrows, context.t('compareFoods'), context.t('compareFoodsSubtitle'), const CompareFoodsScreen()),
      ],
    );
  }
}

// ------------------------------------------------------------------- portion guide

class PortionGuideScreen extends StatefulWidget {
  const PortionGuideScreen({super.key});
  @override
  State<PortionGuideScreen> createState() => _PortionGuideScreenState();
}

class _PortionGuideScreenState extends State<PortionGuideScreen> {
  PortionGuideData? _data;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    try {
      final d = await context.api.portionGuide();
      if (mounted) setState(() => _data = d);
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final d = _data;
    final theme = Theme.of(context);
    return Scaffold(
      appBar: AppBar(title: Text(context.t('portionGuide'))),
      body: d == null
          ? AppPage(children: [if (_error != null) ...[ErrorLine(_error), OutlinedButton(onPressed: _load, child: Text(context.t('retry')))] else const Center(child: CircularProgressIndicator())])
          : AppPage(
              children: [
                Muted(context.t('portionGuideIntro')),
                Section(
                  children: [
                    Text(context.t('yourHandAsAGuide'), style: theme.textTheme.titleMedium),
                    for (final h in d.hands)
                      Semantics(
                        container: true,
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            HandDrawing(h.id, size: 64),
                            const SizedBox(width: 12),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text('${h.name} · ${h.foodGroup}', style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w600)),
                                  const SizedBox(height: 2),
                                  Text(h.roughly),
                                  const SizedBox(height: 2),
                                  Muted(h.examples),
                                ],
                              ),
                            ),
                          ],
                        ),
                      ),
                  ],
                ),
                Section(soft: true, children: [Text(d.note)]),
                Text(context.t('householdMeasures'), style: theme.textTheme.titleMedium),
                for (final g in d.groups)
                  Card(
                    child: ExpansionTile(
                      title: Text(g.title),
                      childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                      expandedCrossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        for (final i in g.items)
                          Padding(
                            padding: const EdgeInsets.symmetric(vertical: 6),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(i.food, style: const TextStyle(fontWeight: FontWeight.w600)),
                                Text(
                                  [for (final m in i.measures) context.t('measureApprox', {'measure': m.name, 'amount': _num(context, m.amount), 'unit': i.symbol})].join(' · '),
                                ),
                              ],
                            ),
                          ),
                      ],
                    ),
                  ),
                if (d.lessonId case final id?)
                  OutlinedButton.icon(
                    icon: const Icon(Icons.menu_book_outlined),
                    label: Text(context.t('portionLesson')),
                    onPressed: () => openLesson(context, id),
                  ),
                if (!d.reviewed) Muted(context.t('notReviewed')),
              ],
            ),
    );
  }
}

// ------------------------------------------------------------------- food comparison

class CompareFoodsScreen extends StatefulWidget {
  const CompareFoodsScreen({super.key});
  @override
  State<CompareFoodsScreen> createState() => _CompareFoodsScreenState();
}

class _CompareFoodsScreenState extends State<CompareFoodsScreen> {
  static const amounts = [50.0, 100.0, 200.0];
  Food? _a, _b;
  double _amount = 100;
  FoodComparisonData? _result;
  bool _busy = false;
  String? _error;

  Future<void> _pick(bool first) async {
    final food = await Navigator.of(context).push<Food>(MaterialPageRoute(builder: (_) => FoodPickerScreen(title: context.t(first ? 'firstFood' : 'secondFood'))));
    if (food == null || !mounted) return;
    setState(() {
      if (first) {
        _a = food;
      } else {
        _b = food;
      }
      _result = null;
    });
    await _compare();
  }

  Future<void> _compare() async {
    final a = _a, b = _b;
    if (a == null || b == null) return;
    if (a.id == b.id) return setState(() => _error = context.session.t('compareSameFood'));
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final r = await context.api.compareFoods(a.id, b.id, _amount);
      if (mounted) setState(() => _result = r);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = context.session.t(e.code == 'compare_same_food' ? 'compareSameFood' : 'networkError'));
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final r = _result;
    final unit = (_a?.isLiquid ?? false) && (_b?.isLiquid ?? false) ? 'ml' : ((_a?.isLiquid ?? false) || (_b?.isLiquid ?? false) ? 'g/ml' : 'g');
    return Scaffold(
      appBar: AppBar(title: Text(context.t('compareFoods'))),
      body: AppPage(
        children: [
          Muted(context.t('compareIntro')),
          _slot(context.t('firstFood'), _a, () => _pick(true)),
          _slot(context.t('secondFood'), _b, () => _pick(false)),
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Label(context.t('compareAmount')),
              const SizedBox(height: 8),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final a in amounts)
                    ChoiceChip(
                      label: Text('${_num(context, a)} $unit'),
                      selected: _amount == a,
                      onSelected: (_) {
                        setState(() => _amount = a);
                        _compare();
                      },
                    ),
                ],
              ),
            ],
          ),
          if (_busy) const Center(child: CircularProgressIndicator()),
          ErrorLine(_error),
          if (r != null) ...[
            Section(
              children: [
                Text(context.t('comparedAt', {'amount': _num(context, r.amount), 'unit': unit}), style: theme.textTheme.titleMedium),
                _table(context, r),
              ],
            ),
            Section(
              soft: true,
              children: [
                Label(context.t('whatDiffers')),
                for (final s in r.sentences) Text('• $s'),
              ],
            ),
            Muted(context.t('compareSources', {'a': r.a.food.source, 'b': r.b.food.source})),
          ] else if (_a == null || _b == null)
            Muted(context.t('compareChooseTwo')),
        ],
      ),
    );
  }

  Widget _slot(String label, Food? food, VoidCallback onTap) => Card(
    child: ListTile(
      minTileHeight: 64,
      leading: Icon(food == null ? Icons.add_circle_outline : Icons.restaurant, color: Theme.of(context).colorScheme.primary),
      title: Text(food?.displayName ?? label),
      subtitle: Text(food == null ? context.t('chooseFood') : '$label · ${food.isVerified ? food.source : context.t('userEnteredFood')}'),
      trailing: Text(food == null ? '' : context.t('change')),
      onTap: onTap,
    ),
  );

  Widget _table(BuildContext context, FoodComparisonData r) {
    final none = context.t('notInSource');
    String g(double? v) => v == null ? none : '${_num(context, v)} g';
    final rows = <(String, String, String)>[
      (context.t('energy'), r.a.values.kcal == null ? none : '${_num(context, r.a.values.kcal!.toDouble(), '#,##0')} kcal', r.b.values.kcal == null ? none : '${_num(context, r.b.values.kcal!.toDouble(), '#,##0')} kcal'),
      (context.t('protein'), g(r.a.values.protein), g(r.b.values.protein)),
      (context.t('carbohydrate'), g(r.a.values.carbohydrate), g(r.b.values.carbohydrate)),
      (context.t('fat'), g(r.a.values.fat), g(r.b.values.fat)),
      (context.t('fibre'), g(r.a.values.fibre), g(r.b.values.fibre)),
    ];
    final bold = Theme.of(context).textTheme.bodyMedium?.copyWith(fontWeight: FontWeight.w600);
    return Table(
      columnWidths: const {0: FlexColumnWidth(1.1), 1: FlexColumnWidth(1), 2: FlexColumnWidth(1)},
      defaultVerticalAlignment: TableCellVerticalAlignment.top,
      children: [
        TableRow(
          children: [
            const SizedBox.shrink(),
            Padding(padding: const EdgeInsets.only(bottom: 8, right: 8), child: Text(r.a.food.name, style: bold, maxLines: 3, overflow: TextOverflow.ellipsis)),
            Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(r.b.food.name, style: bold, maxLines: 3, overflow: TextOverflow.ellipsis)),
          ],
        ),
        for (final (label, a, b) in rows)
          TableRow(
            children: [
              Padding(padding: const EdgeInsets.symmetric(vertical: 4), child: Muted(label)),
              Padding(padding: const EdgeInsets.only(top: 4, bottom: 4, right: 8), child: Text(a)),
              Padding(padding: const EdgeInsets.symmetric(vertical: 4), child: Text(b)),
            ],
          ),
      ],
    );
  }
}

/// A plain food search that returns the chosen food (with its details) to the caller.
class FoodPickerScreen extends StatefulWidget {
  const FoodPickerScreen({super.key, required this.title});
  final String title;
  @override
  State<FoodPickerScreen> createState() => _FoodPickerScreenState();
}

class _FoodPickerScreenState extends State<FoodPickerScreen> {
  final _query = TextEditingController();
  Timer? _debounce;
  List<Food>? _results;
  bool _loading = false;
  String? _error;

  @override
  void dispose() {
    _debounce?.cancel();
    _query.dispose();
    super.dispose();
  }

  void _onChanged(String q) {
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 400), () => _search(q));
  }

  Future<void> _search(String q) async {
    if (q.trim().length < 2) return setState(() => _results = null);
    setState(() => _loading = true);
    try {
      final r = await context.api.searchFoods(q);
      if (mounted && _query.text == q) {
        setState(() {
          _results = r;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final results = _results;
    return Scaffold(
      appBar: AppBar(title: Text(widget.title)),
      body: AppPage(
        children: [
          TextField(
            controller: _query,
            autofocus: true,
            onChanged: _onChanged,
            onSubmitted: _search,
            textInputAction: TextInputAction.search,
            decoration: InputDecoration(prefixIcon: const Icon(Icons.search), hintText: context.t('searchFoods')),
          ),
          if (_loading) const LinearProgressIndicator(),
          ErrorLine(_error),
          if (results != null && results.isEmpty) Muted(context.t('noFoodsToCompare')),
          for (final f in results ?? const <Food>[])
            Card(
              child: ListTile(
                title: Text(f.displayName),
                subtitle: Text([
                  f.isVerified ? f.source : context.t('userEnteredFood'),
                  if (f.kcal != null) context.t('kcalPerHundred', {'kcal': _num(context, f.kcal!, '#,##0'), 'unit': f.baseSymbol}),
                ].join(' · ')),
                onTap: () => Navigator.of(context).pop(f),
              ),
            ),
        ],
      ),
    );
  }
}
