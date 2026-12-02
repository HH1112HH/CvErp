namespace CvErp.Domain.Entities;

/// <summary>Khách hàng mua thành phẩm; thông tin được snapshot lại trên hóa đơn.</summary>
public class Customer
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? TaxCode { get; set; }
    public string? Address { get; set; }
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<SalesOrder> SalesOrders { get; set; } = new();
    public List<Invoice> Invoices { get; set; } = new();
}
