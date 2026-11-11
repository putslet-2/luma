import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:provider/provider.dart';

import 'api/api.dart';
import 'screens/auth.dart';
import 'screens/home.dart';
import 'screens/onboarding.dart';
import 'state/session.dart';
import 'ui/widgets.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await initializeDateFormatting('en');
  await initializeDateFormatting('pt_BR');
  final session = Session(Api());
  runApp(ChangeNotifierProvider.value(value: session, child: const LumaApp()));
  await session.init();
}

class LumaApp extends StatelessWidget {
  const LumaApp({super.key});

  @override
  Widget build(BuildContext context) {
    final session = context.watch<Session>();
    return MaterialApp(
      title: 'Luma',
      debugShowCheckedModeBanner: false,
      theme: lumaTheme(Brightness.light),
      darkTheme: lumaTheme(Brightness.dark),
      locale: session.language == 'pt-BR' ? const Locale('pt', 'BR') : const Locale('en'),
      supportedLocales: const [Locale('en'), Locale('pt', 'BR')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      home: switch (session.status) {
        SessionStatus.loading => const Scaffold(body: Center(child: CircularProgressIndicator())),
        SessionStatus.signedOut => const SignInScreen(),
        SessionStatus.needsConsent => const ConsentScreen(),
        SessionStatus.needsProfile => const OnboardingScreen(),
        SessionStatus.ready => const HomeShell(),
      },
    );
  }
}
