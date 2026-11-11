import 'package:flutter/material.dart';
import 'package:uuid/uuid.dart';

import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'quick_add.dart';

String _n(num v) => v == v.roundToDouble() ? v.toInt().toString() : v.toStringAsFixed(1);

/// Everyday Brazilian meals sized for this meal of the user's day, fitting their eating style and allergies.
/// Values come from the TACO table (no AI); "Add this meal" adds it as shown, with Undo.
class SuggestionsPanel extends StatefulWidget {
  const SuggestionsPanel({super.key, required this.date, required this.mealType, required this.onChanged});
  final String date, mealType;

  /// Called after something was added or undone, so the caller can refresh when it closes.
  final VoidCallback onChanged;

  @override
  State<SuggestionsPanel> createState() => _SuggestionsPanelState();
}

class _SuggestionsPanelState extends State<SuggestionsPanel> {
  Map<String, dynamic>? _data;
  String? _error;
  final _busy = <String>{};

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final api = context.api;
    final session = context.session;
    try {
      final data = await api.mealSuggestions(widget.date, widget.mealType);
      if (mounted) {
        setState(() {
          _data = data;
          _error = null;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _error = session.t('networkError'));
    }
  }

  Future<void> _add(Map<String, dynamic> s) async {
    final id = s['id'] as String;
    if (_busy.contains(id)) return; // a double tap adds only once
    final session = context.session;
    final messenger = ScaffoldMessenger.of(context);
    setState(() => _busy.add(id));
    try {
      final added = await session.api.logSuggestion(id, widget.date, widget.mealType, const Uuid().v4());
      widget.onChanged();
      showAddedBar(messenger, session, widget.mealType, s['name'] as String, added, widget.onChanged);
    } on ApiException {
      messenger.showSnackBar(SnackBar(content: Text(session.t('genericError'))));
    } catch (_) {
      messenger.showSnackBar(SnackBar(content: Text(session.t('networkError'))));
    } finally {
      if (mounted) setState(() => _busy.remove(id));
    }
  }

  Widget _card(BuildContext context, Map<String, dynamic> s) {
    final totals = s['totals'] as Map<String, dynamic>;
    final busy = _busy.contains(s['id']);
    final name = s['name'] as String;
    return Section(
      children: [
        Text(name, style: Theme.of(context).textTheme.titleMedium),
        // One line per food, read as a whole by screen readers.
        Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            for (final i in s['items'] as List)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 2),
                child: Semantics(
                  container: true,
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Expanded(
                        child: Text(
                          // "2 × colher de sopa · Arroz branco (≈50 g)" when there's a kitchen measure, else "150 g · Arroz branco".
                          i['measure'] != null
                              ? '${fmtAmount((i['quantity'] as num).toDouble())} × ${i['measure']} · ${i['name']} (≈${_n(i['grams'] as num)} g)'
                              : '${_n(i['grams'] as num)} g · ${i['name']}',
                        ),
                      ),
                      const SizedBox(width: 8),
                      Muted('${(i['calories'] as num).round()} kcal'),
                    ],
                  ),
                ),
              ),
          ],
        ),
        Muted(
          '${(totals['calories'] as num).round()} kcal · '
          '${context.t('proteinAmount', {'g': (totals['proteinGrams'] as num).round()})}',
        ),
        Semantics(
          container: true,
          label: context.t('addThisMealNamed', {'name': name}),
          button: true,
          excludeSemantics: true,
          child: FilledButton.tonalIcon(
            icon: busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.add),
            label: Text(context.t('addThisMeal')),
            onPressed: busy ? null : () => _add(s),
          ),
        ),
      ],
    );
  }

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
    final data = _data;
    if (data == null) return const Center(child: CircularProgressIndicator());

    final suggestions = [for (final s in data['suggestions'] as List) s as Map<String, dynamic>];
    final budget = data['calorieBudget'] as num?;
    final session = context.session;
    final meal = session.t('Meal_${widget.mealType}');
    return AppPage(
      children: [
        Text(budget == null ? context.t('ideasIntroNoTarget') : context.t('ideasIntro', {'meal': meal.toLowerCase(), 'kcal': budget.round()})),
        if (data['checkAllergies'] == true)
          Section(
            soft: true,
            children: [
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Icon(Icons.info_outline),
                  const SizedBox(width: 12),
                  Expanded(child: Text(context.t('ideasCheckAllergies'))),
                ],
              ),
            ],
          ),
        if (suggestions.isEmpty) Section(soft: true, children: [Text(context.t('ideasEmpty'))]),
        for (final s in suggestions) _card(context, s),
        Muted(context.t('ideasNote')),
      ],
    );
  }
}
