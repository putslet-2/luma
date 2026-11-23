import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/onboarding.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

const _approved = {
  'safetyStatus': 'Approved',
  'dailyCalories': 1740,
  'minimumCaloriesInRange': 1650,
  'maximumCaloriesInRange': 1830,
  'proteinGrams': 94,
  'carbohydrateGrams': 211,
  'fatGrams': 58,
  'fibreGrams': 25,
  'explanation': ['Your estimated daily energy needs are about 2040 kcal.'],
};

void main() {
  final requests = <http.Request>[];
  Map<String, dynamic>? storedProfile;
  Map<String, dynamic>? range;

  List<Map<String, dynamic>> puts() => [
    for (final r in requests)
      if (r.method == 'PUT' && r.url.path == '/api/profile') jsonDecode(r.body) as Map<String, dynamic>,
  ];

  Session session() => Session(Api(client: MockClient((req) async {
    requests.add(req);
    final body = switch ((req.method, req.url.path)) {
      ('PUT', '/api/profile') => {'target': _approved},
      ('POST', '/api/nutrition/healthy-weight-range') => range,
      ('GET', '/api/profile') => storedProfile,
      ('GET', '/api/consents') => [
        {'type': 'HealthDataProcessing', 'granted': true},
      ],
      _ => <String, dynamic>{},
    };
    if (body == null) return http.Response('', req.url.path.endsWith('healthy-weight-range') ? 204 : 404);
    return http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
  })))
    ..membership = {'plan': 'Free', 'showAds': false};

  Future<Session> pump(WidgetTester tester, {Map<String, dynamic>? draft}) async {
    tester.view.physicalSize = const Size(375 * 3, 812 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    final s = session()..draftProfile = draft;
    await tester.pumpWidget(ChangeNotifierProvider.value(value: s, child: const MaterialApp(home: OnboardingScreen())));
    await tester.pumpAndSettle();
    return s;
  }

  Future<void> tapText(WidgetTester tester, String text) async {
    FocusManager.instance.primaryFocus?.unfocus();
    await tester.pumpAndSettle();
    final f = find.text(text).last;
    await tester.ensureVisible(f);
    await tester.pumpAndSettle();
    await tester.tap(f);
    await tester.pumpAndSettle();
  }

  setUp(() {
    requests.clear();
    storedProfile = null;
    range = {'minimumKg': 53, 'maximumKg': 70, 'minimumLb': 116, 'maximumLb': 154, 'minimumBmi': 18.5, 'maximumBmi': 24.9, 'olderAdult': false};
  });

  testWidgets('onboarding is five short steps with progress, Back keeps answers, and each step is saved as a draft', (tester) async {
    await pump(tester);
    expect(find.text('Step 1 of 5'), findsOneWidget);
    expect(find.text('About you'), findsOneWidget);
    expect(find.byType(LinearProgressIndicator), findsOneWidget);
    expect(find.text('Back'), findsNothing); // nothing to go back to
    await tester.enterText(find.widgetWithText(TextField, 'First name (optional)'), 'Sam');
    await tapText(tester, 'Next');

    // Step 2: required answers are pointed at, not silently skipped.
    expect(find.text('Step 2 of 5'), findsOneWidget);
    expect(find.text('Your body'), findsOneWidget);
    expect(find.text('For example 165'), findsOneWidget);
    await tapText(tester, 'Next');
    expect(find.text('Step 2 of 5'), findsOneWidget);
    expect(find.text('Luma needs this to work out your plan.'), findsNWidgets(3));

    await tester.enterText(find.widgetWithText(TextField, 'Date of birth'), '13/05/1990');
    await tester.enterText(find.widgetWithText(TextField, 'Height (cm)'), '168');
    await tester.enterText(find.widgetWithText(TextField, 'Current weight (kg)'), '78');
    await tapText(tester, 'Next');
    expect(find.text('Step 3 of 5'), findsOneWidget);

    // Autosave: the first two steps went to the server, marked as not finished.
    expect(puts(), hasLength(2));
    expect(puts().last['firstName'], 'Sam');
    expect(puts().last['measurements'], containsPair('heightCm', 168));
    expect(puts().last['safetyQuestionnaireCompleted'], false);

    // Back keeps what was typed.
    await tapText(tester, 'Back');
    expect(find.text('Step 2 of 5'), findsOneWidget);
    expect(find.widgetWithText(TextField, '168'), findsOneWidget);
    await tapText(tester, 'Next');

    // Step 3: both choices are needed.
    await tapText(tester, 'Next');
    expect(find.text('Please choose one.'), findsNWidgets(2));
    await tapText(tester, 'Lightly active (1–3 days/week)');
    await tapText(tester, 'Lose weight gradually');
    expect(find.text('Please choose one.'), findsNothing);
    await tapText(tester, 'Next');

    // Step 4: all optional; the technical choices are folded away.
    expect(find.text('Step 4 of 5'), findsOneWidget);
    expect(find.text('MACRO STYLE'), findsNothing);
    await tapText(tester, 'More options (optional)');
    expect(find.text('MACRO STYLE'), findsOneWidget);
    await tapText(tester, 'Next');

    // Step 5: the health check must be answered.
    expect(find.text('Step 5 of 5'), findsOneWidget);
    await tapText(tester, 'See my plan');
    expect(find.text('Please answer the safety questions.'), findsOneWidget);
    await tapText(tester, 'None of these apply to me');
    await tapText(tester, 'See my plan');

    final finished = puts().last;
    expect(finished['safetyQuestionnaireCompleted'], true);
    expect(finished['activityLevel'], 'LightlyActive');
    expect(finished['primaryGoal'], 'LoseWeight');
    expect(finished['dateOfBirth'], '1990-05-13');

    // The plan in plain words; the working-out is one tap away.
    expect(find.text('Your plan'), findsOneWidget);
    expect(find.text('About 1740 calories a day'), findsOneWidget);
    expect(find.text('Any day between 1650 and 1830 calories is a good day.'), findsOneWidget);
    expect(find.text('Three simple habits to start'), findsOneWidget);
    expect(find.textContaining('palm-sized'), findsOneWidget);
    expect(find.text('Your estimated daily energy needs are about 2040 kcal.', findRichText: true), findsNothing);
    await tapText(tester, 'How was this worked out?');
    expect(find.textContaining('Your estimated daily energy needs are about 2040 kcal.'), findsOneWidget);
  });

  testWidgets("the phone's back button goes to the previous step", (tester) async {
    await pump(tester);
    await tapText(tester, 'Next');
    expect(find.text('Step 2 of 5'), findsOneWidget);
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();
    expect(find.text('Step 1 of 5'), findsOneWidget);
  });

  testWidgets('a person who left part-way comes back to the first step with a gap, answers kept', (tester) async {
    await pump(
      tester,
      draft: {
        'firstName': 'Sam',
        'measurementSystem': 'Metric',
        'dateOfBirth': '1990-05-13',
        'heightCm': 168,
        'currentWeightKg': 78,
        'safetyQuestionnaireCompleted': false,
        'safetyFlags': [],
      },
    );
    expect(find.text('Step 3 of 5'), findsOneWidget);
    await tapText(tester, 'Back');
    expect(find.widgetWithText(TextField, '13/05/1990'), findsOneWidget);
  });

  Future<void> toGoalStep(WidgetTester tester, {required String dob}) async {
    await pump(
      tester,
      draft: {'measurementSystem': 'Metric', 'dateOfBirth': dob, 'heightCm': 168, 'currentWeightKg': 78, 'safetyQuestionnaireCompleted': false, 'safetyFlags': []},
    );
    expect(find.text('Step 3 of 5'), findsOneWidget);
  }

  testWidgets('the goal weight shows the healthy range for the age and height, and gently flags a goal below it', (tester) async {
    await toGoalStep(tester, dob: '1990-05-13');
    final ask = requests.lastWhere((r) => r.url.path == '/api/nutrition/healthy-weight-range');
    expect(ask.method, 'POST'); // in the body, never the address
    expect(jsonDecode(ask.body), {'dateOfBirth': '1990-05-13', 'heightCm': 168});
    expect(find.text('For your age and height, a healthy weight is about 53–70 kg.'), findsOneWidget);

    final goal = find.widgetWithText(TextField, 'Goal weight in kg (optional)');
    await tester.ensureVisible(goal);
    await tester.enterText(goal, '48');
    await tester.pumpAndSettle();
    expect(find.text('This goal is below the healthy range for your age and height. A goal of at least 53 kg is safer.'), findsOneWidget);
    await tester.enterText(goal, '62');
    await tester.pumpAndSettle();
    expect(find.textContaining('below the healthy range'), findsNothing);

    // Only a note: the person can still go on.
    await tester.enterText(goal, '48');
    await tapText(tester, 'Lightly active (1–3 days/week)');
    await tapText(tester, 'Lose weight gradually');
    await tapText(tester, 'Next');
    expect(find.text('Step 4 of 5'), findsOneWidget);
  });

  testWidgets('"Lose fat and build muscle" is a goal, explained in plain words, and is sent as BodyRecomposition', (tester) async {
    await toGoalStep(tester, dob: '1990-05-13');
    expect(find.textContaining('strength training'), findsNothing);
    await tapText(tester, 'Lightly active (1–3 days/week)');
    await tapText(tester, 'Lose fat and build muscle');
    expect(find.textContaining('smaller calorie cut and more protein'), findsOneWidget);
    await tapText(tester, 'Next');
    expect(find.text('Step 4 of 5'), findsOneWidget);
    expect(puts().last['primaryGoal'], 'BodyRecomposition');
  });

  testWidgets('from 60 the higher range is used and explained', (tester) async {
    range = {'minimumKg': 63, 'maximumKg': 76, 'minimumLb': 139, 'maximumLb': 168, 'minimumBmi': 22, 'maximumBmi': 27, 'olderAdult': true};
    await toGoalStep(tester, dob: '1960-01-01');
    expect(find.text('For your age and height, a healthy weight is about 63–76 kg. From age 60 the healthy range is a little higher.'), findsOneWidget);
  });

  testWidgets('no hint when adult ranges do not apply', (tester) async {
    range = null; // server: 204
    await toGoalStep(tester, dob: '2010-01-01');
    expect(find.textContaining('a healthy weight is about'), findsNothing);
  });

  testWidgets('Edit profile shows the range in pounds for imperial units, and updates when the height changes', (tester) async {
    tester.view.physicalSize = const Size(375 * 3, 812 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session(),
        child: MaterialApp(
          home: Scaffold(
            body: AppPage(
              children: [
                ProfileForm(
                  initial: const {'measurementSystem': 'Imperial', 'dateOfBirth': '1990-05-13', 'heightFeet': 5, 'heightInches': 6, 'safetyQuestionnaireCompleted': true},
                  onSaved: (_) {},
                ),
              ],
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.text('For your age and height, a healthy weight is about 116–154 lb.'), findsOneWidget);
    expect(jsonDecode(requests.last.body), {'dateOfBirth': '1990-05-13', 'heightFeet': 5, 'heightInches': 6});

    await tester.enterText(find.widgetWithText(TextField, '6'), '8');
    await tester.pump(const Duration(milliseconds: 700));
    await tester.pumpAndSettle();
    expect(jsonDecode(requests.last.body), {'dateOfBirth': '1990-05-13', 'heightFeet': 5, 'heightInches': 8});
  });

  test('a profile with the health check unanswered is still onboarding, and is offered back as a draft', () async {
    storedProfile = {'firstName': 'Sam', 'safetyQuestionnaireCompleted': false};
    final s = session();
    await s.refresh();
    expect(s.status, SessionStatus.needsProfile);
    expect(s.draftProfile?['firstName'], 'Sam');

    storedProfile = null; // no profile at all
    await s.refresh();
    expect(s.status, SessionStatus.needsProfile);
    expect(s.draftProfile, isNull);
  });
}
