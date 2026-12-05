using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;

namespace CvErp.Web.Helpers;

public static class UiText
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static string Money(decimal value) => value.ToString("#,##0", Vi);

    public static string Money4(decimal value) => value.ToString("#,##0.####", Vi);

    public static string Qty(decimal value) => value.ToString("#,##0.####", Vi);

    public static string Qty0(decimal value) => value.ToString("#,##0", Vi);

    public static string Percent(decimal value) => value.ToString("0.0", Vi) + "%";

    public static string Date(DateOnly? value) => value?.ToString("dd/MM/yyyy") ?? "—";

    public static string Date(DateOnly value) => value.ToString("dd/MM/yyyy");

    public static string DateTimeLocal(DateTime? value)
    {
        if (value is null)
        {
            return "—";
        }

        var utc = System.DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        return utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Vi);
    }

    public static string DateLocal(DateTime? value)
    {
        if (value is null)
        {
            return "—";
        }

        var utc = System.DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        return utc.ToLocalTime().ToString("dd/MM/yyyy", Vi);
    }

    public static string StatusLabel(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Nháp",
        DocumentStatus.Submitted => "Chờ duyệt",
        DocumentStatus.Approved => "Đã duyệt",
        DocumentStatus.Posted => "Đã ghi sổ",
        DocumentStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    public static string StatusCss(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "text-bg-secondary",
        DocumentStatus.Submitted => "text-bg-warning",
        DocumentStatus.Approved => "text-bg-info",
        DocumentStatus.Posted => "text-bg-success",
        DocumentStatus.Cancelled => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string ProductionStatusLabel(ProductionOrderStatus status) => status switch
    {
        ProductionOrderStatus.Draft => "Nháp",
        ProductionOrderStatus.Submitted => "Chờ duyệt",
        ProductionOrderStatus.Approved => "Đã duyệt",
        ProductionOrderStatus.InProgress => "Đang sản xuất",
        ProductionOrderStatus.Completed => "Hoàn thành",
        ProductionOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    public static string ProductionStatusCss(ProductionOrderStatus status) => status switch
    {
        ProductionOrderStatus.Draft => "text-bg-secondary",
        ProductionOrderStatus.Submitted => "text-bg-warning",
        ProductionOrderStatus.Approved => "text-bg-info",
        ProductionOrderStatus.InProgress => "text-bg-primary",
        ProductionOrderStatus.Completed => "text-bg-success",
        ProductionOrderStatus.Cancelled => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string SalesOrderStatusLabel(SalesOrderStatus status) => status switch
    {
        SalesOrderStatus.Draft => "Nháp",
        SalesOrderStatus.Confirmed => "Đã xác nhận",
        SalesOrderStatus.Invoiced => "Đã xuất hóa đơn",
        SalesOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    public static string SalesOrderStatusCss(SalesOrderStatus status) => status switch
    {
        SalesOrderStatus.Draft => "text-bg-secondary",
        SalesOrderStatus.Confirmed => "text-bg-info",
        SalesOrderStatus.Invoiced => "text-bg-success",
        SalesOrderStatus.Cancelled => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string PurchaseOrderStatusLabel(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => "Nháp",
        PurchaseOrderStatus.Submitted => "Chờ duyệt",
        PurchaseOrderStatus.Approved => "Đã duyệt",
        PurchaseOrderStatus.PartiallyReceived => "Đang nhận hàng",
        PurchaseOrderStatus.Received => "Đã nhận đủ",
        PurchaseOrderStatus.Closed => "Đã đóng",
        PurchaseOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    public static string PurchaseOrderStatusCss(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => "text-bg-secondary",
        PurchaseOrderStatus.Submitted => "text-bg-warning",
        PurchaseOrderStatus.Approved => "text-bg-info",
        PurchaseOrderStatus.PartiallyReceived => "text-bg-primary",
        PurchaseOrderStatus.Received => "text-bg-success",
        PurchaseOrderStatus.Closed => "text-bg-dark",
        PurchaseOrderStatus.Cancelled => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string InvoiceStatusLabel(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "Đã phát hành",
        InvoiceStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    public static string InvoiceStatusCss(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "text-bg-success",
        InvoiceStatus.Cancelled => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string EInvoiceStatusLabel(EInvoiceStatus status) => status switch
    {
        EInvoiceStatus.NotApplicable => "In giấy mô phỏng",
        EInvoiceStatus.Queued => "Chờ gửi",
        EInvoiceStatus.Sending => "Đang gửi",
        EInvoiceStatus.Accepted => "Đã cấp mã CQT",
        EInvoiceStatus.Rejected => "Bị từ chối",
        EInvoiceStatus.Failed => "Gửi lỗi",
        _ => status.ToString()
    };

    public static string EInvoiceStatusCss(EInvoiceStatus status) => status switch
    {
        EInvoiceStatus.Queued => "text-bg-secondary",
        EInvoiceStatus.Sending => "text-bg-info",
        EInvoiceStatus.Accepted => "text-bg-success",
        EInvoiceStatus.Rejected => "text-bg-danger",
        EInvoiceStatus.Failed => "text-bg-warning",
        _ => "text-bg-light"
    };

    public static string InvoiceKindLabel(InvoiceKind kind, InvoiceAdjustmentDirection? direction = null) => kind switch
    {
        InvoiceKind.Original => "Hóa đơn gốc",
        InvoiceKind.Replacement => "Hóa đơn thay thế",
        InvoiceKind.Adjustment => direction == InvoiceAdjustmentDirection.Decrease ? "Điều chỉnh giảm" : "Điều chỉnh tăng",
        _ => kind.ToString()
    };

    /// <summary>Số hóa đơn hiển thị: HĐĐT theo TT 78 tối đa 8 chữ số, in giấy mô phỏng 7 chữ số.</summary>
    public static string InvoiceNumberText(Invoice invoice) =>
        invoice.InvoiceNumber.ToString(invoice.EInvoiceStatus == EInvoiceStatus.NotApplicable ? "D7" : "D8");

    public static string InvoiceTypeLabel(InvoiceType type) => type switch
    {
        InvoiceType.Vat => "Hóa đơn GTGT",
        InvoiceType.Sales => "Hóa đơn bán hàng",
        _ => type.ToString()
    };

    public static string DocTypeLabel(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => "Nhập kho",
        StockDocumentType.Issue => "Xuất kho",
        StockDocumentType.Transfer => "Điều chuyển",
        _ => type.ToString()
    };

    public static string DocTypeCss(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => "text-bg-success",
        StockDocumentType.Issue => "text-bg-warning",
        _ => "text-bg-primary"
    };

    public static string TemplateKindLabel(DocumentTemplateKind kind) => kind switch
    {
        DocumentTemplateKind.StockReceipt => "Phiếu nhập kho",
        DocumentTemplateKind.StockIssue => "Phiếu xuất kho",
        DocumentTemplateKind.StockTransfer => "Phiếu điều chuyển kho",
        DocumentTemplateKind.MaterialIssue => "Phiếu cấp phát vật tư",
        DocumentTemplateKind.ProductionOrder => "Lệnh sản xuất",
        DocumentTemplateKind.InvoiceVat => "Hóa đơn GTGT",
        DocumentTemplateKind.InvoiceSales => "Hóa đơn bán hàng",
        _ => kind.ToString()
    };

    public static string AttachmentTypeLabel(AttachmentDocumentType type) => type switch
    {
        AttachmentDocumentType.StockDocument => "Chứng từ kho",
        AttachmentDocumentType.MaterialIssue => "Phiếu cấp phát",
        AttachmentDocumentType.ProductionOrder => "Lệnh sản xuất",
        AttachmentDocumentType.SalesOrder => "Đơn bán hàng",
        AttachmentDocumentType.Invoice => "Hóa đơn",
        _ => type.ToString()
    };

    public static string ItemTypeLabel(ItemType type) => type switch
    {
        ItemType.RawMaterial => "Nguyên vật liệu",
        ItemType.FinishedGood => "Thành phẩm",
        _ => type.ToString()
    };

    public static string TxTypeLabel(InventoryTransactionType type) => type switch
    {
        InventoryTransactionType.Opening => "Tồn đầu kỳ",
        InventoryTransactionType.GoodsReceipt => "Nhập kho",
        InventoryTransactionType.GoodsIssue => "Xuất kho",
        InventoryTransactionType.TransferIn => "Nhận điều chuyển",
        InventoryTransactionType.TransferOut => "Xuất điều chuyển",
        InventoryTransactionType.ProductionIssue => "Cấp phát sản xuất",
        InventoryTransactionType.ProductionReceipt => "Nhập thành phẩm",
        InventoryTransactionType.AdjustmentIn => "Điều chỉnh tăng",
        InventoryTransactionType.AdjustmentOut => "Điều chỉnh giảm",
        _ => type.ToString()
    };

    public static string RoleLabel(string role) => role switch
    {
        "Administrator" => "Quản trị viên",
        "Manager" => "Quản lý",
        "Warehouse" => "Thủ kho",
        "Production" => "Sản xuất",
        "Purchasing" => "Mua hàng",
        "Sales" => "Kinh doanh",
        _ => role
    };

    public static string ActionLabel(string action) => action switch
    {
        "LOGIN" => "Đăng nhập",
        "LOGIN_FAILED" => "Đăng nhập thất bại",
        "CREATE" => "Tạo mới",
        "UPDATE" => "Cập nhật",
        "SUBMIT" => "Trình duyệt",
        "APPROVE" => "Phê duyệt",
        "POST" => "Ghi sổ",
        "CANCEL" => "Hủy",
        "COMPLETE" => "Hoàn thành",
        "SEED" => "Khởi tạo dữ liệu",
        "IMPORT" => "Nhập Excel",
        "UPLOAD" => "Tải tệp",
        "DELETE" => "Xóa",
        "CLONE" => "Sao chép",
        "CLOSE" => "Đóng đơn",
        _ => action
    };

    public static string EntityLabel(string? entity) => entity switch
    {
        "Account" => "Tài khoản",
        "ApplicationUser" => "Người dùng",
        "StockDocument" => "Chứng từ kho",
        "PurchaseOrder" => "Đơn mua hàng",
        "Stocktake" => "Phiếu kiểm kê",
        "MaterialIssue" => "Phiếu cấp phát",
        "ProductionOrder" => "Lệnh sản xuất",
        "ProductionOutput" => "Sản lượng",
        "InventoryTransaction" => "Giao dịch kho",
        "Item" => "Vật tư",
        "Warehouse" => "Kho hàng",
        "Supplier" => "Nhà cung cấp",
        "Bom" => "Định mức BOM",
        "CompanyProfile" => "Hồ sơ công ty",
        "Department" => "Phòng ban",
        "UserDepartment" => "Phân công chức danh",
        "DocumentTemplate" => "Mẫu chứng từ",
        "DocumentAttachment" => "Tệp đính kèm",
        _ => entity ?? "—"
    };

    public static string Badge(string label, string cssClass)
        => $"<span class=\"badge rounded-pill {cssClass}\">{System.Net.WebUtility.HtmlEncode(label)}</span>";
}
