import 'dart:convert';

import 'package:cverp_mobile/main.dart';
import 'package:cverp_mobile/src/api/api_client.dart';
import 'package:cverp_mobile/src/api/models.dart';
import 'package:cverp_mobile/src/session.dart';
import 'package:cverp_mobile/src/storage/session_store.dart';
import 'package:cverp_mobile/src/ui/approvals_page.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

http.Response jsonResponse(Object body, [int status = 200]) =>
    http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json'});

Map<String, Object?> approval(int id, {bool own = false}) => {
      'kind': 'stock-document',
      'id': id,
      'number': 'PN-2026-000$id',
      'date': '2026-12-06',
      'amount': 1500000,
      'description': 'Phiếu nhập Kho chính',
      'submittedAt': '2026-12-06T08:00:00',
      'isOwnDocument': own,
      'approvePath': '/api/v1/stock-documents/$id/approve',
    };

void main() {
  final password = 'P${DateTime.now().microsecondsSinceEpoch}!';

  CvErpApi signedInApi(MockClientHandler handler) => CvErpApi(
        baseUrl: Uri.parse('http://erp.local:5090'),
        client: MockClient(handler),
      )..restore(AuthTokens(
          accessToken: 'A', refreshToken: 'R', expiresAt: DateTime.now().add(const Duration(hours: 1))));

  testWidgets('login validates inputs, then signs in and shows the dashboard', (tester) async {
    final session = SessionController(
      store: MemorySessionStore(),
      apiFactory: (b, c) => CvErpApi(
        baseUrl: b,
        onTokensChanged: c,
        client: MockClient((req) async => switch (req.url.path) {
              '/api/v1/auth/token' => jsonResponse({'accessToken': 'A', 'refreshToken': 'R', 'expiresIn': 3600}),
              '/api/v1/auth/me' => jsonResponse({'userName': 'manager', 'fullName': 'Trần Minh Quân', 'roles': ['Manager']}),
              '/api/v1/dashboard' => jsonResponse({
                  'totalStockValue': 1234567,
                  'itemCount': 20,
                  'rawMaterialCount': 12,
                  'lowStockCount': 0,
                  'stockByWarehouse': [],
                  'lowStock': [],
                  'pendingApprovalCount': 2,
                  'unreadNotificationCount': 0,
                }),
              _ => http.Response('', 404),
            }),
      ),
    );
    await session.restore();
    await tester.pumpWidget(CvErpApp(session: session));

    await tester.tap(find.byKey(const Key('login')));
    await tester.pump();
    expect(find.text('Nhập tên đăng nhập'), findsOneWidget);
    expect(find.text('Nhập mật khẩu'), findsOneWidget);

    await tester.enterText(find.byKey(const Key('server')), 'http://erp.local:5090');
    await tester.enterText(find.byKey(const Key('username')), 'manager');
    await tester.enterText(find.byKey(const Key('password')), password);
    await tester.tap(find.byKey(const Key('login')));
    await tester.pumpAndSettle();

    expect(session.status, SessionStatus.signedIn);
    expect(find.text('1.234.567 ₫'), findsOneWidget);
    expect(find.text('Duyệt'), findsOneWidget, reason: 'Manager sees the approvals tab');
  });

  testWidgets('approvals hide the approve button on own documents and approve others', (tester) async {
    var approved = false;
    final api = signedInApi((req) async {
      if (req.method == 'POST' && req.url.path == '/api/v1/stock-documents/1/approve') {
        approved = true;
        return jsonResponse({'id': 1, 'status': 'Approved', 'message': 'Đã duyệt PN-2026-0001.'});
      }
      return jsonResponse(approved ? [approval(2, own: true)] : [approval(1), approval(2, own: true)]);
    });

    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ApprovalsPage(api: api))));
    await tester.pumpAndSettle();

    final own = find.byKey(const Key('approval-stock-document-2'));
    expect(find.descendant(of: own, matching: find.text('Của bạn')), findsOneWidget);
    expect(find.descendant(of: own, matching: find.text('Duyệt')), findsNothing);

    final other = find.byKey(const Key('approval-stock-document-1'));
    await tester.tap(find.descendant(of: other, matching: find.text('Duyệt')));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Duyệt').last);
    await tester.pumpAndSettle();

    expect(approved, isTrue);
    expect(find.text('Đã duyệt PN-2026-0001.'), findsOneWidget);
    expect(find.byKey(const Key('approval-stock-document-1')), findsNothing, reason: 'list reloads after approval');
  });

  testWidgets('approval business-rule error is shown to the user', (tester) async {
    final api = signedInApi((req) async => req.method == 'POST'
        ? jsonResponse({'title': 'Vi phạm luật nghiệp vụ', 'detail': 'Kỳ 11/2026 đã khóa sổ.'}, 422)
        : jsonResponse([approval(1)]));

    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ApprovalsPage(api: api))));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Duyệt'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Duyệt').last);
    await tester.pumpAndSettle();

    expect(find.text('Kỳ 11/2026 đã khóa sổ.'), findsOneWidget);
  });

  testWidgets('load error shows retry that reloads', (tester) async {
    var calls = 0;
    final api = signedInApi((_) async => ++calls == 1 ? http.Response('', 500) : jsonResponse([]));

    await tester.pumpWidget(MaterialApp(home: Scaffold(body: ApprovalsPage(api: api))));
    await tester.pumpAndSettle();
    expect(find.text('Lỗi máy chủ (HTTP 500).'), findsOneWidget);

    await tester.tap(find.text('Thử lại'));
    await tester.pumpAndSettle();
    expect(find.text('Không có chứng từ chờ duyệt.'), findsOneWidget);
  });
}
