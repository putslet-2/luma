import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:luma/api/api.dart';

void main() {
  test('a connection failure becomes a network_error ApiException', () async {
    final api = Api(client: MockClient((_) async => throw http.ClientException('connection refused')), baseUrl: 'https://api.test');
    await expectLater(api.get('/api/consents'), throwsA(isA<ApiException>().having((e) => e.code, 'code', Api.networkError)));
  });

  testWidgets('a server that never answers times out instead of hanging', (tester) async {
    final api = Api(client: MockClient((_) => Completer<http.Response>().future), baseUrl: 'https://api.test');
    Object? error;
    api.get('/api/consents').then<void>((_) {}, onError: (Object e) => error = e);
    await tester.pump(Api.timeout - const Duration(seconds: 1));
    expect(error, isNull);
    await tester.pump(const Duration(seconds: 2));
    expect(error, isA<ApiException>().having((e) => e.code, 'code', Api.networkError));
  });

  test('requests go to the configured base address', () async {
    Uri? seen;
    final api = Api(client: MockClient((r) async { seen = r.url; return http.Response('[]', 200); }), baseUrl: 'https://api.test');
    await api.get('/api/consents');
    expect(seen.toString(), 'https://api.test/api/consents');
  });
  test('an offline tunnel page (ngrok 404) counts as a network error, not a missing profile', () async {
    final api = Api(
        client: MockClient((_) async => http.Response('<html>endpoint offline</html>', 404, headers: {'ngrok-error-code': 'ERR_NGROK_3200'})),
        baseUrl: 'https://api.test');
    await expectLater(api.get('/api/profile'), throwsA(isA<ApiException>().having((e) => e.code, 'code', Api.networkError)));
  });

  for (final status in [502, 503, 504]) {
    test('a gateway $status counts as a network error', () async {
      final api = Api(client: MockClient((_) async => http.Response('Bad gateway', status)), baseUrl: 'https://api.test');
      await expectLater(api.get('/api/consents'), throwsA(isA<ApiException>().having((e) => e.code, 'code', Api.networkError)));
    });
  }

  test("the API's own 404 is still a 404", () async {
    final api = Api(client: MockClient((_) async => http.Response('{"code":"profile_not_found"}', 404)), baseUrl: 'https://api.test');
    await expectLater(api.get('/api/profile'), throwsA(isA<ApiException>().having((e) => e.status, 'status', 404)));
  });
}
