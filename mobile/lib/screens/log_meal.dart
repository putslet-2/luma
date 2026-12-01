import 'dart:async';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:provider/provider.dart';
import 'package:uuid/uuid.dart';

import '../api/api.dart';
import '../api/models.dart';
import '../services/voice.dart';
import '../state/data_version.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'ai_usage.dart';
import 'barcode_scanner.dart';
import 'quick_add.dart';
import 'suggestions.dart';

/// Entry point for logging a meal: search the database, describe it in words, or use a photo.
/// Every path ends in [ConfirmMealScreen]; nothing is saved before the user confirms.
/// Which tab "Log meal" opens on. `scan` opens search and starts the barcode scanner straight away.
enum LogMode { quick, search, ideas, describe, photo, scan }

class LogMealScreen extends StatefulWidget {
  const LogMealScreen({super.key, required this.mealType, required this.date, this.mode = LogMode.quick});
  final String mealType;
  final String date;
  final LogMode mode;
  @override
  State<LogMealScreen> createState() => _LogMealScreenState();
}

class _LogMealScreenState extends State<LogMealScreen> with SingleTickerProviderStateMixin {
  late final _tabs = TabController(length: 5, vsync: this, initialIndex: widget.mode == LogMode.scan ? 1 : widget.mode.index);

  /// True once a quick add (or undo) happened, so the dashboard refreshes when this screen closes.
  bool _changed = false;

  /// Starts from the time of day; the person can change it here before choosing anything.
  late String _meal = widget.mealType;

  @override
  void dispose() {
    _tabs.dispose();
    super.dispose();
  }

  Future<void> _review(List<DraftEntry> items, {MealDraft? draft}) async {
    final saved = await Navigator.of(context).push<bool>(
      MaterialPageRoute(
        builder: (_) => ConfirmMealScreen(mealType: draft?.mealType ?? _meal, date: widget.date, initial: items, draft: draft),
      ),
    );
    // Only close this screen if it is still the one on top (guards against double pops).
    if (saved == true && mounted && (ModalRoute.of(context)?.isCurrent ?? false)) Navigator.of(context).pop(true);
  }

  /// Tabs grow with the text size and scroll sideways, so every label is shown in full at any size.
  PreferredSizeWidget _tabBar(BuildContext context) {
    final height = 24 + 10 + MediaQuery.textScalerOf(context).scale(20) + 8; // icon + gap + one line of label + padding
    Tab tab(IconData icon, String key) => Tab(height: height < 72 ? 72 : height, icon: Icon(icon), text: context.t(key));
    return TabBar(
      controller: _tabs,
      isScrollable: true,
      tabAlignment: TabAlignment.start,
      tabs: [
        tab(Icons.history, 'modeQuick'),
        tab(Icons.search, 'modeSearch'),
        tab(Icons.lightbulb_outline, 'modeIdeas'),
        tab(Icons.edit_note, 'modeDescribe'),
        tab(Icons.photo_camera_outlined, 'modePhoto'),
      ],
    );
  }

  @override
  Widget build(BuildContext context) => PopScope<bool>(
    canPop: false,
    onPopInvokedWithResult: (didPop, _) {
      if (!didPop) Navigator.of(context).pop(_changed);
    },
    // Its own messenger: "Added … · Undo" belongs to this screen and closes with it.
    child: ScaffoldMessenger(
      child: Scaffold(
        appBar: AppBar(title: Text(context.t('addWhatYouAte')), bottom: _tabBar(context)),
        body: Column(
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(LumaSpace.l, LumaSpace.m, LumaSpace.l, 0),
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 640),
                  child: Choice<String>(
                    label: context.t('whichMeal'),
                    options: {for (final m in const ['Breakfast', 'Lunch', 'Dinner', 'Snack']) m: context.t('Meal_$m')},
                    value: _meal,
                    onChanged: (v) => setState(() => _meal = v),
                  ),
                ),
              ),
            ),
            Expanded(child: TabBarView(
          controller: _tabs,
          children: [
            QuickAddPanel(
              key: ValueKey('quick-$_meal'),
              date: widget.date,
              mealType: _meal,
              onChanged: () => _changed = true,
              // Nothing logged before (e.g. a new user): start on search instead.
              onEmpty: () {
                if (_tabs.index == 0 && widget.mode == LogMode.quick) _tabs.animateTo(1);
              },
            ),
            FoodSearchPanel(onPick: (food) => _review([draftForFood(food)]), scanOnOpen: widget.mode == LogMode.scan),
            SuggestionsPanel(key: ValueKey('ideas-$_meal'), date: widget.date, mealType: _meal, onChanged: () => _changed = true),
            _DescribePanel(onDraft: (d) => _review(d.items, draft: d)),
            _PhotoPanel(onDraft: (d) => _review(d.items, draft: d)),
          ],
        )),
          ],
        ),
      ),
    ),
  );
}

