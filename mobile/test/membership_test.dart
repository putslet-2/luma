import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/ai_usage.dart';
import 'package:luma/screens/onboarding.dart';
import 'package:luma/screens/paywall.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

Map<String, dynamic> free({int used = 0}) => {
  'plan': 'Free',
  'showAds': true,
  'aiUsage': {
    'plan': 'Free',
    'freeLimit': 2,
    'usedInteractions': used,
    'remainingInteractions': 2 - used,
    'aiAvailable': used < 2,
    'upgradeAvailable': true,
    'fairUseLimit': 100,
  },
  'entitlements': {'ai': used < 2, 'customMacroDistribution': false, 'advancedReports': false},
};

Map<String, dynamic> premium() => {
  'plan': 'Premium',
  'showAds': false,
  'aiUsage': {
    'plan': 'Premium',
    'freeLimit': 2,
    'usedInteractions': 2,
    'remainingInteractions': 0,
    'aiAvailable': true,
    'upgradeAvailable': false,
    'fairUseLimit': 100,
    'fairUseUsed': 4,
  },
  'entitlements': {'ai': true, 'customMacroDistribution': true, 'advancedReports': true},
};

void main() {
  Session session(Map<String, dynamic>? membership, [Api? api]) => Session(api ?? Api())..membership = membership;

  Future<void> pump(WidgetTester tester, Session s, Widget child) => tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: s,
      child: MaterialApp(home: Scaffold(body: SingleChildScrollView(child: child))),
    ),
  );

  test('free members see how many shared AI interactions are left', () {
    expect(aiUsageText(session(free())), '2 of 2 free AI interactions left');
    expect(aiUsageText(session(free(used: 1))), '1 of 2 free AI interactions left');
    expect(aiUsageText(session(free(used: 2))), '0 of 2 free AI interactions left');
    expect(session(free(used: 1)).aiAvailable, isTrue);
    expect(session(free(used: 2)).aiAvailable, isFalse);
    expect(session(free()).showAds, isTrue);
  });

  test('premium members see no counter, have AI and premium features, and no ads', () {
    final s = session(premium());
    expect(aiUsageText(s), isNull);
    expect(s.aiAvailable, isTrue); // even with both free interactions spent
    expect(s.entitled('customMacroDistribution'), isTrue);
    expect(s.isPremium, isTrue);
    expect(s.showAds, isFalse);
  });

  test('before membership loads, AI is not locked and no ads are shown', () {
    final s = session(null);
    expect(s.aiAvailable, isTrue);
    expect(aiUsageText(s), isNull);
    expect(s.showAds, isFalse);
  });

  test('a quota error updates the counters straight away', () {
    final s = session(free(used: 1));
    s.applyQuotaExceeded({'freeLimit': 2, 'usedInteractions': 2, 'remainingInteractions': 0});
    expect(s.aiAvailable, isFalse);
    expect(aiUsageText(s), '0 of 2 free AI interactions left');
  });

  test('error responses keep their structured fields', () async {
    final api = Api(
      client: MockClient(
        (req) async => http.Response(
          jsonEncode({
            'status': 402,
            'code': 'AI_QUOTA_EXCEEDED',
            'freeLimit': 2,
            'usedInteractions': 2,
            'remainingInteractions': 0,
            'upgradeAvailable': true,
          }),
          402,
        ),
      ),
    );
    try {
      await api.parseText('rice', idempotencyKey: 'key-12345678');
      fail('expected an error');
    } on ApiException catch (e) {
      expect(e.status, 402);
      expect(e.code, 'AI_QUOTA_EXCEEDED');
      expect(e.details['remainingInteractions'], 0);
      expect(e.details['upgradeAvailable'], isTrue);
    }
  });

  test('AI requests send an idempotency key', () async {
    final seen = <String?>[];
    final api = Api(
      client: MockClient((req) async {
        seen.add(req.headers['Idempotency-Key']);
        return http.Response(jsonEncode({'reply': 'ok'}), 200);
      }),
    );
    await api.coach([{'fromUser': true, 'text': 'hi'}], '2026-11-12', idempotencyKey: 'abc-12345678');
    expect(seen, ['abc-12345678']);
  });

  test('limit errors that are not the quota get their own message', () {
    final s = session(premium());
    expect(aiError(s, ApiException(429, 'AI_FAIR_USE_EXCEEDED')), contains('fair-use'));
    expect(aiError(s, ApiException(503, 'ai_unavailable')), contains("isn't available"));
  });

  testWidgets('the usage indicator shows the free meter', (tester) async {
    await pump(tester, session(free(used: 1)), const AiUsageIndicator());
    expect(find.text('1 of 2 free AI interactions left'), findsOneWidget);
    expect(tester.widget<LinearProgressIndicator>(find.byType(LinearProgressIndicator)).value, 0.5);
    expect(find.textContaining('Searching and logging food is always free'), findsOneWidget);
  });

  testWidgets('the locked state offers Premium and points to manual logging', (tester) async {
    await pump(tester, session(free(used: 2)), const AiLockedCard(alternative: 'You can still search for foods.'));
    expect(find.text("You've used your free AI interactions"), findsOneWidget);
    expect(find.text('You can still search for foods.'), findsOneWidget);
    expect(find.widgetWithText(FilledButton, 'Go Premium'), findsOneWidget);
  });

  testWidgets('premium-only features are locked for free and unlocked for premium', (tester) async {
    await pump(tester, session(free()), const PremiumFeatureTile(feature: 'customMacroDistribution', titleKey: 'featureCustomMacros'));
    expect(find.byIcon(Icons.lock_outline), findsOneWidget);
    expect(find.text('Premium'), findsOneWidget);

    await pump(tester, session(premium()), const PremiumFeatureTile(feature: 'customMacroDistribution', titleKey: 'featureCustomMacros'));
    expect(find.byIcon(Icons.lock_outline), findsNothing);
    expect(find.text('Included in your plan'), findsOneWidget);
  });

  testWidgets('a quota error shows the upgrade prompt', (tester) async {
    final s = session(free(used: 1), Api(client: MockClient((_) async => http.Response(jsonEncode(free(used: 2)), 200))));
    late BuildContext ctx;
    await pump(
      tester,
      s,
      Builder(
        builder: (c) {
          ctx = c;
          return const SizedBox();
        },
      ),
    );
    final handled = handleAiLimit(ctx, ApiException(402, 'AI_QUOTA_EXCEEDED', {'freeLimit': 2, 'usedInteractions': 2, 'remainingInteractions': 0}));
    await tester.pumpAndSettle();
    expect(find.textContaining('used your 2 free AI interactions'), findsOneWidget);
    await tester.tap(find.text('Not now'));
    await tester.pumpAndSettle();
    expect(await handled, isTrue);
    expect(s.aiAvailable, isFalse);
  });

  testWidgets('the Premium screen always has a back button, and shows test Premium only when the server allows it', (tester) async {
    Future<void> open(Map<String, dynamic> membership) => tester.pumpWidget(
      ChangeNotifierProvider.value(value: session(membership), child: const MaterialApp(home: PaywallScreen())),
    );

    await open({...free(), 'testActivationAvailable': false});
    expect(find.byType(BackButton), findsOneWidget); // even as the first screen, nothing to pop
    expect(find.textContaining('test Premium'), findsNothing);

    await open({...free(), 'testActivationAvailable': true});
    expect(find.text('Activate test Premium (development)'), findsOneWidget);
  });

  group('macro styles', () {
    // Long options are rows, not chips; this reads the selected state from either.
    ({bool selected}) chip(WidgetTester tester, String label) {
      final row = find.widgetWithText(OptionRow, label);
      if (row.evaluate().isNotEmpty) return (selected: tester.widget<OptionRow>(row).selected);
      return (selected: tester.widget<ChoiceChip>(find.widgetWithText(ChoiceChip, label)).selected);
    }

    testWidgets('free members see the non-Balanced styles marked Premium; choosing one opens the upgrade screen', (tester) async {
      await pump(tester, session(free()), ProfileForm(onSaved: (_) {}));
      expect(find.text('Higher protein · Luma Premium'), findsOneWidget);
      expect(find.text('Lower carbohydrate · Luma Premium'), findsOneWidget);
      expect(find.widgetWithText(OptionRow, 'Balanced'), findsOneWidget);

      await tester.ensureVisible(find.text('Higher protein · Luma Premium'));
      await tester.tap(find.text('Higher protein · Luma Premium'));
      await tester.pumpAndSettle();
      expect(find.byType(PaywallScreen), findsOneWidget);
      await tester.pageBack();
      await tester.pumpAndSettle();
      expect(chip(tester, 'Balanced').selected, isTrue);
      expect(chip(tester, 'Higher protein · Luma Premium').selected, isFalse);
    });

    testWidgets('a style chosen earlier stays selected for a free member, with a note that Balanced is used', (tester) async {
      await pump(tester, session(free()), ProfileForm(initial: const {'macroPreference': 'HigherProtein'}, onSaved: (_) {}));
      expect(chip(tester, 'Higher protein · Luma Premium').selected, isTrue);
      expect(find.text('This style is part of Premium. Until then your targets use the Balanced style.'), findsOneWidget);
    });

    testWidgets('premium members can pick any style', (tester) async {
      await pump(tester, session(premium()), ProfileForm(onSaved: (_) {}));
      expect(find.textContaining('· Luma Premium'), findsNothing);
      await tester.ensureVisible(find.text('Higher protein'));
      await tester.tap(find.text('Higher protein'));
      await tester.pump();
      expect(chip(tester, 'Higher protein').selected, isTrue);
    });
  });
}
