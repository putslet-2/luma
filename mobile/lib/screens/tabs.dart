import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:intl/intl.dart';

import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'fasting.dart';
import 'log_meal.dart' show allowanceText, handleLimit;
import 'paywall.dart';
import '../ui/ad_banner.dart';

import 'package:provider/provider.dart';

import 'onboarding.dart';

// ------------------------------------------------------------------- Progress

class ProgressScreen extends StatefulWidget {
  const ProgressScreen({super.key, required this.active});
  final bool active;
  @override
  State<ProgressScreen> createState() => _ProgressScreenState();
}

class _ProgressScreenState extends State<ProgressScreen> {
  final _weight = TextEditingController();
  final _activityType = TextEditingController();
  final _minutes = TextEditingController();
  String _unit = 'Metric';
  List<Map<String, dynamic>> _weights = [];
  Map<String, dynamic>? _review;
  int _energy = 3, _hunger = 3, _mood = 3;
  String? _message, _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void didUpdateWidget(ProgressScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _load();
  }

  Future<void> _load() async {
    try {
      final api = context.api;
      final results = await Future.wait([api.weights(), api.weeklyReview(), api.profile()]);
      if (!mounted) return;
      setState(() {
        _weights = results[0] as List<Map<String, dynamic>>;
        _review = results[1] as Map<String, dynamic>?;
        _unit = (results[2] as Map<String, dynamic>)['measurementSystem'] as String? ?? 'Metric';
      });
    } catch (_) {
      if (mounted) setState(() => _error = context.session.t('networkError'));
    }
  }

  String _showKg(num kg) => _unit == 'Metric' ? '${kg.toStringAsFixed(1)} kg' : '${(kg / 0.45359237).toStringAsFixed(1)} lb';

  Future<void> _decide(bool accept) async {
    final id = _review?['id'] as String?;
    if (id == null) return;
    try {
      accept ? await context.api.acceptReview(id) : await context.api.rejectReview(id);
      if (accept) setState(() => _message = context.session.t('changeApplied'));
      await _load();
    } catch (_) {
      setState(() => _error = context.session.t('genericError'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final lang = context.session.language == 'pt-BR' ? 'pt_BR' : 'en';
    final today = isoDate(DateTime.now());
    final review = _review;
    final proposal = review?['proposal'] as Map<String, dynamic>?;
    final scale = {for (var i = 1; i <= 5; i++) i: '$i'};

    return AppPage(
      title: context.t('tabProgress'),
      children: [
        Section(
          children: [
            Text(context.t('logWeight'), style: theme.textTheme.titleMedium),
            Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: _weight,
                    keyboardType: const TextInputType.numberWithOptions(decimal: true),
                    decoration: InputDecoration(labelText: '${context.t('weight')} (${_unit == 'Metric' ? 'kg' : 'lb'})'),
                  ),
                ),
                const SizedBox(width: 12),
                FilledButton(
                  style: FilledButton.styleFrom(minimumSize: const Size(0, 48)),
                  onPressed: () async {
                    final w = parseNum(_weight.text);
                    if (w == null) return;
                    await context.api.addWeight(today, w, _unit);
                    _weight.clear();
                    await _load();
                  },
                  child: Text(context.t('add')),
                ),
              ],
            ),
            Muted(context.t('trendNote')),
          ],
        ),
        if (review != null)
          Section(
            children: [
              Text(context.t('review'), style: theme.textTheme.titleMedium),
              for (final e in (review['explanation'] as List)) Muted('• $e'),
              if (proposal != null && review['requiresUserConfirmation'] == true) ...[
                Badge2(
                  '${proposal['proposedTarget']['dailyCalories']} kcal (${(proposal['deltaKcal'] as num) > 0 ? '+' : ''}${proposal['deltaKcal']})',
                  accent: true,
                ),
                FilledButton(onPressed: () => _decide(true), child: Text(context.t('acceptChange'))),
                OutlinedButton(onPressed: () => _decide(false), child: Text(context.t('keepCurrent'))),
              ],
              if (_message != null) Text(_message!, style: TextStyle(color: theme.colorScheme.primary)),
            ],
          ),
        Section(
          children: [
            Text(context.t('checkIn'), style: theme.textTheme.titleMedium),
            Choice<int>(label: context.t('energy'), options: scale, value: _energy, onChanged: (v) => setState(() => _energy = v)),
            Choice<int>(label: context.t('hunger'), options: scale, value: _hunger, onChanged: (v) => setState(() => _hunger = v)),
            Choice<int>(label: context.t('mood'), options: scale, value: _mood, onChanged: (v) => setState(() => _mood = v)),
            OutlinedButton(
              onPressed: () async {
                await context.api.addWellbeing(today, _energy, _hunger, _mood);
                setState(() => _message = context.session.t('saved'));
              },
              child: Text(context.t('saveCheckIn')),
            ),
          ],
        ),
        Section(
          children: [
            Text(context.t('activity'), style: theme.textTheme.titleMedium),
            Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: _activityType,
                    decoration: InputDecoration(labelText: context.t('activityType')),
                  ),
                ),
                const SizedBox(width: 12),
                SizedBox(
                  width: 100,
                  child: TextField(
                    controller: _minutes,
                    keyboardType: TextInputType.number,
                    decoration: InputDecoration(labelText: context.t('minutes')),
                  ),
                ),
              ],
            ),
            OutlinedButton(
              onPressed: () async {
                final m = int.tryParse(_minutes.text);
                if (_activityType.text.trim().isEmpty || m == null) return;
                await context.api.addActivity(today, _activityType.text.trim(), m);
                _activityType.clear();
                _minutes.clear();
                setState(() => _message = context.session.t('saved'));
              },
              child: Text(context.t('add')),
            ),
          ],
        ),
        Section(
          children: [
            Text(context.t('recentWeighIns'), style: theme.textTheme.titleMedium),
            if (_weights.isEmpty) Muted(context.t('noWeighIns')),
            for (final w in _weights.reversed.take(10))
              Row(
                children: [
                  Expanded(child: Text(DateFormat.yMd(lang).format(DateTime.parse(w['date'] as String)))),
                  Text(_showKg(w['weightKg'] as num)),
                ],
              ),
          ],
        ),
        ErrorLine(_error),
        AdBanner(show: context.watch<Session>().showAds),
      ],
    );
  }
}

