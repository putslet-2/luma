import 'package:flutter/foundation.dart';

/// Where the app runs. Chosen at build time with `--dart-define=APP_ENV=development|staging|production`.
enum AppEnvironment { development, staging, production }

/// The app's only configuration: which environment and which Luma API. Nothing secret lives here — AI, food-database
/// and store keys stay on the server.
///
/// Build-time values:
/// - `APP_ENV`: defaults to `production` in release builds and `development` in debug/profile builds.
/// - `API_URL`: required for staging and production (no default, so a store build can never fall back to a
///   development server). Development defaults to `http://localhost:5299`.
///
/// Release builds must be staging or production and must use `https://` on a public host; otherwise the app shows a
/// "not configured" screen instead of talking to the wrong server.
class AppConfig {
  const AppConfig({required this.environment, required this.apiUrl, required this.isRelease});

  static const _env = String.fromEnvironment('APP_ENV', defaultValue: kReleaseMode ? 'production' : 'development');
  static const _url = String.fromEnvironment('API_URL');
  static const developmentApiUrl = 'http://localhost:5299';

  /// The configuration this build was made with.
  static final AppConfig current = AppConfig.from(_env, _url, isRelease: kReleaseMode);

  final AppEnvironment? environment;
  final String apiUrl;
  final bool isRelease;

  factory AppConfig.from(String env, String url, {required bool isRelease}) {
    final environment = AppEnvironment.values.where((e) => e.name == env.trim().toLowerCase()).firstOrNull;
    final trimmed = url.trim().replaceAll(RegExp(r'/+$'), '');
    return AppConfig(
      environment: environment,
      apiUrl: trimmed.isEmpty && environment == AppEnvironment.development ? developmentApiUrl : trimmed,
      isRelease: isRelease,
    );
  }

  /// Why this configuration can't be used, or null when it can. Codes are shown on the "not configured" screen.
  String? get problem {
    final env = environment;
    if (env == null) return 'app_env_invalid';
    if (isRelease && env == AppEnvironment.development) return 'development_in_release';
    if (apiUrl.isEmpty) return 'api_url_missing';
    final uri = Uri.tryParse(apiUrl);
    if (uri == null || !uri.hasScheme || uri.host.isEmpty || (uri.scheme != 'http' && uri.scheme != 'https')) return 'api_url_invalid';
    if (uri.hasQuery || uri.hasFragment || uri.userInfo.isNotEmpty) return 'api_url_invalid';
    if (env == AppEnvironment.development) return null; // local servers over http are fine while developing
    if (uri.scheme != 'https') return 'api_url_not_https';
    if (isLocalHost(uri.host)) return 'api_url_local';
    // Staging may use a tunnel for a short beta; a store build must point at a stable server the team controls.
    if (env == AppEnvironment.production && isTemporaryTunnel(uri.host)) return 'api_url_temporary';
    return null;
  }

  bool get isValid => problem == null;

  /// Free tunnelling services whose addresses can disappear or change hands (ngrok, Cloudflare quick tunnels,
  /// localtunnel and similar). Never valid in production.
  static const temporaryTunnelDomains = [
    'ngrok.io', 'ngrok.app', 'ngrok.dev', 'ngrok-free.app', 'ngrok-free.dev', 'trycloudflare.com', 'loca.lt',
    'localtunnel.me', 'serveo.net', 'localhost.run', 'lhr.life', 'pinggy.link', 'pinggy.io', 'devtunnels.ms',
  ];

  static bool isTemporaryTunnel(String host) {
    final h = host.toLowerCase();
    return temporaryTunnelDomains.any((d) => h == d || h.endsWith('.$d'));
  }

  /// localhost, loopback, private IPv4/IPv6 ranges, link-local and `.local`/`.lan` names: never valid outside development.
  static bool isLocalHost(String host) {
    final h = host.toLowerCase().replaceAll(RegExp(r'^\[|\]$'), '');
    if (h == 'localhost' || h.endsWith('.localhost') || h.endsWith('.local') || h.endsWith('.lan') || h.endsWith('.internal')) return true;
    if (h == '::1' || h.startsWith('fe80:') || h.startsWith('fc') || h.startsWith('fd')) return h.contains(':');
    final parts = h.split('.');
    if (parts.length != 4) return false;
    final octets = parts.map(int.tryParse).toList();
    if (octets.any((o) => o == null || o < 0 || o > 255)) return false;
    final a = octets[0]!, b = octets[1]!;
    return a == 10 || a == 127 || a == 0 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168) || (a == 169 && b == 254) ||
        (a == 100 && b >= 64 && b <= 127);
  }
}
