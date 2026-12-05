using CvErp.Infrastructure.Chat;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.EInvoice;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CvErp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Missing connection string 'Default'.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(connectionString, sql =>
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));

        services.AddScoped<DbSeeder>();
        services.AddScoped<ReportingViewsInstaller>();
        services.AddScoped<NumberSequenceService>();
        services.AddScoped<AuditService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<ProductionService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<ReportingService>();
        services.AddScoped<ForecastService>();
        services.AddScoped<InventoryPolicyService>();
        services.AddScoped<QualitySpcService>();
        services.AddScoped<OeeService>();
        services.AddScoped<MachineLogService>();
        services.AddSingleton<ChatQueryGate>();
        services.AddScoped<ChatQueryExecutor>();
        services.AddScoped<ChatService>();
        services.AddSingleton<IChatSqlGenerator>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<ChatOptions>>().Value;
            return options.Provider switch
            {
                var name when string.Equals(name, ChatOptions.TemplateProvider, StringComparison.OrdinalIgnoreCase) =>
                    new TemplateChatSqlGenerator(),
                var name when string.Equals(name, ChatOptions.NoneProvider, StringComparison.OrdinalIgnoreCase) =>
                    new DisabledChatSqlGenerator("Trợ lý hỏi dữ liệu đang tắt (Chatbot:Provider = None)."),
                // Provider LLM thật đăng ký tại đây khi cài đặt (đọc API key từ biến môi trường).
                var name => new DisabledChatSqlGenerator(
                    $"Provider '{name}' chưa được cài đặt trong bản này — chưa nạp API LLM. Dùng Chatbot:Provider = Template.")
            };
        });
        services.AddScoped<NotificationService>();
        services.AddScoped<ExcelImportService>();
        services.AddScoped<ItemExcelImportService>();
        services.AddScoped<ReceiptExcelImportService>();
        services.AddScoped<InventoryCostingService>();
        services.AddScoped<ApprovalLimitPolicy>();
        services.AddScoped<PurchaseReceiptPolicy>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<StocktakeFreezePolicy>();
        services.AddScoped<StocktakeService>();

        // Hóa đơn điện tử 4.2 (D056): options là một thể hiện singleton (test bật/tắt Mock khi chạy);
        // nhà cung cấp giả lập giữ trạng thái trong bộ nhớ nên cũng singleton.
        services.AddSingleton(configuration.GetSection(EInvoiceOptions.SectionName).Get<EInvoiceOptions>() ?? new EInvoiceOptions());
        services.AddSingleton<MockEInvoiceProvider>();
        services.AddScoped<EInvoiceService>();
        services.AddScoped<InvoiceCorrectionService>();
        services.AddScoped<InventoryQueryService>();
        services.AddScoped<LotService>();
        services.AddScoped<CompanyProfileService>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<DocumentTemplateService>();
        services.AddScoped<DocumentPrintService>();
        services.AddScoped<AttachmentService>();
        services.AddScoped<ArchiveService>();
        services.AddScoped<SalesService>();

        services.Configure<AttachmentStorageOptions>(configuration.GetSection(AttachmentStorageOptions.SectionName));

        return services;
    }
}
