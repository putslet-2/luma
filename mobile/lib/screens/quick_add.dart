import 'package:flutter/material.dart';
import 'package:uuid/uuid.dart';

import '../api/api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../ui/widgets.dart';

String _n(double v) => v == v.roundToDouble() ? v.toInt().toString() : v.toStringAsFixed(1);

/// "1 × medium (118 g)" or "150 g".
String amountText(String unit, double quantity, String? portion, double grams, String baseUnit) {
  final base = baseUnit == 'Millilitre' ? 'ml' : 'g';
  return unit == 'Portion' ? '${fmtAmount(quantity)} × ${portion ?? ''} (${_n(grams)} $base)' : '${_n(grams)} $base';
}

/// Logging without searching: yesterday's meal, favourite meals and recent foods, each added in one tap.
/// Values are copied exactly as logged before, so there is nothing to review; every add can be undone.
class QuickAddPanel extends StatefulWidget {
  const QuickAddPanel({super.key, required this.date, required this.mealType, required this.onChanged, this.onEmpty});
  final String date, mealType;

  /// Called after something was added or undone, so the caller can refresh when it closes.
  final VoidCallback onChanged;

  /// Called once if there is nothing to show (e.g. a new user), so the caller can switch to search.
  final VoidCallback? onEmpty;

  @override
  State<QuickAddPanel> createState() => _QuickAddPanelState();
}

class _QuickAddPanelState extends State<QuickAddPanel> {
  List<Map<String, dynamic>>? _recent, _favourites;
  Meal? _yesterday;
  String? _error;
  final _busy = <String>{};

  String get _yesterdayDate => isoDate(DateTime.parse(widget.date).subtract(const Duration(days: 1)));

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final api = context.api;
    try {
      final results = await Future.wait([api.recentFoods(), api.favourites(), api.meal(_yesterdayDate, widget.mealType)]);
      if (!mounted) return;
      setState(() {
        _recent = results[0] as List<Map<String, dynamic>>;
        _favourites = results[1] as List<Map<String, dynamic>>;
        _yesterday = results[2] as Meal?;
        _error = null;
      });
      if (_isEmpty) widget.onEmpty?.call();
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    }
  }

  bool get _isEmpty => (_recent?.isEmpty ?? false) && (_favourites?.isEmpty ?? false) && _yesterday == null;

  /// Runs one add, shows "Added … · Undo", and guards against double taps.
  Future<void> _add(String busyKey, String what, Future<List<String>> Function(String idempotencyKey) save) async {
    if (_busy.contains(busyKey)) return;
    final session = context.session;
    final messenger = ScaffoldMessenger.of(context);
    setState(() => _busy.add(busyKey));
    try {
      final added = await save(const Uuid().v4());
      widget.onChanged();
      showAddedBar(messenger, session, widget.mealType, what, added, widget.onChanged);
    } on ApiException {
      messenger.showSnackBar(SnackBar(content: Text(session.t('genericError'))));
    } catch (_) {
      messenger.showSnackBar(SnackBar(content: Text(session.t('networkError'))));
    } finally {
      if (mounted) setState(() => _busy.remove(busyKey));
    }
  }

  Future<void> _deleteFavourite(Map<String, dynamic> f) async {
    final session = context.session;
    final ok = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(
        title: Text(session.t('removeFavouriteTitle', {'name': f['name'] as String})),
        content: Text(session.t('removeFavouriteBody')),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: Text(session.t('cancel'))),
          FilledButton(style: dialogAction, onPressed: () => Navigator.pop(c, true), child: Text(session.t('remove'))),
        ],
      ),
    );
    if (ok != true) return;
    try {
      await session.api.deleteFavourite(f['id'] as String);
      await _load();
    } catch (_) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(session.t('genericError'))));
    }
  }

  Widget _addButton(String busyKey, String tooltip, VoidCallback onPressed) => _busy.contains(busyKey)
      ? const SizedBox(
          width: 48,
          height: 48,
          child: Padding(padding: EdgeInsets.all(14), child: CircularProgressIndicator(strokeWidth: 2)),
        )
      : IconButton.filledTonal(tooltip: tooltip, icon: const Icon(Icons.add), onPressed: onPressed);

  @override
  Widget build(BuildContext context) {
    if (_error != null) {
      return AppPage(
        children: [
          ErrorLine(_error),
          OutlinedButton(onPressed: _load, child: Text(context.t('tryAgain'))),
        ],
      );
    }
    if (_recent == null) return const Center(child: CircularProgressIndicator());

    return AppPage(
      children: [
        if (_isEmpty) Section(soft: true, children: [Text(context.t('quickEmpty'))]),
        if (_yesterday case final y?)
          Section(
            children: [
              Text(context.t('sameAsYesterday'), style: Theme.of(context).textTheme.titleMedium),
              Text(y.items.map((i) => i.foodName).join(', ')),
              Muted('${context.t(y.items.length == 1 ? 'oneFood' : 'foodsCount', {'n': y.items.length})} · ${y.totals.calories.round()} kcal'),
              FilledButton.icon(
                icon: _busy.contains('yesterday')
                    ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                    : const Icon(Icons.replay),
                label: Text(context.t('addAll', {'kcal': y.totals.calories.round()})),
                onPressed: () => _add(
                  'yesterday',
                  context.session.t('yesterdaysMeal'),
                  (key) => context.api.repeatItems(widget.date, widget.mealType, [for (final i in y.items) i.id], key),
                ),
              ),
            ],
          ),
        if (_favourites!.isNotEmpty) ...[
          Label(context.t('favourites')),
          for (final f in _favourites!)
            Card(
              child: ListTile(
                contentPadding: const EdgeInsetsDirectional.only(start: 16, end: 4),
                leading: Icon(Icons.star, color: Theme.of(context).colorScheme.primary),
                title: Text(f['name'] as String),
                subtitle: Text(
                  '${[for (final i in f['items'] as List) i['foodName']].join(', ')}\n${(f['totals']['calories'] as num).round()} kcal',
                  maxLines: 3,
                  overflow: TextOverflow.ellipsis,
                ),
                isThreeLine: true,
                trailing: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    _addButton(
                      'fav:${f['id']}',
                      context.t('addNamed', {'name': f['name'] as String}),
                      () =>
                          _add('fav:${f['id']}', f['name'] as String, (key) => context.api.logFavourite(f['id'] as String, widget.date, widget.mealType, key)),
                    ),
                    PopupMenuButton<String>(
                      tooltip: context.t('moreOptions'),
                      onSelected: (_) => _deleteFavourite(f),
                      itemBuilder: (_) => [PopupMenuItem(value: 'remove', child: Text(context.t('removeFavourite')))],
                    ),
                  ],
                ),
              ),
            ),
        ],
        if (_recent!.isNotEmpty) ...[
          Label(context.t('recentFoods')),
          for (final r in _recent!)
            Card(
              child: ListTile(
                contentPadding: const EdgeInsetsDirectional.only(start: 16, end: 8),
                title: Text(r['foodName'] as String),
                subtitle: Text(
                  '${amountText(r['unit'] as String, (r['quantity'] as num).toDouble(), r['portionDescription'] as String?, (r['grams'] as num).toDouble(), r['baseUnit'] as String)}'
                  ' · ${(r['calories'] as num).round()} kcal',
                ),
                trailing: _addButton(
                  'item:${r['itemId']}',
                  context.t('addNamed', {'name': r['foodName'] as String}),
                  () => _add(
                    'item:${r['itemId']}',
                    r['foodName'] as String,
                    (key) => context.api.repeatItems(widget.date, widget.mealType, [r['itemId'] as String], key),
                  ),
                ),
              ),
            ),
        ],
        if (!_isEmpty) Muted(context.t('quickHint')),
      ],
    );
  }
}

