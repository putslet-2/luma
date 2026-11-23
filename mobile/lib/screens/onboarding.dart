import 'dart:async';

import 'package:flutter/material.dart';

import '../api/api.dart';
import '../api/models.dart';
import '../logic/birth_date.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'paywall.dart';

const safetyFlags = [
  'Pregnant',
  'Breastfeeding',
  'EatingDisorderHistory',
  'DiabetesOnGlucoseLoweringMedication',
  'ChronicKidneyDisease',
  'RecentBariatricSurgery',
  'OtherConditionRequiringIndividualCare',
];
const activityLevels = ['Sedentary', 'LightlyActive', 'ModeratelyActive', 'VeryActive', 'ExtraActive'];
const goals = ['LoseWeight', 'BodyRecomposition', 'MaintainWeight', 'GainWeight', 'ImproveEatingHabits'];
const macroPreferences = ['Balanced', 'HigherProtein', 'LowerCarbohydrate', 'HigherCarbohydrate'];

/// Balanced is free; the other macro styles are Premium (the server checks this too).
bool isPremiumMacro(String m) => m != 'Balanced';
const dietaryPatterns = ['Omnivore', 'Pescatarian', 'Vegetarian', 'Vegan'];
const exerciseTypes = ['None', 'Endurance', 'Strength', 'Mixed'];

class OnboardingScreen extends StatefulWidget {
  const OnboardingScreen({super.key});
  @override
  State<OnboardingScreen> createState() => _OnboardingScreenState();
}

class _OnboardingScreenState extends State<OnboardingScreen> {
  Target? _target;

  @override
  Widget build(BuildContext context) => Scaffold(
    body: _target == null
        ? AppPage(
            children: [ProfileForm(initial: context.session.draftProfile, stepped: true, onSaved: (t) => setState(() => _target = t))],
          )
        : AppPage(
            key: const ValueKey('plan'), // new scroll position: the plan must open at the top, not where step 5 was scrolled
            title: context.t('planTitle'),
            children: [
              PlanSummary(target: _target!),
              FilledButton(onPressed: context.session.refresh, child: Text(context.t('continueToApp'))),
            ],
          ),
  );
}

/// The first thing a new person sees after onboarding: one number in plain words, three habits, and the working-out
/// folded away. When there is no number (missing data or a safety referral) it shows the server's explanation instead.
class PlanSummary extends StatelessWidget {
  const PlanSummary({super.key, required this.target});
  final Target target;

  @override
  Widget build(BuildContext context) {
    final t = target;
    if (!t.approved) return TargetSummary(target: t, initiallyOpen: true);
    final theme = Theme.of(context);
    Widget habit(IconData icon, String text) => Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ExcludeSemantics(child: Icon(icon, color: theme.colorScheme.primary)),
        const SizedBox(width: LumaSpace.m),
        Expanded(child: Text(text, style: theme.textTheme.bodyLarge)),
      ],
    );
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: gap([
        Section(
          soft: true,
          children: [
            Text(
              context.t('planCalories', {'kcal': t.dailyCalories!}),
              style: theme.textTheme.headlineSmall?.copyWith(fontWeight: FontWeight.w700, color: theme.colorScheme.onSurface),
            ),
            Text(context.t('planCaloriesWhy'), style: theme.textTheme.bodyLarge),
            if (t.minCalories != null && t.maxCalories != null) Muted(context.t('planRange', {'min': t.minCalories!, 'max': t.maxCalories!})),
          ],
        ),
        Section(
          children: [
            Text(context.t('planHabitsTitle'), style: theme.textTheme.titleMedium),
            habit(Icons.restaurant_outlined, context.t('planHabit1')),
            habit(Icons.back_hand_outlined, context.t('planHabit2')),
            habit(Icons.monitor_weight_outlined, context.t('planHabit3')),
          ],
        ),
        Folded(label: context.t('planHowWorkedOut'), child: TargetSummary(target: t, initiallyOpen: true)),
      ]),
    );
  }
}

