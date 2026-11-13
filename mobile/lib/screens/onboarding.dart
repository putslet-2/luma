import 'package:flutter/material.dart';

import '../api/api.dart';
import '../api/models.dart';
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
const goals = ['LoseWeight', 'MaintainWeight', 'GainWeight', 'ImproveEatingHabits'];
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
            title: context.t('aboutYou'),
            children: [ProfileForm(onSaved: (t) => setState(() => _target = t))],
          )
        : AppPage(
            title: context.t('yourTargets'),
            children: [
              TargetSummary(target: _target!, initiallyOpen: true),
              FilledButton(onPressed: context.session.refresh, child: Text(context.t('continueToApp'))),
            ],
          ),
  );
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
  const ProfileForm({super.key, this.initial, required this.onSaved});
  final Map<String, dynamic>? initial;
  final ValueChanged<Target> onSaved;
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
  bool _noneApply = false, _saving = false;
  String? _error;

  String _s(Object? v) => v == null ? '' : '$v';

  @override
  void initState() {
    super.initState();
    final p = widget.initial ?? const {};
    _system = p['measurementSystem'] as String? ?? 'Metric';
    final metric = _system == 'Metric';
    _firstName = TextEditingController(text: _s(p['firstName']));
    _level = widget.initial == null ? ExperienceLevel.beginner : ExperienceLevel.parse(p['experienceLevel']);
    _dob = TextEditingController(text: _s(p['dateOfBirth']));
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
  }

  List<String> _list(String s) => [
    for (final x in s.split(','))
      if (x.trim().isNotEmpty) x.trim(),
  ];

  Future<void> _save() async {
    final t = context.session.t;
    if (!_noneApply && _flags.isEmpty) return setState(() => _error = t('answerSafety'));
    setState(() {
      _saving = true;
      _error = null;
    });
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
    try {
      final target = await context.api.saveProfile({
        'firstName': _firstName.text.trim(), // empty removes it
        'experienceLevel': _level.api,
        'dateOfBirth': RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(_dob.text.trim()) ? _dob.text.trim() : null,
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
        'safetyQuestionnaireCompleted': true,
        'safetyFlags': _noneApply ? <String>[] : _flags.toList(),
      });
      widget.onSaved(target);
    } on ApiException catch (e) {
      setState(() => _error = t(e.code == 'premium_required' ? 'macroPremiumOnly' : e.code == Api.networkError ? 'networkError' : 'genericError'));
    } catch (_) {
      setState(() => _error = t('genericError'));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final metric = _system == 'Metric';
    final premium = context.session.isPremium; // display only; the server decides
    InputDecoration dec(String label) => InputDecoration(labelText: label);
    const numKeyboard = TextInputType.numberWithOptions(decimal: true);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: gap([
        Section(
          children: [
            TextField(
              controller: _firstName,
              maxLength: 50,
              textCapitalization: TextCapitalization.words,
              autofillHints: const [AutofillHints.givenName],
              decoration: dec(context.t('firstName')).copyWith(helperText: context.t('firstNameHelp'), counterText: ''),
            ),
            ExperienceChoice(value: _level, onChanged: (v) => setState(() => _level = v)),
          ],
        ),
        Section(
          children: [
            Choice<String>(
              label: context.t('units'),
              options: {'Metric': context.t('metric'), 'Imperial': context.t('imperial')},
              value: _system,
              onChanged: (v) => setState(() => _system = v),
            ),
            TextField(
              controller: _dob,
              decoration: dec(context.t('dateOfBirth')).copyWith(hintText: context.t('dateFormat')),
            ),
            if (metric)
              TextField(controller: _heightCm, keyboardType: numKeyboard, decoration: dec('${context.t('height')} (cm)'))
            else
              Row(
                children: [
                  Expanded(
                    child: TextField(controller: _feet, keyboardType: numKeyboard, decoration: dec('${context.t('height')} (ft)')),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: TextField(controller: _inches, keyboardType: numKeyboard, decoration: dec('in')),
                  ),
                ],
              ),
            TextField(controller: _weight, keyboardType: numKeyboard, decoration: dec('${context.t('currentWeight')} (${metric ? 'kg' : 'lb'})')),
            TextField(controller: _targetWeight, keyboardType: numKeyboard, decoration: dec(context.t('targetWeight'))),
            TextField(
              controller: _referenceWeight,
              keyboardType: numKeyboard,
              decoration: dec('${context.t('referenceWeight')} (${metric ? 'kg' : 'lb'})').copyWith(helperText: context.t('referenceWeightHelp'), helperMaxLines: 3),
            ),
            Choice<String>(
              label: context.t('calcProfile'),
              help: context.t('calcProfileHelp'),
              options: {'Female': context.t('female'), 'Male': context.t('male'), 'None': context.t('preferNotToSay')},
              value: _calcProfile,
              onChanged: (v) => setState(() => _calcProfile = v),
            ),
          ],
        ),
        Section(
          children: [
            Choice<String>(
              label: context.t('activityLevel'),
              options: {for (final a in activityLevels) a: context.t('ActivityLevel_$a')},
              value: _activity,
              onChanged: (v) => setState(() => _activity = v),
            ),
            Choice<String>(
              label: context.t('exerciseType'),
              help: context.t('exerciseHelp'),
              options: {for (final e in exerciseTypes) e: context.t('Exercise_$e')},
              value: _exercise,
              onChanged: (v) => setState(() => _exercise = v),
            ),
            if (_exercise != 'None')
              TextField(controller: _sessions, keyboardType: TextInputType.number, decoration: dec(context.t('exerciseSessions'))),
            Choice<String>(
              label: context.t('goal'),
              options: {for (final g in goals) g: context.t('Goal_$g')},
              value: _goal,
              onChanged: (v) => setState(() => _goal = v),
            ),
          ],
        ),
        Section(
          children: [
            Choice<String>(
              label: context.t('eatingStyle'),
              options: {for (final d in dietaryPatterns) d: context.t('Diet_$d')},
              value: _diet,
              onChanged: (v) => setState(() => _diet = v),
            ),
            Choice<String>(
              label: context.t('macroStyle'),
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
            if (isPremiumMacro(_macro) && !premium)
              Text(context.t('macroPremiumFallback'), style: Theme.of(context).textTheme.bodySmall),
            TextField(
              controller: _allergies,
              decoration: dec(context.t('allergies')).copyWith(hintText: 'peanut, gluten'),
            ),
            TextField(
              controller: _prefs,
              decoration: dec(context.t('preferences')).copyWith(hintText: 'halal, lactose_free'),
            ),
          ],
        ),
        Section(
          children: [
            Text(context.t('safetyTitle'), style: Theme.of(context).textTheme.titleMedium),
            Muted(context.t('safetyHelp')),
            for (final f in safetyFlags)
              CheckboxListTile(
                dense: true,
                contentPadding: EdgeInsets.zero,
                controlAffinity: ListTileControlAffinity.leading,
                value: _flags.contains(f),
                title: Text(context.t('Flag_$f')),
                onChanged: (v) => setState(() {
                  _noneApply = false;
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
                _flags.clear();
              }),
            ),
          ],
        ),
        ErrorLine(_error),
        FilledButton(onPressed: _saving ? null : _save, child: Text(context.t(_saving ? 'saving' : 'saveProfile'))),
      ]),
    );
  }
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
