import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:intl/intl.dart';
import 'package:purchases_flutter/purchases_flutter.dart';

import '../services/billing.dart';
import '../state/session.dart';
import '../ui/widgets.dart';
import 'ai_usage.dart';

/// Shows Premium benefits and the store's real prices. Premium becomes active when Luma's server receives
/// RevenueCat's webhook, so after a purchase the screen waits briefly for the server to confirm.
class PaywallScreen extends StatefulWidget {
  const PaywallScreen({super.key});
  @override
  State<PaywallScreen> createState() => _PaywallScreenState();
}

class _PaywallScreenState extends State<PaywallScreen> {
  List<Package>? _packages;
  bool _busy = false;
  String? _message;

  @override
  void initState() {
    super.initState();
    Billing.packages().then((p) => mounted ? setState(() => _packages = p) : null);
  }

  Future<void> _waitForServer() async {
    final session = context.session;
    setState(() => _message = session.t('purchaseProcessing'));
    for (var i = 0; i < 10 && !session.isPremium; i++) {
      await Future<void>.delayed(const Duration(seconds: 2));
      await session.refreshMembership();
    }
    if (mounted && session.isPremium) Navigator.of(context).pop(true);
  }

  Future<void> _buy(Package p) async {
    setState(() {
      _busy = true;
      _message = null;
    });
    final outcome = await Billing.buy(p);
    if (!mounted) return;
    setState(() => _busy = false);
    switch (outcome) {
      case PurchaseOutcome.purchased:
        await _waitForServer();
      case PurchaseOutcome.cancelled:
        break;
      default:
        setState(() => _message = context.session.t('purchaseFailed'));
    }
  }

  @override
  Widget build(BuildContext context) {
    final session = context.session;
    final theme = Theme.of(context);
    final lang = session.language == 'pt-BR' ? 'pt_BR' : 'en_GB';
    final m = session.membership;
    Widget benefit(String key) => Row(
      children: [
        Icon(Icons.check_circle, color: theme.colorScheme.primary),
        const SizedBox(width: 12),
        Expanded(child: Text(context.t(key))),
      ],
    );

    return Scaffold(
      // Explicit, so there is always a way out (the paywall can open from dialogs and locked cards).
      appBar: AppBar(leading: const BackButton(), title: Text(context.t('premium'))),
      body: AppPage(
        children: [
          if (session.isPremium)
            Section(
              soft: true,
              children: [
                Text(context.t('premiumActive'), style: theme.textTheme.titleLarge),
                if (m?['expiresAt'] case final String exp)
                  Muted(context.t('premiumUntil', {'date': DateFormat.yMMMd(lang).format(DateTime.parse(exp).toLocal())})),
                Muted(context.t('manageSubscription')),
              ],
            ),
          Section(
            children: [
              benefit('premiumBenefitAi'),
              benefit('premiumBenefitMacros'),
              benefit('premiumBenefitReports'),
              benefit('premiumBenefitNoAds'),
              if (session.aiUsage?['fairUseLimit'] case final int n) Muted(context.t('premiumFairUse', {'n': n})),
            ],
          ),
          if (!session.isPremium) const AiUsageIndicator(),
          Muted(context.t('premiumFree')),
          if (!session.isPremium) ...[
            if (!Billing.available)
              Muted(context.t(kIsWeb ? 'subscriptionsMobileOnly' : 'subscriptionsNotConfigured'))
            else if (_packages == null)
              const Center(child: CircularProgressIndicator())
            else
              for (final p in _packages!)
                FilledButton(
                  onPressed: _busy ? null : () => _buy(p),
                  child: Text('${p.storeProduct.title.isEmpty ? context.t('goPremium') : p.storeProduct.title} · ${p.storeProduct.priceString}'),
                ),
            if (Billing.available)
              TextButton(
                onPressed: _busy
                    ? null
                    : () async {
                        if (await Billing.restore()) await _waitForServer();
                      },
                child: Text(context.t('restorePurchases')),
              ),
          ],
          if (_message != null) Text(_message!, style: TextStyle(color: theme.colorScheme.primary)),
          // Development helper, shown only when the server says test activation is allowed (never in production).
          if (session.membership?['testActivationAvailable'] == true)
            TextButton(
              onPressed: () async {
                try {
                  await session.api.post('/api/membership/test-activate?days=${session.isPremium ? 0 : 7}');
                  await session.refreshMembership();
                  if (mounted) setState(() {});
                } catch (_) {}
              },
              child: Text(context.t(session.isPremium ? 'endTestPremium' : 'testPremium')),
            ),
        ],
      ),
    );
  }
}

/// Opens the paywall; returns true if the user became Premium.
Future<bool> openPaywall(BuildContext context) async =>
    await Navigator.of(context).push<bool>(MaterialPageRoute(builder: (_) => const PaywallScreen())) ?? false;