class EditProfileScreen extends StatefulWidget {
  const EditProfileScreen({super.key});
  @override
  State<EditProfileScreen> createState() => _EditProfileScreenState();
}

class _EditProfileScreenState extends State<EditProfileScreen> {
  Map<String, dynamic>? _profile;
  Target? _target;

  @override
  void initState() {
    super.initState();
    context.api.profile().then((p) => setState(() => _profile = p));
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(context.t('editProfile'))),
    body: _profile == null
        ? const Center(child: CircularProgressIndicator())
        : AppPage(
            children: [
              if (_target != null) TargetSummary(target: _target!, initiallyOpen: true),
              ProfileForm(initial: _profile, onSaved: (t) => setState(() => _target = t)),
            ],
          ),
  );
}

class ProfileForm extends StatefulWidget {
  const ProfileForm({super.key, this.initial, required this.onSaved, this.stepped = false});
  final Map<String, dynamic>? initial;
  final ValueChanged<Target> onSaved;

  /// Onboarding: one short step at a time with a progress bar. Each step is saved to the server as a draft, so
  /// nothing is lost if the app closes, and Back (including the phone's back button) keeps every answer.
  final bool stepped;
  @override
  State<ProfileForm> createState() => _ProfileFormState();
}

class _ProfileFormState extends State<ProfileForm> {
  late String _system;
  late final TextEditingController _firstName, _dob, _heightCm, _feet, _inches, _weight, _targetWeight, _referenceWeight, _sessions, _allergies, _prefs;
  String _calcProfile = 'None';
  String? _activity, _goal;
  String _macro = 'Balanced', _diet = 'Omnivore', _exercise = 'None';
  String _savedMacro = 'Balanced';
  ExperienceLevel _level = ExperienceLevel.intermediate;
  final Set<String> _flags = {};
  bool _noneApply = false, _saving = false, _more = false;
  String? _error, _dobError, _heightError, _weightError, _activityError, _goalError;
  int _step = 0;
  Future<void> _draft = Future.value();

  /// Healthy weight range for the entered age and height, from the server, to guide the goal weight.
  Map<String, dynamic>? _range;
  String? _rangeKey;
  Timer? _rangeTimer;

  static const _steps = ['about', 'body', 'activity', 'food', 'safety'];

  String _s(Object? v) => v == null ? '' : '$v';

  @override
  void initState() {
    super.initState();
    final p = widget.initial ?? const {};
    _system = p['measurementSystem'] as String? ?? 'Metric';
    final metric = _system == 'Metric';
    _firstName = TextEditingController(text: _s(p['firstName']));
    _level = widget.initial == null ? ExperienceLevel.beginner : ExperienceLevel.parse(p['experienceLevel']);
    _dob = TextEditingController(text: showBirthDate(p['dateOfBirth'] as String?));
    _heightCm = TextEditingController(text: _s(p['heightCm']));
    _feet = TextEditingController(text: _s(p['heightFeet']));
    _inches = TextEditingController(text: _s(p['heightInches']));
    _weight = TextEditingController(text: _s(metric ? p['currentWeightKg'] : p['currentWeightLb']));
    _targetWeight = TextEditingController(text: _s(metric ? p['targetWeightKg'] : p['targetWeightLb']));
    _referenceWeight = TextEditingController(text: _s(metric ? p['referenceWeightKg'] : p['referenceWeightLb']));
    _exercise = p['exerciseType'] as String? ?? 'None';
    _sessions = TextEditingController(text: _s(p['exerciseSessionsPerWeek']));
    _allergies = TextEditingController(text: (p['allergies'] as List? ?? const []).join(', '));
    _prefs = TextEditingController(text: (p['dietaryPreferences'] as List? ?? const []).join(', '));
    _calcProfile = p['physiologicalCalculationProfile'] as String? ?? 'None';
    _activity = p['activityLevel'] as String?;
    _goal = p['primaryGoal'] as String?;
    _macro = p['macroPreference'] as String? ?? 'Balanced';
    _savedMacro = _macro;
    _diet = p['dietaryPattern'] as String? ?? 'Omnivore';
    _flags.addAll([for (final f in (p['safetyFlags'] as List? ?? const [])) f as String]);
    _noneApply = p['safetyQuestionnaireCompleted'] == true && _flags.isEmpty;
    if (widget.stepped && widget.initial != null) _step = _resumeStep();
    _more = !widget.stepped || _macro != 'Balanced' || _referenceWeight.text.isNotEmpty;
    if (!widget.stepped || _steps[_step] == 'activity') WidgetsBinding.instance.addPostFrameCallback((_) => _loadRange());
  }

