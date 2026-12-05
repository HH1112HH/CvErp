import 'dart:convert';

import 'package:cverp_mobile/src/api/api_client.dart';
import 'package:cverp_mobile/src/api/models.dart';
import 'package:cverp_mobile/src/session.dart';
import 'package:cverp_mobile/src/storage/session_store.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

http.Response jsonResponse(Object body, [int status = 200]) =>
    http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json'});

/// Máy chủ giả: chấp nhận manager/[password], cấp token, trả /me; [refreshOk]=false mô phỏng refresh token hết hạn.
class FakeServer {
  FakeServer({required this.password});

  final String password;
  bool refreshOk = true;
  bool dashboardUnauthorized = false;

  Future<http.Response> handle(http.Request req) async {
    switch (req.url.path) {
      case '/api/v1/auth/token':
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        return body['username'] == 'manager' && body['password'] == password
            ? jsonResponse({'accessToken': 'A', 'refreshToken': 'R', 'expiresIn': 3600})
            : jsonResponse({'detail': 'Sai tài khoản hoặc mật khẩu.'}, 401);
      case '/api/v1/auth/refresh':
        return refreshOk
            ? jsonResponse({'accessToken': 'A2', 'refreshToken': 'R2', 'expiresIn': 3600})
            : http.Response('', 401);
      case '/api/v1/auth/me':
        return jsonResponse({'userName': 'manager', 'fullName': 'Trần Minh Quân', 'roles': ['Manager']});
      case '/api/v1/dashboard':
        return dashboardUnauthorized ? http.Response('', 401) : jsonResponse({'itemCount': 1});
    }
    return http.Response('', 404);
  }
}

void main() {
  // Mật khẩu sinh lúc chạy: không để chuỗi mật khẩu cố định trong mã nguồn.
  final password = 'P${DateTime.now().microsecondsSinceEpoch}!';
  late FakeServer server;
  late MemorySessionStore store;
  late SessionController session;

  setUp(() async {
    server = FakeServer(password: password);
    store = MemorySessionStore();
    session = SessionController(
      store: store,
      apiFactory: (baseUrl, onChanged) =>
          CvErpApi(baseUrl: baseUrl, client: MockClient(server.handle), onTokensChanged: onChanged),
    );
    // Như main.dart: app luôn restore() trước khi hiện màn đăng nhập.
    await session.restore();
  });

  test('parseServerUrl accepts http(s) with host and normalizes trailing slash', () {
    expect(SessionController.parseServerUrl(' http://10.0.2.2:5090/ ').toString(), 'http://10.0.2.2:5090');
    expect(SessionController.parseServerUrl('https://erp.example.com/cverp/').toString(), 'https://erp.example.com/cverp');
    expect(SessionController.parseServerUrl('ftp://x'), isNull);
    expect(SessionController.parseServerUrl('localhost:5090'), isNull);
    expect(SessionController.parseServerUrl(''), isNull);
  });

  test('restore without saved session goes to signed out', () async {
    await session.restore();
    expect(session.status, SessionStatus.signedOut);
  });

  test('login success stores server + tokens but never the password', () async {
    final ok = await session.login('http://erp.local:5090/', 'manager', password);

    expect(ok, isTrue);
    expect(session.status, SessionStatus.signedIn);
    expect(session.user?.fullName, 'Trần Minh Quân');
    expect(store.current?.serverUrl, 'http://erp.local:5090');
    expect(store.current?.tokens?.accessToken, 'A');
    expect(store.current.toString().contains(password), isFalse);
  });

  test('login failure keeps signed out with server message and no tokens', () async {
    final ok = await session.login('http://erp.local:5090', 'manager', 'wrong-$password');

    expect(ok, isFalse);
    expect(session.status, SessionStatus.signedOut);
    expect(session.error, 'Sai tài khoản hoặc mật khẩu.');
    expect(store.current?.tokens, isNull);
  });

  test('invalid server URL is rejected before any request', () async {
    final ok = await session.login('not a url', 'manager', password);
    expect(ok, isFalse);
    expect(session.error, contains('http'));
  });

  test('restore reuses saved tokens', () async {
    store = MemorySessionStore(StoredSession(
      serverUrl: 'http://erp.local:5090',
      tokens: AuthTokens(accessToken: 'A', refreshToken: 'R', expiresAt: DateTime.now().add(const Duration(hours: 1))),
    ));
    session = SessionController(
      store: store,
      apiFactory: (b, c) => CvErpApi(baseUrl: b, client: MockClient(server.handle), onTokensChanged: c),
    );

    await session.restore();

    expect(session.status, SessionStatus.signedIn);
    expect(session.user?.canApprove, isTrue);
  });

  test('logout clears tokens, keeps server URL, and shows no expiry error', () async {
    await session.login('http://erp.local:5090', 'manager', password);

    await session.logout();

    expect(session.status, SessionStatus.signedOut);
    expect(session.error, isNull);
    expect(store.current?.tokens, isNull);
    expect(store.current?.serverUrl, 'http://erp.local:5090');
  });

  test('expired refresh token mid-session returns to login with a message', () async {
    await session.login('http://erp.local:5090', 'manager', password);
    server
      ..refreshOk = false
      ..dashboardUnauthorized = true;

    await expectLater(session.api.dashboard(), throwsA(isA<ApiException>()));

    expect(session.status, SessionStatus.signedOut);
    expect(session.error, contains('hết hạn'));
    expect(store.current?.tokens, isNull);
  });

  group('review regressions', () {
    test('restore never stays loading when secure storage throws', () async {
      final broken = SessionController(store: _ThrowingStore());
      await broken.restore();
      expect(broken.status, SessionStatus.signedOut);
      expect(broken.error, contains('phiên đã lưu'));
    });

    test('login returns false (not stuck) when saving the session fails', () async {
      final s = SessionController(
        store: _ThrowingStore(failLoad: false),
        apiFactory: (b, c) => CvErpApi(baseUrl: b, client: MockClient(server.handle), onTokensChanged: c),
      );
      await s.restore();

      final ok = await s.login('http://erp.local:5090', 'manager', password);

      expect(ok, isFalse);
      expect(s.status, SessionStatus.signedOut);
      expect(s.error, isNotNull);
    });

    test('logout notifies listeners before the api is cleared asynchronously', () async {
      await session.login('http://erp.local:5090', 'manager', password);
      final seen = <SessionStatus>[];
      session.addListener(() => seen.add(session.status));

      await session.logout();

      expect(seen.first, SessionStatus.signedOut);
    });
  });
}

class _ThrowingStore implements SessionStore {
  _ThrowingStore({this.failLoad = true});

  final bool failLoad;

  @override
  Future<StoredSession?> load() async => failLoad ? throw StateError('keystore locked') : null;

  @override
  Future<void> saveServerUrl(String serverUrl) async => throw StateError('keystore locked');

  @override
  Future<void> saveTokens(AuthTokens? tokens) async => throw StateError('keystore locked');
}
