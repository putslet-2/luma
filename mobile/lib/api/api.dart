import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../config/app_config.dart';
import 'models.dart';

/// The app only talks to the Luma backend. No AI or food-database credentials ever live in the app.
/// The address comes from [AppConfig] (one place, checked at start-up).

class ApiException implements Exception {
  ApiException(this.status, this.code, [this.details = const {}]);
  final int status;
  final String code;

  /// The whole problem response, e.g. `freeLimit` and `remainingInteractions` for `AI_QUOTA_EXCEEDED`.
  final Map<String, dynamic> details;
  @override
  String toString() => 'ApiException($status, $code)';
}

class Api {
  Api({http.Client? client, String? baseUrl}) : _http = client ?? http.Client(), baseUrl = baseUrl ?? AppConfig.current.apiUrl;

  /// How long to wait for the server. AI requests (text, photo, coach) can take a while; everything else is quick.
  static const timeout = Duration(seconds: 20);
  static const aiTimeout = Duration(seconds: 90);

  /// Code of the [ApiException] thrown when the server can't be reached or doesn't answer in time.
  static const networkError = 'network_error';

  final http.Client _http;
  final String baseUrl;
  String? token;
  String language = 'en';
  void Function()? onUnauthorized;

  Map<String, String> _headers({bool json = false}) => {
    'Accept': 'application/json',
    'Accept-Language': language,
    if (json) 'Content-Type': 'application/json',
    if (token != null) 'Authorization': 'Bearer $token',
  };

  Future<dynamic> _send(String method, String path, [Object? body, String? idempotencyKey]) async {
    final request = http.Request(method, Uri.parse('$baseUrl$path'))
      ..headers.addAll(_headers(json: body != null))
      ..headers.addAll({'Idempotency-Key': ?idempotencyKey});
    if (body != null) request.body = jsonEncode(body);
    return _handle(await _receive(request, idempotencyKey != null ? aiTimeout : timeout));
  }

  /// Sends and reads the whole response within [limit]. A connection failure or timeout becomes
  /// `ApiException(0, network_error)`, so screens show "can't reach Luma" instead of hanging or crashing.
  ///
  /// A gateway's own error page counts as "can't reach" too: when the server is offline, a tunnel (ngrok) or proxy
  /// answers in its place with 404/502/503/504, which is not the Luma API saying anything.
  Future<http.Response> _receive(http.BaseRequest request, Duration limit) async {
    try {
      final res = await _http.send(request).then(http.Response.fromStream).timeout(limit);
      if (isGatewayError(res)) throw ApiException(0, networkError);
      return res;
    } on TimeoutException {
      throw ApiException(0, networkError);
    } on http.ClientException {
      throw ApiException(0, networkError);
    }
  }

  /// True when the response came from a tunnel or proxy in front of the API rather than from the API itself.
  static bool isGatewayError(http.Response res) =>
      res.statusCode >= 400 && (res.headers.containsKey('ngrok-error-code') || const {502, 503, 504}.contains(res.statusCode));

  dynamic _handle(http.Response res) {
    if (res.statusCode == 401 && token != null) onUnauthorized?.call();
    if (res.statusCode >= 400) {
      var code = 'http_${res.statusCode}';
      var details = const <String, dynamic>{};
      try {
        final problem = jsonDecode(res.body) as Map<String, dynamic>;
        code = (problem['code'] ?? problem['title'] ?? code) as String;
        details = problem;
      } catch (_) {}
      throw ApiException(res.statusCode, code, details);
    }
    if (res.statusCode == 204 || res.body.isEmpty) return null;
    return jsonDecode(utf8.decode(res.bodyBytes));
  }

  Future<dynamic> get(String path) => _send('GET', path);

  /// A file download (e.g. a PDF). Errors are reported like any other request.
  Future<Uint8List> getBytes(String path) async {
    final request = http.Request('GET', Uri.parse('$baseUrl$path'))..headers.addAll(_headers());
    final res = await _receive(request, timeout);
    if (res.statusCode >= 400) _handle(res);
    return res.bodyBytes;
  }

  Future<dynamic> post(String path, [Object? body]) => _send('POST', path, body ?? const {});
  Future<dynamic> put(String path, [Object? body]) => _send('PUT', path, body ?? const {});
  Future<dynamic> patch(String path, Object body) => _send('PATCH', path, body);
  Future<dynamic> delete(String path) => _send('DELETE', path);

