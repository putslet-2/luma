import 'dart:async';

import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../state/session.dart';
import '../ui/widgets.dart';

const fastingProtocols = ['TwelveTwelve', 'FourteenTen', 'SixteenEight'];

String _hm(Session s, double hours, String key) {
  final total = (hours * 60).round();
  return s.t(key, {'hours': total ~/ 60, 'minutes': total % 60});
}

/// Today-screen card: shows the running fast with a live timer, or lets the user start one.
class FastingCard extends StatefulWidget {
  const FastingCard({super.key, required this.overview, required this.onChanged});
  final Map<String, dynamic> overview;
  final VoidCallback onChanged;
  @override
  State<FastingCard> createState() => _FastingCardState();
}

class _FastingCardState extends State<FastingCard> {
  Timer? _tick;

  @override
  void initState() {
    super.initState();
    _tick = Timer.periodic(const Duration(seconds: 30), (_) => mounted ? setState(() {}) : null);
  }

  @override
  void dispose() {
    _tick?.cancel();
    super.dispose();
  }

  Future<void> _run(Future<void> Function() action) async {
    try {
      await action();
    } catch (_) {}
    widget.onChanged();
  }

  @override
  Widget build(BuildContext context) {
    final s = context.session;
    final theme = Theme.of(context);
    final plan = widget.overview['plan'] as Map<String, dynamic>?;
    final current = widget.overview['current'] as Map<String, dynamic>;
    if (plan == null || plan['active'] != true) return const SizedBox.shrink();

    final active = current['active'] == true;
    final hours = plan['fastingHours'] as int;
    // Recompute from the start time so the timer moves between refreshes.
    final started = active ? DateTime.parse(current['startedAt'] as String).toLocal() : null;
    final elapsed = started == null ? 0.0 : DateTime.now().difference(started).inMinutes / 60;
    final remaining = (hours - elapsed).clamp(0, 99).toDouble();
    final start = plan['eatingWindowStart'] as String;
    final parts = start.split(':').map(int.parse).toList();
    final end = DateFormat.Hm().format(DateTime(2000, 1, 1, parts[0], parts[1]).add(Duration(hours: 24 - hours)));

    return Section(
      children: [
        Row(
          children: [
            Expanded(child: Text(context.t('fasting'), style: theme.textTheme.titleMedium)),
            Badge2(context.t('protocol_${plan['protocol']}')),
          ],
        ),
        if (active) ...[
          Text(context.t('fastingNow'), style: theme.textTheme.labelLarge),
          Semantics(
            container: true,
            label: context.t('a11yFastProgress', {
              'elapsed': _hm(s, elapsed, 'fastElapsed'),
              'remaining': remaining <= 0 ? context.t('fastGoalReached') : _hm(s, remaining, 'fastHoursLeft'),
            }),
            excludeSemantics: true,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  _hm(s, elapsed, 'fastElapsed'),
                  style: theme.textTheme.headlineMedium?.copyWith(color: theme.colorScheme.primary, fontWeight: FontWeight.w700),
                ),
                const SizedBox(height: 8),
                ClipRRect(
                  borderRadius: BorderRadius.circular(5),
                  child: LinearProgressIndicator(value: (elapsed / hours).clamp(0, 1).toDouble(), minHeight: 10),
                ),
                const SizedBox(height: 8),
                Muted(remaining <= 0 ? context.t('fastGoalReached') : _hm(s, remaining, 'fastHoursLeft')),
              ],
            ),
          ),
          FilledButton.tonal(onPressed: () => _run(s.api.endFast), child: Text(context.t('endFast'))),
          Muted(context.t('endEarlyOk')),
        ] else ...[
          Muted('${context.t('notFasting')} · ${context.t('eatingWindow', {'start': start, 'end': end})}'),
          Wrap(
            spacing: 8,
            runSpacing: 4,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              FilledButton.tonal(
                style: FilledButton.styleFrom(minimumSize: const Size(160, 48)),
                onPressed: () => _run(s.api.startFast),
                child: Text(context.t('startFast')),
              ),
              TextButton(
                onPressed: () async {
                  final picked = await showTimePicker(context: context, initialTime: TimeOfDay.fromDateTime(DateTime.now().subtract(const Duration(hours: 2))));
                  if (picked == null) return;
                  final now = DateTime.now();
                  var at = DateTime(now.year, now.month, now.day, picked.hour, picked.minute);
                  if (at.isAfter(now)) at = at.subtract(const Duration(days: 1));
                  await _run(() => s.api.startFast(startedAt: at));
                },
                child: Text(context.t('startedEarlier')),
              ),
            ],
          ),
        ],
      ],
    );
  }
}

