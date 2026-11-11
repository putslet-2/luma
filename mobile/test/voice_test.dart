import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/log_meal.dart';
import 'package:luma/services/voice.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

/// Stands in for the phone's speech recognizer.
class FakeVoice implements VoiceInput {
  String? language;
  bool stopped = false;
  late void Function(String, bool) words;
  late VoidCallback done;
  late void Function(VoiceProblem) problem;

  @override
  Future<void> start({
    required String language,
    required void Function(String text, bool isFinal) onWords,
    required VoidCallback onDone,
    required void Function(VoiceProblem problem) onProblem,
  }) async {
    this.language = language;
    words = onWords;
    done = onDone;
    problem = onProblem;
  }

  @override
  Future<void> stop() async {
    stopped = true;
    done();
  }
}

final _requests = <(String, Map<String, dynamic>?)>[];

final _client = MockClient((req) async {
  _requests.add((req.url.path, req.body.isEmpty ? null : jsonDecode(req.body) as Map<String, dynamic>));
  final Object body = switch (req.url.path) {
    '/api/consents' => [
      {'type': 'HealthDataProcessing', 'granted': true},
      {'type': 'AiCoach', 'granted': true},
    ],
    '/api/meals/recent-foods' || '/api/favourites' => [],
    '/api/meals/daily' => {'meals': []},
    '/api/meals/parse-text' => {'mealType': 'Breakfast', 'items': [], 'warnings': []},
    _ => <String, dynamic>{},
  };
  return http.Response(jsonEncode(body), 200, headers: {'content-type': 'application/json; charset=utf-8'});
});

Future<FakeVoice> _openDescribe(WidgetTester tester, {String language = 'en', double textScale = 1}) async {
  final voice = FakeVoice();
  VoiceInput.instance = voice;
  _requests.clear();
  final session = Session(Api(client: _client))..language = language;
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: session,
      child: MaterialApp(
        theme: lumaTheme(Brightness.light),
        builder: (context, w) => MediaQuery(
          data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(textScale)),
          child: w!,
        ),
        home: const LogMealScreen(mealType: 'Breakfast', date: '2026-11-11'),
      ),
    ),
  );
  await tester.pumpAndSettle();
  final tab = find.text(language == 'en' ? 'Describe' : 'Descrever');
  await tester.ensureVisible(tab); // with large text the tabs scroll sideways
  await tester.pumpAndSettle();
  await tester.tap(tab);
  await tester.pumpAndSettle();
  return voice;
}

String _field(WidgetTester tester) => tester.widget<TextField>(find.byType(TextField)).controller!.text;

void main() {
  testWidgets('speaking fills in the description as words arrive', (tester) async {
    final voice = await _openDescribe(tester);
    await tester.tap(find.text('Speak your meal'));
    await tester.pump();

    expect(voice.language, 'en');
    expect(find.text('Stop listening'), findsOneWidget);
    expect(find.textContaining('Listening…'), findsOneWidget);

    voice.words('two slices of bread', false);
    await tester.pump();
    expect(_field(tester), 'two slices of bread');

    voice.words('two slices of bread with cheese and a coffee with milk', true);
    voice.done();
    await tester.pump();
    expect(_field(tester), 'two slices of bread with cheese and a coffee with milk');
    expect(find.text('Speak your meal'), findsOneWidget); // back to normal
  });

  testWidgets('what you say is checked by you, then sent as text', (tester) async {
    final voice = await _openDescribe(tester);
    await tester.tap(find.text('Speak your meal'));
    await tester.pump();
    voice.words('a banana', true);
    voice.done();
    await tester.pump();

    await tester.tap(find.text('Find foods'));
    await tester.pumpAndSettle();
    final parse = _requests.where((r) => r.$1 == '/api/meals/parse-text').single;
    expect(parse.$2, {'text': 'a banana'});
  });

  testWidgets('spoken words are added after what was already typed', (tester) async {
    final voice = await _openDescribe(tester);
    await tester.enterText(find.byType(TextField), 'Rice and beans');
    await tester.tap(find.text('Speak your meal'));
    await tester.pump();
    voice.words('and a glass of orange juice', true);
    await tester.pump();
    expect(_field(tester), 'Rice and beans, and a glass of orange juice');
  });

  testWidgets('Stop listening stops the microphone', (tester) async {
    final voice = await _openDescribe(tester);
    await tester.tap(find.text('Speak your meal'));
    await tester.pump();
    await tester.tap(find.text('Stop listening'));
    await tester.pump();
    expect(voice.stopped, isTrue);
    expect(find.text('Speak your meal'), findsOneWidget);
  });

  testWidgets('explains when the microphone is not allowed', (tester) async {
    final voice = await _openDescribe(tester);
    await tester.tap(find.text('Speak your meal'));
    await tester.pump();
    voice.problem(VoiceProblem.notAllowed);
    await tester.pump();
    expect(find.textContaining("isn't allowed to use the microphone"), findsOneWidget);
    expect(find.text('Speak your meal'), findsOneWidget);
  });

  testWidgets('listens in Portuguese for Portuguese users', (tester) async {
    final voice = await _openDescribe(tester, language: 'pt-BR');
    await tester.tap(find.text('Falar a refeição'));
    await tester.pump();
    expect(voice.language, 'pt-BR');
  });

  for (final scale in [2.0, 3.0]) {
    testWidgets('Describe with the microphone fits on a small phone at ${scale}x text', (tester) async {
      tester.view.physicalSize = const Size(375 * 3, 812 * 3);
      tester.view.devicePixelRatio = 3;
      addTearDown(tester.view.reset);
      final voice = await _openDescribe(tester, textScale: scale);
      await tester.ensureVisible(find.byIcon(Icons.mic));
      await tester.pumpAndSettle();
      await tester.tap(find.byIcon(Icons.mic));
      await tester.pump();
      expect(find.text('Stop listening'), findsOneWidget);
      voice.words('two slices of bread with cheese and a coffee with milk', false);
      await tester.pump();
      expect(tester.takeException(), isNull);
    });
  }

  test('browser and phone error codes become a clear message', () {
    expect(voiceProblemFor('not-allowed', permanent: true), VoiceProblem.notAllowed); // browser blocked the mic
    expect(voiceProblemFor('error_permission', permanent: true), VoiceProblem.notAllowed);
    expect(voiceProblemFor('no-speech', permanent: false), VoiceProblem.noSpeech);
    expect(voiceProblemFor('error_no_match', permanent: false), VoiceProblem.noSpeech);
    expect(voiceProblemFor('audio-capture', permanent: true), VoiceProblem.unavailable);
    expect(voiceProblemFor('error_busy', permanent: false), isNull);
  });
}
