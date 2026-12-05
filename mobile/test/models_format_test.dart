import 'package:cverp_mobile/src/api/models.dart';
import 'package:cverp_mobile/src/format.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('Dashboard.fromJson', () {
    test('parses decimals, nested lists and counts from API v1 JSON', () {
      final d = Dashboard.fromJson({
        'totalStockValue': 131716825359.4,
        'itemCount': 20,
        'rawMaterialCount': 12,
        'lowStockCount': 1,
        'stockByWarehouse': [
          {'warehouseName': 'Kho chính', 'quantity': 1250.5, 'value': 98000000.0},
        ],
        'lowStock': [
          {'itemId': 4, 'code': 'NVL-004', 'name': 'Thép tấm', 'unit': 'kg', 'onHand': 80, 'minStock': 100, 'shortage': 20},
        ],
        'pendingApprovalCount': 3,
        'unreadNotificationCount': 5,
      });

      expect(d.totalStockValue, closeTo(131716825359.4, 0.001));
      expect(d.stockByWarehouse.single.warehouseName, 'Kho chính');
      expect(d.lowStock.single.shortage, 20);
      expect(d.pendingApprovalCount, 3);
      expect(() => (d.lowStock as List).add(d.lowStock.first), throwsUnsupportedError);
    });

    test('tolerates missing or wrongly typed fields', () {
      final d = Dashboard.fromJson({'itemCount': 'x', 'lowStock': 'oops'});
      expect(d.itemCount, 0);
      expect(d.lowStock, isEmpty);
      expect(d.stockByWarehouse, isEmpty);
    });
  });

  test('ApprovalItem parses DateOnly and labels each kind', () {
    final item = ApprovalItem.fromJson({
      'kind': 'purchase-order',
      'id': 9,
      'number': 'PO-2026-0009',
      'date': '2026-12-05',
      'amount': 250000000,
      'description': 'Đơn mua NCC Minh Phát',
      'submittedAt': '2026-12-05T09:15:00',
      'isOwnDocument': true,
      'approvePath': '/api/v1/purchase-orders/9/approve',
    });
    expect(item.date, DateTime(2026, 12, 5));
    expect(item.isOwnDocument, isTrue);
    expect(item.kindLabel, 'Đơn mua');
    expect(ApprovalItem.fromJson({'kind': 'stocktake'}).kindLabel, 'Kiểm kê');
    expect(ApprovalItem.fromJson({'kind': 'other'}).kindLabel, 'other');
  });

  test('CurrentUser.canApprove only for Administrator or Manager', () {
    expect(CurrentUser.fromJson({'roles': ['Manager']}).canApprove, isTrue);
    expect(CurrentUser.fromJson({'roles': ['Administrator', 'Sales']}).canApprove, isTrue);
    expect(CurrentUser.fromJson({'roles': ['Warehouse']}).canApprove, isFalse);
    expect(CurrentUser.fromJson({}).canApprove, isFalse);
  });

  test('AuthTokens treats the last minute before expiry as expired', () {
    final t = AuthTokens(accessToken: 'a', refreshToken: 'r', expiresAt: DateTime.utc(2026, 1, 1, 12));
    expect(t.isExpiredAt(DateTime.utc(2026, 1, 1, 11, 58)), isFalse);
    expect(t.isExpiredAt(DateTime.utc(2026, 1, 1, 11, 59, 1)), isTrue);
    expect(AuthTokens.fromJson({'accessToken': 'a'}).isValid, isFalse);
  });

  group('format', () {
    test('money uses dot thousands and rounds to dong', () {
      expect(formatMoney(131716825359.4), '131.716.825.359 ₫');
      expect(formatMoney(999), '999 ₫');
      expect(formatMoney(-1234567.6), '-1.234.568 ₫');
      expect(formatMoney(0), '0 ₫');
    });

    test('quantity uses comma decimals and trims zeros', () {
      expect(formatQuantity(1234.5), '1.234,5');
      expect(formatQuantity(1000), '1.000');
      expect(formatQuantity(0.125), '0,125');
      expect(formatQuantity(-2.5), '-2,5');
      expect(formatQuantity(-0.0001), '0');
    });

    test('dates are dd/MM/yyyy', () {
      expect(formatDate(DateTime(2026, 3, 7)), '07/03/2026');
      expect(formatDate(null), '—');
      expect(formatDateTime(DateTime(2026, 3, 7, 9, 5)), '07/03/2026 09:05');
    });
  });
}
