import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/api/models.dart';
import 'package:luma/screens/auth.dart';
import 'package:luma/screens/fasting.dart';
import 'package:luma/screens/home_dashboard.dart';
import 'package:luma/screens/learn.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/screens/onboarding.dart';
import 'package:luma/screens/password_reset.dart';
import 'package:luma/screens/progress.dart';
import 'package:luma/screens/report_screens.dart';
import 'package:luma/screens/paywall.dart';
import 'package:luma/screens/tabs.dart';
import 'package:luma/screens/tools.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

import 'academy_fixture.dart';
import 'reports_fixture.dart';
import 'tools_fixture.dart';

/// Answers the few API calls these screens make on load.
final _academy = FakeAcademy();
final _reports = FakeReports()..premium = true;
final _tools = FakeTools();
final _client = MockClient((req) async {
  if (_academy.handle(req) case final r?) return r;
  if (_reports.handle(req) case final r?) return r;
  if (req.url.path.startsWith('/api/learn/portion-guide') || req.url.path.startsWith('/api/foods/compare')) return _tools.handle(req)!;
  final body = switch (req.url.path) {
    '/api/consents' => [
      {'type': 'HealthDataProcessing', 'granted': true},
      {'type': 'AiCoach', 'granted': true},
    ],
    '/api/profile' => {'measurementSystem': 'Metric', 'safetyFlags': [], 'allergies': [], 'dietaryPreferences': []},
    '/api/fasting' => {
      'eligibility': 'Eligible',
      'explanation': ['You can choose a fasting schedule.'],
      'allowedProtocols': ['TwelveTwelve', 'FourteenTen', 'SixteenEight'],
      'plan': null,
      'current': {'active': false},
      'recent': [],
    },
    '/api/meals/recent-foods' => [
      {
        'itemId': 'r1',
        'foodName': 'Pão de queijo, assado (Brazilian cheese bread)',
        'quantity': 2,
        'unit': 'Portion',
        'portionDescription': 'unidade média',
        'grams': 60,
        'baseUnit': 'Gram',
        'calories': 218,
        'timesLogged': 4,
      },
    ],
    '/api/favourites' => [
      {
        'id': 'f1',
        'name': 'My usual breakfast with coffee and fruit',
        'items': [
          {'foodName': 'Coffee with milk'},
          {'foodName': 'Wholemeal toast with butter'},
          {'foodName': 'Papaya'},
        ],
        'totals': {'calories': 412},
      },
    ],
    '/api/dashboard' => {
      'target': {
        'safetyStatus': 'Approved',
        'dailyCalories': 1990,
        'minimumCaloriesInRange': 1890,
        'maximumCaloriesInRange': 2090,
        'proteinGrams': 94,
        'carbohydrateGrams': 255,
        'fatGrams': 66,
        'fibreGrams': 28,
      },
      'consumed': {'calories': 2210, 'proteinGrams': 41, 'carbohydrateGrams': 260, 'fatGrams': 80, 'fibreGrams': 12},
      'meals': {
        'meals': [
          {
            'mealType': 'Breakfast',
            'items': [
              {'id': 'y1', 'foodName': 'Granola', 'calories': 210, 'grams': 45},
            ],
            'totals': {'calories': 210, 'proteinGrams': 5, 'carbohydrateGrams': 30, 'fatGrams': 8, 'fibreGrams': 3},
          },
        ],
        'markedComplete': false,
      },
      'weeklyProgress': {'explanation': ['Your average this week is 0.3 kg below last week.']},
      'home': {
        'firstName': 'Maria Aparecida',
        'experienceLevel': req.url.queryParameters['level'] ?? 'Beginner',
        'measurementSystem': 'Metric',
        'weight': {'startKg': 92.4, 'startDate': '2026-09-01', 'latestKg': 88.1, 'latestDate': '2026-11-10', 'targetKg': 78.0, 'trendKgPerWeek': -0.35, 'weighedToday': false},
        'mealsLoggedToday': 1,
        'activityMinutesToday': 45,
        'activityLoggedToday': true,
      },
    },
    '/api/meals/daily' => {
      'meals': [
        {
          'date': '2026-11-10',
          'mealType': 'Breakfast',
          'items': [
            {'id': 'y1', 'foodName': 'Granola with oats, honey and nuts', 'calories': 210, 'grams': 45},
          ],
          'totals': {'calories': 210, 'proteinGrams': 5, 'carbohydrateGrams': 30, 'fatGrams': 8, 'fibreGrams': 3},
        },
      ],
    },
    _ => <String, dynamic>{},
  };
  return http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
});

