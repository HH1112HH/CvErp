import 'package:flutter/material.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../format.dart';
import 'async_view.dart';

class DashboardPage extends StatelessWidget {
  const DashboardPage({super.key, required this.api});

  final CvErpApi api;

  @override
  Widget build(BuildContext context) {
    return AsyncView<Dashboard>(
      load: api.dashboard,
      builder: (context, data, _) => ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.all(16),
        children: [
          _KpiGrid(data: data),
          const SizedBox(height: 24),
          Text('Tồn theo kho', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          if (data.stockByWarehouse.isEmpty) const Text('Chưa có tồn kho.'),
          for (final w in data.stockByWarehouse)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.warehouse_outlined),
              title: Text(w.warehouseName),
              subtitle: Text('SL ${formatQuantity(w.quantity)}'),
              trailing: Text(formatMoney(w.value)),
            ),
          const SizedBox(height: 16),
          Text('Dưới tồn tối thiểu', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          if (data.lowStock.isEmpty) const Text('Không có mã nào dưới tồn tối thiểu.'),
          for (final item in data.lowStock)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: Icon(Icons.warning_amber, color: Theme.of(context).colorScheme.error),
              title: Text('${item.code} · ${item.name}'),
              subtitle: Text('Tồn ${formatQuantity(item.onHand)} / tối thiểu ${formatQuantity(item.minStock)} ${item.unit}'),
              trailing: Text('-${formatQuantity(item.shortage)}'),
            ),
        ],
      ),
    );
  }
}

class _KpiGrid extends StatelessWidget {
  const _KpiGrid({required this.data});

  final Dashboard data;

  @override
  Widget build(BuildContext context) {
    final cards = [
      ('Giá trị tồn kho', formatMoney(data.totalStockValue), Icons.payments_outlined),
      ('Mã hàng', '${data.itemCount} (NVL ${data.rawMaterialCount})', Icons.category_outlined),
      ('Dưới tồn tối thiểu', '${data.lowStockCount}', Icons.trending_down),
      ('Chờ duyệt', '${data.pendingApprovalCount}', Icons.pending_actions),
    ];
    return LayoutBuilder(
      builder: (context, constraints) {
        final columns = constraints.maxWidth >= 600 ? 4 : 2;
        final width = (constraints.maxWidth - (columns - 1) * 12) / columns;
        return Wrap(
          spacing: 12,
          runSpacing: 12,
          children: [
            for (final (label, value, icon) in cards)
              SizedBox(width: width, child: _KpiCard(label: label, value: value, icon: icon)),
          ],
        );
      },
    );
  }
}

class _KpiCard extends StatelessWidget {
  const _KpiCard({required this.label, required this.value, required this.icon});

  final String label;
  final String value;
  final IconData icon;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Card(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Icon(icon, color: theme.colorScheme.primary),
            const SizedBox(height: 8),
            Text(label, style: theme.textTheme.bodySmall),
            Text(value, style: theme.textTheme.titleMedium, maxLines: 1, overflow: TextOverflow.ellipsis),
          ],
        ),
      ),
    );
  }
}
