import 'dart:convert';
import 'dart:ui' as ui;

import 'package:flutter/widgets.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:provider/provider.dart';

import '../api/api.dart';
import '../l10n/strings.dart';
import '../api/models.dart';
import '../services/billing.dart';
import '../ui/palettes.dart';

enum SessionStatus { loading, signedOut, needsConsent, needsProfile, ready }

/// Holds the sign-in token (in the platform keychain/keystore), language and onboarding state.
/// No health data is cached on the device.
class Session extends ChangeNotifier {
  Session(this.api) {
    api.onUnauthorized = () => signOut();
  }

  final Api api;
  final _storage = const FlutterSecureStorage();
  SessionStatus status = SessionStatus.loading;

  // --- Display (accessibility). Stored on the device only.
  /// Extra text size on top of the phone's own setting: 1.0 normal, 1.3 large, 1.6 extra large.
  double textScale = 1.0;
  bool highContrast = false;
  bool largeTargets = false;

  /// The app's colours (Luma's green unless the person picks another in Settings).
  LumaPalette palette = LumaPalette.sage;

  void setPalette(LumaPalette p) {
    palette = p;
    _storage.write(key: 'luma.palette', value: p.name);
    notifyListeners();
  }

  void setTextScale(double v) {
    textScale = v;
    _storage.write(key: 'luma.textScale', value: '$v');
    notifyListeners();
  }

  void setHighContrast(bool v) {
    highContrast = v;
    _storage.write(key: 'luma.highContrast', value: '$v');
    notifyListeners();
  }

  void setLargeTargets(bool v) {
    largeTargets = v;
    _storage.write(key: 'luma.largeTargets', value: '$v');
    notifyListeners();
  }

  /// Plan, AI usage, entitlements and whether to show ads, as decided by the server. The app only displays these;
  /// the server enforces them on every AI request.
  Map<String, dynamic>? membership;
  bool get isPremium => membership?['plan'] == 'Premium';
  bool get showAds => membership?['showAds'] == true;

  /// `aiUsage` from the server: freeLimit, usedInteractions, remainingInteractions, aiAvailable, fair use.
  Map<String, dynamic>? get aiUsage => membership?['aiUsage'] as Map<String, dynamic>?;

  /// False only when the server said this account has no AI left (Free with both free interactions used).
  /// Unknown (not loaded yet) counts as available: the server decides when the request is made.
  bool get aiAvailable => aiUsage?['aiAvailable'] as bool? ?? true;

  /// A Premium-only feature (`customMacroDistribution`, `advancedReports`).
  bool entitled(String feature) => (membership?['entitlements'] as Map<String, dynamic>?)?[feature] == true;

  /// Applies the numbers from an `AI_QUOTA_EXCEEDED` response without waiting for a refresh.
  void applyQuotaExceeded(Map<String, dynamic> details) {
    final m = membership;
    if (m == null) return;
    membership = {
      ...m,
      'aiUsage': {
        ...?aiUsage,
        'freeLimit': details['freeLimit'],
        'usedInteractions': details['usedInteractions'],
        'remainingInteractions': details['remainingInteractions'],
        'aiAvailable': false,
      },
    };
    notifyListeners();
  }

  /// The Luma user ID, read from the sign-in token. Used to link store purchases to this account.
  String? get userId {
    final t = api.token;
    if (t == null) return null;
    try {
      final payload = t.split('.')[1];
      final json = jsonDecode(utf8.decode(base64Url.decode(base64Url.normalize(payload)))) as Map<String, dynamic>;
      return json['sub'] as String?;
    } catch (_) {
      return null;
    }
  }

  Future<void> refreshMembership() async {
    try {
      membership = (await api.get('/api/membership')) as Map<String, dynamic>;
      notifyListeners();
    } catch (_) {}
  }

  String language = ui.PlatformDispatcher.instance.locale.languageCode == 'pt' ? 'pt-BR' : 'en';

  String t(String key, [Map<String, Object> values = const {}]) {
    var s = strings[language]?[key] ?? strings['en']![key] ?? key;
    values.forEach((k, v) => s = s.replaceAll('{$k}', '$v'));
    return s;
  }

  /// How much the app explains, as last loaded from the server (presentation only). Null until known.
  ExperienceLevel? level;

  /// A profile saved part-way through onboarding (on the server, never on the device), or null.
  Map<String, dynamic>? draftProfile;

  /// A password reset code from the link in the reset email (web: `?reset=…` in the address).
  String? pendingResetCode;

  Future<void> init() async {
    final code = Uri.base.queryParameters['reset'];
    if (code != null && code.length >= 20) pendingResetCode = code;
    textScale = double.tryParse(await _storage.read(key: 'luma.textScale') ?? '') ?? 1.0;
    highContrast = await _storage.read(key: 'luma.highContrast') == 'true';
    largeTargets = await _storage.read(key: 'luma.largeTargets') == 'true';
    palette = LumaPalette.byName(await _storage.read(key: 'luma.palette'));
    final savedLang = await _storage.read(key: 'luma.language');
    if (savedLang == 'en' || savedLang == 'pt-BR') language = savedLang!;
    api.language = language;
    api.token = await _storage.read(key: 'luma.token');
    if (api.token == null) {
      _set(SessionStatus.signedOut);
    } else {
      await refresh();
    }
  }

  Future<void> refresh() async {
    try {
      final consents = await api.consents();
      if (consents['HealthDataProcessing'] != true) return _set(SessionStatus.needsConsent);
      final profile = await api.profile();
      // Onboarding saves each step as it goes; until the health check is answered the person is still onboarding,
      // and comes back to the step they left.
      if (profile['safetyQuestionnaireCompleted'] != true) {
        draftProfile = profile;
        return _set(SessionStatus.needsProfile);
      }
      draftProfile = null;
      _set(SessionStatus.ready);
      if (userId case final id?) await Billing.logIn(id);
      await refreshMembership();
    } on ApiException catch (e) {
      if (e.status == 404) {
        draftProfile = null;
        _set(SessionStatus.needsProfile);
      } else if (e.status == 401) {
        await signOut();
      } else if (e.status == 403) {
        _set(SessionStatus.needsConsent);
      } else {
        _set(SessionStatus.ready);
      }
    }
  }

  Future<void> signIn(String email, String password, {required bool register}) async {
    final token = register ? await api.register(email, password, language) : await api.login(email, password);
    api.token = token;
    await _storage.write(key: 'luma.token', value: token);
    await refresh();
  }

  /// Sets a new password with the code from the reset email; the server signs this device in.
  Future<void> resetPassword(String code, String newPassword) async {
    final token = await api.resetPassword(code, newPassword);
    pendingResetCode = null;
    api.token = token;
    await _storage.write(key: 'luma.token', value: token);
    await refresh();
  }

  void clearPendingReset() {
    pendingResetCode = null;
    notifyListeners();
  }

  Future<void> signOut() async {
    await Billing.logOut();
    membership = null;
    api.token = null;
    await _storage.delete(key: 'luma.token');
    _set(SessionStatus.signedOut);
  }

  void setLanguage(String lang) {
    language = lang;
    api.language = lang;
    _storage.write(key: 'luma.language', value: lang);
    notifyListeners();
  }

  void _set(SessionStatus s) {
    status = s;
    notifyListeners();
  }
}

extension SessionContext on BuildContext {
  Session get session => read<Session>();
  Api get api => read<Session>().api;
  String t(String key, [Map<String, Object> values = const {}]) => watch<Session>().t(key, values);
}
