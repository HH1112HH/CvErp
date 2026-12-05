import 'dart:convert';

import 'package:cverp_mobile/src/api/api_client.dart';
import 'package:cverp_mobile/src/api/models.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

http.Response jsonResponse(Object body, [int status = 200]) => http.Response.bytes(
      utf8.encode(jsonEncode(body)),
      status,
      headers: {'content-type': status >= 400 ? 'application/problem+json' : 'application/json; charset=utf-8'},
    );

Map<String, Object> tokenJson(String access, String refresh, {int expiresIn = 3600}) =>
    {'tokenType': 'Bearer', 'accessToken': access, 'expiresIn': expiresIn, 'refreshToken': refresh};

void main() {
  final now = DateTime.utc(2026, 12, 6, 8);
  final base = Uri.parse('http://erp.local:5090');
  // Sinh lúc chạy: không để chuỗi mật khẩu cố định trong mã nguồn.
  final password = 'P${DateTime.now().microsecondsSinceEpoch}!';

  CvErpApi apiWith(MockClientHandler handler, {List<AuthTokens?>? changes}) => CvErpApi(
        baseUrl: base,
        client: MockClient(handler),
        clock: () => now,
        onTokensChanged: (t) async => changes?.add(t),
      );

  AuthTokens fresh(String access, {Duration life = const Duration(hours: 1)}) =>
      AuthTokens(accessToken: access, refreshToken: 'r-$access', expiresAt: now.add(life));

  group('login', () {
    test('posts credentials as JSON and stores tokens with absolute expiry', () async {
      final changes = <AuthTokens?>[];
      late http.Request sent;
      final api = apiWith((req) async {
        sent = req;
        return jsonResponse(tokenJson('A1', 'R1', expiresIn: 3600));
      }, changes: changes);

      final tokens = await api.login('manager', password);

      expect(sent.method, 'POST');
      expect(sent.url.toString(), 'http://erp.local:5090/api/v1/auth/token');
      expect(jsonDecode(sent.body), {'username': 'manager', 'password': password});
      expect(sent.headers.containsKey('Authorization'), isFalse);
      expect(tokens.accessToken, 'A1');
      expect(tokens.expiresAt, now.add(const Duration(hours: 1)));
      expect(changes.single?.refreshToken, 'R1');
    });

    test('maps 401 ProblemDetails to ApiException with server message', () async {
      final api = apiWith((_) async =>
          jsonResponse({'title': 'Đăng nhập thất bại', 'detail': 'Sai tài khoản hoặc mật khẩu.', 'status': 401}, 401));

      await expectLater(
        api.login('x', password),
        throwsA(isA<ApiException>()
            .having((e) => e.statusCode, 'status', 401)
            .having((e) => e.message, 'message', 'Sai tài khoản hoặc mật khẩu.')),
      );
    });

    test('maps 429 without body to a friendly message', () async {
      final api = apiWith((_) async => http.Response('', 429));
      await expectLater(api.login('x', password),
          throwsA(isA<ApiException>().having((e) => e.message, 'message', contains('thử lại'))));
    });

    test('network failure becomes status 0', () async {
      final api = apiWith((_) async => throw http.ClientException('refused'));
      await expectLater(
          api.login('x', password), throwsA(isA<ApiException>().having((e) => e.statusCode, 'status', 0)));
    });

    test('response without tokens is rejected', () async {
      final api = apiWith((_) async => jsonResponse({'tokenType': 'Bearer'}));
      await expectLater(api.login('x', password), throwsA(isA<ApiException>()));
      expect(api.tokens, isNull);
    });
  });

  group('authorized calls', () {
    test('send bearer token and keep a sub-path in the base URL', () async {
      late http.Request sent;
      final api = CvErpApi(
        baseUrl: Uri.parse('https://host/cverp/'),
        client: MockClient((req) async {
          sent = req;
          return jsonResponse({'userName': 'manager', 'fullName': 'Trần Minh Quân', 'roles': ['Manager']});
        }),
        clock: () => now,
      )..restore(fresh('A1'));

      final me = await api.me();

      expect(sent.url.toString(), 'https://host/cverp/api/v1/auth/me');
      expect(sent.headers['Authorization'], 'Bearer A1');
      expect(me.canApprove, isTrue);
    });

    test('throw 401 without calling the server when not signed in', () async {
      var calls = 0;
      final api = apiWith((_) async {
        calls++;
        return jsonResponse({});
      });
      await expectLater(api.dashboard(), throwsA(isA<ApiException>().having((e) => e.statusCode, 'status', 401)));
      expect(calls, 0);
    });

    test('refresh once on 401 then retry with the new token', () async {
      final changes = <AuthTokens?>[];
      final seen = <String>[];
      final api = apiWith((req) async {
        seen.add('${req.method} ${req.url.path} ${req.headers['Authorization'] ?? '-'}');
        if (req.url.path.endsWith('/auth/refresh')) {
          expect(jsonDecode(req.body), {'refreshToken': 'r-OLD'});
          return jsonResponse(tokenJson('NEW', 'R2'));
        }
        return req.headers['Authorization'] == 'Bearer NEW' ? jsonResponse([]) : http.Response('', 401);
      }, changes: changes)
        ..restore(fresh('OLD'));

      final items = await api.approvals();

      expect(items, isEmpty);
      expect(seen, [
        'GET /api/v1/approvals Bearer OLD',
        'POST /api/v1/auth/refresh -',
        'GET /api/v1/approvals Bearer NEW',
      ]);
      expect(changes.single?.accessToken, 'NEW');
    });

    test('refresh proactively when the access token is about to expire', () async {
      final seen = <String>[];
      final api = apiWith((req) async {
        seen.add(req.url.path);
        return req.url.path.endsWith('/auth/refresh')
            ? jsonResponse(tokenJson('NEW', 'R2'))
            : jsonResponse({'items': [], 'page': 1, 'pageSize': 20, 'totalCount': 0});
      })
        ..restore(fresh('OLD', life: const Duration(seconds: 30)));

      await api.notifications();

      expect(seen, ['/api/v1/auth/refresh', '/api/v1/notifications']);
    });

    test('concurrent calls share a single refresh', () async {
      var refreshes = 0;
      final api = apiWith((req) async {
        if (req.url.path.endsWith('/auth/refresh')) {
          refreshes++;
          await Future<void>.delayed(const Duration(milliseconds: 10));
          return jsonResponse(tokenJson('NEW', 'R2'));
        }
        return jsonResponse([]);
      })
        ..restore(fresh('OLD', life: Duration.zero));

      await Future.wait([api.approvals(), api.approvals(), api.approvals()]);

      expect(refreshes, 1);
    });

    test('failed refresh clears the session and reports 401', () async {
      final changes = <AuthTokens?>[];
      final api = apiWith((req) async => http.Response('', 401), changes: changes)..restore(fresh('OLD'));

      await expectLater(api.dashboard(), throwsA(isA<ApiException>().having((e) => e.isUnauthorized, '401', isTrue)));
      expect(changes, [null]);
      expect(api.tokens, isNull);
    });
  });

  group('approve', () {
    ApprovalItem item(String path) => ApprovalItem(
          kind: 'stock-document',
          id: 7,
          number: 'PN-2026-0007',
          date: DateTime(2026, 12, 6),
          amount: 1500000,
          description: 'Phiếu nhập Kho chính',
          submittedAt: null,
          isOwnDocument: false,
          approvePath: path,
        );

    test('posts to the server-provided approve path', () async {
      late http.Request sent;
      final api = apiWith((req) async {
        sent = req;
        return jsonResponse({'id': 7, 'status': 'Approved', 'message': 'Đã duyệt PN-2026-0007.'});
      })
        ..restore(fresh('A1'));

      final result = await api.approve(item('/api/v1/stock-documents/7/approve'));

      expect(sent.method, 'POST');
      expect(sent.url.path, '/api/v1/stock-documents/7/approve');
      expect(result.status, 'Approved');
    });

    test('surfaces 422 business-rule message', () async {
      final api = apiWith((_) async =>
          jsonResponse({'title': 'Vi phạm luật nghiệp vụ', 'detail': 'Kỳ 11/2026 đã khóa sổ.', 'status': 422}, 422))
        ..restore(fresh('A1'));

      await expectLater(
        api.approve(item('/api/v1/stock-documents/7/approve')),
        throwsA(isA<ApiException>()
            .having((e) => e.statusCode, 'status', 422)
            .having((e) => e.message, 'message', 'Kỳ 11/2026 đã khóa sổ.')),
      );
    });

    test('refuses paths outside /api/v1/ so the token is never sent elsewhere', () async {
      var calls = 0;
      final api = apiWith((_) async {
        calls++;
        return jsonResponse({});
      })
        ..restore(fresh('A1'));

      for (final bad in ['https://evil.example/x', '/admin/approve', '/api/v1/../../x']) {
        await expectLater(api.approve(item(bad)), throwsA(isA<ApiException>()));
      }
      expect(calls, 0);
    });
  });

  test('notifications passes paging query and parses items', () async {
    late Uri url;
    final api = apiWith((req) async {
      url = req.url;
      return jsonResponse({
        'items': [
          {
            'id': 3,
            'title': 'Tồn thấp',
            'message': 'NVL-001 dưới tồn tối thiểu',
            'category': 'LowStock',
            'severity': 'Warning',
            'linkUrl': null,
            'createdAt': '2026-12-06T07:30:00',
            'isActive': true,
            'isRead': false,
          }
        ],
        'page': 1,
        'pageSize': 20,
        'totalCount': 1,
      });
    })
      ..restore(fresh('A1'));

    final items = await api.notifications(unreadOnly: true);

    expect(url.queryParameters, {'unreadOnly': 'true', 'page': '1', 'pageSize': '20'});
    expect(items.single.severity, 'Warning');
    expect(items.single.isRead, isFalse);
    expect(items.single.markedRead().isRead, isTrue);
  });

  group('review regressions', () {
    test('transient refresh failure (503) keeps the session', () async {
      final changes = <AuthTokens?>[];
      final api = apiWith((req) async => req.url.path.endsWith('/auth/refresh')
          ? http.Response('', 503)
          : http.Response('', 401), changes: changes)
        ..restore(fresh('OLD'));

      await expectLater(api.dashboard(), throwsA(isA<ApiException>().having((e) => e.statusCode, 'status', 503)));
      expect(api.tokens?.accessToken, 'OLD');
      expect(changes, isEmpty);
    });

    test('logout during an in-flight refresh discards the refreshed tokens', () async {
      final changes = <AuthTokens?>[];
      late CvErpApi api;
      api = apiWith((req) async {
        if (req.url.path.endsWith('/auth/refresh')) {
          await api.logout(); // người dùng bấm đăng xuất trong lúc refresh đang chạy
          return jsonResponse(tokenJson('NEW', 'R2'));
        }
        return jsonResponse([]);
      }, changes: changes)
        ..restore(fresh('OLD', life: Duration.zero));

      await expectLater(api.approvals(), throwsA(isA<ApiException>()));
      expect(api.tokens, isNull);
      expect(changes, [null], reason: 'refreshed tokens must not be saved after logout');
    });

    test('401 after another call already refreshed retries without a second refresh', () async {
      var refreshes = 0;
      late CvErpApi api;
      api = apiWith((req) async {
        if (req.url.path.endsWith('/auth/refresh')) {
          refreshes++;
          return jsonResponse(tokenJson('NEW', 'R2'));
        }
        if (req.headers['Authorization'] == 'Bearer OLD') {
          api.restore(fresh('NEW')); // một lời gọi khác đã làm mới token trong lúc request này đang chạy
          return http.Response('', 401);
        }
        return jsonResponse([]);
      })
        ..restore(fresh('OLD'));

      expect(await api.approvals(), isEmpty);
      expect(refreshes, 0);
    });

    test('authorized requests do not follow redirects', () async {
      late http.BaseRequest sent;
      final api = apiWith((req) async {
        sent = req;
        return http.Response('', 302, headers: {'location': 'https://elsewhere.example/'});
      })
        ..restore(fresh('A1'));

      await expectLater(api.dashboard(), throwsA(isA<ApiException>().having((e) => e.statusCode, 'status', 302)));
      expect(sent.followRedirects, isFalse);
    });

    test('non-ClientException transport errors become ApiException', () async {
      final api = apiWith((_) async => throw const FormatException('handshake failed'));
      await expectLater(api.login('x', password), throwsA(isA<ApiException>().having((e) => e.statusCode, 'status', 0)));
    });
  });
}