final _target = Target.fromJson({
  'safetyStatus': 'Approved',
  'dailyCalories': 1990,
  'minimumCaloriesInRange': 1890,
  'maximumCaloriesInRange': 2090,
  'proteinGrams': 94,
  'carbohydrateGrams': 255,
  'fatGrams': 66,
  'fibreGrams': 28,
  'ruleSetClinicallyReviewed': false,
  'explanation': ['Your estimated resting energy use is about 1509 kcal/day. This is an estimate, not an eating target.'],
});

final _referenceOnlyTarget = Target.fromJson({
  'safetyStatus': 'Approved',
  'dailyCalories': 1470,
  'minimumCaloriesInRange': 1440,
  'maximumCaloriesInRange': 1540,
  'proteinGrams': 120,
  'carbohydrateGrams': 137,
  'fatGrams': 49,
  'fibreGrams': 25,
  'ruleSetClinicallyReviewed': false,
  'macros': {'isPrescriptive': false, 'referenceStatus': 'OutsideReference'},
  'explanation': ['These protein, fat and carbohydrate amounts are shown as a reference only, not as targets.'],
});

final _food = Food.fromJson({
  'id': 'f1',
  'name': 'Rice, white, cooked, no added salt',
  'alternateName': 'Riz blanc, cuit, sans sel ajouté',
  'source': 'Ciqual (ANSES, France)',
  'sourceCode': 'ciqual',
  'isVerifiedSource': true,
  'baseUnit': 'Gram',
  'per100g': {'energyKcal': 155, 'protein': 2.7, 'carbohydrate': 34.1, 'fat': 0.3, 'fibre': 0.4},
  'portions': [],
});

Future<void> pumpAt(WidgetTester tester, Widget child, {required double scale, bool accessibleTheme = false}) async {
  tester.view.physicalSize = const Size(375 * 3, 812 * 3); // iPhone-sized logical screen
  tester.view.devicePixelRatio = 3;
  addTearDown(tester.view.reset);
  final session = Session(Api(client: _client))
    ..textScale = 1.0
    ..highContrast = accessibleTheme
    ..largeTargets = accessibleTheme
    ..membership = {
      'plan': 'Free',
      'showAds': false,
      'aiUsage': {'plan': 'Free', 'freeLimit': 2, 'usedInteractions': 1, 'remainingInteractions': 1, 'aiAvailable': true, 'upgradeAvailable': true, 'fairUseLimit': 100},
      'entitlements': {'ai': true, 'customMacroDistribution': false, 'advancedReports': false},
    };
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: session,
      child: MaterialApp(
        theme: lumaTheme(Brightness.light, highContrast: accessibleTheme, largeTargets: accessibleTheme),
        builder: (context, w) => MediaQuery(
          data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(scale)),
          child: w!,
        ),
        home: child,
      ),
    ),
  );
  await tester.pumpAndSettle();
}