/// Plan screen: eligibility, schedule choice, eating window, and recent fasts.
class FastingScreen extends StatefulWidget {
  const FastingScreen({super.key});
  @override
  State<FastingScreen> createState() => _FastingScreenState();
}

class _FastingScreenState extends State<FastingScreen> {
  Map<String, dynamic>? _o;
  String? _protocol;
  TimeOfDay _window = const TimeOfDay(hour: 12, minute: 0);
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final o = await context.api.fasting();
    if (!mounted) return;
    setState(() {
      _o = o;
      final plan = o['plan'] as Map<String, dynamic>?;
      _protocol ??= plan?['protocol'] as String? ?? 'TwelveTwelve';
      if (plan != null) {
        final p = (plan['eatingWindowStart'] as String).split(':').map(int.parse).toList();
        _window = TimeOfDay(hour: p[0], minute: p[1]);
      }
    });
  }

  String get _windowText => '${_window.hour.toString().padLeft(2, '0')}:${_window.minute.toString().padLeft(2, '0')}';

  @override
  Widget build(BuildContext context) {
    final o = _o;
    final theme = Theme.of(context);
    final lang = context.session.language == 'pt-BR' ? 'pt_BR' : 'en_GB';
    return Scaffold(
      appBar: AppBar(title: Text(context.t('fasting'))),
      body: o == null
          ? const Center(child: CircularProgressIndicator())
          : AppPage(
              children: [
                if (o['eligibility'] != 'Eligible')
                  Section(
                    children: [
                      Text(context.t('fastingNotForYou'), style: theme.textTheme.titleMedium),
                      for (final e in o['explanation'] as List) Text('• $e', style: theme.textTheme.bodySmall),
                    ],
                  )
                else ...[
                  Muted(context.t('fastingIntro')),
                  Section(
                    children: [
                      Choice<String>(
                        options: {for (final p in (o['allowedProtocols'] as List).cast<String>()) p: context.t('protocol_$p')},
                        value: _protocol,
                        onChanged: (v) => setState(() => _protocol = v),
                      ),
                      ListTile(
                        contentPadding: EdgeInsets.zero,
                        title: Text(context.t('eatingWindowStarts')),
                        trailing: Text(_windowText, style: theme.textTheme.titleMedium),
                        onTap: () async {
                          final t = await showTimePicker(context: context, initialTime: _window);
                          if (t != null) setState(() => _window = t);
                        },
                      ),
                      for (final e in o['explanation'] as List) Muted(e as String),
                      ErrorLine(_error),
                      FilledButton(
                        onPressed: _protocol == null
                            ? null
                            : () async {
                                try {
                                  await context.api.saveFastingPlan(_protocol!, _windowText);
                                  if (context.mounted) Navigator.of(context).pop(true);
                                } catch (_) {
                                  setState(() => _error = context.session.t('genericError'));
                                }
                              },
                        child: Text(context.t('savePlan')),
                      ),
                      if ((o['plan'] as Map?)?['active'] == true)
                        TextButton(
                          onPressed: () async {
                            await context.api.stopFastingPlan();
                            if (context.mounted) Navigator.of(context).pop(true);
                          },
                          child: Text(context.t('stopPlan')),
                        ),
                    ],
                  ),
                ],
                if ((o['recent'] as List).isNotEmpty)
                  Section(
                    children: [
                      Text(context.t('recentFasts'), style: theme.textTheme.titleMedium),
                      for (final f in (o['recent'] as List).cast<Map<String, dynamic>>())
                        Row(
                          children: [
                            Expanded(child: Text(DateFormat.MMMd(lang).add_Hm().format(DateTime.parse(f['startedAt'] as String).toLocal()))),
                            Text('${(f['durationHours'] as num).toStringAsFixed(1)} h · ${context.t('endReason_${f['endReason']}')}'),
                          ],
                        ),
                    ],
                  ),
              ],
            ),
    );
  }
}