// ------------------------------------------------------------------- Coach

class CoachScreen extends StatefulWidget {
  const CoachScreen({super.key, this.active = true});
  final bool active;
  @override
  State<CoachScreen> createState() => _CoachScreenState();
}

class _CoachScreenState extends State<CoachScreen> {
  bool? _consent;
  final List<Map<String, dynamic>> _messages = [];
  final _input = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _loadConsent();
  }

  @override
  void didUpdateWidget(CoachScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _loadConsent(); // consent may have changed on another screen
  }

  void _loadConsent() => context.api
      .consents()
      .then((c) => mounted ? setState(() => _consent = c['AiCoach'] == true) : null)
      .catchError((_) => mounted ? setState(() => _consent = false) : null);

  Future<void> _send() async {
    final text = _input.text.trim();
    if (text.isEmpty) return;
    setState(() {
      _messages.add({'fromUser': true, 'text': text});
      _input.clear();
      _busy = true;
      _error = null;
    });
    try {
      // The conversation stays on the device; only the last 20 turns are sent.
      final history = _messages.length > 20 ? _messages.sublist(_messages.length - 20) : _messages;
      final reply = await context.api.coach(history, isoDate(DateTime.now()));
      setState(() => _messages.add({'fromUser': false, 'text': reply}));
      if (mounted) await context.session.refreshMembership();
    } on ApiException catch (e) {
      if (e.code == 'premium_required' && mounted) {
        setState(() => _messages.removeLast());
        await handleLimit(context, 'CoachMessage');
      } else {
        setState(() => _error = context.session.t('networkError'));
      }
    } catch (_) {
      setState(() => _error = context.session.t('networkError'));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    if (_consent == null) return const Center(child: CircularProgressIndicator());
    if (!_consent!) {
      return AppPage(
        title: context.t('coachConsentTitle'),
        children: [
          Section(children: [Text(context.t('coachConsentBody'))]),
          FilledButton(
            onPressed: () async {
              await context.api.setConsent('AiCoach', true);
              setState(() => _consent = true);
            },
            child: Text(context.t('enableCoach')),
          ),
        ],
      );
    }
    return AppPage(
      title: context.t('tabCoach'),
      children: [
        Section(soft: true, children: [Text(context.t('coachIntro'))]),
        if (allowanceText(context.watch<Session>(), 'CoachMessage', 'coachLeft') case final text?) Muted(text),
        for (final m in _messages)
          Align(
            alignment: m['fromUser'] == true ? Alignment.centerRight : Alignment.centerLeft,
            child: Container(
              constraints: const BoxConstraints(maxWidth: 480),
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: m['fromUser'] == true ? theme.colorScheme.primary : theme.cardTheme.color,
                borderRadius: BorderRadius.circular(16),
                border: m['fromUser'] == true ? null : Border.all(color: theme.colorScheme.outlineVariant),
              ),
              child: Text(m['text'] as String, style: TextStyle(color: m['fromUser'] == true ? theme.colorScheme.onPrimary : null)),
            ),
          ),
        if (_busy) Muted(context.t('thinking')),
        ErrorLine(_error),
        Row(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            Expanded(
              child: TextField(
                controller: _input,
                minLines: 1,
                maxLines: 4,
                onChanged: (_) => setState(() {}),
                decoration: InputDecoration(hintText: context.t('askCoach')),
              ),
            ),
            const SizedBox(width: 8),
            FilledButton(
              style: FilledButton.styleFrom(minimumSize: const Size(0, 48)),
              onPressed: _busy || _input.text.trim().isEmpty ? null : _send,
              child: Text(context.t('send')),
            ),
          ],
        ),
      ],
    );
  }
}

