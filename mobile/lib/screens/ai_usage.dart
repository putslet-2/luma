import 'package:flutter/material.dart';
import 'package:provider/provider.dart';

import '../api/api.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'paywall.dart';

/// "1 of 2 free AI interactions left" for Free accounts; nothing for Premium (fair use is generous and shown on the
/// Premium screen). Null before the membership has loaded.
String? aiUsageText(Session s) {
  final u = s.aiUsage;
  if (u == null || s.isPremium) return null;
  return s.t('aiLeft', {'n': u['remainingInteractions'] ?? 0, 'limit': u['freeLimit'] ?? 2});
}

/// The free AI interactions as a small meter: shared across coach, meal text and meal photos.
class AiUsageIndicator extends StatelessWidget {
  const AiUsageIndicator({super.key});

  @override
  Widget build(BuildContext context) {
    final s = context.watch<Session>();
    final text = aiUsageText(s);
    if (text == null) return const SizedBox.shrink();
    final limit = (s.aiUsage?['freeLimit'] as int?) ?? 2;
    final used = ((s.aiUsage?['usedInteractions'] as int?) ?? 0).clamp(0, limit);
    return Semantics(
      container: true,
      label: text,
      excludeSemantics: true,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Muted(text),
          const SizedBox(height: 4),
          LinearProgressIndicator(value: limit == 0 ? 1 : used / limit, minHeight: 6, borderRadius: BorderRadius.circular(3)),
          const SizedBox(height: 4),
          Muted(s.t('aiShared')),
        ],
      ),
    );
  }
}

/// Shown instead of an AI feature once a Free account has used its free interactions. Manual logging stays one tap away.
class AiLockedCard extends StatelessWidget {
  const AiLockedCard({super.key, this.alternative});

  /// What to do without AI here, e.g. "Search for foods instead".
  final String? alternative;

  @override
  Widget build(BuildContext context) {
    final s = context.watch<Session>();
    return Section(
      soft: true,
      children: [
        Row(
          children: [
            Icon(Icons.lock_outline, color: Theme.of(context).colorScheme.primary),
            const SizedBox(width: 12),
            Expanded(child: Text(s.t('aiLockedTitle'), style: Theme.of(context).textTheme.titleMedium)),
          ],
        ),
        Text(s.t('aiLockedBody', {'limit': s.aiUsage?['freeLimit'] ?? 2})),
        if (alternative != null) Muted(alternative!),
        FilledButton(onPressed: () => openPaywall(context), child: Text(s.t('goPremium'))),
      ],
    );
  }
}

/// [AiLockedCard] as a whole tab.
class AiLockedCardPage extends StatelessWidget {
  const AiLockedCardPage({super.key, this.alternative});
  final String? alternative;

  @override
  Widget build(BuildContext context) => AppPage(children: [AiLockedCard(alternative: alternative)]);
}

/// Handles the server's AI limit errors. Returns true when [e] was one (the caller shows nothing else).
Future<bool> handleAiLimit(BuildContext context, Object e) async {
  if (e is! ApiException) return false;
  final s = context.session;
  switch (e.code) {
    case 'AI_QUOTA_EXCEEDED':
    case 'premium_required': // older servers
      s.applyQuotaExceeded(e.details);
      final go = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text(s.t('aiLockedTitle')),
          content: Text(s.t('aiQuotaReached', {'limit': e.details['freeLimit'] ?? 2})),
          actions: [
            TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(s.t('notNow'))),
            FilledButton(style: dialogAction, onPressed: () => Navigator.of(ctx).pop(true), child: Text(s.t('goPremium'))),
          ],
        ),
      );
      if (go == true && context.mounted) await openPaywall(context);
      await s.refreshMembership();
      return true;
    default:
      return false;
  }
}

/// A short message for AI errors that aren't the free limit.
String aiError(Session s, Object e) => switch (e is ApiException ? e.code : '') {
  'ai_unavailable' || 'ai_invalid_response' => s.t('aiUnavailable'),
  'ai_declined' => s.t('aiDeclined'),
  'AI_FAIR_USE_EXCEEDED' => s.t('aiFairUse'),
  'AI_TOO_MANY_IN_FLIGHT' || 'AI_REQUEST_IN_PROGRESS' => s.t('aiBusy'),
  'AI_NETWORK_LIMIT' || 'http_429' => s.t('aiTooMany'),
  Api.networkError => s.t('networkError'),
  _ => s.t('genericError'),
};

/// A Premium-only feature row: locked with an upgrade action for Free, "coming soon" for Premium until it ships.
class PremiumFeatureTile extends StatelessWidget {
  const PremiumFeatureTile({super.key, required this.feature, required this.titleKey});
  final String feature;
  final String titleKey;

  @override
  Widget build(BuildContext context) {
    final s = context.watch<Session>();
    final unlocked = s.entitled(feature);
    return ListTile(
      contentPadding: EdgeInsets.zero,
      leading: Icon(unlocked ? Icons.workspace_premium_outlined : Icons.lock_outline),
      title: Text(s.t(titleKey)),
      subtitle: Text(s.t(unlocked ? 'includedInPlan' : 'premiumOnly')),
      onTap: unlocked ? null : () => openPaywall(context),
    );
  }
}