/// A new review item for a food the user picked: one standard serving if the database has one, else 100 g/ml.
DraftEntry draftForFood(Food food) {
  final serving = food.defaultPortion;
  return DraftEntry(
    detectedName: food.name,
    food: food,
    quantity: serving != null ? 1 : 100,
    unit: serving != null ? 'Portion' : (food.isLiquid ? 'Millilitre' : 'Gram'),
    portionId: serving?.id,
  );
}

// ------------------------------------------------------------------- Search

/// Searches the food database by name or brand, with barcode lookup and custom foods.
class FoodSearchPanel extends StatefulWidget {
  const FoodSearchPanel({super.key, required this.onPick, this.initialQuery = '', this.scanOnOpen = false});
  final ValueChanged<Food> onPick;
  final String initialQuery;

  /// Opens the barcode scanner as soon as the panel appears ("Scan barcode" from Home or the Add menu).
  final bool scanOnOpen;
  @override
  State<FoodSearchPanel> createState() => _FoodSearchPanelState();
}

class _FoodSearchPanelState extends State<FoodSearchPanel> {
  late final _query = TextEditingController(text: widget.initialQuery);
  final _barcode = TextEditingController();
  Timer? _debounce;
  List<Food>? _results;
  bool _loading = false, _typeBarcode = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    if (widget.initialQuery.length >= 2) _search(widget.initialQuery);
    if (widget.scanOnOpen) WidgetsBinding.instance.addPostFrameCallback((_) => _scan());
  }

  Future<void> _scan() async {
    final code = await Navigator.of(context).push<String>(MaterialPageRoute(builder: (_) => const BarcodeScannerScreen()));
    if (code == null || !mounted) return;
    _barcode.text = code;
    await _lookupBarcode();
  }

  @override
  void dispose() {
    _debounce?.cancel();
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

  Future<void> _pick(Food f) async {
    try {
      widget.onPick(await context.api.food(f.id)); // loads standard portions
    } catch (_) {
      widget.onPick(f);
    }
  }

  Future<void> _lookupBarcode() async {
    final code = _barcode.text.trim();
    if (code.isEmpty) return;
    try {
      final f = await context.api.barcode(code);
      if (!mounted) return;
      if (f == null) {
        setState(() => _error = context.session.t('barcodeNotFound'));
      } else {
        await _pick(f);
      }
    } on ApiException {
      setState(() => _error = context.session.t('barcodeNotFound'));
    }
  }

  @override
  Widget build(BuildContext context) => AppPage(
    children: [
      TextField(
        controller: _query,
        autofocus: widget.initialQuery.isEmpty && !widget.scanOnOpen,
        onChanged: _onChanged,
        textInputAction: TextInputAction.search,
        onSubmitted: (q) {
          _debounce?.cancel();
          _search(q);
        },
        decoration: InputDecoration(prefixIcon: const Icon(Icons.search), hintText: context.t('searchFoods')),
      ),
      ErrorLine(_error),
      if (_loading) const LinearProgressIndicator(),
      if (_results != null && _results!.isEmpty && !_loading) Muted(context.t('noResults')),
      if (_results?.isNotEmpty ?? false) Muted(context.t('per100Explain')),
      for (final f in _results ?? const <Food>[])
        Card(
          child: ListTile(
            onTap: () => _pick(f),
            title: Text(f.name),
            subtitle: f.brand == null && f.isVerified
                ? null
                : Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      if (f.brand != null) Text(f.brand!),
                      // Only foods that aren't from an official table get a badge; the others need no explanation.
                      if (!f.isVerified) ...[const SizedBox(height: 4), SourceBadge(food: f)],
                    ],
                  ),
            trailing: Text(
              '${f.kcal?.round() ?? '–'} kcal\n${context.t('per100', {'unit': f.baseSymbol})}',
              textAlign: TextAlign.right,
            ),
          ),
        ),
      OutlinedButton.icon(
        icon: const Icon(Icons.qr_code_scanner),
        label: Text(context.t('scanBarcode')),
        onPressed: _scan,
      ),
      if (!_typeBarcode)
        Align(
          alignment: Alignment.centerLeft,
          child: TextButton(onPressed: () => setState(() => _typeBarcode = true), child: Text(context.t('typeBarcode'))),
        )
      else
        Row(
          children: [
            Expanded(
              child: TextField(
                controller: _barcode,
                autofocus: true,
                keyboardType: TextInputType.number,
                decoration: InputDecoration(labelText: context.t('barcode')),
                onSubmitted: (_) => _lookupBarcode(),
              ),
            ),
            const SizedBox(width: 8),
            OutlinedButton(onPressed: _lookupBarcode, child: Text(context.t('lookUp'))),
          ],
        ),
      OutlinedButton.icon(
        icon: const Icon(Icons.add),
        label: Text(context.t('createFood')),
        onPressed: () async {
          final f = await Navigator.of(context).push<Food>(MaterialPageRoute(builder: (_) => const CreateFoodScreen()));
          if (f != null) widget.onPick(f);
        },
      ),
      if (_results?.isNotEmpty ?? false) Muted(context.t('dataSource')),
    ],
  );
}