  @override
  void dispose() {
    _rangeTimer?.cancel();
    super.dispose();
  }

  /// Asks the server for the healthy range once date of birth and height are known (again only when they change).
  /// Guidance only: a failure just leaves the hint out.
  void _loadRange({bool soon = false}) {
    _rangeTimer?.cancel();
    if (soon) {
      _rangeTimer = Timer(const Duration(milliseconds: 600), _loadRange);
      return;
    }
    final dob = parseBirthDate(_dob.text.trim());
    final metric = _system == 'Metric';
    final body = <String, dynamic>{
      if (dob != null) 'dateOfBirth': isoDate(dob),
      if (metric) 'heightCm': parseNum(_heightCm.text) else ...{'heightFeet': parseNum(_feet.text), 'heightInches': parseNum(_inches.text) ?? 0},
    };
    final key = body.entries.map((e) => '${e.key}=${e.value}').join('&');
    if (dob == null || (metric ? body['heightCm'] : body['heightFeet']) == null) {
      if (_range != null && mounted) setState(() => _range = null);
      _rangeKey = null;
      return;
    }
    if (key == _rangeKey) return;
    _rangeKey = key;
    context.api.healthyWeightRange(body).then((r) {
      if (mounted && _rangeKey == key) setState(() => _range = r?['minimumKg'] is num ? r : null);
    }, onError: (_) {});
  }

  /// Where a returning person picks up: the first step with a required answer missing, else the food step.
  int _resumeStep() {
    final p = widget.initial!;
    final hasHeight = p['heightCm'] != null || p['heightFeet'] != null;
    final hasWeight = p['currentWeightKg'] != null || p['currentWeightLb'] != null;
    if (p['dateOfBirth'] == null || !hasHeight || !hasWeight) return p['firstName'] == null && !hasHeight && !hasWeight ? 0 : 1;
    if (_activity == null || _goal == null) return 2;
    return 3;
  }

  /// Checks the current step's required answers and points at each one that is missing.
  bool _stepIsValid() {
    final t = context.session.t;
    switch (_steps[_step]) {
      case 'body':
        final dobText = _dob.text.trim();
        final metric = _system == 'Metric';
        final height = metric ? parseNum(_heightCm.text) : parseNum(_feet.text);
        setState(() {
          _dobError = dobText.isEmpty ? t('neededForPlan') : parseBirthDate(dobText) == null ? t('dateOfBirthInvalid') : null;
          _heightError = height == null || height <= 0 ? t('neededForPlan') : null;
          _weightError = (parseNum(_weight.text) ?? 0) <= 0 ? t('neededForPlan') : null;
        });
        return _dobError == null && _heightError == null && _weightError == null;
      case 'activity':
        setState(() {
          _activityError = _activity == null ? t('pickOne') : null;
          _goalError = _goal == null ? t('pickOne') : null;
        });
        return _activityError == null && _goalError == null;
      case 'safety':
        if (!_noneApply && _flags.isEmpty) {
          setState(() => _error = t('answerSafety'));
          return false;
        }
    }
    return true;
  }

  void _goTo(int step) {
    setState(() {
      _step = step;
      _error = null;
    });
    if (_steps[step] == 'activity') _loadRange();
    final scroll = Scrollable.maybeOf(context)?.position;
    if (scroll != null && scroll.pixels > 0) {
      MediaQuery.of(context).disableAnimations
          ? scroll.jumpTo(0)
          : scroll.animateTo(0, duration: const Duration(milliseconds: 250), curve: Curves.easeOut);
    }
  }

