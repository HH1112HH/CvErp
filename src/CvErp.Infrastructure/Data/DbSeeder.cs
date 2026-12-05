using CvErp.Domain.Constants;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>Khởi tạo dữ liệu mẫu cho nhà máy kéo sợi (Vinatex Phú Hưng — KCN Phú Bài, Huế).</summary>
public partial class DbSeeder
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    /// <summary>Số tháng lịch sử hoàn chỉnh dùng cho backfill và dự báo 3.1.</summary>
    private const int HistoryMonths = 24;

    private readonly Random _random = new(20261124);
    private readonly Dictionary<(string Prefix, int Year), int> _sequences = new();
    private readonly Dictionary<(string Prefix, int Year), int> _invoiceSequences = new();
    private readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);

    private ApplicationUser _admin = null!;
    private ApplicationUser _manager = null!;
    private ApplicationUser _warehouse = null!;
    private ApplicationUser _production = null!;
    private ApplicationUser _purchasing = null!;
    private ApplicationUser _sales = null!;

    private readonly Dictionary<string, Item> _items = new();
    private readonly Dictionary<string, Warehouse> _warehouses = new();
    private readonly Dictionary<string, Supplier> _suppliers = new();
    private readonly Dictionary<string, Bom> _boms = new();

    public DbSeeder(AppDbContext db, UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager)
    {
        _db = db;
        _userManager = userManager;
        _roleManager = roleManager;
    }

    public async Task SeedAsync()
    {
        // Định mức chi phí và hạn mức duyệt phải tồn tại cả khi cơ sở dữ liệu
        // đã có dữ liệu demo (SeedAsync bên dưới sẽ early-return nếu Items đã có).
        await SeedApprovalLimitsAsync();
        await SeedProductionCostRatesAsync();

        // Các danh mục nền của 2.8 cũng phải được bổ sung vào database demo cũ.
        await SeedIdentityAsync();
        await SeedCompanyProfilesAsync();
        await SeedDepartmentsAsync();
        await SeedDocumentTemplatesAsync();

        if (await _db.Items.AnyAsync())
        {
            await LoadMasterDataAsync();
            await InitializeSequencesAsync();
            await SeedHistoricalBackfillAsync();
            await SeedSalesAsync();
            await SeedMachineOeeAsync();
            await SeedPurchaseOrdersAsync();
            return;
        }

        await SeedMasterDataAsync();
        await SeedCustomersAsync();
        await SeedOpeningStockAsync();
        await SeedHistoricalOperationsAsync(-HistoryMonths, -1);
        await SeedCurrentOperationsAsync();
        await SeedExpiredLotDemoAsync();
        await PersistSequencesAsync();
        await SeedSalesAsync();
        await SeedMachineOeeAsync();
        await SeedPurchaseOrdersAsync();
        await SeedAuditLogsAsync();
    }

    private async Task SeedProductionCostRatesAsync()
    {
        if (await _db.ProductionCostRates.AnyAsync())
        {
            return;
        }

        _db.ProductionCostRates.AddRange(
            new ProductionCostRate
            {
                Category = ProductionCostCategory.Labor,
                RatePerUnit = 4_500m,
                Description = "Lương công nhân trực tiếp trên mỗi kg sợi",
                UpdatedAt = DateTime.UtcNow
            },
            new ProductionCostRate
            {
                Category = ProductionCostCategory.Depreciation,
                RatePerUnit = 2_000m,
                Description = "Khấu hao máy dệt/se trên mỗi kg sợi",
                UpdatedAt = DateTime.UtcNow
            },
            new ProductionCostRate
            {
                Category = ProductionCostCategory.Overhead,
                RatePerUnit = 1_800m,
                Description = "Điện, nước, bảo trì và chi phí chung trên mỗi kg sợi",
                UpdatedAt = DateTime.UtcNow
            });
        await _db.SaveChangesAsync();
    }

    private async Task SeedApprovalLimitsAsync()
    {
        if (await _db.ApprovalLimits.AnyAsync())
        {
            return;
        }

        // MaxAmount = 0 nghĩa là không giới hạn (Administrator).
        _db.ApprovalLimits.AddRange(
            new ApprovalLimit { RoleName = AppRoles.Administrator, MaxAmount = 0m },
            new ApprovalLimit { RoleName = AppRoles.Manager, MaxAmount = 500_000_000m },
            new ApprovalLimit { RoleName = AppRoles.Warehouse, MaxAmount = 100_000_000m },
            new ApprovalLimit { RoleName = AppRoles.Production, MaxAmount = 100_000_000m },
            new ApprovalLimit { RoleName = AppRoles.Purchasing, MaxAmount = 200_000_000m });
        await _db.SaveChangesAsync();
    }

    private async Task SeedIdentityAsync()
    {
        foreach (var role in AppRoles.All)
        {
            if (!await _roleManager.RoleExistsAsync(role))
            {
                await _roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        _admin = await EnsureUserAsync("admin", "Admin@123", "Quản trị hệ thống", AppRoles.Administrator);
        _manager = await EnsureUserAsync("manager", "Manager@123", "Trần Minh Quân", AppRoles.Manager);
        _warehouse = await EnsureUserAsync("kho", "Kho@123", "Nguyễn Văn Khoa", AppRoles.Warehouse);
        _production = await EnsureUserAsync("sanxuat", "Sanxuat@123", "Lê Thị Hương", AppRoles.Production);
        _purchasing = await EnsureUserAsync("muahang", "Muahang@123", "Phạm Anh Tuấn", AppRoles.Purchasing);
        _sales = await EnsureUserAsync("kinhdoanh", "Kinhdoanh@123", "Nguyễn Thu Hà", AppRoles.Sales);
    }

    private async Task<ApplicationUser> EnsureUserAsync(string username, string password, string fullName, string role)
    {
        var user = await _userManager.FindByNameAsync(username);
        if (user is not null)
        {
            return user;
        }

        user = new ApplicationUser
        {
            UserName = username,
            Email = $"{username}@vph-demo.vn",
            FullName = fullName,
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow.AddMonths(-8)
        };

        var result = await _userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Không tạo được tài khoản mẫu: " +
                                                string.Join("; ", result.Errors.Select(x => x.Description)));
        }

        await _userManager.AddToRoleAsync(user, role);
        return user;
    }

    private async Task SeedMasterDataAsync()
    {
        _warehouses["NVL"] = new Warehouse { Code = "KHO-NVL", Name = "Kho nguyên liệu xơ", Location = "Nhà máy 1 - KCN Phú Bài", CreatedAt = DateTime.UtcNow.AddMonths(-10) };
        _warehouses["TP"] = new Warehouse { Code = "KHO-TP", Name = "Kho thành phẩm sợi", Location = "Nhà máy 2 - KCN Phú Bài", CreatedAt = DateTime.UtcNow.AddMonths(-10) };
        _warehouses["PK"] = new Warehouse { Code = "KHO-PK", Name = "Kho phụ liệu & bao bì", Location = "Nhà máy 2 - KCN Phú Bài", CreatedAt = DateTime.UtcNow.AddMonths(-10) };
        _db.Warehouses.AddRange(_warehouses.Values);

        // Xơ cotton
        AddItem("COT-US", "Xơ cotton Mỹ", "kg", "Xơ cotton", ItemType.RawMaterial, 50_000, 52_000, true, 30, 600_000, 18);
        AddItem("COT-BR", "Xơ cotton Brazil", "kg", "Xơ cotton", ItemType.RawMaterial, 40_000, 50_000, true, 30, 600_000, 18);
        AddItem("COT-VN", "Xơ cotton Việt Nam", "kg", "Xơ cotton", ItemType.RawMaterial, 60_000, 46_000, true, 25, 550_000, 18);
        // Xơ polyester và xơ tái chế
        AddItem("PES-14", "Xơ polyester 1.4D", "kg", "Xơ polyester", ItemType.RawMaterial, 40_000, 31_000, true, 25, 450_000, 20);
        AddItem("PES-12", "Xơ polyester 1.2D", "kg", "Xơ polyester", ItemType.RawMaterial, 30_000, 32_000, true, 25, 450_000, 20);
        AddItem("RECY-F", "Xơ tái chế", "kg", "Xơ tái chế", ItemType.RawMaterial, 20_000, 24_000, true, 20, 350_000, 20);
        // Phụ liệu và bao bì
        AddItem("OIL-SP", "Dầu bôi trơn cọc sợi", "kg", "Hóa chất", ItemType.RawMaterial, 12_000, 85_000, true, 15, 300_000, 22);
        AddItem("CONE", "Ống giấy cone", "cái", "Phụ liệu", ItemType.RawMaterial, 20_000, 7_500, false, 15, 200_000, 25);
        AddItem("BAG-PP", "Bao PP đóng kiện", "cái", "Bao bì", ItemType.RawMaterial, 10_000, 12_000, false, 12, 150_000, 25);
        AddItem("LABEL", "Nhãn kiện sợi", "cái", "Bao bì", ItemType.RawMaterial, 20_000, 1_500, false, 12, 150_000, 25);
        AddItem("WRAP-PE", "Màng PE bọc kiện", "kg", "Bao bì", ItemType.RawMaterial, 2_000, 38_000, false, 15, 200_000, 25);
        AddItem("STRAP", "Dây đai kiện", "m", "Bao bì", ItemType.RawMaterial, 5_000, 4_000, false, 12, 150_000, 25);

        // Thành phẩm sợi — lead time ngắn vì sản xuất theo lệnh
        AddItem("CVCM-30", "Sợi CVCM Ne 30", "kg", "Sợi cotton", ItemType.FinishedGood, 8_000, 82_000, true, 7, 300_000, 15);
        AddItem("CVCD-30", "Sợi CVCD Ne 30", "kg", "Sợi cotton", ItemType.FinishedGood, 6_000, 84_000, true, 7, 300_000, 15);
        AddItem("TCCM-30", "Sợi TCCM Ne 30", "kg", "Sợi pha", ItemType.FinishedGood, 6_000, 76_000, true, 7, 300_000, 15);
        AddItem("TCCD-30", "Sợi TCCD Ne 30", "kg", "Sợi pha", ItemType.FinishedGood, 6_000, 78_000, true, 7, 300_000, 15);
        AddItem("RECY-30", "Sợi Recycled Ne 30", "kg", "Sợi tái chế", ItemType.FinishedGood, 5_000, 68_000, true, 7, 300_000, 15);
        AddItem("CVCM-26", "Sợi CVCM Ne 26", "kg", "Sợi cotton", ItemType.FinishedGood, 4_000, 80_000, true, 7, 300_000, 15);
        AddItem("TCCM-26", "Sợi TCCM Ne 26", "kg", "Sợi pha", ItemType.FinishedGood, 4_000, 74_000, true, 7, 300_000, 15);
        AddItem("RECY-26", "Sợi Recycled Ne 26", "kg", "Sợi tái chế", ItemType.FinishedGood, 4_000, 66_000, true, 7, 300_000, 15);

        _db.Items.AddRange(_items.Values);

        _suppliers["COT"] = new Supplier
        {
            Code = "NCC-COT", Name = "Công ty CP Bông Việt Nam", TaxCode = "0301234567",
            Phone = "028 3821 2345", Email = "sales@bongvietnam.vn",
            Address = "KCN Tân Bình, Q. Tân Phú, TP.HCM"
        };
        _suppliers["PES"] = new Supplier
        {
            Code = "NCC-PES", Name = "Công ty CP Xơ sợi Polyester Đình Vũ", TaxCode = "0201234567",
            Phone = "0225 3769 888", Email = "sales@dinhvu-polyester.vn",
            Address = "KCN Đình Vũ, Hải Phòng"
        };
        _suppliers["RECY"] = new Supplier
        {
            Code = "NCC-RECY", Name = "Công ty TNHH Tái chế Sợi Xanh", TaxCode = "0312345678",
            Phone = "028 3777 6666", Email = "info@soixanh.vn",
            Address = "KCN Tân Tạo, Q. Bình Tân, TP.HCM"
        };
        _suppliers["PK"] = new Supplier
        {
            Code = "NCC-PK", Name = "Công ty TNHH Bao bì Phú Bài", TaxCode = "3301234567",
            Phone = "0234 3863 240", Email = "sales@baobiphu.vn",
            Address = "KCN Phú Bài, TP. Huế"
        };
        _suppliers["OIL"] = new Supplier
        {
            Code = "NCC-OIL", Name = "Công ty TNHH Dầu công nghiệp Miền Trung", TaxCode = "3302345678",
            Phone = "0234 3951 234", Email = "info@daucongnghiep.vn",
            Address = "KCN Hòa Khánh, Đà Nẵng"
        };
        _db.Suppliers.AddRange(_suppliers.Values);

        await _db.SaveChangesAsync();

        var bomCvcm = CreateBom("BOM-CVCM30-V1", "Định mức sợi CVCM Ne 30", _items["CVCM-30"], "1.0",
            new[]
            {
                ("COT-VN", 1.05m, 2m), ("PES-14", 0.03m, 1m), ("OIL-SP", 0.008m, 0m),
                ("CONE", 0.033m, 0m), ("BAG-PP", 0.02m, 0m), ("LABEL", 0.02m, 0m)
            });

        var bomCvcd = CreateBom("BOM-CVCD30-V1", "Định mức sợi CVCD Ne 30", _items["CVCD-30"], "1.0",
            new[]
            {
                ("COT-US", 0.55m, 2m), ("COT-BR", 0.50m, 2m), ("OIL-SP", 0.008m, 0m),
                ("CONE", 0.033m, 0m), ("BAG-PP", 0.02m, 0m), ("LABEL", 0.02m, 0m)
            });

        var bomTccm = CreateBom("BOM-TCCM30-V1", "Định mức sợi TCCM Ne 30", _items["TCCM-30"], "1.0",
            new[]
            {
                ("PES-14", 0.65m, 1m), ("COT-VN", 0.40m, 2m), ("OIL-SP", 0.008m, 0m),
                ("CONE", 0.033m, 0m), ("BAG-PP", 0.02m, 0m), ("LABEL", 0.02m, 0m)
            });

        var bomTccd = CreateBom("BOM-TCCD30-V1", "Định mức sợi TCCD Ne 30", _items["TCCD-30"], "1.0",
            new[]
            {
                ("PES-12", 0.55m, 1m), ("COT-US", 0.50m, 2m), ("OIL-SP", 0.008m, 0m),
                ("CONE", 0.033m, 0m), ("BAG-PP", 0.02m, 0m), ("LABEL", 0.02m, 0m)
            });

        var bomRecy = CreateBom("BOM-RECY30-V1", "Định mức sợi Recycled Ne 30", _items["RECY-30"], "1.0",
            new[]
            {
                ("RECY-F", 0.85m, 1m), ("COT-VN", 0.20m, 2m), ("OIL-SP", 0.008m, 0m),
                ("CONE", 0.033m, 0m), ("BAG-PP", 0.02m, 0m), ("LABEL", 0.02m, 0m)
            });

        _boms["CVCM-30"] = bomCvcm;
        _boms["CVCD-30"] = bomCvcd;
        _boms["TCCM-30"] = bomTccm;
        _boms["TCCD-30"] = bomTccd;
        _boms["RECY-30"] = bomRecy;

        _db.Boms.AddRange(_boms.Values);
        await _db.SaveChangesAsync();
    }

    private void AddItem(string code, string name, string unit, string category, ItemType type, decimal minStock,
        decimal cost, bool isLotTracked = false, int leadTimeDays = 30, decimal orderingCost = 500_000m,
        decimal holdingCostRatePct = 20m)
    {
        _items[code] = new Item
        {
            Code = code,
            Name = name,
            Unit = unit,
            Category = category,
            Type = type,
            MinStock = minStock,
            StandardCost = cost,
            LeadTimeDays = leadTimeDays,
            OrderingCost = orderingCost,
            HoldingCostRatePct = holdingCostRatePct,
            IsLotTracked = isLotTracked,
            CreatedAt = DateTime.UtcNow.AddMonths(-10)
        };
    }

    private Bom CreateBom(string code, string name, Item finishedGood, string version,
        IEnumerable<(string ItemCode, decimal Qty, decimal Scrap)> lines)
    {
        var bom = new Bom
        {
            Code = code,
            Name = name,
            FinishedGoodItem = finishedGood,
            Version = version,
            CreatedAt = DateTime.UtcNow.AddMonths(-9)
        };

        foreach (var line in lines)
        {
            bom.Lines.Add(new BomLine
            {
                ComponentItem = _items[line.ItemCode],
                QuantityPerUnit = line.Qty,
                ScrapPercent = line.Scrap
            });
        }

        return bom;
    }

    private async Task SeedOpeningStockAsync()
    {
        // Tồn đầu kỳ đặt tại tháng -24 để toàn bộ 24 tháng lịch sử có hàng
        // để sản xuất/bán trước khi các phiếu nhập của tháng đầu tiên về.
        var openingDate = MonthStart(-HistoryMonths).AddDays(3);
        var opening = OpeningStockLines();

        foreach (var (code, qty, warehouseCode) in opening)
        {
            var item = _items[code];
            if (!item.IsLotTracked)
            {
                AddOpeningTransaction(item, _warehouses[warehouseCode].Id, qty, openingDate, null);
                continue;
            }

            // Tồn đầu kỳ chia 2 lô: lô A hạn ngắn (dầu bôi trơn đã quá hạn để demo
            // cảnh báo FEFO), lô B hạn dài. Số lượng cộng lại đúng bằng tồn đầu kỳ.
            // Thành phẩm sợi cũng quản lý lô để truy xuất nguồn gốc nhưng không
            // có hạn sử dụng.
            var firstQuantity = decimal.Round(qty * 0.6m, 4);
            var secondQuantity = qty - firstQuantity;
            var isFinishedGood = item.Type == ItemType.FinishedGood;
            DateOnly? firstExpiry = isFinishedGood ? null
                : item.Code == "OIL-SP" ? openingDate.AddMonths(6) : openingDate.AddMonths(12);
            DateOnly? secondExpiry = isFinishedGood ? null
                : item.Code == "OIL-SP" ? openingDate.AddMonths(18) : openingDate.AddMonths(18);

            var firstLot = CreateLot(item, $"LOT-{item.Code}-OPEN-{openingDate:yyMMdd}-A", openingDate, firstExpiry,
                "Tồn đầu kỳ 24 tháng - lô A");
            var secondLot = CreateLot(item, $"LOT-{item.Code}-OPEN-{openingDate:yyMMdd}-B", openingDate, secondExpiry,
                "Tồn đầu kỳ 24 tháng - lô B");
            AddOpeningTransaction(item, _warehouses[warehouseCode].Id, firstQuantity, openingDate, firstLot);
            AddOpeningTransaction(item, _warehouses[warehouseCode].Id, secondQuantity, openingDate, secondLot);
        }

        await _db.SaveChangesAsync();
    }

    private static (string Code, decimal Qty, string Warehouse)[] OpeningStockLines() =>
    [
        ("COT-US", 280_000, "NVL"), ("COT-BR", 140_000, "NVL"), ("COT-VN", 480_000, "NVL"),
        ("PES-14", 210_000, "NVL"), ("PES-12", 170_000, "NVL"), ("RECY-F", 260_000, "NVL"),
        ("OIL-SP", 12_000, "NVL"),
        ("CONE", 70_000, "NVL"), ("BAG-PP", 45_000, "NVL"), ("LABEL", 100_000, "NVL"),
        ("WRAP-PE", 6_000, "NVL"), ("STRAP", 25_000, "NVL"),
        ("CVCM-30", 90_000, "TP"), ("CVCD-30", 75_000, "TP"), ("TCCM-30", 85_000, "TP"),
        ("TCCD-30", 65_000, "TP"), ("RECY-30", 60_000, "TP"),
        ("CVCM-26", 8_000, "TP"), ("TCCM-26", 6_000, "TP"), ("RECY-26", 5_000, "TP")
    ];

    private void AddOpeningTransaction(Item item, int warehouseId, decimal quantity, DateOnly date, ItemLot? lot)
    {
        _db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = date,
            ItemId = item.Id,
            WarehouseId = warehouseId,
            Type = InventoryTransactionType.Opening,
            Quantity = quantity,
            UnitCost = item.StandardCost,
            Amount = quantity * item.StandardCost,
            Lot = lot,
            ReferenceType = ReferenceType.Opening,
            ReferenceNo = "SỐ DƯ ĐẦU KỲ",
            Note = "Số dư đầu kỳ",
            CreatedById = _admin.Id,
            CreatedAt = date.ToDateTime(new TimeOnly(7, 0), DateTimeKind.Utc)
        });
    }

    private ItemLot CreateLot(Item item, string lotNumber, DateOnly receivedDate, DateOnly? expiryDate, string? note)
    {
        var lot = new ItemLot
        {
            ItemId = item.Id,
            LotNumber = lotNumber,
            ReceivedDate = receivedDate,
            ExpiryDate = expiryDate,
            Note = note,
            CreatedAt = DateTime.UtcNow
        };
        _db.ItemLots.Add(lot);
        return lot;
    }

    /// <summary>
    /// Nhập vật tư của một tháng lịch sử. Lượng nhập bám theo định mức BOM của
    /// 5 dòng sợi chủ lực và chừa biên an toàn cho tháng cao điểm.
    /// </summary>
    private async Task SeedMonthlyPurchasesAsync(int month)
    {
        var receiptDate = MonthStart(month).AddDays(1);

        await AddStockDocumentAsync(StockDocumentType.Receipt, receiptDate,
            "NVL", null, "COT", new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("COT-US", 112_000m, "Nhập xơ cotton Mỹ"),
                ("COT-BR", 57_000m, "Nhập xơ cotton Brazil"),
                ("COT-VN", 220_000m, "Nhập xơ cotton Việt Nam")
            }, DocumentStatus.Posted, _purchasing, _purchasing, _manager, _warehouse,
            "Nhập xơ cotton tháng " + receiptDate.ToString("MM/yyyy"));

        await AddStockDocumentAsync(StockDocumentType.Receipt, receiptDate.AddDays(1),
            "NVL", null, "PES", new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("PES-14", 84_000m, null),
                ("PES-12", 54_000m, null),
                ("RECY-F", 79_000m, null),
                ("OIL-SP", 4_500m, "Dầu bôi trơn cọc sợi")
            }, DocumentStatus.Posted, _purchasing, _purchasing, _manager, _warehouse,
            "Nhập xơ polyester, xơ tái chế và dầu bôi trơn tháng " + receiptDate.ToString("MM/yyyy"));

        if (month % 3 == 0)
        {
            await AddStockDocumentAsync(StockDocumentType.Receipt, receiptDate.AddDays(2),
                "NVL", null, "PK", new (string ItemCode, decimal Qty, string? Note)[]
                {
                    ("CONE", 70_000m, null), ("BAG-PP", 40_000m, null), ("LABEL", 45_000m, null),
                    ("WRAP-PE", 2_500m, null), ("STRAP", 9_000m, null)
                }, DocumentStatus.Posted, _purchasing, _purchasing, _manager, _warehouse,
                "Nhập bao bì quý " + receiptDate.ToString("MM/yyyy"));
        }
    }

    /// <summary>Các chứng từ đang dở của tháng hiện tại để demo quy trình duyệt.</summary>
    private async Task SeedCurrentOperationsAsync()
    {
        // Phiếu nhập đang chờ duyệt.
        await AddStockDocumentAsync(StockDocumentType.Receipt, _today.AddDays(-1),
            "NVL", null, "PK", new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("BAG-PP", 20_000m, null), ("WRAP-PE", 2_000m, null), ("LABEL", 50_000m, null)
            }, DocumentStatus.Submitted, _purchasing, _purchasing, null, null,
            "Đề nghị nhập bao bì tháng này");

        // Điều chuyển bao bì từ kho nguyên liệu sang kho phụ liệu để đóng kiện.
        await AddStockDocumentAsync(StockDocumentType.Transfer, MonthStart(-2).AddDays(20),
            "NVL", "PK", null, new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("CONE", 20_000m, null), ("BAG-PP", 10_000m, null), ("LABEL", 30_000m, null),
                ("WRAP-PE", 4_000m, null), ("STRAP", 10_000m, null)
            }, DocumentStatus.Posted, _warehouse, _warehouse, _manager, _warehouse,
            "Điều chuyển bao bì sang kho phụ liệu");

        // Xuất vật tư đóng gói đã ghi sổ.
        await AddStockDocumentAsync(StockDocumentType.Issue, _today.AddDays(-3),
            "PK", null, null, new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("WRAP-PE", 300m, "Xuất bọc hàng mẫu"), ("STRAP", 1_000m, "Xuất đóng kiện mẫu")
            }, DocumentStatus.Posted, _warehouse, _warehouse, _manager, _warehouse,
            "Xuất vật tư đóng gói cho xưởng mẫu");

        // Phiếu xuất đã duyệt, chờ thủ kho ghi sổ. Lô của dòng dầu bôi trơn
        // được gán ở cuối quá trình seed (SeedExpiredLotDemoAsync) vì phải
        // chọn lô còn tồn sau khi các phiếu cấp phát FEFO đã tiêu thụ xong.
        await AddStockDocumentAsync(StockDocumentType.Issue, _today.AddDays(-2),
            "NVL", null, null, new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("OIL-SP", 50m, "Xuất bảo trì cọc sợi")
            }, DocumentStatus.Approved, _warehouse, _warehouse, _manager, null,
            "Xuất dầu bôi trơn bảo trì thiết bị");

        // Lệnh sản xuất của tháng hiện tại: đủ trạng thái để demo quy trình.
        await SeedProductionMonthAsync(0);
    }

    private async Task<StockDocument> AddStockDocumentAsync(StockDocumentType type, DateOnly date,
        string warehouseCode, string? destinationWarehouseCode, string? supplierCode,
        IEnumerable<(string ItemCode, decimal Qty, string? Note)> lines, DocumentStatus status,
        ApplicationUser creator, ApplicationUser? submitter, ApplicationUser? approver, ApplicationUser? poster,
        string? note)
    {
        var document = new StockDocument
        {
            DocumentNo = NextNo(type switch
            {
                StockDocumentType.Receipt => DocumentPrefixes.Receipt,
                StockDocumentType.Issue => DocumentPrefixes.Issue,
                _ => DocumentPrefixes.Transfer
            }, date),
            Type = type,
            Status = status,
            DocumentDate = date,
            WarehouseId = _warehouses[warehouseCode].Id,
            DestinationWarehouseId = destinationWarehouseCode is null ? null : _warehouses[destinationWarehouseCode].Id,
            SupplierId = supplierCode is null ? null : _suppliers[supplierCode].Id,
            Note = note,
            CreatedById = creator.Id,
            CreatedAt = Stamp(date, 7)
        };

        foreach (var (itemCode, qty, lineNote) in lines)
        {
            var item = _items[itemCode];
            ItemLot? lot = null;
            if (type == StockDocumentType.Receipt && item.IsLotTracked)
            {
                var lotNumber = $"LOT-{item.Code}-{date:yyMMdd}";
                var expiryMonths = item.Code == "OIL-SP" ? 24 : 12;
                lot = CreateLot(item, lotNumber, date, date.AddMonths(expiryMonths),
                    $"Nhập kho ngày {date:dd/MM/yyyy}");
            }

            document.Lines.Add(new StockDocumentLine
            {
                ItemId = item.Id,
                Quantity = qty,
                UnitCost = item.StandardCost,
                Amount = qty * item.StandardCost,
                Lot = lot,
                Note = lineNote
            });
        }

        document.TotalAmount = document.Lines.Sum(x => x.Amount);

        if (status is DocumentStatus.Submitted or DocumentStatus.Approved or DocumentStatus.Posted)
        {
            document.SubmittedById = submitter?.Id;
            document.SubmittedAt = Stamp(date, 8);
        }

        if (status is DocumentStatus.Approved or DocumentStatus.Posted)
        {
            document.ApprovedById = approver?.Id;
            document.ApprovedAt = Stamp(date, 9);
        }

        if (status == DocumentStatus.Posted)
        {
            document.PostedById = poster?.Id;
            document.PostedAt = Stamp(date, 10);
        }

        _db.StockDocuments.Add(document);
        await _db.SaveChangesAsync();

        if (status != DocumentStatus.Posted)
        {
            return document;
        }

        foreach (var line in document.Lines)
        {
            if (type == StockDocumentType.Receipt)
            {
                AddLedgerTransaction(date, line.ItemId, document.WarehouseId, InventoryTransactionType.GoodsReceipt,
                    line.Quantity, line.UnitCost, ReferenceType.StockDocument, document.Id, document.DocumentNo,
                    note, poster!.Id, lot: line.Lot);
            }
            else if (type == StockDocumentType.Issue)
            {
                AddLedgerTransaction(date, line.ItemId, document.WarehouseId, InventoryTransactionType.GoodsIssue,
                    -line.Quantity, line.UnitCost, ReferenceType.StockDocument, document.Id, document.DocumentNo,
                    note, poster!.Id, lot: line.Lot);
            }
            else
            {
                AddLedgerTransaction(date, line.ItemId, document.WarehouseId, InventoryTransactionType.TransferOut,
                    -line.Quantity, line.UnitCost, ReferenceType.StockDocument, document.Id, document.DocumentNo,
                    note, poster!.Id, lot: line.Lot);
                AddLedgerTransaction(date, line.ItemId, document.DestinationWarehouseId!.Value,
                    InventoryTransactionType.TransferIn, line.Quantity, line.UnitCost,
                    ReferenceType.StockDocument, document.Id, document.DocumentNo, note, poster!.Id, lot: line.Lot);
            }
        }

        await _db.SaveChangesAsync();
        return document;
    }

    private async Task SeedExpiredLotDemoAsync()
    {
        // Một lô dầu bôi trơn còn tồn nhưng đã quá hạn, tạo sau khi đã cấp phát
        // để không bị tiêu thụ hết — phục vụ demo cảnh báo FEFO trên UI.
        var receiptDate = _today.AddDays(-10);
        var document = await AddStockDocumentAsync(StockDocumentType.Receipt, receiptDate,
            "NVL", null, "OIL", new (string ItemCode, decimal Qty, string? Note)[]
            {
                ("OIL-SP", 200m, "Lô dầu quá hạn — dữ liệu demo cảnh báo FEFO")
            }, DocumentStatus.Posted, _purchasing, _purchasing, _manager, _warehouse,
            "Nhập lô dầu đã quá hạn (demo cảnh báo)");

        ItemLot? expiredLot = null;
        foreach (var line in document.Lines)
        {
            if (line.Lot is not null)
            {
                line.Lot.ExpiryDate = _today.AddDays(-1);
                expiredLot = line.Lot;
            }
        }

        // Gán lô quá hạn cho phiếu xuất dầu đã duyệt (PX-...) để thủ kho ghi sổ
        // được ngay trong demo; ghi sổ sẽ kèm cảnh báo "lô quá hạn vẫn cho xuất".
        if (expiredLot is not null)
        {
            var oilIssueLine = await _db.StockDocumentLines
                .Include(x => x.StockDocument)
                .Where(x => x.ItemId == _items["OIL-SP"].Id
                            && x.StockDocument!.Type == StockDocumentType.Issue
                            && x.StockDocument.Status == DocumentStatus.Approved
                            && x.StockDocument.DocumentNo.StartsWith("PX-"))
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync();
            if (oilIssueLine is not null)
            {
                oilIssueLine.LotId = expiredLot.Id;
            }
        }

        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Sinh lệnh sản xuất cho một tháng. Tháng lịch sử hoàn thành toàn bộ;
    /// tháng hiện tại giữ đủ trạng thái Nháp → Hoàn thành để demo quy trình.
    /// </summary>
    private async Task SeedProductionMonthAsync(int month)
    {
        var costRates = await _db.ProductionCostRates.AsNoTracking()
            .ToDictionaryAsync(x => x.Category, x => x.RatePerUnit);
        var products = new[] { "CVCM-30", "CVCD-30", "TCCM-30", "TCCD-30", "RECY-30" };

        for (var p = 0; p < products.Length; p++)
        {
            var status = month < 0
                ? ProductionOrderStatus.Completed
                : p switch
                {
                    0 => ProductionOrderStatus.Completed,
                    1 => ProductionOrderStatus.InProgress,
                    2 => ProductionOrderStatus.Approved,
                    3 => ProductionOrderStatus.Submitted,
                    _ => ProductionOrderStatus.Draft
                };

            var dueDate = month < 0
                ? MonthStart(month).AddDays(11)
                : _today.AddDays(p switch { 0 => -6, 1 => -2, 2 => 5, 3 => 10, _ => 15 });

            if (month == 0)
            {
                // Đầu tháng, hạn giao của lệnh "đã hoàn thành" có thể rơi vào
                // tháng trước; kẹp vào tháng hiện tại để sản lượng tháng hiện
                // tại không làm nhiễu tháng lịch sử cuối cùng (dùng cho 3.1).
                var monthStart = MonthStart(0);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                if (dueDate < monthStart)
                {
                    dueDate = monthStart;
                }
                else if (dueDate > monthEnd)
                {
                    dueDate = monthEnd;
                }
            }

            var plannedQuantity = PlannedOutput(products[p], dueDate, month);
            var product = _items[products[p]];
            var bom = _boms[products[p]];
            var startDate = dueDate.AddDays(-12);
            var order = new ProductionOrder
            {
                OrderNo = NextNo(DocumentPrefixes.ProductionOrder, dueDate),
                FinishedGoodItemId = product.Id,
                BomId = bom.Id,
                OutputWarehouseId = _warehouses["TP"].Id,
                PlannedQuantity = plannedQuantity,
                StartDate = startDate,
                DueDate = dueDate,
                Status = status,
                Note = $"Lệnh sản xuất {product.Name} theo BOM {bom.Code}",
                CreatedById = _production.Id,
                CreatedAt = Stamp(startDate, 8)
            };

            if (status is ProductionOrderStatus.Submitted or ProductionOrderStatus.Approved
                or ProductionOrderStatus.InProgress or ProductionOrderStatus.Completed)
            {
                order.SubmittedById = _production.Id;
                order.SubmittedAt = Stamp(startDate, 10);
            }

            if (status is ProductionOrderStatus.Approved or ProductionOrderStatus.InProgress
                or ProductionOrderStatus.Completed)
            {
                order.ApprovedById = _manager.Id;
                order.ApprovedAt = Stamp(startDate.AddDays(1), 9);
            }

            foreach (var line in bom.Lines)
            {
                var component = _items.Values.First(x => x.Id == line.ComponentItemId);
                var standardQty = decimal.Round(
                    plannedQuantity * line.QuantityPerUnit * (1 + line.ScrapPercent / 100m), 4,
                    MidpointRounding.AwayFromZero);
                var standardAmount = decimal.Round(standardQty * component.StandardCost, 4,
                    MidpointRounding.AwayFromZero);

                order.Materials.Add(new ProductionOrderMaterial
                {
                    ItemId = component.Id,
                    StandardQuantity = standardQty,
                    UnitCost = component.StandardCost,
                    StandardAmount = standardAmount
                });
            }

            order.StandardMaterialCost = order.Materials.Sum(x => x.StandardAmount);
            _db.ProductionOrders.Add(order);
            await _db.SaveChangesAsync();

            if (status is ProductionOrderStatus.InProgress or ProductionOrderStatus.Completed)
            {
                var issueDate = status == ProductionOrderStatus.Completed
                    ? dueDate.AddDays(-8)
                    : _today.AddDays(-3);
                if (issueDate > _today)
                {
                    issueDate = _today.AddDays(-1);
                }

                var factorBase = status == ProductionOrderStatus.Completed ? 1m : 0.55m;
                var issueLines = new List<(Item Item, decimal Quantity, decimal UnitCost, string? Note)>();

                foreach (var material in order.Materials)
                {
                    var component = _items.Values.First(x => x.Id == material.ItemId);
                    var factor = status == ProductionOrderStatus.Completed
                        ? 0.92m + (decimal)_random.NextDouble() * 0.25m
                        : factorBase;
                    if (status == ProductionOrderStatus.Completed && (p + Math.Abs(month)) % 7 == 0)
                    {
                        factor += 0.04m;
                    }

                    var qty = decimal.Round(material.StandardQuantity * factor, 4, MidpointRounding.AwayFromZero);
                    if (qty <= 0)
                    {
                        continue;
                    }

                    issueLines.Add((component, qty, component.StandardCost, null));
                }

                var postedCost = await AddMaterialIssueAsync(order, issueDate, issueLines, DocumentStatus.Posted,
                    $"Cấp phát vật tư cho {order.OrderNo}");

                var nonMaterialCost = 0m;
                if (status is ProductionOrderStatus.InProgress or ProductionOrderStatus.Completed)
                {
                    var factor = status == ProductionOrderStatus.Completed
                        ? 0.96m + (decimal)_random.NextDouble() * 0.10m
                        : 0.55m;
                    nonMaterialCost = await AddProductionCostsAsync(order, costRates, factor, issueDate);
                    order.ActualTotalCost = postedCost + nonMaterialCost;
                    await _db.SaveChangesAsync();
                }

                if (status == ProductionOrderStatus.Completed)
                {
                    var goodQty = decimal.Round(plannedQuantity * (0.94m + (decimal)_random.NextDouble() * 0.07m),
                        0, MidpointRounding.AwayFromZero);
                    var defectQty = decimal.Round(goodQty * (0.01m + (decimal)_random.NextDouble() * 0.03m),
                        0, MidpointRounding.AwayFromZero);
                    if (goodQty <= 0)
                    {
                        goodQty = plannedQuantity;
                    }

                    // 3.3: vài lô có nguyên nhân đặc biệt để p-chart có tín hiệu thật. Ghi đè sau khi đã
                    // rút số ngẫu nhiên nên chuỗi _random — và mọi dữ liệu seed khác — không đổi.
                    var specialCause = SpecialCauseLot(products[p], month);
                    if (specialCause is not null)
                    {
                        defectQty = decimal.Round(goodQty * specialCause.Value.DefectRatio, 0, MidpointRounding.AwayFromZero);
                    }

                    var totalCost = postedCost + nonMaterialCost;
                    var unitCost = goodQty > 0 ? decimal.Round(totalCost / goodQty, 4) : 0;
                    var outputDate = dueDate > _today ? _today : dueDate;
                    var outputLot = CreateLot(product, order.OrderNo, outputDate, null,
                        $"Thành phẩm lệnh {order.OrderNo}");
                    _db.ProductionOutputs.Add(new ProductionOutput
                    {
                        ProductionOrderId = order.Id,
                        OutputDate = outputDate,
                        GoodQuantity = goodQty,
                        DefectQuantity = defectQty,
                        UnitCost = unitCost,
                        TotalCost = totalCost,
                        Lot = outputLot,
                        Note = specialCause?.Note ?? "Nhập thành phẩm hoàn thành lệnh sản xuất",
                        CreatedById = _production.Id,
                        CreatedAt = Stamp(outputDate, 16)
                    });

                    AddLedgerTransaction(outputDate, product.Id, _warehouses["TP"].Id,
                        InventoryTransactionType.ProductionReceipt, goodQty, unitCost,
                        ReferenceType.ProductionOrder, order.Id, order.OrderNo,
                        "Nhập thành phẩm từ lệnh sản xuất", _production.Id, totalCost, outputLot);

                    order.ActualQuantity = goodQty;
                    order.DefectQuantity = defectQty;
                    order.ActualMaterialCost = postedCost;
                    order.ActualTotalCost = totalCost;
                    order.Status = ProductionOrderStatus.Completed;
                    order.CompletedAt = Stamp(outputDate, 16);
                    await _db.SaveChangesAsync();
                }
            }
            else if (status == ProductionOrderStatus.Approved)
            {
                var issueLines = order.Materials.Select(material =>
                {
                    var component = _items.Values.First(x => x.Id == material.ItemId);
                    return (component, material.StandardQuantity, material.UnitCost, (string?)null);
                }).ToList();

                await AddMaterialIssueAsync(order, _today.AddDays(-1), issueLines, DocumentStatus.Submitted,
                    "Trình duyệt cấp phát vật tư");
            }
        }
    }

    /// <summary>
    /// Lô demo có tỷ lệ lỗi bất thường (≈ 9–10% so với nền 1–4%) cho SPC 3.3: một lô lịch sử của
    /// sợi tái chế và lô hoàn thành tháng hiện tại của CVCM-30 (hiện trong chuông cảnh báo).
    /// </summary>
    private static (decimal DefectRatio, string Note)? SpecialCauseLot(string productCode, int month) =>
        (productCode, month) switch
        {
            ("RECY-30", -9) => (0.11m, "Lô bất thường: xơ tái chế nhiễm tạp chất, tỷ lệ sợi lỗi tăng"),
            ("CVCM-30", 0) => (0.10m, "Lô bất thường: kim chải thô mòn, nhiều sợi kết tạp"),
            _ => null
        };

    private async Task<decimal> AddMaterialIssueAsync(ProductionOrder order, DateOnly date,
        List<(Item Item, decimal Quantity, decimal UnitCost, string? Note)> lineData, DocumentStatus status,
        string note)
    {
        var issue = new MaterialIssue
        {
            IssueNo = NextNo(DocumentPrefixes.MaterialIssue, date),
            ProductionOrderId = order.Id,
            WarehouseId = _warehouses["NVL"].Id,
            IssueDate = date,
            Status = status,
            Note = note,
            CreatedById = _production.Id,
            CreatedAt = Stamp(date, 8)
        };

        foreach (var (item, quantity, unitCost, lineNote) in lineData)
        {
            if (!item.IsLotTracked)
            {
                issue.Lines.Add(new MaterialIssueLine
                {
                    ItemId = item.Id,
                    Quantity = quantity,
                    UnitCost = unitCost,
                    Amount = decimal.Round(quantity * unitCost, 4),
                    Note = lineNote
                });
                continue;
            }

            // Cấp phát theo FEFO: lấy lần lượt các lô có hạn dùng sớm nhất,
            // tách dòng nếu một lô không đủ số lượng.
            var remaining = quantity;
            var availableLots = await GetAvailableLotsForSeedAsync(item.Id, _warehouses["NVL"].Id);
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

                issue.Lines.Add(new MaterialIssueLine
                {
                    ItemId = item.Id,
                    Quantity = take,
                    UnitCost = unitCost,
                    Amount = decimal.Round(take * unitCost, 4),
                    Lot = lot,
                    Note = lineNote
                });
                remaining = decimal.Round(remaining - take, 4);
            }

            if (remaining > 0)
            {
                // Dữ liệu mẫu luôn đủ tồn; nhánh này chỉ để seed không vỡ nếu
                // cấu hình tương lai thay đổi số lượng nhập.
                var adjustmentLot = CreateLot(item, $"LOT-{item.Code}-ADJ-{issue.IssueNo}", date, null,
                    "Lô bổ sung dữ liệu mẫu");
                issue.Lines.Add(new MaterialIssueLine
                {
                    ItemId = item.Id,
                    Quantity = remaining,
                    UnitCost = unitCost,
                    Amount = decimal.Round(remaining * unitCost, 4),
                    Lot = adjustmentLot,
                    Note = lineNote
                });
            }
        }

        issue.TotalAmount = issue.Lines.Sum(x => x.Amount);

        if (status is DocumentStatus.Submitted or DocumentStatus.Approved or DocumentStatus.Posted)
        {
            issue.SubmittedById = _production.Id;
            issue.SubmittedAt = Stamp(date, 9);
        }

        if (status is DocumentStatus.Approved or DocumentStatus.Posted)
        {
            issue.ApprovedById = _manager.Id;
            issue.ApprovedAt = Stamp(date, 10);
        }

        if (status == DocumentStatus.Posted)
        {
            issue.PostedById = _warehouse.Id;
            issue.PostedAt = Stamp(date, 11);
        }

        _db.MaterialIssues.Add(issue);
        await _db.SaveChangesAsync();

        if (status != DocumentStatus.Posted)
        {
            return 0;
        }

        foreach (var line in issue.Lines)
        {
            AddLedgerTransaction(date, line.ItemId, issue.WarehouseId, InventoryTransactionType.ProductionIssue,
                -line.Quantity, line.UnitCost, ReferenceType.MaterialIssue, issue.Id, issue.IssueNo,
                note, _warehouse.Id, lot: line.Lot);
        }

        order.ActualMaterialCost += issue.TotalAmount;
        if (order.Status == ProductionOrderStatus.Approved)
        {
            order.Status = ProductionOrderStatus.InProgress;
        }

        await _db.SaveChangesAsync();
        return issue.TotalAmount;
    }

    private async Task<List<(ItemLot Lot, decimal Quantity)>> GetAvailableLotsForSeedAsync(int itemId,
        int warehouseId)
    {
        var balances = await _db.InventoryTransactions
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId && x.LotId != null)
            .GroupBy(x => x.LotId!.Value)
            .Select(g => new { LotId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync();

        var lotIds = balances.Where(x => x.Quantity > 0).Select(x => x.LotId).ToList();
        var lots = await _db.ItemLots.Where(x => lotIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        return balances
            .Where(x => x.Quantity > 0 && lots.ContainsKey(x.LotId))
            .Select(x => (Lot: lots[x.LotId], Quantity: x.Quantity))
            .OrderBy(x => x.Lot.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(x => x.Lot.LotNumber)
            .ToList();
    }

    private async Task<decimal> AddProductionCostsAsync(ProductionOrder order,
        Dictionary<ProductionCostCategory, decimal> rates, decimal factor, DateOnly date)
    {
        var lines = new[]
        {
            (Category: ProductionCostCategory.Labor, Label: "Lương công nhân trực tiếp"),
            (Category: ProductionCostCategory.Depreciation, Label: "Khấu hao máy"),
            (Category: ProductionCostCategory.Overhead, Label: "Chi phí sản xuất chung")
        };

        decimal total = 0;
        foreach (var line in lines)
        {
            rates.TryGetValue(line.Category, out var rate);
            var amount = decimal.Round(order.PlannedQuantity * rate * factor, 0, MidpointRounding.AwayFromZero);
            if (amount <= 0)
            {
                continue;
            }

            _db.ProductionCosts.Add(new ProductionCost
            {
                ProductionOrderId = order.Id,
                Category = line.Category,
                Amount = amount,
                CostDate = date,
                Note = $"{line.Label} phân bổ theo định mức",
                CreatedById = _production.Id,
                CreatedAt = Stamp(date, 15)
            });
            total += amount;
        }

        await _db.SaveChangesAsync();
        return total;
    }

    private void AddLedgerTransaction(DateOnly date, int itemId, int warehouseId, InventoryTransactionType type,
        decimal quantity, decimal unitCost, ReferenceType referenceType, int referenceId, string referenceNo,
        string? note, string userId, decimal? amountOverride = null, ItemLot? lot = null)
    {
        _db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = date,
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = type,
            Quantity = quantity,
            UnitCost = unitCost,
            Amount = amountOverride ?? decimal.Round(quantity * unitCost, 4),
            Lot = lot,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            ReferenceNo = referenceNo,
            Note = note,
            CreatedById = userId,
            CreatedAt = Stamp(date, 12)
        });
    }

    /// <summary>
    /// Ghi số kế tiếp vào bảng NumberSequences theo kiểu upsert để seed lại
    /// trên database cũ không vi phạm unique index (Prefix, Year).
    /// </summary>
    private async Task PersistSequencesAsync()
    {
        var merged = new Dictionary<(string Prefix, int Year), int>(_sequences);
        foreach (var ((prefix, year), last) in _invoiceSequences)
        {
            if (!merged.TryGetValue((prefix, year), out var current) || last > current)
            {
                merged[(prefix, year)] = last;
            }
        }

        var existing = await _db.NumberSequences.ToDictionaryAsync(x => (x.Prefix, x.Year));
        foreach (var ((prefix, year), last) in merged)
        {
            if (existing.TryGetValue((prefix, year), out var sequence))
            {
                if (last > sequence.LastNumber)
                {
                    sequence.LastNumber = last;
                }

                continue;
            }

            _db.NumberSequences.Add(new NumberSequence { Prefix = prefix, Year = year, LastNumber = last });
        }

        await _db.SaveChangesAsync();
    }

    private async Task SeedAuditLogsAsync()
    {
        var logs = new[]
        {
            new AuditLog { Timestamp = DateTime.UtcNow.AddDays(-1).AddHours(-3), UserId = _purchasing.Id, UserName = "muahang", Action = "SUBMIT", EntityName = "StockDocument", EntityId = "PN-2026-0005", Description = "Trình duyệt phiếu nhập bao bì tháng này", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddDays(-1).AddHours(-1), UserId = _production.Id, UserName = "sanxuat", Action = "SUBMIT", EntityName = "MaterialIssue", EntityId = "CCP-2026-0009", Description = "Trình duyệt cấp phát vật tư", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddHours(-5), UserId = _warehouse.Id, UserName = "kho", Action = "POST", EntityName = "StockDocument", EntityId = "PN-2026-0004", Description = "Ghi sổ phiếu nhập vật tư lắp ráp", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddHours(-4), UserId = _manager.Id, UserName = "manager", Action = "APPROVE", EntityName = "ProductionOrder", EntityId = "LSX-2026-0008", Description = "Phê duyệt lệnh sản xuất sợi TCCM Ne 30", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddHours(-2), UserId = _warehouse.Id, UserName = "kho", Action = "POST", EntityName = "MaterialIssue", EntityId = "CCP-2026-0007", Description = "Ghi sổ cấp phát vật tư cho LSX-2026-0007", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddMinutes(-40), UserId = _production.Id, UserName = "sanxuat", Action = "COMPLETE", EntityName = "ProductionOrder", EntityId = "LSX-2026-0006", Description = "Hoàn thành lệnh sản xuất sợi CVCM Ne 30, nhập 190.000 kg", IpAddress = "127.0.0.1" },
            new AuditLog { Timestamp = DateTime.UtcNow.AddMinutes(-15), UserId = _admin.Id, UserName = "admin", Action = "LOGIN", EntityName = "Account", EntityId = _admin.Id, Description = "Đăng nhập hệ thống", IpAddress = "127.0.0.1" }
        };

        _db.AuditLogs.AddRange(logs);
        await _db.SaveChangesAsync();
    }

    private string NextNo(string prefix, DateOnly date)
    {
        var key = (prefix, date.Year);
        _sequences.TryGetValue(key, out var last);
        last++;
        _sequences[key] = last;
        return $"{prefix}-{date.Year}-{last:D4}";
    }

    private DateOnly MonthStart(int monthsFromCurrent)
    {
        var month = new DateOnly(_today.Year, _today.Month, 1).AddMonths(monthsFromCurrent);
        return month;
    }

    private int MonthsAgo(DateOnly date)
        => (date.Year - _today.Year) * 12 + date.Month - _today.Month;

    private static DateTime Stamp(DateOnly date, int hour)
        => date.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);
}