/// Shows where a food's values come from. Official tables are "verified"; Open Food Facts is community data.
class SourceBadge extends StatelessWidget {
  const SourceBadge({super.key, required this.food});
  final Food food;

  @override
  Widget build(BuildContext context) {
    final label = switch (food.sourceCode) {
      'ciqual' => 'Ciqual',
      'taco' => 'TACO',
      'usda-fdc' => 'USDA',
      'openfoodfacts' => context.t('communityData'),
      _ => context.t('yourFood'),
    };
    return Badge2(label, accent: !food.isVerified);
  }
}

// ------------------------------------------------------------------- Describe

class _AiGate extends StatefulWidget {
  const _AiGate({required this.child});
  final Widget child;
  @override
  State<_AiGate> createState() => _AiGateState();
}

class _AiGateState extends State<_AiGate> {
  bool? _consent;

  @override
  void initState() {
    super.initState();
    context.api.consents().then((c) => setState(() => _consent = c['AiCoach'] == true)).catchError((_) => setState(() => _consent = false));
  }

  @override
  Widget build(BuildContext context) {
    if (_consent == null) return const Center(child: CircularProgressIndicator());
    if (_consent!) return widget.child;
    return AppPage(
      children: [
        Section(
          children: [
            Text(context.t('coachConsentTitle'), style: Theme.of(context).textTheme.titleMedium),
            Text(context.t('coachConsentBody')),
          ],
        ),
        FilledButton(
          onPressed: () async {
            await context.api.setConsent('AiCoach', true);
            setState(() => _consent = true);
          },
          child: Text(context.t('enableAi')),
        ),
      ],
    );
  }
}

class _DescribePanel extends StatefulWidget {
  const _DescribePanel({required this.onDraft});
  final ValueChanged<MealDraft> onDraft;
  @override
  State<_DescribePanel> createState() => _DescribePanelState();
}

class _DescribePanelState extends State<_DescribePanel> {
  final _text = TextEditingController();
  bool _busy = false, _listening = false;
  String? _error;

  /// One key per distinct description: retrying the same text after an error is never charged twice.
  String? _key, _keyText;

  /// Text typed before speaking; spoken words are added after it.
  String _before = '';

  /// Set when this screen closes: late callbacks from the microphone are ignored after that.
  bool _closed = false;
  bool get _alive => mounted && !_closed;