  // --- Auth & consent
  Future<String> login(String email, String password) async => (await post('/api/auth/login', {'email': email, 'password': password}))['accessToken'] as String;
  Future<void> forgotPassword(String email) => post('/api/auth/forgot-password', {'email': email});
  Future<String> resetPassword(String token, String newPassword) async =>
      (await post('/api/auth/reset-password', {'token': token, 'newPassword': newPassword}))['accessToken'] as String;
  Future<String> register(String email, String password, String lang) async =>
      (await post('/api/auth/register', {'email': email, 'password': password, 'preferredLanguage': lang}))['accessToken'] as String;
  Future<Map<String, bool>> consents() async => {for (final c in (await get('/api/consents')) as List) c['type'] as String: c['granted'] as bool};
  Future<void> setConsent(String type, bool granted) => post('/api/consents', {'type': type, 'granted': granted});

  // --- Profile & targets
  Future<Map<String, dynamic>> profile() async => (await get('/api/profile')) as Map<String, dynamic>;
  Future<Target> saveProfile(Map<String, dynamic> body) async => Target.fromJson((await put('/api/profile', body))['target'] as Map<String, dynamic>);
  /// Presentation only; the server never recalculates targets for this.
  Future<void> setExperienceLevel(String level) => put('/api/profile/experience-level', {'experienceLevel': level});
  Future<Dashboard> dashboard(String date) async => Dashboard.fromJson(await get('/api/dashboard?date=$date') as Map<String, dynamic>);

  // --- Foods
  Future<List<Food>> searchFoods(String q) async => [
    for (final f in (await get('/api/foods/search?q=${Uri.encodeQueryComponent(q)}')) as List) Food.fromJson(f as Map<String, dynamic>),
  ];
  Future<Food> food(String id) async => Food.fromJson(await get('/api/foods/$id') as Map<String, dynamic>);
  Future<Food?> barcode(String code) async {
    try {
      return Food.fromJson(await get('/api/foods/barcode/${Uri.encodeComponent(code)}') as Map<String, dynamic>);
    } on ApiException catch (e) {
      if (e.status == 404) return null;
      rethrow;
    }
  }

  Future<Food> createFood(Map<String, dynamic> body) async => Food.fromJson(await post('/api/foods', body) as Map<String, dynamic>);

  // --- Meal logging
  // AI requests carry an Idempotency-Key: a retry of the same request is never charged twice.
  Future<MealDraft> parseText(String text, {String? idempotencyKey}) async =>
      MealDraft.fromJson(await _send('POST', '/api/meals/parse-text', {'text': text}, idempotencyKey) as Map<String, dynamic>);

  Future<MealDraft> analyzePhoto(Uint8List bytes, String filename, {String? idempotencyKey}) async {
    final request = http.MultipartRequest('POST', Uri.parse('$baseUrl/api/meals/analyze-photo'))
      ..headers.addAll(_headers())
      ..headers.addAll({'Idempotency-Key': ?idempotencyKey})
      ..files.add(http.MultipartFile.fromBytes('photo', bytes, filename: filename));
    return MealDraft.fromJson(_handle(await _receive(request, aiTimeout)) as Map<String, dynamic>);
  }

  Future<Map<String, dynamic>> saveMeal(Map<String, dynamic> body) async => (await post('/api/meals', body)) as Map<String, dynamic>;
  Future<void> updateItem(String id, Map<String, dynamic> body) => patch('/api/meals/items/$id', body);

  // --- Quick logging: recent foods, adding items again, favourite meals
  Future<List<Map<String, dynamic>>> recentFoods() async => [for (final r in (await get('/api/meals/recent-foods')) as List) r as Map<String, dynamic>];
  Future<Meal?> meal(String date, String mealType) async {
    final day = await get('/api/meals/daily?date=$date') as Map<String, dynamic>;
    for (final m in day['meals'] as List) {
      if (m['mealType'] == mealType) return Meal.fromJson(m as Map<String, dynamic>);
    }
    return null;
  }

  /// Adds earlier items again (values as logged). Returns the IDs of the new items, for "Undo".
  Future<List<String>> repeatItems(String date, String mealType, List<String> itemIds, String idempotencyKey) async {
    final r = await post('/api/meals/repeat', {'date': date, 'mealType': mealType, 'itemIds': itemIds, 'idempotencyKey': idempotencyKey});
    return [for (final id in r['addedItemIds'] as List) id as String];
  }

