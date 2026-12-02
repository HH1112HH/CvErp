using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>Seed dữ liệu demo cho 2.9: khách hàng, đơn bán và hóa đơn.</summary>
public partial class DbSeeder
{
    private async Task SeedCustomersAsync()
    {
        if (await _db.Customers.AnyAsync())
        {
            return;
        }

        var customers = new List<Customer>
        {
            new()
            {
                Code = "KH-DETPHU",
                Name = "Công ty CP Dệt Phú Xuân",
                TaxCode = "3301234567",
                Address = "Khu công nghiệp Phú Bài, thị xã Hương Thủy, TP Huế",
                ContactName = "Nguyễn Văn Bình",
                Phone = "0234 3856 999",
                Email = "mua@detphuxuan.vn",
                Note = "Khách hàng dệt may truyền thống",
                CreatedAt = DateTime.UtcNow.AddMonths(-30)
            },
            new()
            {
                Code = "KH-MAYAN",
                Name = "Công ty TNHH May An Phú",
                TaxCode = "3302345678",
                Address = "Cụm công nghiệp An Hòa, TP Huế",
                ContactName = "Trần Thị Mai",
                Phone = "0234 3951 888",
                Email = "vattu@mayanphu.vn",
                Note = "Đặt sợi theo quý, thanh toán chuyển khoản",
                CreatedAt = DateTime.UtcNow.AddMonths(-30)
            },
            new()
            {
                Code = "KH-XNKMT",
                Name = "Công ty CP Xuất nhập khẩu Miền Trung",
                TaxCode = "3303456789",
                Address = "Số 12 Lê Lợi, TP Huế",
                ContactName = "Lê Quốc Hưng",
                Phone = "0234 3822 111",
                Email = "sales@xnkmientrung.vn",
                Note = "Khách xuất khẩu, cần hóa đơn GTGT",
                CreatedAt = DateTime.UtcNow.AddMonths(-30)
            },
            new()
            {
                Code = "KH-BAOAN",
                Name = "Công ty TNHH Bao bì An Khang",
                TaxCode = "3304567890",
                Address = "KCN Hòa Khánh, Đà Nẵng",
                ContactName = "Phạm Anh Khoa",
                Phone = "0236 3737 555",
                Email = "info@baobiankhang.vn",
                Note = "Mua sợi làm dây đai bao bì",
                CreatedAt = DateTime.UtcNow.AddMonths(-30)
            }
        };
        _db.Customers.AddRange(customers);
        await _db.SaveChangesAsync();
    }

    private async Task SeedSalesAsync()
    {
        // Danh mục khách hàng phải có trước khi sinh lịch sử bán hàng;
        // đơn bán hiện tại chỉ tạo khi database chưa có đơn nào.
        await SeedCustomersAsync();
        if (await _db.SalesOrders.AnyAsync())
        {
            return;
        }

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Code == "KHO-TP");
        var profile = await _db.CompanyProfiles.AsNoTracking()
            .Where(x => x.EffectiveTo == null)
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();
        if (warehouse is null || profile is null)
        {
            return;
        }

        var items = await _db.Items
            .Where(x => x.Code == "CVCM-30" || x.Code == "CVCD-30"
                        || x.Code == "TCCM-30" || x.Code == "RECY-30")
            .ToDictionaryAsync(x => x.Code);
        if (items.Count < 4)
        {
            return;
        }

        var customers = await _db.Customers.Where(x => x.IsActive).OrderBy(x => x.Id).ToListAsync();
        if (customers.Count < 4)
        {
            return;
        }