  void _next() {
    if (!_stepIsValid()) return;
    if (_step == _steps.length - 1) {
      _save();
      return;
    }
    // Autosave: the answers so far go to the server as a draft. A failed draft doesn't stop the person; the answers
    // are still here and the final save reports any problem.
    final payload = _payload(finished: false);
    final api = context.api;
    _draft = _draft.then((_) => api.saveProfile(payload)).then((_) {}, onError: (_) {});
    _goTo(_step + 1);
  }

  List<String> _list(String s) => [
    for (final x in s.split(','))
      if (x.trim().isNotEmpty) x.trim(),
  ];

  Future<void> _pickDob() async {
    final now = DateTime.now();
    final picked = await showDatePicker(
      context: context,
      initialDate: parseBirthDate(_dob.text) ?? DateTime(now.year - 30, 1, 1),
      firstDate: DateTime(1900),
      lastDate: now.subtract(const Duration(days: 1)),
      initialDatePickerMode: DatePickerMode.year,
    );
    if (picked != null) {
      setState(() {
        _dob.text = showBirthDate(isoDate(picked));
        _dobError = null;
      });
    }
  }

  Future<void> _save() async {
    final t = context.session.t;
    // A typed date that can't be read is said out loud, never silently dropped (it used to vanish and come back as "missing").
    final dobText = _dob.text.trim();
    final dob = dobText.isEmpty ? null : parseBirthDate(dobText);
    if (dobText.isNotEmpty && dob == null) {
      return setState(() => _error = _dobError = t('dateOfBirthInvalid'));
    }
    setState(() => _dobError = null);
    if (!_noneApply && _flags.isEmpty) return setState(() => _error = t('answerSafety'));
    setState(() {
      _saving = true;
      _error = null;
    });
    final api = context.api;
    try {
      await _draft;
      final target = await api.saveProfile(_payload(finished: true));
      widget.onSaved(target);
    } on ApiException catch (e) {
      setState(() => _error = t(e.code == 'premium_required' ? 'macroPremiumOnly' : e.code == Api.networkError ? 'networkError' : 'genericError'));
    } catch (_) {
      setState(() => _error = t('genericError'));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Map<String, dynamic> _payload({required bool finished}) {
    final dobText = _dob.text.trim();
    final dob = dobText.isEmpty ? null : parseBirthDate(dobText);
    final measurements = _system == 'Metric'
        ? {
            'system': 'Metric',
            'heightCm': parseNum(_heightCm.text),
            'weightKg': parseNum(_weight.text),
            'targetWeightKg': parseNum(_targetWeight.text),
            'referenceWeightKg': parseNum(_referenceWeight.text),
          }
        : {
            'system': 'Imperial',
            'heightFeet': parseNum(_feet.text),
            'heightInches': parseNum(_inches.text),
            'weightLb': parseNum(_weight.text),
            'targetWeightLb': parseNum(_targetWeight.text),
            'referenceWeightLb': parseNum(_referenceWeight.text),
          };
    final exercising = _exercise != 'None';
    return {
        'firstName': _firstName.text.trim(), // empty removes it
        'experienceLevel': _level.api,
        'dateOfBirth': dob == null ? null : isoDate(dob),
        'measurements': measurements..removeWhere((_, v) => v == null),
        'physiologicalCalculationProfile': _calcProfile == 'None' ? null : _calcProfile,
        'activityLevel': _activity,
        'primaryGoal': _goal,
        'macroPreference': _macro,
        'exerciseType': exercising ? _exercise : null,
        'exerciseSessionsPerWeek': exercising ? parseNum(_sessions.text)?.round() : null,
        'dietaryPattern': _diet,
        'dietaryPreferences': _list(_prefs.text),
        'allergies': _list(_allergies.text),
        'safetyQuestionnaireCompleted': finished,
        'safetyFlags': _noneApply ? <String>[] : _flags.toList(),
      };
  }

  @override
  Widget build(BuildContext context) {
    final sections = <String, List<Widget> Function()>{
      'about': _aboutSection,
      'body': _bodySection,
      'activity': _activitySection,
      'food': _foodSection,
      'safety': _safetySection,
    };
    if (!widget.stepped) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: gap([
          for (final s in _steps) Section(children: sections[s]!()),
          ErrorLine(_error),
          FilledButton(onPressed: _saving ? null : _save, child: Text(context.t(_saving ? 'saving' : 'saveProfile'))),
        ]),
      );
    }

    final theme = Theme.of(context);
    final key = _steps[_step];
    final last = _step == _steps.length - 1;
    final stepLabel = context.t('stepOf', {'n': _step + 1, 'total': _steps.length});
    return PopScope(
      // The phone's back button goes to the previous step instead of leaving onboarding.
      canPop: _step == 0,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) _goTo(_step - 1);
      },
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Semantics(
            label: '$stepLabel. ${context.t('step_$key')}',
            excludeSemantics: true,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(stepLabel, style: theme.textTheme.labelLarge?.copyWith(color: theme.colorScheme.onSurfaceVariant)),
                const SizedBox(height: LumaSpace.s),
                ClipRRect(
                  borderRadius: BorderRadius.circular(LumaRadius.s),
                  child: TweenAnimationBuilder<double>(
                    tween: Tween(end: (_step + 1) / _steps.length),
                    duration: MediaQuery.of(context).disableAnimations ? Duration.zero : const Duration(milliseconds: 300),
                    builder: (_, v, _) => LinearProgressIndicator(value: v, minHeight: 6),
                  ),
                ),
                const SizedBox(height: LumaSpace.l),
                Text(context.t('step_$key'), style: theme.textTheme.headlineMedium?.copyWith(fontWeight: FontWeight.w700)),
              ],
            ),
          ),
          const SizedBox(height: LumaSpace.s),
          Muted(context.t('step_${key}_why')),
          const SizedBox(height: LumaSpace.l),
          AnimatedSwitcher(
            duration: MediaQuery.of(context).disableAnimations ? Duration.zero : const Duration(milliseconds: 200),
            child: Section(key: ValueKey(key), children: sections[key]!()),
          ),
          const SizedBox(height: LumaSpace.m),
          ErrorLine(_error),
          const SizedBox(height: LumaSpace.m),
          Row(
            children: [
              if (_step > 0) ...[
                Expanded(child: OutlinedButton(onPressed: _saving ? null : () => _goTo(_step - 1), child: Text(context.t('back')))),
                const SizedBox(width: LumaSpace.m),
              ],
              Expanded(
                flex: 2,
                child: FilledButton(
                  onPressed: _saving ? null : _next,
                  child: Text(context.t(_saving ? 'saving' : last ? 'seeMyPlan' : 'next')),
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }

  InputDecoration _dec(String label, {String? example, String? error}) => InputDecoration(
    labelText: label,
    hintText: example == null ? null : context.t('forExample', {'v': example}),
    errorText: error,
    errorMaxLines: 3,
  );

  static const _numKeyboard = TextInputType.numberWithOptions(decimal: true);

  List<Widget> _aboutSection() => [
    TextField(
      controller: _firstName,
      maxLength: 50,
      textCapitalization: TextCapitalization.words,
      autofillHints: const [AutofillHints.givenName],
      decoration: _dec(context.t('firstName')).copyWith(helperText: context.t('firstNameHelp'), counterText: ''),
    ),
    ExperienceChoice(value: _level, onChanged: (v) => setState(() => _level = v)),
  ];

  List<Widget> _bodySection() {
    final metric = _system == 'Metric';
    return [
      Choice<String>(
        label: context.t('units'),
        options: {'Metric': context.t('metric'), 'Imperial': context.t('imperial')},
        value: _system,
        onChanged: (v) => setState(() => _system = v),
      ),
      TextField(
        controller: _dob,
        keyboardType: TextInputType.datetime,
        onChanged: (_) {
          if (_dobError != null) setState(() => _dobError = null);
          if (!widget.stepped) _loadRange(soon: true);
        },
        decoration: _dec(context.t('dateOfBirth'), error: _dobError).copyWith(
          hintText: context.t('dateFormat'),
          suffixIcon: IconButton(icon: const Icon(Icons.calendar_today_outlined), tooltip: context.t('pickDate'), onPressed: _pickDob),
        ),
      ),
      if (metric)
        TextField(
          controller: _heightCm,
          keyboardType: _numKeyboard,
          onChanged: (_) {
            if (_heightError != null) setState(() => _heightError = null);
            if (!widget.stepped) _loadRange(soon: true);
          },
          decoration: _dec('${context.t('height')} (cm)', example: '165', error: _heightError),
        )
      else
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(
              child: TextField(
                controller: _feet,
                keyboardType: _numKeyboard,
                onChanged: (_) {
                  if (_heightError != null) setState(() => _heightError = null);
                  if (!widget.stepped) _loadRange(soon: true);
                },
                decoration: _dec('${context.t('height')} (ft)', example: '5', error: _heightError),
              ),
            ),
            const SizedBox(width: 12),
            Expanded(
              child: TextField(
                controller: _inches,
                keyboardType: _numKeyboard,
                onChanged: (_) => widget.stepped ? null : _loadRange(soon: true),
                decoration: _dec('in', example: '6'),
              ),
            ),
          ],
        ),
      TextField(
        controller: _weight,
        keyboardType: _numKeyboard,
        onChanged: (_) => _weightError == null ? null : setState(() => _weightError = null),
        decoration: _dec('${context.t('currentWeight')} (${metric ? 'kg' : 'lb'})', example: metric ? '72.5' : '160', error: _weightError),
      ),
      Choice<String>(
        label: context.t('calcProfile'),
        help: context.t('calcProfileHelp'),
        options: {'Female': context.t('female'), 'Male': context.t('male'), 'None': context.t('preferNotToSay')},
        value: _calcProfile,
        onChanged: (v) => setState(() => _calcProfile = v),
      ),
    ];
  }

  List<Widget> _activitySection() {
    final metric = _system == 'Metric';
    return [
      Choice<String>(
        label: context.t('activityLevel'),
        options: {for (final a in activityLevels) a: context.t('ActivityLevel_$a')},
        value: _activity,
        onChanged: (v) => setState(() {
          _activity = v;
          _activityError = null;
        }),
      ),
      ErrorLine(_activityError),
      Choice<String>(
        label: context.t('goal'),
        options: {for (final g in goals) g: context.t('Goal_$g')},
        value: _goal,
        onChanged: (v) => setState(() {
          _goal = v;
          _goalError = null;
        }),
      ),
      ErrorLine(_goalError),
      if (_goal == 'BodyRecomposition') Muted(context.t('recompositionHelp')),
      TextField(
        controller: _targetWeight,
        keyboardType: _numKeyboard,
        onChanged: (_) => setState(() {}),
        decoration: _dec(context.t('targetWeight', {'unit': metric ? 'kg' : 'lb'}), example: metric ? '68' : '150').copyWith(
          helperText: _rangeText(metric),
          helperMaxLines: 10, // wraps fully at large text sizes
        ),
      ),
      ?_goalCheck(metric),
      Choice<String>(
        label: context.t('exerciseType'),
        help: context.t('exerciseHelp'),
        options: {for (final e in exerciseTypes) e: context.t('Exercise_$e')},
        value: _exercise,
        onChanged: (v) => setState(() => _exercise = v),
      ),
      if (_exercise != 'None')
        TextField(controller: _sessions, keyboardType: TextInputType.number, decoration: _dec(context.t('exerciseSessions'), example: '3')),
    ];
  }

  /// "For your age and height, a healthy weight is about 53–70 kg." Null until the range is known.
  String? _rangeText(bool metric) {
    final r = _range;
    if (r == null) return null;
    final unit = metric ? 'kg' : 'lb';
    final min = fmtNum((r[metric ? 'minimumKg' : 'minimumLb'] as num).toDouble());
    final max = fmtNum((r[metric ? 'maximumKg' : 'maximumLb'] as num).toDouble());
    final text = context.t('healthyRange', {'min': min, 'max': max, 'unit': unit});
    return r['olderAdult'] == true ? '$text ${context.t('healthyRangeOlder')}' : text;
  }

  /// A gentle note (never a block) when the goal is outside the healthy range for the person's age and height.
  Widget? _goalCheck(bool metric) {
    final r = _range;
    final goal = parseNum(_targetWeight.text);
    if (r == null || goal == null || goal <= 0) return null;
    final unit = metric ? 'kg' : 'lb';
    final min = (r[metric ? 'minimumKg' : 'minimumLb'] as num).toDouble();
    final max = (r[metric ? 'maximumKg' : 'maximumLb'] as num).toDouble();
    final String text;
    if (goal < min) {
      text = context.t('goalBelowRange', {'min': fmtNum(min), 'unit': unit});
    } else if (goal > max && _goal == 'GainWeight') {
      text = context.t('goalAboveRange', {'max': fmtNum(max), 'unit': unit});
    } else {
      return null;
    }
    final theme = Theme.of(context);
    return Semantics(
      liveRegion: true,
      child: Container(
        padding: const EdgeInsets.all(LumaSpace.m),
        decoration: BoxDecoration(color: theme.colorScheme.tertiaryContainer, borderRadius: BorderRadius.circular(LumaRadius.m)),
        child: Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            ExcludeSemantics(child: Icon(Icons.info_outline, color: theme.colorScheme.onTertiaryContainer)),
            const SizedBox(width: LumaSpace.s),
            Expanded(child: Text(text, style: TextStyle(color: theme.colorScheme.onTertiaryContainer))),
          ],
        ),
      ),
    );
  }

  List<Widget> _foodSection() {
    final metric = _system == 'Metric';
    final premium = context.session.isPremium; // display only; the server decides
    final advanced = [
      Choice<String>(
        label: context.t('macroStyle'),
        help: context.t('macroStyleHelp'),
        options: {
          for (final m in macroPreferences)
            m: isPremiumMacro(m) && !premium ? '${context.t('Macro_$m')} · ${context.t('premium')}' : context.t('Macro_$m'),
        },
        value: _macro,
        onChanged: (v) async {
          // A style chosen earlier stays selectable; a new Premium style opens the upgrade screen.
          if (isPremiumMacro(v) && !premium && v != _savedMacro) {
            await openPaywall(context);
            return;
          }
          setState(() => _macro = v);
        },
      ),
      if (isPremiumMacro(_macro) && !premium) Text(context.t('macroPremiumFallback'), style: Theme.of(context).textTheme.bodySmall),
      TextField(
        controller: _referenceWeight,
        keyboardType: _numKeyboard,
        decoration: _dec(context.t('referenceWeight', {'unit': metric ? 'kg' : 'lb'})).copyWith(helperText: context.t('referenceWeightHelp'), helperMaxLines: 3),
      ),
    ];
    return [
      Choice<String>(
        label: context.t('eatingStyle'),
        options: {for (final d in dietaryPatterns) d: context.t('Diet_$d')},
        value: _diet,
        onChanged: (v) => setState(() => _diet = v),
      ),
      // The "comma separated" hint lives in the helper line, which wraps, instead of the label, which was cut off.
      TextField(
        controller: _allergies,
        decoration: _dec(context.t('allergies')).copyWith(helperText: context.t('listHelp', {'v': context.t('allergyExample')}), helperMaxLines: 3),
      ),
      TextField(
        controller: _prefs,
        decoration: _dec(context.t('preferences')).copyWith(helperText: context.t('listHelp', {'v': context.t('preferenceExample')}), helperMaxLines: 3),
      ),
      if (!widget.stepped)
        ...advanced
      else ...[
        Semantics(
          expanded: _more,
          child: TextButton.icon(
            style: TextButton.styleFrom(alignment: Alignment.centerLeft),
            onPressed: () => setState(() => _more = !_more),
            icon: Icon(_more ? Icons.expand_less : Icons.expand_more),
            label: Text(context.t(_more ? 'fewerOptions' : 'moreOptionsOptional')),
          ),
        ),
        if (_more) ...advanced,
      ],
    ];
  }

  List<Widget> _safetySection() => [
    if (!widget.stepped) ...[Text(context.t('safetyTitle'), style: Theme.of(context).textTheme.titleMedium), Muted(context.t('safetyHelp'))],
    if (widget.stepped) Text(context.t('safetyHelp')),
    for (final f in safetyFlags)
      CheckboxListTile(
        dense: true,
        contentPadding: EdgeInsets.zero,
        controlAffinity: ListTileControlAffinity.leading,
        value: _flags.contains(f),
        title: Text(context.t('Flag_$f')),
        onChanged: (v) => setState(() {
          _noneApply = false;
          _error = null;
          v == true ? _flags.add(f) : _flags.remove(f);
        }),
      ),
    CheckboxListTile(
      dense: true,
      contentPadding: EdgeInsets.zero,
      controlAffinity: ListTileControlAffinity.leading,
      value: _noneApply,
      title: Text(context.t('noneApply')),
      onChanged: (v) => setState(() {
        _noneApply = v ?? false;
        _error = null;
        _flags.clear();
      }),
    ),
  ];
}

