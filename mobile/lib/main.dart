import 'package:flutter/material.dart';

import 'src/session.dart';
import 'src/storage/session_store.dart';
import 'src/ui/home_screen.dart';
import 'src/ui/login_screen.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  final session = SessionController(store: SecureSessionStore())..restore();
  runApp(CvErpApp(session: session));
}

/// CV ERP mobile (4.5): tổng quan kho, hộp duyệt chứng từ, thông báo — qua REST API v1.
class CvErpApp extends StatelessWidget {
  const CvErpApp({super.key, required this.session});

  final SessionController session;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'CV ERP',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(colorSchemeSeed: const Color(0xFF1F6FEB), useMaterial3: true),
      darkTheme: ThemeData(
        colorSchemeSeed: const Color(0xFF1F6FEB),
        brightness: Brightness.dark,
        useMaterial3: true,
      ),
      home: ListenableBuilder(
        listenable: session,
        builder: (context, _) => switch (session.status) {
          SessionStatus.loading => const Scaffold(body: Center(child: CircularProgressIndicator())),
          SessionStatus.signedOut => LoginScreen(session: session),
          SessionStatus.signedIn => HomeScreen(session: session),
        },
      ),
    );
  }
}
