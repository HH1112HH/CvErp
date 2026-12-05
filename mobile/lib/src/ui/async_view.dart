import 'package:flutter/material.dart';

import '../api/api_client.dart';

/// Tải dữ liệu một lần, hiện vòng chờ / lỗi + nút thử lại / nội dung; kéo xuống để tải lại.
class AsyncView<T> extends StatefulWidget {
  const AsyncView({super.key, required this.load, required this.builder});

  final Future<T> Function() load;
  final Widget Function(BuildContext context, T data, Future<void> Function() reload) builder;

  @override
  State<AsyncView<T>> createState() => _AsyncViewState<T>();
}

class _AsyncViewState<T> extends State<AsyncView<T>> {
  late Future<T> _future = widget.load();

  Future<void> _reload() async {
    if (!mounted) return;
    final next = widget.load();
    setState(() {
      _future = next;
    });
    try {
      await next;
    } on Object {
      // Lỗi đã được FutureBuilder hiển thị; bỏ qua ở đây để RefreshIndicator kết thúc bình thường.
    }
  }

  @override
  Widget build(BuildContext context) {
    return FutureBuilder<T>(
      future: _future,
      builder: (context, snapshot) {
        if (snapshot.connectionState != ConnectionState.done) {
          // Khi tải lại, FutureBuilder giữ dữ liệu cũ: tiếp tục hiện nó (không nháy, giữ vị trí cuộn).
          return snapshot.hasData
              ? RefreshIndicator(onRefresh: _reload, child: widget.builder(context, snapshot.data as T, _reload))
              : const Center(child: CircularProgressIndicator());
        }
        if (snapshot.hasError) {
          final error = snapshot.error;
          final message = error is ApiException ? error.message : 'Có lỗi không mong muốn: $error';
          return ErrorPanel(message: message, onRetry: _reload);
        }
        return RefreshIndicator(
          onRefresh: _reload,
          child: widget.builder(context, snapshot.data as T, _reload),
        );
      },
    );
  }
}

class ErrorPanel extends StatelessWidget {
  const ErrorPanel({super.key, required this.message, required this.onRetry});

  final String message;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    return Center(
      child: Padding(
        padding: const EdgeInsets.all(24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(Icons.cloud_off, size: 48, color: Theme.of(context).colorScheme.error),
            const SizedBox(height: 12),
            Text(message, textAlign: TextAlign.center),
            const SizedBox(height: 16),
            FilledButton.icon(onPressed: onRetry, icon: const Icon(Icons.refresh), label: const Text('Thử lại')),
          ],
        ),
      ),
    );
  }
}

/// Danh sách rỗng vẫn cuộn được để kéo-làm-mới hoạt động.
class EmptyList extends StatelessWidget {
  const EmptyList({super.key, required this.message, this.icon = Icons.inbox_outlined});

  final String message;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    return ListView(
      physics: const AlwaysScrollableScrollPhysics(),
      children: [
        const SizedBox(height: 120),
        Icon(icon, size: 48, color: Theme.of(context).colorScheme.outline),
        const SizedBox(height: 12),
        Center(child: Text(message)),
      ],
    );
  }
}