/// Shows targets (or the safety / missing-data message) exactly as the backend returned them.
class TargetSummary extends StatefulWidget {
  const TargetSummary({super.key, required this.target, this.initiallyOpen = false});
  final Target target;
  final bool initiallyOpen;
  @override
  State<TargetSummary> createState() => _TargetSummaryState();
}

class _TargetSummaryState extends State<TargetSummary> {
  late bool _open = widget.initiallyOpen;

  @override
  Widget build(BuildContext context) {
    final t = widget.target;
    final theme = Theme.of(context);
    Widget macro(String label, int? v) => SizedBox(
      width: 80,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Muted(label),
          Text('${v ?? '–'} g', style: theme.textTheme.titleMedium),
        ],
      ),
    );
    return Section(
      children: [
        if (t.approved) ...[
          Label(context.t('yourTargets')),
          Text.rich(
            TextSpan(
              children: [
                TextSpan(
                  text: '${t.dailyCalories} ',
                  style: theme.textTheme.displaySmall?.copyWith(color: theme.colorScheme.primary, fontWeight: FontWeight.w700),
                ),
                TextSpan(text: 'kcal', style: theme.textTheme.titleMedium),
              ],
            ),
          ),
          Muted('${context.t('range')}: ${t.minCalories}–${t.maxCalories} kcal · ${context.t('rangeNote')}'),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              macro(context.t('protein'), t.protein),
              macro(context.t('carbohydrate'), t.carbohydrate),
              macro(context.t('fat'), t.fat),
              macro(context.t('fibre'), t.fibre),
            ],
          ),
          if (!t.macrosPrescriptive) Muted(context.t('macrosReferenceOnly')),
          if (!t.clinicallyReviewed) Badge2(context.t('provisional'), accent: true),
          InkWell(
            onTap: () => setState(() => _open = !_open),
            child: Text(
              '${_open ? '▾' : '▸'} ${context.t('whyTheseTargets')}',
              style: TextStyle(color: theme.colorScheme.primary, fontWeight: FontWeight.w600),
            ),
          ),
        ] else
          Text(context.t(t.safetyStatus == 'ReferralRecommended' ? 'noTargetTitle' : 'needMoreInfo'), style: theme.textTheme.titleMedium),
        if (_open || !t.approved) ...[for (final e in t.explanation) Text('• $e', style: theme.textTheme.bodySmall)],
      ],
    );
  }
}

/// "How much do you know about nutrition?" Changes only how much the app explains, never the numbers.
class ExperienceChoice extends StatelessWidget {
  const ExperienceChoice({super.key, required this.value, required this.onChanged});
  final ExperienceLevel value;
  final ValueChanged<ExperienceLevel> onChanged;

  @override
  Widget build(BuildContext context) => Choice<ExperienceLevel>(
    label: context.t('experienceTitle'),
    help: context.t('experienceHelp'),
    options: {for (final l in ExperienceLevel.values) l: context.t('Level_${l.api}')},
    value: value,
    onChanged: onChanged,
  );
}
