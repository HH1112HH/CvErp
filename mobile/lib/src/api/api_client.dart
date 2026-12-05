import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

import 'models.dart';

/// Lỗi từ API: máy chủ trả ProblemDetails {title, detail, status} (401/403/404/409/422/429/500).
class ApiException implements Exception {
  const ApiException(this.statusCode, this.message);

  /// 0 = không kết nối được / hết thời gian chờ / phản hồi không hợp lệ.
  final int statusCode;
  final String message;

  bool get isUnauthorized => statusCode == 401;

  @override
  String toString() => 'ApiException($statusCode): $message';
}

typedef TokensChanged = Future<void> Function(AuthTokens? tokens);

/// Client REST API v1 của CV ERP. Chỉ dùng bearer token (API không nhận cookie web).
/// Tự làm mới access token khi sắp hết hạn hoặc khi nhận 401, mỗi lần gọi thử lại tối đa một lần.
class CvErpApi {
  CvErpApi({
    required this.baseUrl,
    http.Client? client,
    DateTime Function()? clock,
    this.onTokensChanged,
    this.timeout = const Duration(seconds: 20),
  })  : _client = client ?? http.Client(),
        _clock = clock ?? DateTime.now;

  static const apiPrefix = '/api/v1/';

  final Uri baseUrl;
  final http.Client _client;
  final DateTime Function() _clock;
  final TokensChanged? onTokensChanged;
  final Duration timeout;

  AuthTokens? _tokens;
  Future<AuthTokens>? _refreshing;

  /// Tăng mỗi lần đăng nhập/đăng xuất: refresh đang chạy dở của phiên cũ sẽ bị bỏ, không ghi đè token.
  int _generation = 0;

  AuthTokens? get tokens => _tokens;

  /// Khôi phục phiên đã lưu (không gọi onTokensChanged).
  void restore(AuthTokens? tokens) {
    _generation++;
    _tokens = tokens;
  }

  Future<AuthTokens> login(String username, String password) async {
    final json = await _send('POST', 'auth/token',
        body: {'username': username, 'password': password}, authorized: false);
    final tokens = AuthTokens.fromJson(_asMap(json), now: _clock());
    if (!tokens.isValid) throw const ApiException(0, 'Máy chủ không trả token hợp lệ.');
    _generation++;
    await _setTokens(tokens);
    return tokens;
  }

  Future<void> logout() {
    _generation++;
    return _setTokens(null);
  }

  Future<CurrentUser> me() async => CurrentUser.fromJson(_asMap(await _send('GET', 'auth/me')));

  Future<Dashboard> dashboard() async => Dashboard.fromJson(_asMap(await _send('GET', 'dashboard')));

  Future<List<ApprovalItem>> approvals() async {
    final json = await _send('GET', 'approvals');
    return json is List
        ? List.unmodifiable(json.whereType<Map<String, dynamic>>().map(ApprovalItem.fromJson))
        : const [];
  }

  /// Duyệt theo approvePath máy chủ trả về; chỉ chấp nhận đường dẫn trong /api/v1/ để token không bị gửi đi nơi khác.
  Future<ActionResult> approve(ApprovalItem item) async {
    final path = item.approvePath;
    if (!path.startsWith(apiPrefix) || path.contains('..')) {
      throw ApiException(0, 'Đường dẫn duyệt không hợp lệ: $path');
    }
    final json = await _send('POST', path.substring(apiPrefix.length));
    return ActionResult.fromJson(_asMap(json));
  }

  Future<List<AppNotification>> notifications({bool unreadOnly = false, int page = 1, int pageSize = 20}) async {
    final json = _asMap(await _send('GET', 'notifications',
        query: {'unreadOnly': '$unreadOnly', 'page': '$page', 'pageSize': '$pageSize'}));
    final items = json['items'];
    return items is List
        ? List.unmodifiable(items.whereType<Map<String, dynamic>>().map(AppNotification.fromJson))
        : const [];
  }

  Future<void> markNotificationRead(int id) => _send('POST', 'notifications/$id/read');

  void close() => _client.close();

  // ---------------------------------------------------------------- nội bộ

  Uri _uri(String relativePath, [Map<String, String>? query]) {
    final basePath = baseUrl.path.endsWith('/') ? baseUrl.path : '${baseUrl.path}/';
    return baseUrl.replace(path: '$basePath${apiPrefix.substring(1)}$relativePath', queryParameters: query);
  }

