import 'package:flutter/foundation.dart';

import 'api/api_client.dart';
import 'api/models.dart';
import 'storage/session_store.dart';

typedef ApiFactory = CvErpApi Function(Uri baseUrl, TokensChanged onTokensChanged);

enum SessionStatus { loading, signedOut, signedIn }

/// Trạng thái đăng nhập của app: máy chủ nào, ai đang đăng nhập, client API hiện tại.
class SessionController extends ChangeNotifier {
  SessionController({required SessionStore store, ApiFactory? apiFactory})
      : _store = store,
        _apiFactory = apiFactory ?? _defaultApi;

  final SessionStore _store;
  final ApiFactory _apiFactory;

  SessionStatus _status = SessionStatus.loading;
  String _serverUrl = '';
  CvErpApi? _api;
  CurrentUser? _user;
  String? _error;

  SessionStatus get status => _status;
  String get serverUrl => _serverUrl;
  CurrentUser? get user => _user;
  String? get error => _error;

  /// Chỉ gọi khi status == signedIn.
  CvErpApi get api => _api ?? (throw StateError('Chưa đăng nhập'));

  static CvErpApi _defaultApi(Uri baseUrl, TokensChanged onTokensChanged) =>
      CvErpApi(baseUrl: baseUrl, onTokensChanged: onTokensChanged);

  /// Chấp nhận http/https có host; bỏ query/fragment. Trả null nếu không hợp lệ.
  static Uri? parseServerUrl(String input) {
    final uri = Uri.tryParse(input.trim());
    if (uri == null || !(uri.isScheme('http') || uri.isScheme('https')) || uri.host.isEmpty) return null;
    final path = uri.path.endsWith('/') ? uri.path.substring(0, uri.path.length - 1) : uri.path;
    return Uri(scheme: uri.scheme, host: uri.host, port: uri.hasPort ? uri.port : null, path: path);
  }

  /// Không bao giờ để app kẹt ở trạng thái loading: mọi lỗi (kể cả lỗi Keychain/Keystore) → signedOut + thông báo.
  Future<void> restore() async {
    CvErpApi? api;
    try {
      final saved = await _store.load();
      _serverUrl = saved?.serverUrl ?? '';
      final baseUrl = parseServerUrl(_serverUrl);
      if (saved?.tokens == null || baseUrl == null) {
        _setStatus(SessionStatus.signedOut);
        return;
      }
      api = _createApi(baseUrl)..restore(saved!.tokens);
      _user = await api.me();
      _api = api;
      _error = null;
      _setStatus(SessionStatus.signedIn);
    } on ApiException catch (e) {
      api?.close();
      _error = e.isUnauthorized ? null : '${e.message} Đăng nhập lại khi có kết nối.';
      _setStatus(SessionStatus.signedOut);
    } on Object catch (e) {
      api?.close();
      _error = 'Không đọc được phiên đã lưu: $e';
      _setStatus(SessionStatus.signedOut);
    }
  }

  /// Trả true nếu đăng nhập thành công; lỗi nằm ở [error].
  Future<bool> login(String serverUrl, String username, String password) async {
    final baseUrl = parseServerUrl(serverUrl);
    if (baseUrl == null) {
      _error = 'Địa chỉ máy chủ phải dạng http(s)://máy-chủ:cổng';
      notifyListeners();
      return false;
    }
    final api = _createApi(baseUrl);
    try {
      await api.login(username.trim(), password);
      final user = await api.me();
      _api?.close();
      _api = api;
      _user = user;
      _serverUrl = baseUrl.toString();
      _error = null;
      await _store.saveServerUrl(_serverUrl);
      _setStatus(SessionStatus.signedIn);
      return true;
    } on Object catch (e) {
      api.close();
      try {
        await _store.saveTokens(null);
      } on Object {
        // Lỗi lưu trữ không được che lỗi đăng nhập gốc.
      }
      _error = e is ApiException ? e.message : 'Đăng nhập thất bại: $e';
      notifyListeners();
      return false;
    }
  }

  Future<void> logout() async {
    final api = _api;
    _api = null;
    _user = null;
    _error = null;
    // Đổi trạng thái + báo giao diện trước (không màn nào còn đọc `api`), rồi mới xóa token;
    // đặt trước cũng để callback xóa token không báo nhầm "phiên hết hạn".
    _setStatus(SessionStatus.signedOut);
    try {
      if (api != null) {
        await api.logout();
        api.close();
      } else {
        await _store.saveTokens(null);
      }
    } on Object catch (e) {
      _error = 'Đã đăng xuất nhưng chưa xóa được token trên máy: $e';
      notifyListeners();
    }
  }

  CvErpApi _createApi(Uri baseUrl) => _apiFactory(baseUrl, _onTokensChanged);

  Future<void> _onTokensChanged(AuthTokens? tokens) async {
    await _store.saveTokens(tokens);
    // Refresh thất bại giữa chừng → về màn đăng nhập.
    if (tokens == null && _status == SessionStatus.signedIn) {
      _api = null;
      _user = null;
      _error = 'Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.';
      _setStatus(SessionStatus.signedOut);
    }
  }

  void _setStatus(SessionStatus status) {
    _status = status;
    notifyListeners();
  }

  @override
  void dispose() {
    _api?.close();
    super.dispose();
  }
}
