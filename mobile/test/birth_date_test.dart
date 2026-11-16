import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/logic/birth_date.dart';
import 'package:luma/screens/onboarding.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

void main() {
  final today = DateTime(2026, 11, 13);

  group('parseBirthDate', () {
    test('day first, as people in Brazil and the UK write it, with / . or -', () {
      for (final s in ['13/05/1990', '13.05.1990', '13-05-1990', ' 13/5/1990 ']) {
        expect(parseBirthDate(s, today: today), DateTime(1990, 5, 13), reason: s);
      }
      expect(parseBirthDate('1/2/1990', today: today), DateTime(1990, 2, 1), reason: 'day first, so 1 February');
    });

    test('the ISO form still works', () => expect(parseBirthDate('1990-05-13', today: today), DateTime(1990, 5, 13)));

    test('anything that is not a real past date is refused', () {
      for (final s in ['31/02/1990', '13/13/1990', '00/05/1990', '13/05/90', 'May 1990', '', '13/05/1899', '13/11/2026', '01/01/2030']) {
        expect(parseBirthDate(s, today: today), isNull, reason: s);
      }
    });

    test('a saved date shows day first; something unreadable is shown as it is', () {
      expect(showBirthDate('1990-05-13'), '13/05/1990');
      expect(showBirthDate(null), '');
      expect(showBirthDate('garbage'), 'garbage');
    });
  });

  group('profile form', () {
    late List<http.Request> puts;

    Future<void> pump(WidgetTester tester, {Map<String, dynamic>? initial, String language = 'en'}) async {
      puts = [];
      tester.view.physicalSize = const Size(375 * 3, 812 * 3);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final session = Session(Api(client: MockClient((req) async {
        if (req.method == 'PUT' && req.url.path == '/api/profile') {
          puts.add(req);
          return http.Response(
            jsonEncode({
              'target': {'safetyStatus': 'InsufficientData', 'explanation': <String>[]},
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('{}', 200, headers: {'content-type': 'application/json'});
      })))
        ..language = language
        ..membership = {'plan': 'Free', 'showAds': false};
      await tester.pumpWidget(
        ChangeNotifierProvider.value(
          value: session,
          child: MaterialApp(
            home: Scaffold(body: AppPage(children: [ProfileForm(initial: initial, onSaved: (_) {})])),
          ),
        ),
      );
      await tester.pumpAndSettle();
    }

    Finder dobField() => find.byWidgetPredicate((w) => w is TextField && w.decoration?.labelText == 'Date of birth');

    Future<void> tapText(WidgetTester tester, String text) async {
      await tester.ensureVisible(find.text(text));
      await tester.pumpAndSettle();
      await tester.tap(find.text(text));
      await tester.pumpAndSettle();
    }

    Future<void> answerSafetyAndSave(WidgetTester tester) async {
      FocusManager.instance.primaryFocus?.unfocus(); // close the keyboard first, as a person would
      await tester.pumpAndSettle();
      await tapText(tester, 'None of these apply to me');
      await tapText(tester, 'Save and see my targets');
    }

    testWidgets('a day-first date is sent to the server as 1990-05-13', (tester) async {
      await pump(tester);
      await tester.enterText(dobField(), '13/05/1990');
      await answerSafetyAndSave(tester);
      expect(puts, hasLength(1));
      expect((jsonDecode(puts.single.body) as Map)['dateOfBirth'], '1990-05-13');
    });

    testWidgets('a date that cannot be read is said out loud and nothing is saved', (tester) async {
      await pump(tester);
      await tester.enterText(dobField(), '31/02/1990');
      await answerSafetyAndSave(tester);
      expect(puts, isEmpty, reason: 'it used to be dropped silently and come back as "missing"');
      expect(find.text('Please enter a real date, for example 13/05/1990.'), findsWidgets);

      await tester.enterText(dobField(), '28/02/1990');
      await tester.pump();
      await tapText(tester, 'Save and see my targets');
      expect((jsonDecode(puts.single.body) as Map)['dateOfBirth'], '1990-02-28');
    });

    testWidgets('an empty date is allowed and sent as nothing', (tester) async {
      await pump(tester);
      await answerSafetyAndSave(tester);
      expect((jsonDecode(puts.single.body) as Map)['dateOfBirth'], isNull);
    });

    testWidgets('a saved date is shown day first, with the DD/MM/YYYY hint', (tester) async {
      await pump(tester, initial: const {'dateOfBirth': '1990-05-13'});
      expect(find.widgetWithText(TextField, '13/05/1990'), findsOneWidget);
      expect(tester.widget<TextField>(dobField()).decoration?.hintText, 'DD/MM/YYYY');
    });

    testWidgets('the calendar button opens a date picker', (tester) async {
      await pump(tester);
      await tester.tap(find.byTooltip('Choose on a calendar'));
      await tester.pumpAndSettle();
      expect(find.byType(DatePickerDialog), findsOneWidget);
    });
  });
}
