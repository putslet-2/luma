import 'dart:ui' as ui;

import 'package:flutter/widgets.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:provider/provider.dart';

import '../api/api.dart';
import '../l10n/strings.dart';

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
  String language = ui.PlatformDispatcher.instance.locale.languageCode == 'pt' ? 'pt-BR' : 'en';

  String t(String key, [Map<String, Object> values = const {}]) {
    var s = strings[language]?[key] ?? strings['en']![key] ?? key;
    values.forEach((k, v) => s = s.replaceAll('{$k}', '$v'));
    return s;
  }

  Future<void> init() async {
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
      await api.profile();
      _set(SessionStatus.ready);
    } on ApiException catch (e) {
      if (e.status == 404) {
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

  Future<void> signOut() async {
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
