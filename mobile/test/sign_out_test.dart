import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';
import 'package:luma/main.dart';
import 'package:luma/screens/auth.dart';
import 'package:luma/state/session.dart';
import 'package:provider/provider.dart';

void main() {
  testWidgets('signing out from a page on top (e.g. Settings) closes it and shows sign-in', (tester) async {
    FlutterSecureStorage.setMockInitialValues({});
    final session = Session(Api(client: MockClient((_) async => http.Response('{}', 200)), baseUrl: 'https://api.test'))
      ..status = SessionStatus.needsConsent;
    await tester.pumpWidget(ChangeNotifierProvider.value(value: session, child: const LumaApp()));
    await tester.pump();

    final navigator = tester.state<NavigatorState>(find.byType(Navigator).first);
    navigator.push(MaterialPageRoute<void>(builder: (_) => const Scaffold(body: Text('Settings page'))));
    await tester.pumpAndSettle();
    expect(find.text('Settings page'), findsOneWidget);

    await session.signOut();
    await tester.pumpAndSettle();
    expect(find.text('Settings page'), findsNothing);
    expect(find.byType(SignInScreen), findsOneWidget);
  });
}
