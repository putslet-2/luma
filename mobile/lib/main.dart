import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:provider/provider.dart';

import 'api/api.dart';
import 'config/app_config.dart';
import 'net/tls_setup.dart';
import 'screens/auth.dart';
import 'screens/password_reset.dart';
import 'screens/home.dart';
import 'screens/onboarding.dart';
import 'state/session.dart';
import 'ui/widgets.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  trustExtraRoots(); // older Android phones don't know the API certificate's root (ISRG Root X2)
  await initializeDateFormatting('en_GB');
  await initializeDateFormatting('pt_BR');
  final config = AppConfig.current;
  if (config.problem case final problem?) {
    // Wrong or missing build configuration: never fall back to some other server.
    return runApp(NotConfiguredApp(problem: problem));
  }
  final session = Session(Api());
  runApp(ChangeNotifierProvider.value(value: session, child: const LumaApp()));
  await session.init();
}

class LumaApp extends StatefulWidget {
  const LumaApp({super.key});

  @override
  State<LumaApp> createState() => _LumaAppState();
}

class _LumaAppState extends State<LumaApp> {
  final _navigator = GlobalKey<NavigatorState>();
  SessionStatus? _lastStatus;

  @override
  Widget build(BuildContext context) {
    final session = context.watch<Session>();
    // Signing out (or deleting the account, or an expired token) replaces the home screen, but pages pushed on top
    // (Settings, a lesson…) would otherwise stay open and hide it, so it looked as if nothing happened.
    if (session.status != _lastStatus && _lastStatus != null && _lastStatus != SessionStatus.loading) {
      WidgetsBinding.instance.addPostFrameCallback((_) => _navigator.currentState?.popUntil((r) => r.isFirst));
    }
    _lastStatus = session.status;
    return MaterialApp(
      navigatorKey: _navigator,
      title: 'Luma',
      debugShowCheckedModeBanner: false,
      theme: lumaTheme(Brightness.light, highContrast: session.highContrast, largeTargets: session.largeTargets, palette: session.palette),
      darkTheme: lumaTheme(Brightness.dark, highContrast: session.highContrast, largeTargets: session.largeTargets, palette: session.palette),
      // Luma's text-size choice multiplies the phone's own accessibility text size (capped so layouts stay usable).
      builder: (context, child) {
        final media = MediaQuery.of(context);
        final system = media.textScaler.scale(1);
        final scale = (system * session.textScale).clamp(0.8, 3.0);
        return MediaQuery(
          data: media.copyWith(textScaler: TextScaler.linear(scale)),
          child: child!,
        );
      },
      locale: session.language == 'pt-BR' ? const Locale('pt', 'BR') : const Locale('en', 'GB'), // British English: Monday first, day before month
      supportedLocales: const [Locale('en', 'GB'), Locale('pt', 'BR')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      home: switch (session.status) {
        SessionStatus.loading => const Scaffold(body: Center(child: CircularProgressIndicator())),
        SessionStatus.signedOut => session.pendingResetCode != null ? ResetPasswordScreen(code: session.pendingResetCode) : const SignInScreen(),
        SessionStatus.needsConsent => const ConsentScreen(),
        SessionStatus.needsProfile => const OnboardingScreen(),
        SessionStatus.ready => const HomeShell(),
      },
    );
  }
}

/// Shown instead of the app when the build's environment or API address is missing or unsafe
/// (e.g. a release build pointing at `http://` or a local network address).
class NotConfiguredApp extends StatelessWidget {
  const NotConfiguredApp({super.key, required this.problem});
  final String problem;

  @override
  Widget build(BuildContext context) {
    final pt = WidgetsBinding.instance.platformDispatcher.locale.languageCode == 'pt';
    return MaterialApp(
      title: 'Luma',
      debugShowCheckedModeBanner: false,
      theme: lumaTheme(Brightness.light),
      darkTheme: lumaTheme(Brightness.dark),
      // Builder: the text styles must come from this app's theme (light or dark), not from above it.
      home: Builder(
        builder: (context) => Scaffold(
          body: SafeArea(
            child: Center(
              child: Padding(
                padding: const EdgeInsets.all(24),
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(Icons.cloud_off_outlined, size: 48),
                    const SizedBox(height: 16),
                    Text(
                      pt ? 'A Luma não está configurada corretamente' : 'Luma isn’t set up correctly',
                      style: Theme.of(context).textTheme.titleLarge,
                      textAlign: TextAlign.center,
                    ),
                    const SizedBox(height: 8),
                    Text(
                      pt
                          ? 'Esta versão do app não consegue se conectar com segurança. Instale a versão mais recente pela loja.'
                          : 'This version of the app can’t connect safely. Please install the latest version from the store.',
                      textAlign: TextAlign.center,
                    ),
                    const SizedBox(height: 16),
                    Text('${pt ? 'Código' : 'Code'}: $problem', style: Theme.of(context).textTheme.bodySmall),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