        var order1Date = _today.AddDays(-5);
        var order1 = new SalesOrder
        {
            OrderNo = NextNo(DocumentPrefixes.SalesOrder, order1Date),
            Status = SalesOrderStatus.Invoiced,
            OrderDate = order1Date,
            CustomerId = customers[0].Id,
            WarehouseId = warehouse.Id,
            PaymentMethod = "Chuyển khoản",
            TaxRate = 10m,
            Note = "Hợp đồng nguyên tắc số HĐ-2026-018",
            CreatedById = _sales.Id,
            CreatedAt = Stamp(order1Date, 8),
            ConfirmedById = _sales.Id,
            ConfirmedAt = Stamp(order1Date, 9)
        };
        AddSalesLine(order1, items["CVCM-30"], 2_500m, 105_000m, "Sợi CVCM Ne 30");
        AddSalesLine(order1, items["TCCM-30"], 1_200m, 98_000m, "Sợi TCCM Ne 30");
        RecalculateSalesOrder(order1);
        _db.SalesOrders.Add(order1);
        await _db.SaveChangesAsync();

        var issue1 = await CreatePostedSalesIssueAsync(order1, order1Date, "Xuất bán theo đơn " + order1.OrderNo);
        order1.StockDocumentId = issue1.Id;
        await _db.SaveChangesAsync();

        var invoiceSeries = $"AA/{order1Date:yy}E";
        var cancelledInvoice = BuildInvoice(order1, customers[0], profile, InvoiceType.Vat,
            order1Date.AddDays(1), NextInvoiceNumber(invoiceSeries, order1Date.AddDays(1).Year),
            "Hủy do sai địa chỉ người mua", invoiceSeries);
        cancelledInvoice.Status = InvoiceStatus.Cancelled;
        cancelledInvoice.CancelledById = _manager.Id;
        cancelledInvoice.CancelledAt = Stamp(order1Date.AddDays(1), 15);
        _db.Invoices.Add(cancelledInvoice);
        await _db.SaveChangesAsync();

        var issuedInvoice = BuildInvoice(order1, customers[0], profile, InvoiceType.Vat,
            order1Date.AddDays(2), NextInvoiceNumber(invoiceSeries, order1Date.AddDays(2).Year), null, invoiceSeries);
        issuedInvoice.ReplacesInvoiceId = cancelledInvoice.Id;
        _db.Invoices.Add(issuedInvoice);
        await _db.SaveChangesAsync();

        var order2Date = _today.AddDays(-3);
        var order2 = new SalesOrder
        {
            OrderNo = NextNo(DocumentPrefixes.SalesOrder, order2Date),
            Status = SalesOrderStatus.Confirmed,
            OrderDate = order2Date,
            CustomerId = customers[1].Id,
            WarehouseId = warehouse.Id,
            PaymentMethod = "Chuyển khoản",
            TaxRate = 10m,
            Note = "Đơn hàng tháng, chờ phát hành hóa đơn",
            CreatedById = _sales.Id,
            CreatedAt = Stamp(order2Date, 8),
            ConfirmedById = _sales.Id,
            ConfirmedAt = Stamp(order2Date, 9)
        };
        AddSalesLine(order2, items["CVCD-30"], 800m, 112_000m, "Sợi CVCD Ne 30");
        RecalculateSalesOrder(order2);
        _db.SalesOrders.Add(order2);
        await _db.SaveChangesAsync();

        var issue2 = await CreatePostedSalesIssueAsync(order2, order2Date, "Xuất bán theo đơn " + order2.OrderNo);
        order2.StockDocumentId = issue2.Id;
        await _db.SaveChangesAsync();

