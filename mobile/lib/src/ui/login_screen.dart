import 'package:flutter/material.dart';

import '../session.dart';

/// Đăng nhập bằng tài khoản CV ERP. Mật khẩu chỉ gửi lên /api/v1/auth/token, không lưu trên máy.
class LoginScreen extends StatefulWidget {
  const LoginScreen({super.key, required this.session});

  final SessionController session;

  @override
  State<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends State<LoginScreen> {
  // Android emulator gọi máy chủ trên máy tính qua 10.0.2.2; iOS simulator dùng localhost.
  static const _defaultServer = 'http://10.0.2.2:5090';

  final _formKey = GlobalKey<FormState>();
  late final _server =
      TextEditingController(text: widget.session.serverUrl.isEmpty ? _defaultServer : widget.session.serverUrl);
  final _username = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  bool _obscure = true;

  @override
  void dispose() {
    _server.dispose();
    _username.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false)) return;
    setState(() => _busy = true);
    try {
      final ok = await widget.session.login(_server.text, _username.text, _password.text);
      if (ok) _password.clear();
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  static String? _required(String? value, String label) =>
      (value == null || value.trim().isEmpty) ? 'Nhập $label' : null;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Form(
                key: _formKey,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Icon(Icons.inventory_2_outlined, size: 56, color: theme.colorScheme.primary),
                    const SizedBox(height: 8),
                    Text('CV ERP', textAlign: TextAlign.center, style: theme.textTheme.headlineMedium),
                    Text('Kho · Sản xuất · Duyệt chứng từ',
                        textAlign: TextAlign.center, style: theme.textTheme.bodyMedium),
                    const SizedBox(height: 32),
                    TextFormField(
                      key: const Key('server'),
                      controller: _server,
                      keyboardType: TextInputType.url,
                      autocorrect: false,
                      decoration: const InputDecoration(
                        labelText: 'Máy chủ',
                        helperText: 'Ví dụ http://192.168.1.10:5090',
                        prefixIcon: Icon(Icons.dns_outlined),
                      ),
                      validator: (v) => SessionController.parseServerUrl(v ?? '') == null
                          ? 'Địa chỉ phải dạng http(s)://máy-chủ:cổng'
                          : null,
                    ),
                    const SizedBox(height: 12),
                    TextFormField(
                      key: const Key('username'),
                      controller: _username,
                      autocorrect: false,
                      textInputAction: TextInputAction.next,
                      autofillHints: const [AutofillHints.username],
                      decoration: const InputDecoration(labelText: 'Tên đăng nhập', prefixIcon: Icon(Icons.person)),
                      validator: (v) => _required(v, 'tên đăng nhập'),
                    ),
                    const SizedBox(height: 12),
                    TextFormField(
                      key: const Key('password'),
                      controller: _password,
                      obscureText: _obscure,
                      autofillHints: const [AutofillHints.password],
                      onFieldSubmitted: (_) => _busy ? null : _submit(),
                      decoration: InputDecoration(
                        labelText: 'Mật khẩu',
                        prefixIcon: const Icon(Icons.lock_outline),
                        suffixIcon: IconButton(
                          tooltip: _obscure ? 'Hiện mật khẩu' : 'Ẩn mật khẩu',
                          icon: Icon(_obscure ? Icons.visibility : Icons.visibility_off),
                          onPressed: () => setState(() => _obscure = !_obscure),
                        ),
                      ),
                      validator: (v) => (v == null || v.isEmpty) ? 'Nhập mật khẩu' : null,
                    ),
                    const SizedBox(height: 16),
                    ListenableBuilder(
                      listenable: widget.session,
                      builder: (context, _) {
                        final error = widget.session.error;
                        return error == null
                            ? const SizedBox.shrink()
                            : Padding(
                                padding: const EdgeInsets.only(bottom: 12),
                                child: Text(error,
                                    key: const Key('login-error'),
                                    style: TextStyle(color: theme.colorScheme.error)),
                              );
                      },
                    ),
                    FilledButton(
                      key: const Key('login'),
                      onPressed: _busy ? null : _submit,
                      child: _busy
                          ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2))
                          : const Text('Đăng nhập'),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
