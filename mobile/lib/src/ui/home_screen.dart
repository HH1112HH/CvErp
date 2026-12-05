import 'package:flutter/material.dart';

import '../session.dart';
import 'approvals_page.dart';
import 'dashboard_page.dart';
import 'notifications_page.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.session});

  final SessionController session;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  int _index = 0;

  @override
  Widget build(BuildContext context) {
    final session = widget.session;
    final api = session.api;
    final canApprove = session.user?.canApprove ?? false;

    // Tab duyệt chỉ hiện với Quản trị/Quản lý (API trả rỗng cho vai trò khác).
    final tabs = <(String, IconData, Widget)>[
      ('Tổng quan', Icons.dashboard_outlined, DashboardPage(api: api)),
      if (canApprove) ('Duyệt', Icons.fact_check_outlined, ApprovalsPage(api: api)),
      ('Thông báo', Icons.notifications_outlined, NotificationsPage(api: api)),
    ];
    final index = _index.clamp(0, tabs.length - 1);

    return Scaffold(
      appBar: AppBar(
        title: Text(tabs[index].$1),
        actions: [
          Padding(
            padding: const EdgeInsets.only(right: 4),
            child: Center(child: Text(session.user?.fullName ?? '', overflow: TextOverflow.ellipsis)),
          ),
          IconButton(
            key: const Key('logout'),
            tooltip: 'Đăng xuất',
            icon: const Icon(Icons.logout),
            onPressed: session.logout,
          ),
        ],
      ),
      body: tabs[index].$3,
      bottomNavigationBar: NavigationBar(
        selectedIndex: index,
        onDestinationSelected: (i) => setState(() => _index = i),
        destinations: [
          for (final (label, icon, _) in tabs) NavigationDestination(icon: Icon(icon), label: label),
        ],
      ),
    );
  }
}
