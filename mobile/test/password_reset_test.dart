import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/screens/auth.dart';
import 'package:luma/screens/password_reset.dart';
import 'package:luma/state/session.dart';
import 'package:luma/ui/widgets.dart';
import 'package:provider/provider.dart';

const _code = 'abcdefghijklmnopqrstuvwxyz0123456789ABCDEFG';

class _Server {
  final calls = <(String, Map<String, dynamic>)>[];
  int resetStatus = 200;

  late final client = MockClient((req) async {
    final body = req.body.isEmpty ? <String, dynamic>{} : jsonDecode(req.body) as Map<String, dynamic>;
    calls.add((req.url.path, body));
    return switch (req.url.path) {
      '/api/auth/forgot-password' => http.Response('', 202),
      '/api/auth/reset-password' when resetStatus != 200 => http.Response(jsonEncode({'code': 'reset_link_invalid'}), resetStatus),
      '/api/auth/reset-password' => http.Response(jsonEncode({'accessToken': 'new-token', 'expiresAt': '2026-11-18T00:00:00Z', 'userId': 'u1'}), 200),
      '/api/consents' => http.Response(jsonEncode([]), 200),
      _ => http.Response('{}', 200),
    };
  });
}

Future<Session> _pump(WidgetTester tester, _Server server, Widget home) async {
  FlutterSecureStorage.setMockInitialValues({});
  final session = Session(Api(client: server.client));
  await tester.pumpWidget(
    ChangeNotifierProvider.value(
      value: session,
      child: MaterialApp(theme: lumaTheme(Brightness.light), home: home),
    ),
  );
  await tester.pumpAndSettle();
  return session;
}

void main() {
  testWidgets('sign-in shows "Forgot password?" and sends the reset email', (tester) async {
    final server = _Server();
    await _pump(tester, server, const SignInScreen());
    expect(find.text('Forgot password?'), findsNothing); // only in sign-in mode, not "create account"

    await tester.tap(find.text('I already have an account'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextField, 'Email'), ' Maria@Example.com ');
    await tester.tap(find.text('Forgot password?'));
    await tester.pumpAndSettle();

    expect(find.text('Reset your password'), findsOneWidget);
    expect(find.widgetWithText(TextField, 'Maria@Example.com'), findsOneWidget); // carried over
    await tester.tap(find.text('Send me a link'));
    await tester.pumpAndSettle();

    expect(server.calls.single.$1, '/api/auth/forgot-password');
    expect(server.calls.single.$2, {'email': 'Maria@Example.com'});
    expect(find.text('Check your email'), findsOneWidget);
    expect(find.textContaining('Maria@Example.com'), findsOneWidget);
    expect(find.text('I have a code'), findsOneWidget);
  });

  testWidgets('new password must match and be 10+ characters', (tester) async {
    final server = _Server();
    await _pump(tester, server, const ResetPasswordScreen(code: _code));
    expect(find.text('Code from the email'), findsNothing); // the link already carried the code

    Future<void> type(String label, String text) async {
      await tester.enterText(find.widgetWithText(TextField, label), text);
      await tester.pump();
    }

    bool saveEnabled() => tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Save new password')).onPressed != null;

    await type('New password', 'short');
    await type('Repeat new password', 'short');
    expect(saveEnabled(), isFalse);

    await type('New password', 'a-long-enough-password');
    await type('Repeat new password', 'a-long-enough-passw0rd');
    expect(find.text('The two passwords are different.'), findsOneWidget);
    expect(saveEnabled(), isFalse);

    await type('Repeat new password', 'a-long-enough-password');
    expect(find.text('The two passwords are different.'), findsNothing);
    expect(saveEnabled(), isTrue);

    // "Show passwords" reveals both fields.
    expect(tester.widget<TextField>(find.widgetWithText(TextField, 'New password')).obscureText, isTrue);
    await tester.tap(find.text('Show passwords'));
    await tester.pump();
    expect(tester.widget<TextField>(find.widgetWithText(TextField, 'New password')).obscureText, isFalse);
  });

  testWidgets('saving signs this device in with the new token', (tester) async {
    final server = _Server();
    final session = await _pump(tester, server, const ResetPasswordScreen(code: _code));
    session.pendingResetCode = _code;
    await tester.enterText(find.widgetWithText(TextField, 'New password'), 'a-long-enough-password');
    await tester.enterText(find.widgetWithText(TextField, 'Repeat new password'), 'a-long-enough-password');
    await tester.pump();
    await tester.tap(find.text('Save new password'));
    await tester.pumpAndSettle();

    expect(server.calls.first.$1, '/api/auth/reset-password');
    expect(server.calls.first.$2, {'token': _code, 'newPassword': 'a-long-enough-password'});
    expect(session.api.token, 'new-token');
    expect(session.pendingResetCode, isNull);
  });

  testWidgets('an expired link explains what to do', (tester) async {
    final server = _Server()..resetStatus = 400;
    await _pump(tester, server, const ResetPasswordScreen(code: _code));
    await tester.enterText(find.widgetWithText(TextField, 'New password'), 'a-long-enough-password');
    await tester.enterText(find.widgetWithText(TextField, 'Repeat new password'), 'a-long-enough-password');
    await tester.pump();
    await tester.tap(find.text('Save new password'));
    await tester.pumpAndSettle();

    expect(find.text('This link has expired or was already used. Ask for a new one.'), findsOneWidget);
    expect(find.text('Ask for a new link'), findsOneWidget);
  });

  testWidgets('from an emailed link, "Ask for a new link" opens Reset your password over sign-in', (tester) async {
    final server = _Server()..resetStatus = 400;
    FlutterSecureStorage.setMockInitialValues({});
    final session = Session(Api(client: server.client))..pendingResetCode = _code;
    await tester.pumpWidget(
      ChangeNotifierProvider.value(
        value: session,
        child: Consumer<Session>(
          builder: (_, s, _) => MaterialApp(home: s.pendingResetCode != null ? ResetPasswordScreen(code: s.pendingResetCode) : const SignInScreen()),
        ),
      ),
    );
    await tester.enterText(find.widgetWithText(TextField, 'New password'), 'a-long-enough-password');
    await tester.enterText(find.widgetWithText(TextField, 'Repeat new password'), 'a-long-enough-password');
    await tester.pump();
    await tester.tap(find.text('Save new password'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Ask for a new link'));
    await tester.pumpAndSettle();

    expect(session.pendingResetCode, isNull);
    expect(find.text('Reset your password'), findsOneWidget);
    await tester.tap(find.text('Back to sign in'));
    await tester.pumpAndSettle();
    expect(find.byType(SignInScreen), findsOneWidget);
  });

  testWidgets('without a link, the code can be pasted', (tester) async {
    final server = _Server();
    await _pump(tester, server, const ResetPasswordScreen());
    await tester.enterText(find.widgetWithText(TextField, 'Code from the email'), '  $_code  ');
    await tester.enterText(find.widgetWithText(TextField, 'New password'), 'a-long-enough-password');
    await tester.enterText(find.widgetWithText(TextField, 'Repeat new password'), 'a-long-enough-password');
    await tester.pump();
    await tester.tap(find.text('Save new password'));
    await tester.pumpAndSettle();
    expect(server.calls.first.$2['token'], _code);
  });
}