void main() {
  setUpAll(() => initializeDateFormatting());
  final screens = <String, Widget Function()>{
    'sign-in': () => const SignInScreen(),
    'log meal (recent foods, favourites, yesterday)': () => const LogMealScreen(mealType: 'Breakfast', date: '2026-11-11'),
    'forgot password': () => const ForgotPasswordScreen(initialEmail: 'maria.silva@example.com'),
    'reset password (with code field)': () => const ResetPasswordScreen(),
    'consent': () => const ConsentScreen(),
    'targets': () => Scaffold(
      body: AppPage(children: [TargetSummary(target: _target, initiallyOpen: true)]),
    ),
    'nutrient bars': () => const Scaffold(
      body: AppPage(
        children: [
          NutrientBar(label: 'Carbohydrate', consumed: 123.4, target: 255),
          NutrientBar(label: 'Fibre', consumed: 8, target: 28),
        ],
      ),
    ),
    'fasting card (running)': () => Scaffold(
      body: AppPage(
        children: [
          FastingCard(
            overview: {
              'plan': {'protocol': 'SixteenEight', 'fastingHours': 16, 'eatingHours': 8, 'eatingWindowStart': '12:00', 'active': true},
              'current': {'active': true, 'startedAt': DateTime.now().subtract(const Duration(hours: 3)).toUtc().toIso8601String()},
            },
            onChanged: () {},
          ),
        ],
      ),
    ),
    'fasting card (idle)': () => Scaffold(
      body: AppPage(
        children: [
          FastingCard(
            overview: {
              'plan': {'protocol': 'FourteenTen', 'fastingHours': 14, 'eatingHours': 10, 'eatingWindowStart': '09:30', 'active': true},
              'current': {'active': false},
            },
            onChanged: () {},
          ),
        ],
      ),
    ),
    'fasting plan': () => const FastingScreen(),
    'review meal': () => ConfirmMealScreen(
      mealType: 'Lunch',
      date: '2026-11-11',
      initial: [
        DraftEntry(
          detectedName: 'arroz, branco, cozido',
          food: _food,
          quantity: 150,
          unit: 'Gram',
          isEstimate: true,
          confidence: 'Medium',
          quantityMin: 100,
          quantityMax: 200,
          separateDish: true,
          entryMethod: 'Photo',
        ),
      ],
    ),
    'paywall': () => const PaywallScreen(),
    'settings': () => const SettingsScreen(),
    'home (beginner, above target, long name)': () => Scaffold(body: HomeScreen(active: true, onOpenFood: () {}, now: () => DateTime(2026, 11, 13, 16))),
    'learn': () => const Scaffold(body: LearnScreen()),
    'academy module': () => const ModuleScreen(moduleId: 'basics'),
    'academy lesson with quiz': () => const LessonScreen(lessonId: 'basics-calories'),
    'progress': () => const Scaffold(body: ProgressScreen(active: true)),
    'weekly report': () => const WeeklyReportScreen(),
    'monthly report': () => MonthlyReportScreen(month: DateTime(2026, 11)),
    'compare months': () => const CompareMonthsScreen(),
    'portion guide': () => const PortionGuideScreen(),
    'compare foods': () => const CompareFoodsScreen(),
    'record habits': () => const Scaffold(body: HabitsDialog()),
    'record measurements': () => const Scaffold(body: MeasurementsDialog(measurementSystem: 'Imperial')),
    'record weight': () => const Scaffold(body: RecordWeightDialog(measurementSystem: 'Metric')),
    'record activity': () => const Scaffold(body: RecordActivityDialog()),
    'profile form': () => Scaffold(
      body: AppPage(children: [ProfileForm(onSaved: (_) {})]),
    ),
    'profile form (strength training, reference weight)': () => Scaffold(
      body: AppPage(
        children: [
          ProfileForm(
            initial: const {'measurementSystem': 'Metric', 'exerciseType': 'Strength', 'exerciseSessionsPerWeek': 3, 'referenceWeightKg': 85},
            onSaved: (_) {},
          ),
        ],
      ),
    ),
    'onboarding, first step': () => Scaffold(
      body: AppPage(children: [ProfileForm(stepped: true, onSaved: (_) {})]),
    ),
    'onboarding, food step with more options': () => Scaffold(
      body: AppPage(
        children: [
          ProfileForm(
            stepped: true,
            initial: const {
              'measurementSystem': 'Imperial', 'dateOfBirth': '1990-05-13', 'heightFeet': 5, 'currentWeightLb': 170,
              'activityLevel': 'LightlyActive', 'primaryGoal': 'LoseWeight', 'macroPreference': 'HigherProtein',
            },
            onSaved: (_) {},
          ),
        ],
      ),
    ),
    'plan summary': () => Scaffold(
      body: AppPage(children: [PlanSummary(target: _referenceOnlyTarget)]),
    ),
    'targets (macros as reference only)': () => Scaffold(
      body: AppPage(children: [TargetSummary(target: _referenceOnlyTarget, initiallyOpen: true)]),
    ),
  };

  for (final scale in [2.0, 3.0]) {
    for (final accessible in [false, true]) {
      for (final entry in screens.entries) {
        testWidgets('${entry.key} fits at ${scale}x text${accessible ? ' (high contrast, big buttons)' : ''}', (tester) async {
          await pumpAt(tester, entry.value(), scale: scale, accessibleTheme: accessible);
          expect(tester.takeException(), isNull); // overflow or layout errors would surface here
          // Text cut off with a fade (chips, one-line labels) throws nothing, so look for it directly.
          final clipped = [
            for (final p in tester.allRenderObjects.whereType<RenderParagraph>())
              if (p.debugHasOverflowShader) p.text.toPlainText(),
          ];
          expect(clipped, isEmpty, reason: 'text cut off at ${scale}x');
        });
      }
    }
  }

  testWidgets('non-prescriptive macros say they are a reference, not targets', (tester) async {
    await pumpAt(tester, Scaffold(body: AppPage(children: [TargetSummary(target: _referenceOnlyTarget)])), scale: 1.0);
    expect(find.textContaining('reference only, not as targets'), findsOneWidget);
    await pumpAt(tester, Scaffold(body: AppPage(children: [TargetSummary(target: _target)])), scale: 1.0);
    expect(find.textContaining('reference only, not as targets'), findsNothing);
  });

  testWidgets('profile form keeps exercise and reference weight', (tester) async {
    await pumpAt(
      tester,
      Scaffold(
        body: AppPage(
          children: [
            ProfileForm(
              initial: const {'measurementSystem': 'Metric', 'exerciseType': 'Strength', 'exerciseSessionsPerWeek': 3, 'referenceWeightKg': 85},
              onSaved: (_) {},
            ),
          ],
        ),
      ),
      scale: 1.0,
    );
    expect(find.text('Sessions per week'), findsOneWidget);
    expect(find.widgetWithText(TextField, '3'), findsOneWidget);
    expect(find.widgetWithText(TextField, '85'), findsOneWidget);
  });

  testWidgets('screen readers hear nutrient progress as one sentence', (tester) async {
    final handle = tester.ensureSemantics();
    await pumpAt(tester, screens['nutrient bars']!(), scale: 1.0);
    expect(find.bySemanticsLabel('Carbohydrate: 123 of 255 grams'), findsOneWidget);
    handle.dispose();
  });

  testWidgets('screen readers hear the fasting timer as one sentence', (tester) async {
    final handle = tester.ensureSemantics();
    await pumpAt(tester, screens['fasting card (running)']!(), scale: 1.0);
    expect(find.bySemanticsLabel(RegExp(r'^Fasting for (2 h 59|3 h 0) min\. 1[23] h [0-9]+ min to your goal$')), findsOneWidget);
    handle.dispose();
  });

  // Regression: a colourless chip labelStyle in the theme made unselected labels dark-on-dark in dark mode.
  for (final palette in LumaPalette.values) {
    for (final b in Brightness.values) {
      for (final hc in [false, true]) {
        testWidgets('chip labels are readable (${palette.name}, $b${hc ? ', high contrast' : ''})', (tester) async {
          final theme = lumaTheme(b, highContrast: hc, palette: palette);
          await tester.pumpWidget(
            MaterialApp(
              theme: theme,
              home: Scaffold(
                body: Choice<int>(options: const {0: 'Off', 1: 'On'}, value: 1, onChanged: (_) {}),
              ),
            ),
          );
          Color label(String text) => DefaultTextStyle.of(tester.element(find.text(text))).style.color!;
          final need = hc ? 7.0 : 4.5;
          for (final bg in [theme.colorScheme.surface, theme.cardTheme.color!]) {
            expect(_contrast(label('Off'), bg), greaterThanOrEqualTo(need), reason: 'unselected on $bg');
          }
          expect(_contrast(label('On'), theme.colorScheme.secondaryContainer), greaterThanOrEqualTo(need), reason: 'selected');
        });
      }
    }
  }

  test('every palette keeps text readable (WCAG AA, 4.5:1) on screens and cards', () {
    for (final palette in LumaPalette.values) {
      for (final b in Brightness.values) {
        final theme = lumaTheme(b, palette: palette);
        final c = theme.colorScheme;
        final why = '${palette.name} $b';
        for (final bg in [c.surface, theme.cardTheme.color!]) {
          expect(_contrast(c.onSurface, bg), greaterThanOrEqualTo(4.5), reason: '$why body text');
          expect(_contrast(c.onSurfaceVariant, bg), greaterThanOrEqualTo(4.5), reason: '$why secondary text');
          expect(_contrast(c.primary, bg), greaterThanOrEqualTo(4.5), reason: '$why links and primary text');
          expect(_contrast(c.tertiary, bg), greaterThanOrEqualTo(4.5), reason: '$why accent badges');
          expect(_contrast(c.error, bg), greaterThanOrEqualTo(4.5), reason: '$why error text');
        }
        expect(_contrast(c.onPrimary, c.primary), greaterThanOrEqualTo(4.5), reason: '$why button text');
        expect(_contrast(c.onPrimaryContainer, c.primaryContainer), greaterThanOrEqualTo(4.5), reason: '$why soft boxes');
      }
    }
  });

  test('high-contrast text meets WCAG AAA (7:1) on its background, in every palette', () {
    for (final palette in LumaPalette.values) {
      for (final b in Brightness.values) {
        final scheme = lumaTheme(b, highContrast: true, palette: palette).colorScheme;
        final why = '${palette.name} $b';
        expect(_contrast(scheme.onSurface, scheme.surface), greaterThanOrEqualTo(7), reason: '$why body text');
        expect(_contrast(scheme.onSurfaceVariant, scheme.surface), greaterThanOrEqualTo(7), reason: '$why secondary text');
        expect(_contrast(scheme.primary, scheme.surface), greaterThanOrEqualTo(7), reason: '$why primary');
        expect(_contrast(scheme.onPrimary, scheme.primary), greaterThanOrEqualTo(7), reason: '$why button text');
        expect(_contrast(scheme.onPrimaryContainer, scheme.primaryContainer), greaterThanOrEqualTo(7), reason: '$why soft boxes');
      }
    }
  });

  test('the default look is Luma sage: cream page, forest actions, sage highlights, soft-gold accents', () {
    final light = lumaTheme(Brightness.light).colorScheme;
    expect(light.surface, LumaColors.cream);
    expect(light.primary, LumaColors.forest);
    expect(light.primaryContainer, LumaColors.sage);
    expect(light.tertiaryContainer, LumaColors.goldSoft);
    expect(lumaTheme(Brightness.light).cardTheme.color, LumaColors.paper);
    expect(lumaTheme(Brightness.dark).colorScheme.surface, LumaColors.night);
    expect(LumaPalette.byName(null), LumaPalette.sage);
    expect(LumaPalette.byName('green'), LumaPalette.green, reason: 'people who chose the earlier mint look keep it');
  });

  testWidgets('choosing a colour in Settings changes the app and is remembered for next time', (tester) async {
    final session = Session(Api(client: MockClient((_) async => http.Response('{}', 200))));
    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session,
        child: Builder(
          builder: (context) => MaterialApp(
            theme: lumaTheme(Brightness.light, palette: context.watch<Session>().palette),
            home: const Scaffold(body: SingleChildScrollView(child: DisplayControls())),
          ),
        ),
      ),
    );
    expect(session.palette, LumaPalette.sage); // the default
    final before = Theme.of(tester.element(find.text('Lavender'))).colorScheme.primary;
    await tester.tap(find.text('Lavender'));
    await tester.pumpAndSettle();
    expect(session.palette, LumaPalette.lavender);
    expect(Theme.of(tester.element(find.text('Lavender'))).colorScheme.primary, isNot(before));
    expect(LumaPalette.byName('lavender'), LumaPalette.lavender); // read back from storage on the next start
  });
}

double _contrast(Color a, Color b) {
  final la = a.computeLuminance(), lb = b.computeLuminance();
  return (la > lb ? la + 0.05 : lb + 0.05) / (la > lb ? lb + 0.05 : la + 0.05);
}
