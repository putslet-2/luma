import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/api/models.dart';
import 'package:luma/logic/next_action.dart';
import 'package:luma/screens/home.dart';
import 'package:luma/screens/home_dashboard.dart';
import 'package:luma/screens/onboarding.dart';
import 'package:luma/screens/tabs.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

import 'academy_fixture.dart';
import 'reports_fixture.dart';

const _target = {
  'safetyStatus': 'Approved',
  'dailyCalories': 2000,
  'minimumCaloriesInRange': 1900,
  'maximumCaloriesInRange': 2100,
  'proteinGrams': 100,
  'carbohydrateGrams': 250,
  'fatGrams': 65,
  'fibreGrams': 28,
};

Map<String, dynamic> meal(String type, double kcal, {double protein = 10}) => {
  'mealType': type,
  'items': [
    {'id': 'i-$type', 'foodName': 'Food for $type', 'calories': kcal, 'grams': 100, 'proteinGrams': protein},
  ],
  'totals': {'calories': kcal, 'proteinGrams': protein, 'carbohydrateGrams': 30, 'fatGrams': 10, 'fibreGrams': 4},
};

Map<String, dynamic> dashboardJson({
  List<Map<String, dynamic>> meals = const [],
  Map<String, dynamic>? target = _target,
  double kcal = 0,
  double protein = 0,
  double carbs = 0,
  double fat = 0,
  double fibre = 0,
  bool complete = false,
  String level = 'Intermediate',
  String? firstName,
  String? latestDate,
  double? latestKg,
  bool weighedToday = false,
  bool activity = false,
  int activityMinutes = 0,
  double? trend,
  String? lastMealDate,
}) => {
  'target': target,
  'consumed': {'calories': kcal, 'proteinGrams': protein, 'carbohydrateGrams': carbs, 'fatGrams': fat, 'fibreGrams': fibre},
  'withinFlexibleRange': false,
  'meals': {'meals': meals, 'markedComplete': complete},
  'weeklyProgress': null,
  'home': {
    'firstName': firstName,
    'experienceLevel': level,
    'measurementSystem': 'Metric',
    'goal': 'LoseWeight',
    'weight': {'startKg': 82.0, 'startDate': '2026-10-01', 'latestKg': latestKg, 'latestDate': latestDate, 'targetKg': 75.0, 'trendKgPerWeek': trend, 'weighedToday': weighedToday},
    'mealsLoggedToday': meals.length,
    'activityMinutesToday': activityMinutes,
    'activityLoggedToday': activity,
    'lastMealDate': lastMealDate,
  },
};

Dashboard dash({
  List<Map<String, dynamic>> meals = const [],
  Map<String, dynamic>? target = _target,
  double protein = 0,
  bool complete = false,
  String? latestDate,
  bool weighedToday = false,
  bool activity = false,
  String? lastMealDate,
}) => Dashboard.fromJson(dashboardJson(
  lastMealDate: lastMealDate,
  meals: meals,
  target: target,
  protein: protein,
  complete: complete,
  latestDate: latestDate,
  weighedToday: weighedToday,
  activity: activity,
));

DateTime at(int hour) => DateTime(2026, 11, 13, hour, 30);