// ------------------------------------------------------------------- Settings

class SettingsScreen extends StatefulWidget {
  const SettingsScreen({super.key, this.active = true});
  final bool active;
  @override
  State<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends State<SettingsScreen> {
  bool _ai = false;
  String? _message;

  @override
  void initState() {
    super.initState();
    _loadConsent();
  }

  @override
  void didUpdateWidget(SettingsScreen old) {
    super.didUpdateWidget(old);
    if (widget.active && !old.active) _loadConsent();
  }

  void _loadConsent() => context.api.consents().then((c) => mounted ? setState(() => _ai = c['AiCoach'] == true) : null).catchError((_) => null);

  Future<void> _export() async {
    final json = const JsonEncoder.withIndent('  ').convert(await context.api.exportData());
    await Clipboard.setData(ClipboardData(text: json));
    if (mounted) setState(() => _message = '${context.session.t('exported')} (${kIsWeb ? 'clipboard' : 'copied'})');
  }

  Future<void> _delete() async {
    final session = context.session;
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(session.t('deleteAccount')),
        content: Text(session.t('deleteConfirm')),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(session.t('cancel'))),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: Theme.of(ctx).colorScheme.error, minimumSize: const Size(0, 40)),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: Text(session.t('delete')),
          ),
        ],
      ),
    );
    if (ok == true) {
      await session.api.deleteAccount();
      await session.signOut();
    }
  }

  @override
  Widget build(BuildContext context) {
    final session = context.session;
    return AppPage(
      title: context.t('tabSettings'),
      children: [
        Section(
          children: [
            Choice<String>(
              label: context.t('language'),
              options: const {'en': 'English', 'pt-BR': 'Português'},
              value: session.language,
              onChanged: session.setLanguage,
            ),
          ],
        ),
        Section(children: [Label(context.t('display')), const DisplayControls()]),
        Section(
          children: [
            Label(context.t('account')),
            OutlinedButton(
              onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const EditProfileScreen())),
              child: Text(context.t('editProfile')),
            ),
            OutlinedButton(
              onPressed: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const FastingScreen())),
              child: Text(context.t('fasting')),
            ),
            TextButton(onPressed: session.signOut, child: Text(context.t('signOut'))),
          ],
        ),
        Section(
          children: [
            Label(context.t('membership')),
            Text(context.watch<Session>().isPremium ? context.t('premiumActive') : context.t('planFree')),
            FilledButton.tonal(
              onPressed: () => openPaywall(context),
              child: Text(context.watch<Session>().isPremium ? context.t('premium') : context.t('goPremium')),
            ),
          ],
        ),
        Section(
          children: [
            Label(context.t('privacy')),
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              title: Text(context.t('aiFeatures')),
              value: _ai,
              onChanged: (v) async {
                await session.api.setConsent('AiCoach', v);
                setState(() => _ai = v);
              },
            ),
            OutlinedButton(onPressed: _export, child: Text(context.t('downloadData'))),
            FilledButton(
              style: FilledButton.styleFrom(backgroundColor: Theme.of(context).colorScheme.error),
              onPressed: _delete,
              child: Text(context.t('deleteAccount')),
            ),
            if (_message != null) Text(_message!, style: TextStyle(color: Theme.of(context).colorScheme.primary)),
          ],
        ),
        Section(soft: true, children: [Label(context.t('about')), Muted(context.t('aboutBody'))]),
      ],
    );
  }
}