        var order3Date = _today.AddDays(-1);
        var order3 = new SalesOrder
        {
            OrderNo = NextNo(DocumentPrefixes.SalesOrder, order3Date),
            Status = SalesOrderStatus.Draft,
            OrderDate = order3Date,
            CustomerId = customers[3].Id,
            WarehouseId = warehouse.Id,
            PaymentMethod = "Tiền mặt",
            TaxRate = 10m,
            Note = "Đơn nháp chờ duyệt giá",
            CreatedById = _sales.Id,
            CreatedAt = Stamp(order3Date, 8)
        };
        AddSalesLine(order3, items["RECY-30"], 500m, 92_000m, "Sợi Recycled Ne 30");
        RecalculateSalesOrder(order3);
        _db.SalesOrders.Add(order3);
        await _db.SaveChangesAsync();
    }

    private async Task<StockDocument> CreatePostedSalesIssueAsync(SalesOrder order, DateOnly date, string note)
    {
        var document = new StockDocument
        {
            DocumentNo = NextNo(DocumentPrefixes.Issue, date),
            Type = StockDocumentType.Issue,
            Status = DocumentStatus.Posted,
            DocumentDate = date,
            WarehouseId = order.WarehouseId,
            Note = note,
            CreatedById = _warehouse.Id,
            CreatedAt = Stamp(date, 7),
            SubmittedById = _warehouse.Id,
            SubmittedAt = Stamp(date, 8),
            ApprovedById = _manager.Id,
            ApprovedAt = Stamp(date, 9),
            PostedById = _warehouse.Id,
            PostedAt = Stamp(date, 10)
        };

        var issuedLots = new List<(StockDocumentLine Line, ItemLot? Lot)>();
        foreach (var line in order.Lines)
        {
            var item = await _db.Items.FirstAsync(x => x.Id == line.ItemId);
            if (!item.IsLotTracked)
            {
                var plainLine = new StockDocumentLine
                {
                    ItemId = item.Id,
                    Quantity = line.Quantity,
                    UnitCost = item.StandardCost,
                    Amount = decimal.Round(line.Quantity * item.StandardCost, 4),
                    Note = line.Note
                };
                document.Lines.Add(plainLine);
                issuedLots.Add((plainLine, null));
                continue;
            }

            // Xuất bán cũng đi FEFO trên các lô còn tồn, tách dòng nếu một lô
            // không đủ số lượng — giữ đúng quy tắc của 2.5 khi backfill.
            var remaining = line.Quantity;
            var availableLots = await GetAvailableLotsForSeedAsync(item.Id, order.WarehouseId);
            foreach (var (lot, lotQuantity) in availableLots)
            {
                if (remaining <= 0)
                {
                    break;
                }

                var take = Math.Min(remaining, lotQuantity);
                if (take <= 0)
                {
                    continue;
                }

                var lotLine = new StockDocumentLine
                {
                    ItemId = item.Id,
                    Quantity = take,
                    UnitCost = item.StandardCost,
                    Amount = decimal.Round(take * item.StandardCost, 4),
                    Lot = lot,
                    Note = line.Note
                };
                document.Lines.Add(lotLine);
                issuedLots.Add((lotLine, lot));
                remaining = decimal.Round(remaining - take, 4);
            }

            if (remaining > 0)
            {
                throw new InvalidOperationException(
                    $"Không đủ tồn thành phẩm {item.Code} để xuất bán đơn {order.OrderNo} (thiếu {remaining:N0} {item.Unit}).");
            }
        }

        // Giá vốn xuất bán lấy đúng giá thành thực tế của lô sản xuất, không
        // dùng StandardCost — nếu không giá trị tồn sẽ âm khi giá thành thấp
        // hơn giá chuẩn. Lô tồn đầu kỳ không có ProductionOutput dùng giá chuẩn.
        var lotIds = issuedLots.Where(x => x.Lot is not null).Select(x => x.Lot!.Id).Distinct().ToList();
        var lotCosts = lotIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.ProductionOutputs.AsNoTracking()
                .Where(x => x.LotId != null && lotIds.Contains(x.LotId.Value))
                .Select(x => new { LotId = x.LotId!.Value, x.UnitCost })
                .ToDictionaryAsync(x => x.LotId, x => x.UnitCost);

        foreach (var (line, lot) in issuedLots)
        {
            var item = await _db.Items.FirstAsync(x => x.Id == line.ItemId);
            var unitCost = lot is not null && lotCosts.TryGetValue(lot.Id, out var productionCost)
                ? productionCost
                : item.StandardCost;
            line.UnitCost = unitCost;
            line.Amount = decimal.Round(line.Quantity * unitCost, 4);
        }

        document.TotalAmount = document.Lines.Sum(x => x.Amount);
        _db.StockDocuments.Add(document);
        await _db.SaveChangesAsync();

        foreach (var (line, lot) in issuedLots)
        {
            AddLedgerTransaction(date, line.ItemId, document.WarehouseId, InventoryTransactionType.GoodsIssue,
                -line.Quantity, line.UnitCost, ReferenceType.StockDocument, document.Id, document.DocumentNo,
                note, _warehouse.Id, lot: lot);
        }

        await _db.SaveChangesAsync();
        return document;
    }

    private static void AddSalesLine(SalesOrder order, Item item, decimal quantity, decimal unitPrice, string? note)
    {
        order.Lines.Add(new SalesOrderLine
        {
            ItemId = item.Id,
            Quantity = quantity,
            UnitPrice = unitPrice,
            Amount = decimal.Round(quantity * unitPrice, 2),
            Note = note
        });
    }

    private static void RecalculateSalesOrder(SalesOrder order)
    {
        order.TotalAmount = order.Lines.Sum(x => x.Amount);
        order.TaxAmount = decimal.Round(order.TotalAmount * order.TaxRate / 100m, 0, MidpointRounding.AwayFromZero);
        order.GrandTotal = order.TotalAmount + order.TaxAmount;
    }

    private Invoice BuildInvoice(SalesOrder order, Customer customer, CompanyProfile profile, InvoiceType type,
        DateOnly date, int number, string? cancelReason, string? series = null)
    {
        series ??= type == InvoiceType.Vat ? $"AA/{date:yy}E" : $"BA/{date:yy}E";
        var formNumber = type == InvoiceType.Vat ? "01GTKT0/001" : "02GTTT0/001";
        var subtotal = order.TotalAmount;
        var taxRate = type == InvoiceType.Vat ? order.TaxRate : 0m;
        var taxAmount = decimal.Round(subtotal * taxRate / 100m, 0, MidpointRounding.AwayFromZero);
        var total = subtotal + taxAmount;

        var invoice = new Invoice
        {
            InvoiceNo = $"{series}-{number:D7}",
            InvoiceNumber = number,
            Series = series,
            Symbol = series,
            FormNumber = formNumber,
            Type = type,
            Status = InvoiceStatus.Issued,
            InvoiceDate = date,
            SalesOrderId = order.Id,
            CustomerId = customer.Id,
            SellerName = profile.Name,
            SellerTaxCode = profile.TaxCode,
            SellerAddress = profile.Address,
            SellerPhone = profile.Phone,
            SellerBankName = profile.BankName,
            SellerBankAccount = profile.BankAccount,
            SellerRepresentativeName = profile.RepresentativeName,
            SellerRepresentativeTitle = profile.RepresentativeTitle,
            BuyerName = customer.Name,
            BuyerTaxCode = customer.TaxCode,
            BuyerAddress = customer.Address,
            BuyerContactName = customer.ContactName,
            BuyerPhone = customer.Phone,
            BuyerEmail = customer.Email,
            PaymentMethod = order.PaymentMethod,
            Currency = "VND",
            ContractNumber = order.Note,
            Subtotal = subtotal,
            TaxRate = taxRate,
            TaxAmount = taxAmount,
            TotalAmount = total,
            AmountInWords = VietnameseNumberToWords.Read(total),
            IssuedById = _sales.Id,
            IssuedAt = Stamp(date, 14),
            CancelledById = cancelReason is null ? null : _manager.Id,
            CancelledAt = cancelReason is null ? null : Stamp(date, 15),
            CancelReason = cancelReason
        };

        foreach (var line in order.Lines)
        {
            var item = _db.Items.Local.FirstOrDefault(x => x.Id == line.ItemId)
                       ?? _db.Items.AsNoTracking().First(x => x.Id == line.ItemId);
            invoice.Lines.Add(new InvoiceLine
            {
                ItemId = item.Id,
                ItemCode = item.Code,
                ItemName = item.Name,
                Unit = item.Unit,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                Note = line.Note
            });
        }

        return invoice;
    }
}
