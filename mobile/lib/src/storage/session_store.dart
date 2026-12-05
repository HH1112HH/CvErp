import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../api/models.dart';

/// Phiên lưu trên máy: địa chỉ máy chủ (giữ lại khi đăng xuất) + token (xóa khi đăng xuất).
/// Không bao giờ lưu mật khẩu.
class StoredSession {
  const StoredSession({required this.serverUrl, this.tokens});

  final String serverUrl;
  final AuthTokens? tokens;
}

abstract interface class SessionStore {
  Future<StoredSession?> load();

  Future<void> saveServerUrl(String serverUrl);

  Future<void> saveTokens(AuthTokens? tokens);
}

/// Keychain (iOS) / Keystore (Android).
class SecureSessionStore implements SessionStore {
  SecureSessionStore([FlutterSecureStorage? storage])
      : _storage = storage ??
            const FlutterSecureStorage(
              // Token chỉ dùng trên máy này, không đồng bộ iCloud Keychain / không khôi phục sang máy khác.
              iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock_this_device),
            );

  static const _serverKey = 'cverp.serverUrl';
  static const _accessKey = 'cverp.accessToken';
  static const _refreshKey = 'cverp.refreshToken';
  static const _expiresKey = 'cverp.expiresAt';

  final FlutterSecureStorage _storage;

  @override
  Future<StoredSession?> load() async {
    final values = await _storage.readAll();
    final server = values[_serverKey];
    if (server == null || server.isEmpty) return null;

    final access = values[_accessKey] ?? '';
    final refresh = values[_refreshKey] ?? '';
    final expires = DateTime.tryParse(values[_expiresKey] ?? '');
    final tokens = access.isNotEmpty && refresh.isNotEmpty && expires != null
        ? AuthTokens(accessToken: access, refreshToken: refresh, expiresAt: expires)
        : null;
    return StoredSession(serverUrl: server, tokens: tokens);
  }

  @override
  Future<void> saveServerUrl(String serverUrl) => _storage.write(key: _serverKey, value: serverUrl);

  @override
  Future<void> saveTokens(AuthTokens? tokens) async {
    if (tokens == null) {
      await Future.wait([_accessKey, _refreshKey, _expiresKey].map((k) => _storage.delete(key: k)));
      return;
    }
    await _storage.write(key: _accessKey, value: tokens.accessToken);
    await _storage.write(key: _refreshKey, value: tokens.refreshToken);
    await _storage.write(key: _expiresKey, value: tokens.expiresAt.toUtc().toIso8601String());
  }
}

/// Dùng cho test và khi chạy thử không cần lưu bền.
class MemorySessionStore implements SessionStore {
  MemorySessionStore([this._session]);

  StoredSession? _session;

  StoredSession? get current => _session;

  @override
  Future<StoredSession?> load() async => _session;

  @override
  Future<void> saveServerUrl(String serverUrl) async =>
      _session = StoredSession(serverUrl: serverUrl, tokens: _session?.tokens);

  @override
  Future<void> saveTokens(AuthTokens? tokens) async =>
      _session = StoredSession(serverUrl: _session?.serverUrl ?? '', tokens: tokens);
}
