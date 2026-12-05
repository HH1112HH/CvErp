import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../format.dart';
import 'async_view.dart';

class NotificationsPage extends StatelessWidget {
  const NotificationsPage({super.key, required this.api});

  final CvErpApi api;

  @override
  Widget build(BuildContext context) {
    return AsyncView<List<AppNotification>>(
      load: api.notifications,
      builder: (context, items, _) => items.isEmpty
          ? const EmptyList(message: 'Chưa có thông báo.', icon: Icons.notifications_none)
          : _NotificationList(initial: items, api: api),
    );
  }
}

class _NotificationList extends StatefulWidget {
  const _NotificationList({required this.initial, required this.api});

  final List<AppNotification> initial;
  final CvErpApi api;

  @override
  State<_NotificationList> createState() => _NotificationListState();
}

class _NotificationListState extends State<_NotificationList> {
  late List<AppNotification> _items = widget.initial;

  @override
  void didUpdateWidget(covariant _NotificationList oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!identical(oldWidget.initial, widget.initial)) _items = widget.initial;
  }

  Future<void> _markRead(AppNotification n) async {
    if (n.isRead) return;
    try {
      await widget.api.markNotificationRead(n.id);
      if (!mounted) return;
      setState(() => _items = [for (final x in _items) x.id == n.id ? x.markedRead() : x]);
    } on ApiException catch (e) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(e.message)));
    }
  }

  static IconData _icon(String severity) => switch (severity) {
        'Critical' => Icons.error_outline,
        'Warning' => Icons.warning_amber,
        _ => Icons.info_outline,
      };

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return ListView.separated(
      physics: const AlwaysScrollableScrollPhysics(),
      itemCount: _items.length,
      separatorBuilder: (_, _) => const Divider(height: 1),
      itemBuilder: (context, i) {
        final n = _items[i];
        return ListTile(
          key: Key('notification-${n.id}'),
          leading: Icon(_icon(n.severity), color: n.isRead ? theme.colorScheme.outline : theme.colorScheme.primary),
          title: Text(n.title, style: n.isRead ? null : const TextStyle(fontWeight: FontWeight.w600)),
          subtitle: Text('${n.message}\n${formatDateTime(n.createdAt)}'),
          isThreeLine: true,
          onTap: () => _markRead(n),
        );
      },
    );
  }
}