  @override
  void dispose() {
    _closed = true;
    if (_listening) VoiceInput.instance.stop();
    super.dispose();
  }

  Future<void> _go() async {
    if (_listening) await _stopListening();
    if (!mounted) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    final session = context.session;
    final text = _text.text.trim();
    if (_keyText != text) {
      _key = const Uuid().v4();
      _keyText = text;
    }
    try {
      final draft = await session.api.parseText(text, idempotencyKey: _key);
      _keyText = null; // done: the next request is a new one
      widget.onDraft(draft);
      await session.refreshMembership();
    } catch (e) {
      if (mounted && !await handleAiLimit(context, e) && mounted) setState(() => _error = aiError(session, e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _startListening() async {
    final session = context.session;
    FocusScope.of(context).unfocus(); // hide the keyboard while speaking
    setState(() {
      _listening = true;
      _error = null;
      _before = _text.text.trim();
    });
    await VoiceInput.instance.start(
      language: session.language,
      onWords: (words, _) {
        if (!_alive) return;
        final text = [_before, words.trim()].where((p) => p.isNotEmpty).join(_before.endsWith(',') || _before.endsWith('.') ? ' ' : ', ');
        setState(
          () => _text.value = TextEditingValue(
            text: text,
            selection: TextSelection.collapsed(offset: text.length),
          ),
        );
      },
      onDone: () {
        if (_alive) setState(() => _listening = false);
      },
      onProblem: (p) {
        if (!_alive) return;
        setState(() {
          _listening = false;
          _error = session.t(switch (p) {
            VoiceProblem.notAllowed => 'voiceNotAllowed',
            VoiceProblem.noSpeech => 'voiceNoSpeech',
            _ => 'voiceUnavailable',
          });
        });
      },
    );
  }

  Future<void> _stopListening() async {
    await VoiceInput.instance.stop();
    if (_alive) setState(() => _listening = false);
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    if (!context.watch<Session>().aiAvailable) return AiLockedCardPage(alternative: context.t('aiLockedSearch'));
    return _AiGate(
      child: AppPage(
        children: [
          Muted(context.t('describeHelp')),
          const AiUsageIndicator(),
          if (_listening)
            FilledButton.icon(
              style: FilledButton.styleFrom(backgroundColor: scheme.error, foregroundColor: scheme.onError, minimumSize: const Size.fromHeight(56)),
              onPressed: _stopListening,
              icon: const Icon(Icons.stop),
              label: Text(context.t('voiceStop')),
            )
          else
            FilledButton.tonalIcon(
              style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(56)),
              onPressed: _busy ? null : _startListening,
              icon: const Icon(Icons.mic),
              label: Text(context.t('voiceSpeak')),
            ),
          if (_listening)
            Semantics(
              liveRegion: true,
              child: Row(
                children: [
                  Icon(Icons.graphic_eq, color: scheme.error),
                  const SizedBox(width: 8),
                  Expanded(child: Text(context.t('voiceListening'))),
                ],
              ),
            ),
          TextField(
            controller: _text,
            minLines: 3,
            maxLines: 6,
            maxLength: 1000,
            readOnly: _listening,
            onChanged: (_) => setState(() {}),
            decoration: InputDecoration(hintText: context.t('describeHint')),
          ),
          ErrorLine(_error),
          FilledButton.icon(
            onPressed: _busy || _text.text.trim().length < 2 ? null : _go,
            icon: _busy ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.auto_awesome),
            label: Text(context.t(_busy ? 'analyzing' : 'understand')),
          ),
          Muted(context.t('voicePrivacy')),
        ],
      ),
    );
  }
}

// ------------------------------------------------------------------- Photo

class _PhotoPanel extends StatefulWidget {
  const _PhotoPanel({required this.onDraft});
  final ValueChanged<MealDraft> onDraft;
  @override
  State<_PhotoPanel> createState() => _PhotoPanelState();
}

class _PhotoPanelState extends State<_PhotoPanel> {
  bool _busy = false;
  String? _error;

  Future<void> _pick(ImageSource source) async {
    // Downscale on the device: smaller upload, and enough detail for recognition.
    final file = await ImagePicker().pickImage(source: source, maxWidth: 1600, maxHeight: 1600, imageQuality: 85);
    if (file == null || !mounted) return;
    final session = context.session;
    final api = session.api;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      // A new key per photo picked; the server never charges twice for one key.
      widget.onDraft(await api.analyzePhoto(await file.readAsBytes(), file.name, idempotencyKey: const Uuid().v4()));
      await session.refreshMembership();
    } catch (e) {
      if (mounted) setState(() => _busy = false);
      if (mounted && !await handleAiLimit(context, e) && mounted) setState(() => _error = aiError(session, e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => !context.watch<Session>().aiAvailable
      ? AiLockedCardPage(alternative: context.t('aiLockedSearch'))
      : _AiGate(
    child: AppPage(
      children: [
        Muted(context.t('photoHelp')),
        Badge2(context.t('photoDisclaimer'), accent: true),
        const AiUsageIndicator(),
        if (_busy) ...[const LinearProgressIndicator(), Muted(context.t('analyzing'))],
        ErrorLine(_error),
        FilledButton.icon(onPressed: _busy ? null : () => _pick(ImageSource.camera), icon: const Icon(Icons.photo_camera), label: Text(context.t('takePhoto'))),
        OutlinedButton.icon(
          onPressed: _busy ? null : () => _pick(ImageSource.gallery),
          icon: const Icon(Icons.photo_library_outlined),
          label: Text(context.t('choosePhoto')),
        ),
      ],
    ),
  );
}

// ------------------------------------------------------------------- Confirm

/// Shows every item with its portion and database nutrition. The user can edit, swap or delete items,
/// then saves once. A per-screen idempotency key means double taps or retries can't duplicate the meal.
class ConfirmMealScreen extends StatefulWidget {
  const ConfirmMealScreen({super.key, required this.mealType, required this.date, required this.initial, this.draft});
  final String mealType;
  final String date;
  final List<DraftEntry> initial;
  final MealDraft? draft;
  @override
  State<ConfirmMealScreen> createState() => _ConfirmMealScreenState();
}

class _ConfirmMealScreenState extends State<ConfirmMealScreen> {
  late final List<DraftEntry> _items = [...widget.initial];
  late String _mealType = widget.mealType;
  final String _idempotencyKey = const Uuid().v4();
  bool _saving = false;
  String? _error;

  Totals get _totals => _items.map((i) => i.totals ?? Totals.zero).fold(Totals.zero, (a, b) => a + b);

  Future<void> _save() async {
    if (_saving) return; // a second tap before the button disables must not save or pop twice
    final ready = _items.where((i) => i.ready).toList();
    if (ready.isEmpty || ready.length != _items.length) return setState(() => _error = context.session.t('nothingToSave'));
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      final session = context.session;
      final messenger = ScaffoldMessenger.of(context);
      final response = await context.api.saveMeal({
        'date': widget.date,
        'mealType': _mealType,
        'idempotencyKey': _idempotencyKey,
        if (widget.draft?.photoId != null) 'photoId': widget.draft!.photoId,
        'items': [for (final i in ready) i.toRequest()],
      });
      // "Added to Breakfast: banana · 107 kcal · Undo", on the screen the person returns to.
      final names = [for (final i in ready) i.food?.displayName ?? i.detectedName];
      final what = names.length == 1 ? names.single : session.t('moreFoods', {'first': names.first, 'n': names.length - 1});
      final added = [for (final id in response['addedItemIds'] as List? ?? const []) '$id'];
      showAddedBar(messenger, session, _mealType, '$what · ${_totals.calories.round()} kcal', added, () => dataVersion.value++);
      if (!mounted) return;
      if (ModalRoute.of(context)?.isCurrent ?? false) Navigator.of(context).pop(true);
    } catch (_) {
      // Safe to retry: the same idempotency key is reused, so a save that did reach the server is not repeated.
      setState(() => _error = context.session.t('networkError'));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _chooseFood(DraftEntry item) async {
    final food = await showModalBottomSheet<Food>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => FractionallySizedBox(
        heightFactor: 0.9,
        child: Column(
          children: [
            if (item.candidates.isNotEmpty)
              SizedBox(
                height: 64,
                child: ListView(
                  scrollDirection: Axis.horizontal,
                  padding: const EdgeInsets.all(12),
                  children: [
                    for (final c in item.candidates)
                      Padding(
                        padding: const EdgeInsets.only(right: 8),
                        child: ActionChip(
                          label: Text(c.displayName, overflow: TextOverflow.ellipsis),
                          onPressed: () async {
                            final full = await context.api.food(c.id);
                            if (ctx.mounted) Navigator.of(ctx).pop(full);
                          },
                        ),
                      ),
                  ],
                ),
              ),
            Expanded(
              child: FoodSearchPanel(initialQuery: item.detectedName, onPick: (f) => Navigator.of(ctx).pop(f)),
            ),
          ],
        ),
      ),
    );
    if (food == null) return;
    setState(() {
      item.food = food;
      item.isEstimate = item.isEstimate && item.unit != 'Portion';
      if (item.unit == 'Portion') {
        item.portionId = food.defaultPortion?.id;
      } else if ((item.unit == 'Gram') == food.isLiquid) {
        item.unit = food.isLiquid ? 'Millilitre' : 'Gram';
      }
    });
  }

  Future<void> _addAnother() async {
    final food = await showModalBottomSheet<Food>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => FractionallySizedBox(heightFactor: 0.9, child: FoodSearchPanel(onPick: (f) => Navigator.of(ctx).pop(f))),
    );
    if (food != null) setState(() => _items.add(draftForFood(food)));
  }

  @override
  Widget build(BuildContext context) {
    final totals = _totals;
    final theme = Theme.of(context);
    final beginner = context.session.level == ExperienceLevel.beginner;
    final nutrients = Muted(
      '${context.t('protein')} ${fmtNum(totals.protein, 1)} g · ${context.t('carbohydrate')} ${fmtNum(totals.carbohydrate, 1)} g · '
      '${context.t('fat')} ${fmtNum(totals.fat, 1)} g · ${context.t('fibre')} ${fmtNum(totals.fibre, 1)} g',
    );
    return Scaffold(
      appBar: AppBar(title: Text(context.t('reviewMeal'))),
      body: AppPage(
        children: [
          Choice<String>(
            label: context.t('whichMeal'),
            options: {
              for (final m in const ['Breakfast', 'Lunch', 'Dinner', 'Snack']) m: context.t('Meal_$m'),
            },
            value: _mealType,
            onChanged: (v) => setState(() => _mealType = v),
          ),
          for (final n in widget.draft?.notices ?? const <String>[]) Muted('ⓘ $n'),
          for (final u in widget.draft?.unrecognised ?? const <String>[]) Muted(context.t('notUnderstood', {'text': u}), color: theme.colorScheme.error),
          for (final item in _items)
            _DraftItemCard(
              key: ObjectKey(item),
              item: item,
              simple: beginner,
              source: widget.draft?.source,
              onChanged: () => setState(() {}),
              onChooseFood: () => _chooseFood(item),
              onDelete: () => setState(() => _items.remove(item)),
            ),
          OutlinedButton.icon(onPressed: _addAnother, icon: const Icon(Icons.add), label: Text(context.t('addAnother'))),
          Section(
            soft: true,
            children: [
              Label(context.t('estimatedTotals')),
              Text('${totals.calories.round()} kcal', style: theme.textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w700)),
              if (beginner) Folded(label: context.t('nutrients'), child: nutrients) else nutrients,
              if (_items.any((i) => i.isEstimate)) Muted(context.t('photoDisclaimer')),
            ],
          ),
          ErrorLine(_error),
          FilledButton(
            onPressed: _saving || _items.isEmpty || _items.any((i) => !i.ready) ? null : _save,
            child: _saving ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2)) : Text(context.t('saveMeal')),
          ),
          Muted(context.t('dataSource')),
        ],
      ),
    );
  }
}

class _DraftItemCard extends StatefulWidget {
  const _DraftItemCard({
    super.key,
    required this.item,
    required this.onChanged,
    required this.onChooseFood,
    required this.onDelete,
    this.source,
    this.simple = false,
  });
  final DraftEntry item;

