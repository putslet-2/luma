import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/home.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

/// Bottom-nav labels must stay on one line at every text size and in both languages.
/// The default test font draws every letter as a square, about twice as wide as real text, so this file loads the
/// Roboto the app really uses (shipped with the Flutter SDK). It lives in its own file so other tests keep the strict font.
void main() {
  setUpAll(() async {
    await initializeDateFormatting();
    final root = Platform.environment['FLUTTER_ROOT'];
    if (root == null) return;
    for (final weight in ['Regular', 'Medium']) {
      final file = File('$root/bin/cache/artifacts/material_fonts/Roboto-$weight.ttf');
      if (!file.existsSync()) continue;
      final loader = FontLoader('Roboto')..addFont(Future.value(ByteData.sublistView(file.readAsBytesSync())));
      await loader.load();
    }
  });

  Future<void> pump(WidgetTester tester, String language, double scale) async {
    tester.view.physicalSize = const Size(375 * 3, 812 * 3);
    tester.view.devicePixelRatio = 3;
    addTearDown(tester.view.reset);
    final session = Session(Api(client: MockClient((_) async => http.Response('{}', 404))))
      ..language = language
      ..membership = {'plan': 'Free', 'showAds': false};
    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session,
        child: MaterialApp(
          theme: ThemeData(fontFamily: 'Roboto'),
          builder: (context, w) => MediaQuery(data: MediaQuery.of(context).copyWith(textScaler: TextScaler.linear(scale)), child: w!),
          home: const HomeShell(),
        ),
      ),
    );
    await tester.pumpAndSettle();
  }

  for (final lang in ['en', 'pt-BR']) {
    for (final scale in [1.0, 1.3, 2.0, 3.0]) {
      testWidgets('bottom nav labels stay on one line ($lang, ${scale}x text)', (tester) async {
        await pump(tester, lang, scale);
        final bar = tester.renderObject<RenderBox>(find.byType(NavigationBar));
        final labels = [
          for (final p in tester.allRenderObjects.whereType<RenderParagraph>())
            if (_isInside(p, bar) && p.text.toPlainText().length > 1) p, // icons are one glyph
        ];
        expect(labels.map((p) => p.text.toPlainText()).toSet(), hasLength(5));
        for (final p in labels) {
          final text = p.text.toPlainText();
          final lines = p.getBoxesForSelection(TextSelection(baseOffset: 0, extentOffset: text.length)).map((b) => b.top.round()).toSet();
          expect(lines, hasLength(1), reason: '"$text" wrapped');
          expect(p.debugHasOverflowShader, isFalse, reason: '"$text" was cut off');
          expect(p.textScaler.scale(10) / 10, lessThanOrEqualTo(navMaxTextScale + 1e-9));
        }
      });
    }
  }
}

bool _isInside(RenderObject o, RenderObject ancestor) {
  for (RenderObject? r = o; r != null; r = r.parent) {
    if (r == ancestor) return true;
  }
  return false;
}
