import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/tabs.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

void main() {
  Future<bool?> open(WidgetTester tester, MockClient client) async {
    final session = Session(Api(client: client, baseUrl: 'https://api.test'));
    bool? result;
    await tester.pumpWidget(ChangeNotifierProvider.value(
      value: session,
      child: MaterialApp(
        home: Builder(
          builder: (context) => TextButton(
            onPressed: () async => result = await showDialog<bool>(context: context, builder: (_) => const DeleteAccountDialog()),
            child: const Text('open'),
          ),
        ),
      ),
    ));
    await tester.tap(find.text('open'));
    await tester.pumpAndSettle();
    return result;
  }

  testWidgets('deleting needs the password; a wrong one keeps the account and says so', (tester) async {
    final sent = <Map<String, dynamic>>[];
    final client = MockClient((req) async {
      expect(req.method, 'DELETE');
      expect(req.url.path, '/api/me');
      final body = jsonDecode(req.body) as Map<String, dynamic>;
      sent.add(body);
      return body['password'] == 'right-password'
          ? http.Response('', 204)
          : http.Response(jsonEncode({'code': 'password_incorrect'}), 403);
    });
    await open(tester, client);

    final delete = find.widgetWithText(FilledButton, 'Delete');
    expect(tester.widget<FilledButton>(delete).onPressed, isNull); // nothing typed yet

    await tester.enterText(find.byType(TextField), 'wrong');
    await tester.pump();
    await tester.tap(delete);
    await tester.pumpAndSettle();
    expect(find.text("That password isn't right."), findsOneWidget);
    expect(find.byType(DeleteAccountDialog), findsOneWidget);

    await tester.enterText(find.byType(TextField), 'right-password');
    await tester.pump();
    await tester.tap(delete);
    await tester.pumpAndSettle();
    expect(find.byType(DeleteAccountDialog), findsNothing);
    expect(sent.map((b) => b['password']), ['wrong', 'right-password']);
  });
}
