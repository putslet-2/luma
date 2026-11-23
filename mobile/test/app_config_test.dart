import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:luma/config/app_config.dart';
import 'package:luma/main.dart';

void main() {
  AppConfig cfg(String env, String url, {bool release = true}) => AppConfig.from(env, url, isRelease: release);

  group('production and staging', () {
    test('accept an https public address', () {
      expect(cfg('production', 'https://api.luma.example').problem, isNull);
      expect(cfg('staging', 'https://staging-api.luma.example/').apiUrl, 'https://staging-api.luma.example');
      expect(cfg('staging', 'https://staging-api.luma.example').problem, isNull);
    });

    test('have no default address, so a store build cannot fall back to a development server', () {
      expect(cfg('production', '').problem, 'api_url_missing');
      expect(cfg('staging', '  ').problem, 'api_url_missing');
    });

    test('refuse plain http', () {
      expect(cfg('production', 'http://api.luma.example').problem, 'api_url_not_https');
      expect(cfg('staging', 'http://api.luma.example').problem, 'api_url_not_https');
    });

    test('refuse local and private-network addresses, even over https', () {
      for (final host in [
        'localhost', '127.0.0.1', '10.0.0.5', '172.16.0.1', '172.31.255.255', '192.168.0.61', '169.254.1.1', '100.64.0.1',
        'my-mac.local', 'router.lan', '[::1]', '[fd00::1]', '[fe80::1]',
      ]) {
        expect(cfg('production', 'https://$host:5299').problem, 'api_url_local', reason: host);
      }
      // Public addresses that merely look similar are fine.
      expect(cfg('production', 'https://172.32.0.1').problem, isNull);
      expect(cfg('production', 'https://fdapi.example.com').problem, isNull);
    });

    test('production refuses temporary tunnels; staging may use one for a beta', () {
      for (final url in ['https://reactive-phosphate-ligament.ngrok-free.dev', 'https://abc.ngrok.io', 'https://x-y.trycloudflare.com', 'https://a.loca.lt']) {
        expect(cfg('production', url).problem, 'api_url_temporary', reason: url);
      }
      expect(cfg('staging', 'https://reactive-phosphate-ligament.ngrok-free.dev').problem, isNull);
      expect(cfg('production', 'https://api.notngrok.io').problem, isNull);
    });

    test('refuse malformed addresses', () {
      expect(cfg('production', 'api.luma.example').problem, 'api_url_invalid');
      expect(cfg('production', 'ftp://api.luma.example').problem, 'api_url_invalid');
      expect(cfg('production', 'https://user:pw@api.luma.example').problem, 'api_url_invalid');
      expect(cfg('production', 'https://api.luma.example?x=1').problem, 'api_url_invalid');
    });
  });

  group('development', () {
    test('defaults to the local API and allows http on the local network in debug/profile builds', () {
      expect(cfg('development', '', release: false).apiUrl, AppConfig.developmentApiUrl);
      expect(cfg('development', 'http://192.168.0.61:5299', release: false).problem, isNull);
    });

    test('can never be a release build', () {
      expect(cfg('development', 'http://192.168.0.61:5299').problem, 'development_in_release');
      expect(cfg('development', '').problem, 'development_in_release');
    });
  });

  test('an unknown environment is refused', () => expect(cfg('prod', 'https://api.luma.example').problem, 'app_env_invalid'));

  testWidgets('a bad configuration shows the not-configured screen instead of the app', (tester) async {
    await tester.pumpWidget(const NotConfiguredApp(problem: 'api_url_not_https'));
    expect(find.textContaining('api_url_not_https'), findsOneWidget);
  });

  testWidgets('the not-configured screen is readable in dark mode', (tester) async {
    tester.platformDispatcher.platformBrightnessTestValue = Brightness.dark;
    addTearDown(tester.platformDispatcher.clearPlatformBrightnessTestValue);
    await tester.pumpWidget(const NotConfiguredApp(problem: 'api_url_not_https'));
    final onSurface = Theme.of(tester.element(find.byType(Scaffold))).colorScheme;
    expect(Theme.of(tester.element(find.byType(Scaffold))).brightness, Brightness.dark);
    for (final text in ['Luma isn’t set up correctly', 'Code: api_url_not_https']) {
      final style = DefaultTextStyle.of(tester.element(find.text(text))).style.merge(tester.widget<Text>(find.text(text)).style);
      expect(style.color!.computeLuminance(), greaterThan(0.4), reason: '$text must be light on the dark background (${onSurface.surface})');
    }
  });
}
