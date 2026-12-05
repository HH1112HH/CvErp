// DTO của REST API v1 (src/CvErp.Web/Api/ApiModels.cs): JSON camelCase, enum dạng chuỗi,
// decimal là số JSON, DateOnly là "yyyy-MM-dd". Bất biến, chỉ parse — không suy luận nghiệp vụ.

double _toDouble(Object? value) => value is num ? value.toDouble() : 0;

int _toInt(Object? value) => value is num ? value.toInt() : 0;

String _toStr(Object? value) => value is String ? value : '';

DateTime? _toDate(Object? value) => value is String ? DateTime.tryParse(value) : null;

List<T> _list<T>(Object? value, T Function(Map<String, dynamic>) parse) => value is List
    ? List.unmodifiable(value.whereType<Map<String, dynamic>>().map(parse))
    : List<T>.unmodifiable(const []);

class AuthTokens {
  const AuthTokens({required this.accessToken, required this.refreshToken, required this.expiresAt});

  final String accessToken;
  final String refreshToken;
  final DateTime expiresAt;

  /// Phản hồi AccessTokenResponse của Identity: {tokenType, accessToken, expiresIn, refreshToken}.
  factory AuthTokens.fromJson(Map<String, dynamic> json, {DateTime? now}) {
    final issuedAt = now ?? DateTime.now();
    return AuthTokens(
      accessToken: _toStr(json['accessToken']),
      refreshToken: _toStr(json['refreshToken']),
      expiresAt: issuedAt.add(Duration(seconds: _toInt(json['expiresIn']))),
    );
  }

  bool get isValid => accessToken.isNotEmpty && refreshToken.isNotEmpty;

  /// Còn dưới 60 giây coi như hết hạn để làm mới trước khi gọi.
  bool isExpiredAt(DateTime now) => !now.isBefore(expiresAt.subtract(const Duration(seconds: 60)));
}

class CurrentUser {
  const CurrentUser({required this.userName, required this.fullName, required this.roles});

  final String userName;
  final String fullName;
  final List<String> roles;

  factory CurrentUser.fromJson(Map<String, dynamic> json) => CurrentUser(
        userName: _toStr(json['userName']),
        fullName: _toStr(json['fullName']),
        roles: json['roles'] is List
            ? List.unmodifiable((json['roles'] as List).whereType<String>())
            : const [],
      );

  /// Hộp duyệt chỉ có dữ liệu cho Administrator/Manager (API trả danh sách rỗng với vai trò khác).
  bool get canApprove => roles.contains('Administrator') || roles.contains('Manager');
}

class WarehouseStock {
  const WarehouseStock({required this.warehouseName, required this.quantity, required this.value});

  final String warehouseName;
  final double quantity;
  final double value;

  factory WarehouseStock.fromJson(Map<String, dynamic> json) => WarehouseStock(
        warehouseName: _toStr(json['warehouseName']),
        quantity: _toDouble(json['quantity']),
        value: _toDouble(json['value']),
      );
}

class LowStockItem {
  const LowStockItem({
    required this.itemId,
    required this.code,
    required this.name,
    required this.unit,
    required this.onHand,
    required this.minStock,
    required this.shortage,
  });

  final int itemId;
  final String code;
  final String name;
  final String unit;
  final double onHand;
  final double minStock;
  final double shortage;

  factory LowStockItem.fromJson(Map<String, dynamic> json) => LowStockItem(
        itemId: _toInt(json['itemId']),
        code: _toStr(json['code']),
        name: _toStr(json['name']),
        unit: _toStr(json['unit']),
        onHand: _toDouble(json['onHand']),
        minStock: _toDouble(json['minStock']),
        shortage: _toDouble(json['shortage']),
      );
}

class Dashboard {
  const Dashboard({
    required this.totalStockValue,
    required this.itemCount,
    required this.rawMaterialCount,
    required this.lowStockCount,
    required this.stockByWarehouse,
    required this.lowStock,
    required this.pendingApprovalCount,
    required this.unreadNotificationCount,
  });

  final double totalStockValue;
  final int itemCount;
  final int rawMaterialCount;
  final int lowStockCount;
  final List<WarehouseStock> stockByWarehouse;
  final List<LowStockItem> lowStock;
  final int pendingApprovalCount;
  final int unreadNotificationCount;

  factory Dashboard.fromJson(Map<String, dynamic> json) => Dashboard(
        totalStockValue: _toDouble(json['totalStockValue']),
        itemCount: _toInt(json['itemCount']),
        rawMaterialCount: _toInt(json['rawMaterialCount']),
        lowStockCount: _toInt(json['lowStockCount']),
        stockByWarehouse: _list(json['stockByWarehouse'], WarehouseStock.fromJson),
        lowStock: _list(json['lowStock'], LowStockItem.fromJson),
        pendingApprovalCount: _toInt(json['pendingApprovalCount']),
        unreadNotificationCount: _toInt(json['unreadNotificationCount']),
      );
}

class ApprovalItem {
  const ApprovalItem({
    required this.kind,
    required this.id,
    required this.number,
    required this.date,
    required this.amount,
    required this.description,
    required this.submittedAt,
    required this.isOwnDocument,
    required this.approvePath,
  });

  /// stock-document | material-issue | production-order | purchase-order | stocktake
  final String kind;
  final int id;
  final String number;
  final DateTime? date;
  final double amount;
  final String description;
  final DateTime? submittedAt;

  /// Người lập/trình không được tự duyệt (máy chủ cũng chặn); app ẩn nút duyệt.
  final bool isOwnDocument;
  final String approvePath;

  factory ApprovalItem.fromJson(Map<String, dynamic> json) => ApprovalItem(
        kind: _toStr(json['kind']),
        id: _toInt(json['id']),
        number: _toStr(json['number']),
        date: _toDate(json['date']),
        amount: _toDouble(json['amount']),
        description: _toStr(json['description']),
        submittedAt: _toDate(json['submittedAt']),
        isOwnDocument: json['isOwnDocument'] == true,
        approvePath: _toStr(json['approvePath']),
      );

  String get kindLabel => switch (kind) {
        'stock-document' => 'Phiếu kho',
        'material-issue' => 'Cấp phát vật tư',
        'production-order' => 'Lệnh sản xuất',
        'purchase-order' => 'Đơn mua',
        'stocktake' => 'Kiểm kê',
        _ => kind,
      };
}

class ActionResult {
  const ActionResult({required this.id, required this.status, required this.message});

  final int id;
  final String status;
  final String message;

  factory ActionResult.fromJson(Map<String, dynamic> json) => ActionResult(
        id: _toInt(json['id']),
        status: _toStr(json['status']),
        message: _toStr(json['message']),
      );
}

class AppNotification {
  const AppNotification({
    required this.id,
    required this.title,
    required this.message,
    required this.category,
    required this.severity,
    required this.createdAt,
    required this.isRead,
  });

  final int id;
  final String title;
  final String message;
  final String category;
  final String severity;
  final DateTime? createdAt;
  final bool isRead;

  factory AppNotification.fromJson(Map<String, dynamic> json) => AppNotification(
        id: _toInt(json['id']),
        title: _toStr(json['title']),
        message: _toStr(json['message']),
        category: _toStr(json['category']),
        severity: _toStr(json['severity']),
        createdAt: _toDate(json['createdAt']),
        isRead: json['isRead'] == true,
      );

  AppNotification markedRead() => AppNotification(
        id: id,
        title: title,
        message: message,
        category: category,
        severity: severity,
        createdAt: createdAt,
        isRead: true,
      );
}