void main() {
  setUpAll(() => initializeDateFormatting());
  group('next action', () {
    test('without approved targets, the person is pointed to them first', () {
      expect(nextAction(data: dash(target: null), now: at(9)), NextAction.checkTargets);
      expect(nextAction(data: dash(target: {..._target, 'safetyStatus': 'ReferToProfessional', 'dailyCalories': null}), now: at(9)), NextAction.checkTargets);
    });

    test('suggests the meal that fits the time of day', () {
      expect(nextAction(data: dash(), now: at(8)), NextAction.logBreakfast);
      expect(nextAction(data: dash(meals: [meal('Breakfast', 300)]), now: at(12)), NextAction.logLunch);
      expect(nextAction(data: dash(meals: [meal('Breakfast', 300), meal('Lunch', 600)]), now: at(19)), NextAction.logDinner);
    });

    test('asks for a first entry, not a specific meal, when nothing is logged by midday', () {
      expect(nextAction(data: dash(), now: at(12)), NextAction.logFirstMeal);
      expect(nextAction(data: dash(), now: at(16)), NextAction.logFirstMeal);
      expect(nextAction(data: dash(), now: at(19)), NextAction.logFirstMeal);
    });

    test('suggests protein late in the day only when under half the target', () {
      final meals = [meal('Breakfast', 300), meal('Lunch', 600)];
      expect(nextAction(data: dash(meals: meals, protein: 40), now: at(16)), NextAction.addProtein);
      expect(nextAction(data: dash(meals: meals, protein: 50, activity: true), now: at(16)), NextAction.onTrack);
      expect(nextAction(data: dash(meals: meals, protein: 10), now: at(13)), isNot(NextAction.addProtein)); // too early to judge
    });

    test('suggests weighing in at most once a week, and only in the morning', () {
      final breakfast = [meal('Breakfast', 300)];
      expect(nextAction(data: dash(meals: breakfast), now: at(8)), NextAction.weighIn); // never weighed
      expect(nextAction(data: dash(meals: breakfast, latestDate: '2026-11-06'), now: at(8)), NextAction.weighIn); // 7 days ago
      expect(nextAction(data: dash(meals: breakfast, latestDate: '2026-11-10'), now: at(8)), NextAction.onTrack); // 3 days ago
      expect(nextAction(data: dash(meals: breakfast, latestDate: '2026-11-13', weighedToday: true), now: at(8)), NextAction.onTrack);
    });

    test('suggests a little movement in the afternoon when none is recorded', () {
      final meals = [meal('Breakfast', 300, protein: 30), meal('Lunch', 600, protein: 40)];
      expect(nextAction(data: dash(meals: meals, protein: 70), now: at(16)), NextAction.moveABit);
      expect(nextAction(data: dash(meals: meals, protein: 70, activity: true), now: at(16)), NextAction.onTrack);
    });

    test('in the evening, suggests reviewing the day until it is marked complete', () {
      final meals = [meal('Breakfast', 300), meal('Lunch', 600), meal('Dinner', 700)];
      expect(nextAction(data: dash(meals: meals, protein: 80), now: at(21)), NextAction.reviewDay);
      expect(nextAction(data: dash(meals: meals, protein: 80, complete: true), now: at(21)), NextAction.onTrack);
    });

    test('welcomes the person back after 3+ days without meals, never counting missed days', () {
      expect(nextAction(data: dash(lastMealDate: '2026-11-10'), now: at(9)), NextAction.welcomeBack);
      expect(nextAction(data: dash(lastMealDate: '2026-11-11'), now: at(9)), NextAction.logBreakfast);
      expect(nextAction(data: dash(lastMealDate: '2026-11-01', meals: [meal('Breakfast', 300)]), now: at(9)), isNot(NextAction.welcomeBack));
      expect(nextAction(data: dash(), now: at(9)), NextAction.logBreakfast); // brand-new account: nothing to come back to
    });

    test('a meal with no items does not count as logged', () {
      final empty = {...meal('Breakfast', 0), 'items': <Object>[]};
      expect(nextAction(data: dash(meals: [empty]), now: at(8)), NextAction.logBreakfast);
    });

    test('every action has a title and an explanation in both languages', () {
      for (final lang in ['en', 'pt-BR']) {
        final s = Session(Api())..language = lang;
        for (final a in NextAction.values) {
          expect(s.t('next_${a.name}'), isNot('next_${a.name}'), reason: '$lang ${a.name}');
          expect(s.t('next_${a.name}_why'), isNot('next_${a.name}_why'), reason: '$lang ${a.name}');
        }
      }
    });
  });

  test('greeting and default meal follow the local time', () {
    expect(greetingKey(at(6)), 'greetMorning');
    expect(greetingKey(at(13)), 'greetAfternoon');
    expect(greetingKey(at(20)), 'greetEvening');
    expect(greetingKey(at(2)), 'greetEvening');
    expect(mealForHour(7), 'Breakfast');
    expect(mealForHour(12), 'Lunch');
    expect(mealForHour(16), 'Snack');
    expect(mealForHour(19), 'Dinner');
    expect(mealForHour(23), 'Snack');
  });

  // ------------------------------------------------------------------ widgets

  final requests = <http.Request>[];
  late Map<String, dynamic> dashboard;
  late FakeAcademy academy;
  var weightResponse = <String, dynamic>{};

  Session session() => Session(Api(client: MockClient((req) async {
    requests.add(req);
    if (academy.handle(req) case final r?) return r;
    if (FakeReports().handle(req) case final r?) return r;
    final body = switch (req.url.path) {
      '/api/dashboard' => dashboard,
      '/api/profile' => {'measurementSystem': 'Metric', 'experienceLevel': 'Intermediate', 'safetyFlags': [], 'allergies': [], 'dietaryPreferences': []},
      '/api/consents' => [
        {'type': 'HealthDataProcessing', 'granted': true},
      ],
      '/api/fasting' => {'eligibility': 'NotEligible', 'plan': null},
      '/api/weight-entries' => weightResponse,
      _ => <String, dynamic>{},
    };
    return http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
  })))
    ..membership = {'plan': 'Free', 'showAds': false};

  Future<void> pump(WidgetTester tester, Widget child, {Session? s}) async {
    tester.view.physicalSize = const Size(375 * 3, 812 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(ChangeNotifierProvider.value(value: s ?? session(), child: MaterialApp(home: child)));
    await tester.pumpAndSettle();
  }

  setUp(() {
    requests.clear();
    weightResponse = {};
    dashboard = dashboardJson();
    academy = FakeAcademy();
  });

  Widget home(int hour) => Scaffold(body: HomeScreen(active: true, onOpenFood: () {}, now: () => at(hour)));

  testWidgets('Home greets by name and time of day, with the next step', (tester) async {
    dashboard = dashboardJson(firstName: 'Ana');
    await pump(tester, home(8));
    expect(find.text('Good morning, Ana'), findsOneWidget);
    expect(find.text('Log your breakfast'), findsOneWidget);
    expect(find.byTooltip('Profile and settings'), findsOneWidget);
  });

  testWidgets('Home without a name just greets', (tester) async {
    await pump(tester, home(20));
    expect(find.text('Good evening'), findsOneWidget);
  });

  testWidgets('Home doesn\'t mention water, sleep or steps until they are recorded', (tester) async {
    await pump(tester, home(9));
    expect(find.textContaining('ml water'), findsNothing);
    expect(find.textContaining('sleep'), findsNothing);
    expect(find.textContaining('steps'), findsNothing);
  });

  testWidgets('Home shows the habits recorded today', (tester) async {
    (dashboard['home'] as Map<String, dynamic>)['habitsToday'] = {'date': '2026-11-13', 'waterMl': 1500, 'sleepMinutes': 450, 'steps': null};
    await pump(tester, home(9));
    expect(find.text('1,500 ml water'), findsOneWidget);
    expect(find.text('7 h 30 min sleep'), findsOneWidget);
    expect(find.textContaining('steps'), findsNothing);
  });

  testWidgets('the Add menu can record habits and measurements', (tester) async {
    await pump(tester, const HomeShell());
    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Add')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Record habits'));
    await tester.pumpAndSettle();
    expect(find.text('Water (ml)'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();
    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Add')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Record measurements'));
    await tester.pumpAndSettle();
    expect(find.text('Waist (cm)'), findsOneWidget);
  });

  testWidgets('Home never invents a weight: no weigh-in shows a dash, read out as "not recorded"', (tester) async {
    await pump(tester, home(9));
    await tester.scrollUntilVisible(find.text('Your progress'.toUpperCase()), 200, scrollable: find.byType(Scrollable).first);
    expect(find.text('82.0 kg'), findsOneWidget); // start, from the profile
    expect(find.text('–'), findsOneWidget);
    expect(find.byWidgetPredicate((w) => w is Text && w.data == '–' && w.semanticsLabel == 'not recorded'), findsOneWidget);
    expect(find.text('75.0 kg'), findsOneWidget);
    expect(find.text('Your trend appears after two weeks of weigh-ins.'), findsOneWidget);
  });

  testWidgets('Home shows weight change and trend once there are weigh-ins', (tester) async {
    dashboard = dashboardJson(latestKg: 80.6, latestDate: '2026-11-13', weighedToday: true, trend: -0.4);
    await pump(tester, home(9));
    await tester.scrollUntilVisible(find.text('Change since you started: −1.4 kg'), 200, scrollable: find.byType(Scrollable).first);
    expect(find.text('Trend: −0.4 kg per week'), findsOneWidget);
    expect(find.text('Weighed today'), findsOneWidget);
  });

  testWidgets('Home shows the healthy weight range for the age and height under the goal', (tester) async {
    dashboard = dashboardJson();
    (dashboard['home']['weight'] as Map)['healthyRange'] = {'minimumKg': 45, 'maximumKg': 59, 'minimumLb': 100, 'maximumLb': 131, 'olderAdult': false};
    await pump(tester, home(9));
    await tester.scrollUntilVisible(find.text('For your age and height, a healthy weight is about 45–59 kg.'), 200, scrollable: find.byType(Scrollable).first);
    expect(find.text('75.0 kg'), findsOneWidget);
  });

  testWidgets('Home shows no range without one (no height or date of birth, or under 18)', (tester) async {
    await pump(tester, home(9));
    await tester.scrollUntilVisible(find.text('Your progress'.toUpperCase()), 200, scrollable: find.byType(Scrollable).first);
    expect(find.textContaining('a healthy weight is about'), findsNothing);
  });

  group('experience level changes explanations, never numbers', () {
    for (final level in ['Beginner', 'Intermediate', 'Advanced']) {
      testWidgets(level, (tester) async {
        dashboard = dashboardJson(level: level, kcal: 600, protein: 30, carbs: 70, fat: 20, fibre: 8, meals: [meal('Breakfast', 600, protein: 30)]);
        await pump(tester, home(12));
        expect(find.text('1400'), findsOneWidget); // kcal left: identical at every level
        expect(find.text("You've had about 600 of the 2000 calories planned for today."), level == 'Beginner' ? findsOneWidget : findsNothing);
        // Beginners get protein in hands, not grams, and the gram bars are folded away; Quick actions are for others.
        expect(find.textContaining('palm-sized'), level == 'Beginner' ? findsOneWidget : findsNothing);
        expect(find.text('See all nutrients'), level == 'Beginner' ? findsOneWidget : findsNothing);
        expect(find.text('Quick actions'.toUpperCase()), level == 'Beginner' ? findsNothing : findsOneWidget);
        expect(find.textContaining('Energy eaten:'), level == 'Advanced' ? findsOneWidget : findsNothing);
        expect(find.textContaining('Remaining: 70 g protein · 180 g carbohydrate · 45 g fat · 20 g fibre'), level == 'Advanced' ? findsOneWidget : findsNothing);
      });
    }

    testWidgets('Beginner nutrient bars open and close under "See all nutrients"', (tester) async {
      dashboard = dashboardJson(level: 'Beginner', kcal: 600, protein: 30, carbs: 70, fat: 20, fibre: 8, meals: [meal('Breakfast', 600, protein: 30)]);
      await pump(tester, home(12));
      expect(find.byType(NutrientBar), findsNothing);
      await tester.scrollUntilVisible(find.text('See all nutrients'), 200, scrollable: find.byType(Scrollable).first);
      await tester.tap(find.text('See all nutrients'));
      await tester.pumpAndSettle();
      expect(find.byType(NutrientBar), findsWidgets);
      await tester.tap(find.text('Hide nutrients'));
      await tester.pumpAndSettle();
      expect(find.byType(NutrientBar), findsNothing);
    });

    testWidgets('advanced percentages are shares of the energy eaten', (tester) async {
      // 30 g protein = 120 kcal, 70 g carbs = 280 kcal, 20 g fat = 180 kcal; total 580.
      dashboard = dashboardJson(level: 'Advanced', kcal: 580, protein: 30, carbs: 70, fat: 20, meals: [meal('Breakfast', 580)]);
      await pump(tester, home(12));
      expect(find.text('Energy eaten: 21% protein · 48% carbohydrate · 31% fat'), findsOneWidget);
    });
  });

  testWidgets('"Why does this matter?" lists Academy lessons that open the full lesson', (tester) async {
    await pump(tester, home(12));
    await tester.scrollUntilVisible(find.text('Why does this matter?'), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Why does this matter?'));
    await tester.pumpAndSettle();
    expect(find.text('What is a calorie?'), findsOneWidget);
    expect(find.text('Written by the Luma team. Not yet reviewed by a registered dietitian.'), findsOneWidget);
    await tester.tap(find.text('What is a calorie?'));
    await tester.pumpAndSettle();
    expect(find.textContaining('A calorie (kcal) is a unit of energy.'), findsOneWidget);
  });

  testWidgets('navigation: Home · Food · Add · Progress · Learn; Add opens a menu, not a page', (tester) async {
    await pump(tester, const HomeShell());
    for (final label in ['Home', 'Food', 'Add', 'Progress', 'Learn']) {
      expect(find.descendant(of: find.byType(NavigationBar), matching: find.text(label)), findsOneWidget);
    }
    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Add')));
    await tester.pumpAndSettle();
    expect(find.text('What would you like to add?'), findsOneWidget);
    for (final item in ['Add food', 'Scan barcode', 'Take photo', 'Record weight', 'Record activity', 'Record habits', 'Record measurements', 'Ask Coach']) {
      expect(find.descendant(of: find.byType(BottomSheet), matching: find.text(item)), findsOneWidget, reason: item);
    }
    expect(tester.widget<NavigationBar>(find.byType(NavigationBar)).selectedIndex, 0); // still on Home

    await tester.tap(find.descendant(of: find.byType(BottomSheet), matching: find.text('Record weight')));
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField), '80,480,4');
    await tester.tap(find.widgetWithText(FilledButton, 'Save'));
    await tester.pumpAndSettle();
    expect(find.text('Enter your weight as a number, for example 72.5.'), findsOneWidget); // says what to fix
    expect(requests.where((r) => r.method == 'POST' && r.url.path == '/api/weight-entries'), isEmpty);
    await tester.enterText(find.byType(TextField), '80,4');
    await tester.tap(find.widgetWithText(FilledButton, 'Save'));
    await tester.pumpAndSettle();
    final post = requests.lastWhere((r) => r.method == 'POST' && r.url.path == '/api/weight-entries');
    expect(jsonDecode(post.body), {'date': isoDate(DateTime.now()), 'weight': 80.4, 'unit': 'Metric'});
    expect(find.text('Weight recorded'), findsOneWidget);

    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Learn')));
    await tester.pumpAndSettle();
    expect(find.text('Luma Academy'), findsOneWidget);
    expect(find.text('What is a calorie?'), findsOneWidget); // where to start

    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Food')));
    await tester.pumpAndSettle();
    expect(find.text('Food diary'), findsOneWidget);
  });

  testWidgets('weighing in again the same day says it corrected the earlier weight, with Undo', (tester) async {
    weightResponse = {'id': 'w1', 'date': isoDate(DateTime.now()), 'weightKg': 78.6, 'weightLb': 173.3, 'previousWeightKg': 87.6};
    await pump(tester, const HomeShell());
    await tester.tap(find.descendant(of: find.byType(NavigationBar), matching: find.text('Add')));
    await tester.pumpAndSettle();
    await tester.tap(find.descendant(of: find.byType(BottomSheet), matching: find.text('Record weight')));
    await tester.pumpAndSettle();
    expect(find.text('One weigh-in a day: saving again today corrects it.'), findsOneWidget);
    // Cancel and Save sit side by side.
    expect(tester.getTopLeft(find.text('Cancel')).dy, closeTo(tester.getTopLeft(find.text('Save')).dy, 4));
    await tester.enterText(find.byType(TextField), '78,6');
    await tester.tap(find.widgetWithText(FilledButton, 'Save'));
    await tester.pumpAndSettle();
    expect(find.text("Today's weight updated to 78.6 kg (was 87.6 kg)"), findsOneWidget);
    await tester.tap(find.text('Undo'));
    await tester.pumpAndSettle();
    final undo = requests.where((r) => r.method == 'POST' && r.url.path == '/api/weight-entries').last;
    expect(jsonDecode(undo.body), {'date': isoDate(DateTime.now()), 'weight': 87.6, 'unit': 'Metric'});
  });

  testWidgets('removing a logged item asks first; cancelling keeps it', (tester) async {
    final item = MealItem.fromJson({'id': 'item-1', 'foodName': 'Banana', 'calories': 89, 'grams': 100});
    await pump(tester, Scaffold(body: EditItemSheet(item: item)));
    await tester.scrollUntilVisible(find.widgetWithText(TextButton, 'Remove'), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.widgetWithText(TextButton, 'Remove'));
    await tester.pumpAndSettle();
    expect(find.text('Remove this item?'), findsOneWidget);
    expect(find.text('Banana will be removed from this meal.'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();
    expect(requests.where((r) => r.method == 'DELETE'), isEmpty);

    await tester.tap(find.widgetWithText(TextButton, 'Remove'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Remove'));
    await tester.pumpAndSettle();
    expect(requests.where((r) => r.method == 'DELETE').single.url.path, '/api/meals/items/item-1');
  });

  testWidgets('the profile form sends first name and experience level (new users start as Beginner)', (tester) async {
    await pump(tester, Scaffold(body: SingleChildScrollView(child: ProfileForm(onSaved: (_) {}))));
    await tester.enterText(find.widgetWithText(TextField, 'First name (optional)'), '  Bia ');
    await tester.scrollUntilVisible(find.text('None of these apply to me'), 300, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('None of these apply to me'));
    await tester.scrollUntilVisible(find.text('Save and see my targets'), 300, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Save and see my targets'));
    await tester.pumpAndSettle();
    final body = jsonDecode(requests.lastWhere((r) => r.url.path == '/api/profile' && r.method == 'PUT').body) as Map<String, dynamic>;
    expect(body['firstName'], 'Bia');
    expect(body['experienceLevel'], 'Beginner');
  });

  testWidgets('editing keeps the saved level; clearing the name sends empty to remove it', (tester) async {
    await pump(
      tester,
      Scaffold(body: SingleChildScrollView(child: ProfileForm(initial: const {'firstName': 'Bia', 'experienceLevel': 'Advanced', 'safetyQuestionnaireCompleted': true}, onSaved: (_) {}))),
    );
    await tester.enterText(find.widgetWithText(TextField, 'First name (optional)'), '');
    await tester.scrollUntilVisible(find.text('Save and see my targets'), 300, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Save and see my targets'));
    await tester.pumpAndSettle();
    final body = jsonDecode(requests.lastWhere((r) => r.url.path == '/api/profile' && r.method == 'PUT').body) as Map<String, dynamic>;
    expect(body['firstName'], '');
    expect(body['experienceLevel'], 'Advanced');
  });

  testWidgets('Settings changes the level without touching the profile', (tester) async {
    await pump(tester, const Scaffold(body: SettingsScreen()));
    await tester.scrollUntilVisible(find.text('Beginner: explain things simply'), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Beginner: explain things simply'));
    await tester.pumpAndSettle();
    final put = requests.where((r) => r.method == 'PUT').single;
    expect(put.url.path, '/api/profile/experience-level');
    expect(jsonDecode(put.body), {'experienceLevel': 'Beginner'});
    expect(find.text("Saved. Your targets haven't changed."), findsOneWidget);
  });
}