  Future<List<Map<String, dynamic>>> favourites() async => [for (final f in (await get('/api/favourites')) as List) f as Map<String, dynamic>];
  Future<void> createFavourite(String name, List<String> itemIds) => post('/api/favourites', {'name': name, 'itemIds': itemIds});
  Future<List<String>> logFavourite(String id, String date, String mealType, String idempotencyKey) async {
    final r = await post('/api/favourites/$id/log', {'date': date, 'mealType': mealType, 'idempotencyKey': idempotencyKey});
    return [for (final id in r['addedItemIds'] as List) id as String];
  }

  /// Brazilian meal ideas sized for this meal of the user's day.
  Future<Map<String, dynamic>> mealSuggestions(String date, String mealType) async =>
      await get('/api/meals/suggestions?date=$date&mealType=$mealType') as Map<String, dynamic>;
  Future<List<String>> logSuggestion(String id, String date, String mealType, String idempotencyKey) async {
    final r = await post('/api/meals/suggestions/$id/log', {'date': date, 'mealType': mealType, 'idempotencyKey': idempotencyKey});
    return [for (final id in r['addedItemIds'] as List) id as String];
  }

  Future<void> deleteFavourite(String id) => delete('/api/favourites/$id');
  Future<void> deleteItem(String id) => delete('/api/meals/items/$id');
  Future<void> setDayComplete(String date, bool complete) => put('/api/meals/days/$date/complete?complete=$complete');

  // --- Progress
  Future<List<Map<String, dynamic>>> weights() async => [for (final w in (await get('/api/weight-entries')) as List) w as Map<String, dynamic>];
  /// Saves a weigh-in. A second one on the same day replaces the first; the response then has `previousWeightKg`.
  Future<Map<String, dynamic>> addWeight(String date, double weight, String unit) async =>
      (await post('/api/weight-entries', {'date': date, 'weight': weight, 'unit': unit})) as Map<String, dynamic>;
  Future<void> deleteWeight(String id) => delete('/api/weight-entries/$id');

  /// The healthy weight range for a height and date of birth (a higher band from 60), or null when adult ranges don't
  /// apply. Sent in the body; the server stores nothing.
  Future<Map<String, dynamic>?> healthyWeightRange(Map<String, dynamic> body) async =>
      await post('/api/nutrition/healthy-weight-range', body) as Map<String, dynamic>?;
  Future<void> addActivity(String date, String type, int minutes) => post('/api/activity-entries', {'date': date, 'activityType': type, 'minutes': minutes});
  Future<void> addWellbeing(String date, int energy, int hunger, int mood) =>
      post('/api/wellbeing-entries', {'date': date, 'energy': energy, 'hunger': hunger, 'mood': mood});
  Future<Map<String, dynamic>?> weeklyReview() async {
    try {
      return (await get('/api/nutrition/weekly-review')) as Map<String, dynamic>;
    } on ApiException {
      return null;
    }
  }

  Future<void> acceptReview(String id) => post('/api/nutrition/weekly-review/$id/accept');
  Future<void> rejectReview(String id) => post('/api/nutrition/weekly-review/$id/reject');

  // --- Intermittent fasting
  Future<Map<String, dynamic>> fasting() async => (await get('/api/fasting')) as Map<String, dynamic>;
  Future<void> saveFastingPlan(String protocol, String eatingWindowStart) =>
      put('/api/fasting/plan', {'protocol': protocol, 'eatingWindowStart': eatingWindowStart});
  Future<void> stopFastingPlan() => delete('/api/fasting/plan');
  Future<void> startFast({DateTime? startedAt}) => post('/api/fasting/start', {if (startedAt != null) 'startedAt': startedAt.toUtc().toIso8601String()});
  Future<void> endFast() => post('/api/fasting/end');

  // --- Coach & privacy
  Future<CoachReply> coach(List<Map<String, dynamic>> messages, String date, {String? idempotencyKey}) async =>
      CoachReply.fromJson(await _send('POST', '/api/coach/messages', {'messages': messages, 'date': date}, idempotencyKey) as Map<String, dynamic>);
  Future<dynamic> exportData() => get('/api/me/export');
  /// Deletes the account; the server asks for the password again (403 `password_incorrect` if wrong).
  Future<void> deleteAccount(String password) => _send('DELETE', '/api/me', {'password': password});
}

String isoDate(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
