import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../format.dart';
import 'async_view.dart';

/// Hộp duyệt: 5 loại chứng từ chờ duyệt. Luật nghiệp vụ (hạn mức, kỳ khóa sổ, không tự duyệt)
/// do máy chủ kiểm tra; app chỉ ẩn nút với chứng từ của chính mình và hiện lỗi 409/422 trả về.
class ApprovalsPage extends StatelessWidget {
  const ApprovalsPage({super.key, required this.api});

  final CvErpApi api;

  @override
  Widget build(BuildContext context) {
    return AsyncView<List<ApprovalItem>>(
      load: api.approvals,
      builder: (context, items, reload) => items.isEmpty
          ? const EmptyList(message: 'Không có chứng từ chờ duyệt.', icon: Icons.task_alt)
          : ListView.separated(
              physics: const AlwaysScrollableScrollPhysics(),
              itemCount: items.length,
              separatorBuilder: (_, _) => const Divider(height: 1),
              itemBuilder: (context, i) => _ApprovalTile(item: items[i], api: api, onApproved: reload),
            ),
    );
  }
}

class _ApprovalTile extends StatefulWidget {
  const _ApprovalTile({required this.item, required this.api, required this.onApproved});

  final ApprovalItem item;
  final CvErpApi api;
  final Future<void> Function() onApproved;

  @override
  State<_ApprovalTile> createState() => _ApprovalTileState();
}

class _ApprovalTileState extends State<_ApprovalTile> {
  bool _busy = false;

  Future<void> _approve() async {
    final item = widget.item;
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text('Duyệt ${item.number}?'),
        content: Text('${item.kindLabel} · ${item.description}\nGiá trị ${formatMoney(item.amount)}'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          FilledButton(onPressed: () => Navigator.pop(context, true), child: const Text('Duyệt')),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    setState(() => _busy = true);
    final messenger = ScaffoldMessenger.of(context);
    try {
      final result = await widget.api.approve(item);
      messenger.showSnackBar(SnackBar(content: Text(result.message.isEmpty ? 'Đã duyệt ${item.number}.' : result.message)));
      await widget.onApproved();
    } on ApiException catch (e) {
      messenger.showSnackBar(SnackBar(content: Text(e.message)));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    return ListTile(
      key: Key('approval-${item.kind}-${item.id}'),
      title: Text('${item.number} · ${item.kindLabel}'),
      subtitle: Text('${item.description}\n${formatDate(item.date)} · ${formatMoney(item.amount)}'),
      isThreeLine: true,
      trailing: item.isOwnDocument
          ? const Tooltip(message: 'Chứng từ do bạn lập/trình — người khác phải duyệt', child: Chip(label: Text('Của bạn')))
          : _busy
              ? const SizedBox(width: 24, height: 24, child: CircularProgressIndicator(strokeWidth: 2))
              : FilledButton.tonal(onPressed: _approve, child: const Text('Duyệt')),
    );
  }
}