  /// Beginners see calories per food; the nutrient line is on the totals card, folded.
  final bool simple;
  final String? source;
  final VoidCallback onChanged, onChooseFood, onDelete;
  @override
  State<_DraftItemCard> createState() => _DraftItemCardState();
}

class _DraftItemCardState extends State<_DraftItemCard> {
  late final _qty = TextEditingController(text: fmtAmount(widget.item.quantity));

  String _fmt(double v) => v == v.roundToDouble() ? v.toInt().toString() : v.toStringAsFixed(1);

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    final food = item.food;
    final theme = Theme.of(context);
    final totals = item.totals;
    final units = <String, String>{
      if (food == null || !food.isLiquid) 'Gram': context.t('unitGram'),
      if (food == null || food.isLiquid) 'Millilitre': context.t('unitMillilitre'),
    };
    final mismatch = food != null && !units.containsKey(item.unit) && item.unit != 'Portion';

    return Section(
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(food?.displayName ?? item.detectedName, style: theme.textTheme.titleMedium),
                  if (widget.source != null && food != null && food.name != item.detectedName)
                    Muted(context.t(widget.source == 'Photo' ? 'aiSaw' : 'youSaid', {'name': item.detectedName})),
                  const SizedBox(height: 4),
                  Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      if (food != null && !food.isVerified) SourceBadge(food: food),
                      if (item.isEstimate) Badge2(context.t('estimatedPortion'), accent: true),
                      if (item.separateDish) Badge2(context.t('separateDish'), accent: true),
                      if (item.isEstimate && item.confidence != null) Badge2(context.t('confidence_${item.confidence}'), accent: true),
                    ],
                  ),
                ],
              ),
            ),
            IconButton(tooltip: context.t('remove'), icon: const Icon(Icons.delete_outline), onPressed: widget.onDelete),
          ],
        ),
        if (food == null) ...[
          Muted(context.t('chooseFood'), color: theme.colorScheme.error),
          FilledButton.tonal(onPressed: widget.onChooseFood, child: Text(context.t('chooseFood'))),
        ] else ...[
          AmountStepper(
            controller: _qty,
            step: item.unit == 'Portion' ? 0.5 : 10,
            label: context.t('amount'),
            onChanged: (v) {
              item.quantity = v;
              item.isEstimate = false; // the user corrected the portion
              widget.onChanged();
            },
          ),
          // One list: grams (or ml), then the food's portions and kitchen measures, e.g. "concha (≈100 g)".
          DropdownButton<String>(
            isExpanded: true,
            value: item.unit == 'Portion' ? (item.portion == null ? null : 'P:${item.portion!.id}') : (units.containsKey(item.unit) ? item.unit : null),
            hint: Text(context.t('choosePortion')),
            items: [
              for (final e in units.entries) DropdownMenuItem(value: e.key, child: Text(e.value)),
              for (final p in food.portions)
                DropdownMenuItem(value: 'P:${p.id}', child: Text('${p.description} (${p.isEstimate ? '≈' : ''}${_fmt(p.amount)} ${food.baseSymbol})')),
            ],
            onChanged: (v) {
              if (v == null) return;
              final before = item.baseAmount;
              if (v.startsWith('P:')) {
                if (item.unit != 'Portion') item.quantity = 1;
                item.unit = 'Portion';
                item.portionId = v.substring(2);
              } else {
                // From a measure back to grams: keep the same amount of food.
                if (item.unit == 'Portion' && before != null) item.quantity = before.roundToDouble();
                item.unit = v;
              }
              item.isEstimate = false;
              _qty.text = fmtAmount(item.quantity);
              widget.onChanged();
            },
          ),
          if (mismatch) Muted(context.t('unitMismatch', {'unit': food.baseSymbol}), color: theme.colorScheme.error),
          if (item.unit == 'Portion' && item.portion == null) Muted(context.t('choosePortion'), color: theme.colorScheme.error),
          if (item.isEstimate && item.quantityMin != null && item.quantityMax != null)
            Muted(context.t('likelyRange', {'min': _fmt(item.quantityMin!), 'max': _fmt(item.quantityMax!), 'unit': food.baseSymbol})),
          if (totals != null && widget.simple)
            Text('${totals.calories.round()} kcal', style: theme.textTheme.titleMedium)
          else if (totals != null)
            Text(
              '${totals.calories.round()} kcal · ${context.t('protein')} ${fmtNum(totals.protein, 1)} g · ${context.t('carbohydrate')} ${fmtNum(totals.carbohydrate, 1)} g · '
              '${context.t('fat')} ${fmtNum(totals.fat, 1)} g · ${context.t('fibre')} ${fmtNum(totals.fibre, 1)} g',
              style: theme.textTheme.bodySmall,
            ),
          TextButton.icon(onPressed: widget.onChooseFood, icon: const Icon(Icons.swap_horiz), label: Text(context.t('changeFood'))),
        ],
      ],
    );
  }
}