  Future<Object?> _send(String method, String path,
      {Object? body, Map<String, String>? query, bool authorized = true}) async {
    if (authorized) {
      final current = _tokens;
      if (current == null) throw const ApiException(401, 'Chưa đăng nhập.');
      if (current.isExpiredAt(_clock())) await _refresh();
    }

    final usedAccessToken = _tokens?.accessToken;
    var response = await _raw(method, path, body: body, query: query, authorized: authorized);
    if (authorized && response.statusCode == 401) {
      // Lời gọi khác có thể đã làm mới token trong lúc chờ: chỉ refresh nếu token vẫn là token vừa bị từ chối.
      if (_tokens == null) throw const ApiException(401, 'Phiên đăng nhập đã kết thúc.');
      if (_tokens!.accessToken == usedAccessToken) await _refresh();
      response = await _raw(method, path, body: body, query: query, authorized: true);
    }
    return _decode(response);
  }

  Future<http.Response> _raw(String method, String path,
      {Object? body, Map<String, String>? query, required bool authorized}) async {
    final request = http.Request(method, _uri(path, query))
      ..headers['Accept'] = 'application/json'
      // Không theo chuyển hướng: tránh mang header Authorization sang địa chỉ khác; 3xx coi là lỗi.
      ..followRedirects = false;
    if (authorized && _tokens != null) request.headers['Authorization'] = 'Bearer ${_tokens!.accessToken}';
    if (body != null) {
      request.headers['Content-Type'] = 'application/json; charset=utf-8';
      request.body = jsonEncode(body);
    }
    try {
      return await http.Response.fromStream(await _client.send(request).timeout(timeout));
    } on TimeoutException {
      throw const ApiException(0, 'Máy chủ không phản hồi (hết thời gian chờ).');
    } on http.ClientException catch (e) {
      throw ApiException(0, 'Không kết nối được máy chủ: ${e.message}');
    } on Exception catch (e) {
      // SocketException/HandshakeException (chứng chỉ HTTPS)... không bị IOClient bọc thành ClientException.
      throw ApiException(0, 'Lỗi kết nối máy chủ: $e');
    }
  }

  /// Gộp các lời gọi làm mới đồng thời thành một (refresh token chỉ nên dùng một lần).
  Future<AuthTokens> _refresh() {
    return _refreshing ??= _doRefresh().whenComplete(() => _refreshing = null);
  }

  Future<AuthTokens> _doRefresh() async {
    final refreshToken = _tokens?.refreshToken;
    if (refreshToken == null || refreshToken.isEmpty) {
      throw const ApiException(401, 'Phiên đăng nhập đã hết hạn.');
    }
    final generation = _generation;
    final response =
        await _raw('POST', 'auth/refresh', body: {'refreshToken': refreshToken}, authorized: false);
    if (generation != _generation) {
      throw const ApiException(401, 'Phiên đăng nhập đã kết thúc.');
    }
    final status = response.statusCode;
    if (status == 400 || status == 401 || status == 403) {
      _generation++;
      await _setTokens(null);
      throw const ApiException(401, 'Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.');
    }
    if (status != 200) {
      // Lỗi tạm thời (500/503/429...): giữ phiên, người dùng thử lại sau.
      throw ApiException(status, _problemMessage(status, null));
    }
    final tokens = AuthTokens.fromJson(_asMap(_decode(response)), now: _clock());
    if (!tokens.isValid) throw const ApiException(0, 'Máy chủ không trả token hợp lệ.');
    await _setTokens(tokens);
    return tokens;
  }

  Future<void> _setTokens(AuthTokens? tokens) async {
    _tokens = tokens;
    await onTokensChanged?.call(tokens);
  }

  Object? _decode(http.Response response) {
    final text = utf8.decode(response.bodyBytes);
    Object? json;
    if (text.isNotEmpty) {
      try {
        json = jsonDecode(text);
      } on FormatException {
        json = null;
      }
    }
    if (response.statusCode >= 200 && response.statusCode < 300) return json;
    throw ApiException(response.statusCode, _problemMessage(response.statusCode, json));
  }

  static String _problemMessage(int status, Object? json) {
    if (json is Map<String, dynamic>) {
      final detail = json['detail'];
      if (detail is String && detail.isNotEmpty) return detail;
      final title = json['title'];
      if (title is String && title.isNotEmpty) return title;
    }
    return switch (status) {
      401 => 'Sai tài khoản hoặc mật khẩu, hoặc phiên đã hết hạn.',
      403 => 'Không có quyền thực hiện thao tác này.',
      404 => 'Không tìm thấy dữ liệu.',
      429 => 'Thao tác quá nhanh, vui lòng thử lại sau ít phút.',
      _ => 'Lỗi máy chủ (HTTP $status).',
    };
  }

  static Map<String, dynamic> _asMap(Object? json) {
    if (json is Map<String, dynamic>) return json;
    throw const ApiException(0, 'Phản hồi từ máy chủ không đúng định dạng.');
  }
}