/// "Added to Lunch: … · Undo". Undo deletes the added items. Closes by itself after 8 seconds.
void showAddedBar(ScaffoldMessengerState messenger, Session session, String mealType, String what, List<String> added, VoidCallback onChanged) {
  messenger
    ..hideCurrentSnackBar()
    ..showSnackBar(
      SnackBar(
        content: Text(session.t('quickAdded', {'what': what, 'meal': session.t('Meal_$mealType')})),
        duration: const Duration(seconds: 8),
        persist: false, // a bar with a button would otherwise stay until dismissed
        action: SnackBarAction(
          label: session.t('undo'),
          onPressed: () async {
            for (final id in added) {
              await session.api.deleteItem(id);
            }
            onChanged();
          },
        ),
      ),
    );
}

/// Saves a logged meal as a favourite. Returns true when saved.
Future<bool> saveFavouriteDialog(BuildContext context, Meal meal) async {
  final session = context.session;
  final mealName = session.t('Meal_${meal.mealType}');
  // "My usual breakfast" (lower case in English); "Café da manhã de sempre" in Portuguese.
  final name = TextEditingController(text: session.t('favouriteDefaultName', {'meal': session.language == 'en' ? mealName.toLowerCase() : mealName}));
  final saved = await showDialog<bool>(
    context: context,
    builder: (c) {
      var busy = false;
      String? error;
      return StatefulBuilder(
        builder: (c, setState) => AlertDialog(
          title: Text(session.t('saveFavouriteTitle')),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(session.t('saveFavouriteBody')),
              const SizedBox(height: 12),
              TextField(
                controller: name,
                autofocus: true,
                maxLength: 100,
                decoration: InputDecoration(labelText: session.t('favouriteName')),
              ),
              ErrorLine(error),
            ],
          ),
          actions: [
            TextButton(onPressed: busy ? null : () => Navigator.pop(c, false), child: Text(session.t('cancel'))),
            FilledButton(
              style: dialogAction,
              onPressed: busy
                  ? null
                  : () async {
                      if (name.text.trim().isEmpty) return;
                      setState(() => busy = true);
                      try {
                        await session.api.createFavourite(name.text.trim(), [for (final i in meal.items) i.id]);
                        if (c.mounted) Navigator.pop(c, true);
                      } on ApiException catch (e) {
                        setState(() {
                          busy = false;
                          error = session.t(e.code == 'too_many_favourites' ? 'tooManyFavourites' : 'genericError');
                        });
                      } catch (_) {
                        setState(() {
                          busy = false;
                          error = session.t('networkError');
                        });
                      }
                    },
              child: Text(session.t('save')),
            ),
          ],
        ),
      );
    },
  );
  if (saved == true && context.mounted) {
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(session.t('favouriteSaved', {'name': name.text.trim()}))));
  }
  return saved == true;
}