// ------------------------------------------------------------------- Custom food

class CreateFoodScreen extends StatefulWidget {
  const CreateFoodScreen({super.key});
  @override
  State<CreateFoodScreen> createState() => _CreateFoodScreenState();
}

class _CreateFoodScreenState extends State<CreateFoodScreen> {
  final _c = {
    for (final k in ['name', 'brand', 'kcal', 'protein', 'carbs', 'fat', 'fibre', 'serving', 'servingName']) k: TextEditingController(),
  };
  String _baseUnit = 'Gram';
  String? _error;

  Future<void> _save() async {
    double n(String k) => parseNum(_c[k]!.text) ?? 0;
    try {
      final food = await context.api.createFood({
        'name': _c['name']!.text.trim(),
        if (_c['brand']!.text.trim().isNotEmpty) 'brand': _c['brand']!.text.trim(),
        'energyKcalPer100g': n('kcal'),
        'proteinPer100g': n('protein'),
        'carbohydratePer100g': n('carbs'),
        'fatPer100g': n('fat'),
        'fibrePer100g': n('fibre'),
        'baseUnit': _baseUnit,
        'servingSize': ?parseNum(_c['serving']!.text),
        if (_c['servingName']!.text.trim().isNotEmpty) 'servingDescription': _c['servingName']!.text.trim(),
      });
      if (mounted) Navigator.of(context).pop(food);
    } catch (_) {
      setState(() => _error = context.session.t('genericError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final unit = _baseUnit == 'Gram' ? 'g' : 'ml';
    TextField f(String key, String label, {bool number = true}) => TextField(
      controller: _c[key],
      keyboardType: number ? const TextInputType.numberWithOptions(decimal: true) : TextInputType.text,
      decoration: InputDecoration(labelText: label),
      onChanged: (_) => setState(() {}),
    );
    return Scaffold(
      appBar: AppBar(title: Text(context.t('createFood'))),
      body: AppPage(
        children: [
          Muted(context.t('userEnteredNote')),
          Section(
            children: [
              f('name', context.t('foodName'), number: false),
              f('brand', context.t('brand'), number: false),
              Choice<String>(
                label: context.t('measuredIn'),
                options: const {'Gram': 'g', 'Millilitre': 'ml'},
                value: _baseUnit,
                onChanged: (v) => setState(() => _baseUnit = v),
              ),
              f('kcal', 'kcal / 100 $unit'),
              f('protein', '${context.t('protein')} g / 100 $unit'),
              f('carbs', '${context.t('carbohydrate')} g / 100 $unit'),
              f('fat', '${context.t('fat')} g / 100 $unit'),
              f('fibre', '${context.t('fibre')} g / 100 $unit'),
              f('serving', '${context.t('servingSize')} ($unit)'),
              f('servingName', context.t('servingName'), number: false),
            ],
          ),
          ErrorLine(_error),
          FilledButton(onPressed: _c['name']!.text.trim().isEmpty || _c['kcal']!.text.isEmpty ? null : _save, child: Text(context.t('saveFood'))),
        ],
      ),
    );
  }
}
