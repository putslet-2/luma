import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../api/api.dart';
import '../api/models.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'fasting.dart';
import 'ai_usage.dart';
import 'package:uuid/uuid.dart';
import 'paywall.dart';

import 'package:provider/provider.dart';
import 'package:share_plus/share_plus.dart';

import 'onboarding.dart';
import 'learn.dart' show openLesson;

// ------------------------------------------------------------------- Coach

/// The coach model sometimes answers in Markdown. Shown as plain text, "**balanced plate**" and "- " bullets read as
/// stray symbols, so this turns the common bits into formatting: **bold**, "- "/"* " bullets and "#" headings.
/// Anything else is left as written.
final _italic = RegExp(r'(?<![\w*])\*(?!\s)([^*]+?)(?<!\s)\*(?![\w*])');

List<InlineSpan> coachReplySpans(String text) {
  const bold = TextStyle(fontWeight: FontWeight.w700);
  final spans = <InlineSpan>[];
  final lines = text.replaceAll('\r\n', '\n').split('\n');
  for (final (i, raw) in lines.indexed) {
    var line = raw;
    var lineBold = false;
    final heading = RegExp(r'^\s{0,3}#{1,6}\s+').firstMatch(line);
    if (heading != null) {
      line = line.substring(heading.end);
      lineBold = true;
    }
    final bullet = RegExp(r'^(\s*)[-*•]\s+').firstMatch(line);
    if (bullet != null) line = '${bullet.group(1)}• ${line.substring(bullet.end)}';
    final parts = line.split('**');
    if (parts.length.isEven) {
      // An unmatched ** is not formatting: put it back.
      final last = parts.removeLast();
      parts[parts.length - 1] = '${parts.last}**$last';
    }
    for (final (j, part) in parts.indexed) {
      if (part.isEmpty) continue;
      final isBold = lineBold || j.isOdd; // odd pieces sit between a ** pair
      // *text* (italic) has its asterisks removed; a lone * (as in 5 * 2) stays.
      var at = 0;
      for (final m in _italic.allMatches(part)) {
        if (m.start > at) spans.add(TextSpan(text: part.substring(at, m.start).replaceAll('`', ''), style: isBold ? bold : null));
        spans.add(TextSpan(text: m.group(1)!.replaceAll('`', ''), style: TextStyle(fontStyle: FontStyle.italic, fontWeight: isBold ? FontWeight.w700 : null)));
        at = m.end;
      }
      if (at < part.length) spans.add(TextSpan(text: part.substring(at).replaceAll('`', ''), style: isBold ? bold : null));
    }
    if (i < lines.length - 1) spans.add(const TextSpan(text: '\n'));
  }
  return spans;
}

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
      final recent = _messages.length > 20 ? _messages.sublist(_messages.length - 20) : _messages;
      final history = [for (final m in recent) {'fromUser': m['fromUser'], 'text': m['text']}];
      final reply = await context.api.coach(history, isoDate(DateTime.now()), idempotencyKey: const Uuid().v4());
      setState(() => _messages.add({'fromUser': false, 'text': reply.text, 'lessons': reply.lessons}));
      if (mounted) await context.session.refreshMembership();
    } on ApiException catch (e) {
      if (!mounted) return;
      if (e.code == 'AI_QUOTA_EXCEEDED' || e.code == 'premium_required') {
        setState(() {
          _messages.removeLast();
          _input.text = text; // keep what they typed
        });
        await handleAiLimit(context, e);
      } else {
        setState(() => _error = e.status == 429 || e.code.startsWith('ai_') ? aiError(context.session, e) : context.session.t('networkError'));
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
        const AiUsageIndicator(),
        if (!context.watch<Session>().aiAvailable) const AiLockedCard(),
        for (final m in _messages) ...[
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
              child: m['fromUser'] == true
                  ? Text(m['text'] as String, style: TextStyle(color: theme.colorScheme.onPrimary))
                  : Text.rich(TextSpan(children: coachReplySpans(m['text'] as String))),
            ),
          ),
          if (m['lessons'] case final List<CoachLesson> lessons when lessons.isNotEmpty)
            Align(
              alignment: Alignment.centerLeft,
              child: Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final l in lessons)
                    ActionChip(
                      avatar: Icon(Icons.menu_book_outlined, size: 18, color: theme.colorScheme.primary),
                      label: ChipText(context.t('coachLesson', {'title': l.title, 'n': l.minutes})),
                      tooltip: context.t('readLesson'),
                      onPressed: () => openLesson(context, l.id),
                    ),
                ],
              ),
            ),
        ],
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
              onPressed: _busy || _input.text.trim().isEmpty || !context.watch<Session>().aiAvailable ? null : _send,
              child: Text(context.t('send')),
            ),
          ],
        ),
        // The full "used your free AI interactions" card sits above the conversation, out of sight after a few
        // messages; without this line Send just stays grey with no reason given.
        if (!context.watch<Session>().aiAvailable)
          TextButton.icon(
            onPressed: () => openPaywall(context),
            icon: const Icon(Icons.lock_outline, size: 18),
            label: Text(context.t('aiLockedTitle')),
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
  ExperienceLevel? _level;
  String? _message, _levelMessage;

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

  void _loadConsent() {
    context.api.consents().then((c) => mounted ? setState(() => _ai = c['AiCoach'] == true) : null).catchError((_) => null);
    context.api.profile().then((p) => mounted ? setState(() => _level = ExperienceLevel.parse(p['experienceLevel'])) : null).catchError((_) => null);
  }

  Future<void> _setLevel(ExperienceLevel level) async {
    final session = context.session;
    final previous = _level;
    setState(() => _level = level);
    try {
      await session.api.setExperienceLevel(level.api);
      session.level = level;
      if (mounted) setState(() => _levelMessage = session.t('levelSaved'));
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _level = previous;
          _levelMessage = session.t(e.code == Api.networkError ? 'networkError' : 'genericError');
        });
      }
    }
  }

  /// Shares the export as a JSON file (save to Files/Drive, email…). Never via the clipboard, which other apps and
  /// cloud clipboard sync can read.
  Future<void> _export(BuildContext buttonContext) async {
    final session = context.session;
    final box = buttonContext.findRenderObject() as RenderBox?;
    try {
      final json = const JsonEncoder.withIndent('  ').convert(await session.api.exportData());
      final name = 'luma-export-${isoDate(DateTime.now())}.json';
      await SharePlus.instance.share(ShareParams(
        files: [XFile.fromData(Uint8List.fromList(utf8.encode(json)), mimeType: 'application/json', name: name)],
        fileNameOverrides: [name],
        subject: session.t('downloadData'),
        sharePositionOrigin: box == null ? null : box.localToGlobal(Offset.zero) & box.size, // iPad
      ));
      if (mounted) setState(() => _message = session.t('exported'));
    } on ApiException catch (e) {
      if (mounted) setState(() => _message = session.t(e.code == Api.networkError ? 'networkError' : 'genericError'));
    }
  }

  Future<void> _delete() async {
    final session = context.session;
    final deleted = await showDialog<bool>(context: context, builder: (_) => const DeleteAccountDialog());
    if (deleted == true) await session.signOut();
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
        if (_level case final level?)
          Section(
            children: [
              ExperienceChoice(value: level, onChanged: _setLevel),
              if (_levelMessage != null) Muted(_levelMessage!),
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
            const AiUsageIndicator(),
            const PremiumFeatureTile(feature: 'customMacroDistribution', titleKey: 'featureCustomMacros'),
            const PremiumFeatureTile(feature: 'advancedReports', titleKey: 'featureAdvancedReports'),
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
            Builder(builder: (b) => OutlinedButton(onPressed: () => _export(b), child: Text(context.t('downloadData')))),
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

/// Confirms account deletion with the password. Deletes on the server, then closes with `true`.
class DeleteAccountDialog extends StatefulWidget {
  const DeleteAccountDialog({super.key});
  @override
  State<DeleteAccountDialog> createState() => _DeleteAccountDialogState();
}

class _DeleteAccountDialogState extends State<DeleteAccountDialog> {
  final _password = TextEditingController();
  String? _error;
  bool _busy = false;

  @override
  void dispose() {
    _password.dispose();
    super.dispose();
  }

  Future<void> _delete() async {
    final session = context.session;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await session.api.deleteAccount(_password.text);
      if (mounted) Navigator.of(context).pop(true);
    } on ApiException catch (e) {
      setState(() => _error = session.t(switch (e.code) {
        'password_incorrect' => 'passwordIncorrect',
        Api.networkError => 'networkError',
        _ => 'genericError',
      }));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = context.t;
    return AlertDialog(
      title: Text(t('deleteAccount')),
      content: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(t('deleteConfirm')),
          const SizedBox(height: 12),
          TextField(
            controller: _password,
            obscureText: true,
            autofillHints: const [AutofillHints.password],
            decoration: InputDecoration(labelText: t('deletePasswordLabel'), errorText: _error),
            onChanged: (_) => setState(() {}),
          ),
        ],
      ),
      actions: [
        TextButton(onPressed: _busy ? null : () => Navigator.of(context).pop(false), child: Text(t('cancel'))),
        FilledButton(
          style: FilledButton.styleFrom(backgroundColor: Theme.of(context).colorScheme.error, minimumSize: const Size(0, 40)),
          onPressed: _busy || _password.text.isEmpty ? null : _delete,
          child: Text(t('delete')),
        ),
      ],
    );
  }
}
