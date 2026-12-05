namespace CvErp.Infrastructure.Common;

public sealed record UserContext(string UserId, string UserName, string? IpAddress = null,
    IReadOnlyList<string>? Roles = null);

public class BusinessRuleException : Exception
{
    public BusinessRuleException(string message) : base(message)
    {
    }
}

public static class DocumentPrefixes
{
    public const string Receipt = "PN";
    public const string Issue = "PX";
    public const string Transfer = "DC";
    public const string ProductionOrder = "LSX";
    public const string MaterialIssue = "CCP";
    public const string SalesOrder = "SO";
    public const string PurchaseOrder = "PO";
    public const string Stocktake = "KK";
}
