using CvErp.Domain.Entities;
using CvErp.Infrastructure.Reporting;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Item> Items => Set<Item>();
    public DbSet<ItemLot> ItemLots => Set<ItemLot>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();
    public DbSet<StockDocumentLine> StockDocumentLines => Set<StockDocumentLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeLine> StocktakeLines => Set<StocktakeLine>();
    public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();
    public DbSet<Bom> Boms => Set<Bom>();
    public DbSet<BomLine> BomLines => Set<BomLine>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionOrderMaterial> ProductionOrderMaterials => Set<ProductionOrderMaterial>();
    public DbSet<MaterialIssue> MaterialIssues => Set<MaterialIssue>();
    public DbSet<MaterialIssueLine> MaterialIssueLines => Set<MaterialIssueLine>();
    public DbSet<ProductionOutput> ProductionOutputs => Set<ProductionOutput>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationRead> NotificationReads => Set<NotificationRead>();
    public DbSet<ApprovalLimit> ApprovalLimits => Set<ApprovalLimit>();
    public DbSet<ProductionCost> ProductionCosts => Set<ProductionCost>();
    public DbSet<ProductionCostRate> ProductionCostRates => Set<ProductionCostRate>();
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<UserDepartment> UserDepartments => Set<UserDepartment>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<DocumentAttachment> DocumentAttachments => Set<DocumentAttachment>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<ForecastRun> ForecastRuns => Set<ForecastRun>();
    public DbSet<ForecastResult> ForecastResults => Set<ForecastResult>();
    public DbSet<ForecastAccuracy> ForecastAccuracies => Set<ForecastAccuracy>();
    public DbSet<InventoryPolicyRow> InventoryPolicyRows => Set<InventoryPolicyRow>();
    public DbSet<QualityLotSpcRow> QualityLotSpcRows => Set<QualityLotSpcRow>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<MachineShiftLog> MachineShiftLogs => Set<MachineShiftLog>();
    public DbSet<MachineStop> MachineStops => Set<MachineStop>();
    public DbSet<MachineOeeMonthlyRow> MachineOeeMonthlyRows => Set<MachineOeeMonthlyRow>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Item>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.LeadTimeDays).HasDefaultValue(30).HasSentinel(-1);
            e.Property(x => x.OrderingCost).HasDefaultValue(500_000m).HasSentinel(-1m);
            e.Property(x => x.HoldingCostRatePct).HasDefaultValue(20m).HasSentinel(-1m);
            e.HasOne(x => x.DefaultSupplier).WithMany()
                .HasForeignKey(x => x.DefaultSupplierId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ItemLot>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.LotNumber }).IsUnique();
            e.HasIndex(x => new { x.ItemId, x.ExpiryDate });
            e.Property(x => x.LotNumber).HasMaxLength(50);
            e.Property(x => x.Note).HasMaxLength(300);

            e.HasOne(x => x.Item).WithMany(x => x.Lots)
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Supplier).WithMany()
                .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Warehouse>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.Location).HasMaxLength(250);
        });

        builder.Entity<Supplier>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TaxCode).HasMaxLength(30);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Address).HasMaxLength(300);
        });

        builder.Entity<StockDocument>(e =>
        {
            e.HasIndex(x => x.DocumentNo).IsUnique();
            e.HasIndex(x => new { x.Type, x.Status, x.DocumentDate });
            e.Property(x => x.DocumentNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Warehouse).WithMany()
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.DestinationWarehouse).WithMany()
                .HasForeignKey(x => x.DestinationWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Supplier).WithMany()
                .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PurchaseOrder).WithMany()
                .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.StockDocument!)
                .HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<StockDocumentLine>(e =>
        {
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany()
                .HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.LotId);
            e.HasOne(x => x.PurchaseOrderLine).WithMany()
                .HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PurchaseOrder>(e =>
        {
            e.HasIndex(x => x.OrderNo).IsUnique();
            e.HasIndex(x => new { x.Status, x.OrderDate });
            e.HasIndex(x => x.SupplierId);
            e.Property(x => x.OrderNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.CreatedById).HasMaxLength(450);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Supplier).WithMany()
                .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany()
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.PurchaseOrder!)
                .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("CK_PurchaseOrders_ExpectedDate",
                "[ExpectedDate] IS NULL OR [ExpectedDate] >= [OrderDate]"));
        });

        builder.Entity<Stocktake>(e =>
        {
            e.HasIndex(x => x.StocktakeNo).IsUnique();
            e.HasIndex(x => new { x.WarehouseId, x.Status, x.StocktakeDate });
            // Mỗi kho tối đa một phiếu chưa ghi sổ/chưa hủy (Draft/Submitted/Approved).
            e.HasIndex(x => x.WarehouseId).IsUnique().HasFilter("[Status] IN (0, 1, 2)")
                .HasDatabaseName("IX_Stocktakes_WarehouseId_Open");
            e.Property(x => x.StocktakeNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.CreatedById).HasMaxLength(450);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Warehouse).WithMany()
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.Stocktake!)
                .HasForeignKey(x => x.StocktakeId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<StocktakeLine>(e =>
        {
            // HasFilter(null): mặc định EF lọc "LotId IS NOT NULL" khiến vật tư không lô trùng được dòng (D055).
            e.HasIndex(x => new { x.StocktakeId, x.ItemId, x.LotId }).IsUnique().HasFilter(null);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany()
                .HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_StocktakeLines_Counted",
                "[CountedQuantity] IS NULL OR [CountedQuantity] >= 0"));
        });

        builder.Entity<PurchaseOrderLine>(e =>
        {
            e.HasIndex(x => new { x.PurchaseOrderId, x.ItemId }).IsUnique();
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            // Dung sai nhận = 0 (D055): DB cũng chặn nhận vượt số đặt.
            e.ToTable(t => t.HasCheckConstraint("CK_PurchaseOrderLines_Quantities",
                "[Quantity] > 0 AND [UnitCost] >= 0 AND [ReceivedQuantity] >= 0 AND [ReceivedQuantity] <= [Quantity]"));
        });

        builder.Entity<InventoryTransaction>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.WarehouseId, x.TransactionDate });
            e.HasIndex(x => new { x.ReferenceType, x.ReferenceId });
            e.Property(x => x.ReferenceNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(400);
            e.Property(x => x.CreatedById).HasMaxLength(450);

            e.HasOne(x => x.Item).WithMany(x => x.InventoryTransactions)
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany(x => x.InventoryTransactions)
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany()
                .HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.LotId, x.WarehouseId });
        });

        builder.Entity<Bom>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Version).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);

            e.HasOne(x => x.FinishedGoodItem).WithMany()
                .HasForeignKey(x => x.FinishedGoodItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.Bom!)
                .HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<BomLine>(e =>
        {
            e.HasIndex(x => new { x.BomId, x.ComponentItemId }).IsUnique();
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.ComponentItem).WithMany(x => x.BomLines)
                .HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ProductionOrder>(e =>
        {
            e.HasIndex(x => x.OrderNo).IsUnique();
            e.HasIndex(x => new { x.Status, x.DueDate });
            e.Property(x => x.OrderNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.FinishedGoodItem).WithMany()
                .HasForeignKey(x => x.FinishedGoodItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Bom).WithMany()
                .HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OutputWarehouse).WithMany()
                .HasForeignKey(x => x.OutputWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Materials).WithOne(x => x.ProductionOrder!)
                .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.MaterialIssues).WithOne(x => x.ProductionOrder!)
                .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Outputs).WithOne(x => x.ProductionOrder!)
                .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Costs).WithOne(x => x.ProductionOrder!)
                .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProductionOrderMaterial>(e =>
        {
            e.HasIndex(x => new { x.ProductionOrderId, x.ItemId }).IsUnique();
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MaterialIssue>(e =>
        {
            e.HasIndex(x => x.IssueNo).IsUnique();
            e.HasIndex(x => new { x.Status, x.IssueDate });
            e.Property(x => x.IssueNo).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Warehouse).WithMany()
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.MaterialIssue!)
                .HasForeignKey(x => x.MaterialIssueId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MaterialIssueLine>(e =>
        {
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany()
                .HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.LotId);
            e.Property(x => x.Note).HasMaxLength(300);
        });

        builder.Entity<ProductionOutput>(e =>
        {
            e.HasIndex(x => x.ProductionOrderId);
            e.Property(x => x.Note).HasMaxLength(400);
            e.HasOne(x => x.Lot).WithMany()
                .HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => new { x.EntityName, x.EntityId });
            e.Property(x => x.UserId).HasMaxLength(450);
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.EntityName).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.IpAddress).HasMaxLength(64);
        });

        builder.Entity<NumberSequence>(e =>
        {
            e.HasIndex(x => new { x.Prefix, x.Year }).IsUnique();
            // Series hóa đơn dài hơn prefix chứng từ kho (ví dụ INV-AA/26E).
            e.Property(x => x.Prefix).HasMaxLength(30);
        });

        builder.Entity<Notification>(e =>
        {
            // Chỉ một cảnh báo đang mở cho mỗi DedupKey; cảnh báo đã xử lý
            // được giữ lại làm lịch sử nên không tham gia ràng buộc unique.
            e.HasIndex(x => x.DedupKey).IsUnique().HasFilter("[IsActive] = 1");
            e.HasIndex(x => new { x.IsActive, x.Category, x.CreatedAt });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.Property(x => x.LinkUrl).HasMaxLength(300);
            e.Property(x => x.DedupKey).HasMaxLength(100);

            e.HasMany(x => x.Reads).WithOne(x => x.Notification!)
                .HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<NotificationRead>(e =>
        {
            e.HasKey(x => new { x.NotificationId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.Property(x => x.UserId).HasMaxLength(450);
        });

        builder.Entity<ApprovalLimit>(e =>
        {
            e.HasIndex(x => x.RoleName).IsUnique();
            e.Property(x => x.RoleName).HasMaxLength(50);
        });

        builder.Entity<ProductionCost>(e =>
        {
            e.HasIndex(x => new { x.ProductionOrderId, x.Category });
            e.HasIndex(x => x.CostDate);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.CreatedById).HasMaxLength(450);
        });

        builder.Entity<ProductionCostRate>(e =>
        {
            e.HasIndex(x => x.Category).IsUnique();
            e.Property(x => x.Description).HasMaxLength(200);
        });

        builder.Entity<CompanyProfile>(e =>
        {
            // Tại một thời điểm chỉ có tối đa một bản đang hiệu lực (EffectiveTo = null).
            e.HasIndex(x => x.EffectiveTo).IsUnique().HasFilter("[EffectiveTo] IS NULL");
            e.HasIndex(x => new { x.EffectiveFrom, x.EffectiveTo });
            e.Property(x => x.Name).HasMaxLength(250);
            e.Property(x => x.ShortName).HasMaxLength(100);
            e.Property(x => x.TaxCode).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Property(x => x.Fax).HasMaxLength(50);
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Website).HasMaxLength(150);
            e.Property(x => x.BankName).HasMaxLength(150);
            e.Property(x => x.BankAccount).HasMaxLength(60);
            e.Property(x => x.RepresentativeName).HasMaxLength(150);
            e.Property(x => x.RepresentativeTitle).HasMaxLength(100);
            e.Property(x => x.LogoPath).HasMaxLength(300);
            e.Property(x => x.CreatedById).HasMaxLength(450);
        });

        builder.Entity<Department>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => new { x.EffectiveFrom, x.EffectiveTo });
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(150);
        });

        builder.Entity<UserDepartment>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.EffectiveFrom });
            e.HasIndex(x => x.DepartmentId);
            e.Property(x => x.JobTitle).HasMaxLength(150);

            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Department).WithMany()
                .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DocumentTemplate>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            // Mỗi loại chứng từ chỉ có tối đa một mẫu mặc định.
            e.HasIndex(x => x.Kind).IsUnique().HasFilter("[IsDefault] = 1");
            e.Property(x => x.Code).HasMaxLength(50);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.PaperSize).HasMaxLength(20);
            e.Property(x => x.Orientation).HasMaxLength(20);
        });

        builder.Entity<DocumentAttachment>(e =>
        {
            e.HasIndex(x => new { x.DocumentType, x.DocumentId });
            e.HasIndex(x => x.IsSignatureScan);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.StoragePath).HasMaxLength(300);
            e.Property(x => x.UploadedById).HasMaxLength(450);
        });

        builder.Entity<Customer>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TaxCode).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.ContactName).HasMaxLength(150);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Note).HasMaxLength(300);
        });

        builder.Entity<SalesOrder>(e =>
        {
            e.HasIndex(x => x.OrderNo).IsUnique();
            e.HasIndex(x => new { x.Status, x.OrderDate });
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.StockDocumentId).IsUnique().HasFilter("[StockDocumentId] IS NOT NULL");
            e.Property(x => x.OrderNo).HasMaxLength(30);
            e.Property(x => x.PaymentMethod).HasMaxLength(50);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.Customer).WithMany(x => x.SalesOrders)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Warehouse).WithMany()
                .HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.StockDocument).WithMany()
                .HasForeignKey(x => x.StockDocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.SalesOrder!)
                .HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SalesOrderLine>(e =>
        {
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Note).HasMaxLength(300);
        });

        builder.Entity<Invoice>(e =>
        {
            e.HasIndex(x => x.InvoiceNo).IsUnique();
            e.HasIndex(x => new { x.Series, x.InvoiceNumber }).IsUnique();
            e.HasIndex(x => new { x.InvoiceDate, x.Status });
            e.HasIndex(x => x.CustomerId);
            // Mỗi đơn bán chỉ có tối đa một hóa đơn GỐC đang hiệu lực; hóa đơn đã hủy (in giấy) hoặc bị CQT
            // từ chối (HĐĐT) được giữ lại và có thể lập hóa đơn mới. Hóa đơn điều chỉnh/thay thế (Kind ≠ 0)
            // vẫn gắn đơn bán để truy vết nên không nằm trong ràng buộc này.
            e.HasIndex(x => x.SalesOrderId).IsUnique()
                .HasFilter("[SalesOrderId] IS NOT NULL AND [Status] = 1 AND [Kind] = 0 AND [EInvoiceStatus] <> 4");
            e.HasIndex(x => x.TransactionId).IsUnique().HasFilter("[TransactionId] IS NOT NULL");
            e.HasIndex(x => new { x.EInvoiceStatus, x.NextAttemptAt });
            // Mỗi hóa đơn gốc chỉ bị thay thế một lần (hóa đơn thay thế bị từ chối không tính).
            e.HasIndex(x => x.RelatedInvoiceId).IsUnique()
                .HasFilter("[RelatedInvoiceId] IS NOT NULL AND [Kind] = 2 AND [EInvoiceStatus] <> 4")
                .HasDatabaseName("IX_Invoices_RelatedInvoiceId_Replacement");
            e.HasIndex(x => x.RelatedInvoiceId);
            e.Property(x => x.ProviderName).HasMaxLength(50);
            e.Property(x => x.TaxAuthorityCode).HasMaxLength(50);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("CK_Invoices_AdjustmentDirection",
                "([Kind] = 1 AND [AdjustmentDirection] IS NOT NULL) OR ([Kind] <> 1 AND [AdjustmentDirection] IS NULL)"));
            e.Property(x => x.InvoiceNo).HasMaxLength(40);
            e.Property(x => x.Series).HasMaxLength(20);
            e.Property(x => x.Symbol).HasMaxLength(20);
            e.Property(x => x.FormNumber).HasMaxLength(30);
            e.Property(x => x.SellerName).HasMaxLength(250);
            e.Property(x => x.SellerTaxCode).HasMaxLength(30);
            e.Property(x => x.SellerAddress).HasMaxLength(300);
            e.Property(x => x.SellerPhone).HasMaxLength(50);
            e.Property(x => x.SellerBankName).HasMaxLength(150);
            e.Property(x => x.SellerBankAccount).HasMaxLength(60);
            e.Property(x => x.SellerRepresentativeName).HasMaxLength(150);
            e.Property(x => x.SellerRepresentativeTitle).HasMaxLength(100);
            e.Property(x => x.BuyerName).HasMaxLength(250);
            e.Property(x => x.BuyerTaxCode).HasMaxLength(30);
            e.Property(x => x.BuyerAddress).HasMaxLength(300);
            e.Property(x => x.BuyerContactName).HasMaxLength(150);
            e.Property(x => x.BuyerPhone).HasMaxLength(30);
            e.Property(x => x.BuyerEmail).HasMaxLength(150);
            e.Property(x => x.PaymentMethod).HasMaxLength(50);
            e.Property(x => x.Currency).HasMaxLength(10);
            e.Property(x => x.ContractNumber).HasMaxLength(50);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.AmountInWords).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();

            e.HasOne(x => x.SalesOrder).WithMany(x => x.Invoices)
                .HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReplacesInvoice).WithMany()
                .HasForeignKey(x => x.ReplacesInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.RelatedInvoice).WithMany()
                .HasForeignKey(x => x.RelatedInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Customer).WithMany(x => x.Invoices)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.Invoice!)
                .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<InvoiceLine>(e =>
        {
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ItemCode).HasMaxLength(30);
            e.Property(x => x.ItemName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(300);
        });

        builder.Entity<ForecastRun>(e =>
        {
            e.Property(x => x.Model).HasMaxLength(80);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => x.TrainedAt);
        });

        builder.Entity<ForecastResult>(e =>
        {
            e.HasIndex(x => new { x.ForecastRunId, x.ItemId, x.ForecastMonth }).IsUnique();
            e.HasIndex(x => x.ForecastMonth);
            e.HasOne(x => x.ForecastRun).WithMany(x => x.Results)
                .HasForeignKey(x => x.ForecastRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ForecastAccuracy>(e =>
        {
            e.Property(x => x.Model).HasMaxLength(80);
            e.HasIndex(x => new { x.ForecastRunId, x.ItemId }).IsUnique();
            e.HasOne(x => x.ForecastRun).WithMany(x => x.Accuracies)
                .HasForeignKey(x => x.ForecastRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany()
                .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<InventoryPolicyRow>(e =>
        {
            e.HasNoKey();
            e.ToView("vw_InventoryAbcXyz");
            e.Property(x => x.ItemCode).HasMaxLength(30);
            e.Property(x => x.ItemName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.AbcClass).HasMaxLength(1);
            e.Property(x => x.XyzClass).HasMaxLength(1);
            e.Property(x => x.Segment).HasMaxLength(2);
            e.Property(x => x.PolicyStatus).HasMaxLength(50);
        });

        builder.Entity<QualityLotSpcRow>(e =>
        {
            e.HasNoKey();
            e.ToView("vw_QualityLotSpc");
            e.Property(x => x.OrderNo).HasMaxLength(30);
            e.Property(x => x.LotNumber).HasMaxLength(50);
            e.Property(x => x.ProductCode).HasMaxLength(30);
            e.Property(x => x.ProductName).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.SpcStatus).HasMaxLength(30);
        });

        builder.Entity<Machine>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.Area).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
        });

        builder.Entity<MachineShiftLog>(e =>
        {
            e.HasIndex(x => new { x.MachineId, x.LogDate, x.Shift }).IsUnique();
            e.HasIndex(x => x.LogDate);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedById).HasMaxLength(450);
            e.HasOne(x => x.Machine).WithMany(x => x.ShiftLogs)
                .HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_MachineShiftLogs_Shift", "[Shift] BETWEEN 1 AND 3");
                t.HasCheckConstraint("CK_MachineShiftLogs_Minutes", "[PlannedMinutes] BETWEEN 1 AND 480");
                t.HasCheckConstraint("CK_MachineShiftLogs_Quantities",
                    "[OutputQuantity] >= 0 AND [DefectQuantity] >= 0 AND [DefectQuantity] <= [OutputQuantity] AND [RatedOutputPerHour] > 0");
            });
        });

        builder.Entity<MachineStop>(e =>
        {
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne(x => x.MachineShiftLog).WithMany(x => x.Stops)
                .HasForeignKey(x => x.MachineShiftLogId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("CK_MachineStops_Minutes", "[Minutes] > 0"));
        });

        builder.Entity<MachineOeeMonthlyRow>(e =>
        {
            e.HasNoKey();
            e.ToView("vw_MachineOeeMonthly");
            e.Property(x => x.MachineCode).HasMaxLength(30);
            e.Property(x => x.MachineName).HasMaxLength(150);
            e.Property(x => x.Area).HasMaxLength(100);
        });

        // Tất cả số lượng/tiền tệ dùng DECIMAL(18,4), không dùng float.
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties()
                         .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
            {
                property.SetPrecision(18);
                property.SetScale(4);
            }
        }
    }
}
