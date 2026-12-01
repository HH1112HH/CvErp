using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CvErp.Web.Helpers;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class BarcodeTests : IntegrationTestBase
{
    public BarcodeTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Theory]
    [InlineData(" cot-vn ", "CVERP:ITEM:COT-VN")]
    [InlineData("COT-VN", "CVERP:ITEM:COT-VN")]
    public void BuildPayload_NormalizesItemCode(string input, string expected)
    {
        Assert.Equal(expected, ItemQr.BuildPayload(input));
    }

    [Theory]
    [InlineData(" CVERP:ITEM:cot-vn\r\n", "cot-vn")]
    [InlineData("COT-VN", "COT-VN")]
    [InlineData("  ", "")]
    public void NormalizeScannedCode_AcceptsQrPayloadAndPlainCode(string input, string expected)
    {
        Assert.Equal(expected, ItemQr.NormalizeScannedCode(input));
    }

    [Fact]
    public async Task ResolveBarcode_ReturnsItemAndTotalAcrossWarehouses()
    {
        var item = await CreateItemAsync();
        var firstWarehouse = await CreateWarehouseAsync();
        var secondWarehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, firstWarehouse.Id, 60m);
        await AddOpeningStockAsync(item.Id, secondWarehouse.Id, 40m);

        var client = await CreateLoggedInClientAsync("kho", "Kho@123");
        var code = Uri.EscapeDataString(ItemQr.BuildPayload(item.Code));
        var response = await client.GetAsync($"/Stock/ResolveBarcode?code={code}");
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(root.GetProperty("found").GetBoolean());
        Assert.Equal(item.Id, root.GetProperty("itemId").GetInt32());
        Assert.Equal(item.Code, root.GetProperty("code").GetString());
        Assert.Equal(100m, root.GetProperty("totalQuantity").GetDecimal());

        var warehouses = root.GetProperty("warehouses");
        Assert.Equal(2, warehouses.GetArrayLength());
        Assert.Equal(100m, warehouses.EnumerateArray().Sum(x => x.GetProperty("quantity").GetDecimal()));
    }

    [Fact]
    public async Task ResolveBarcode_UnknownCode_ReturnsNotFound()
    {
        var client = await CreateLoggedInClientAsync("kho", "Kho@123");
        var response = await client.GetAsync($"/Stock/ResolveBarcode?code={Unique("UNKNOWN")}");
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.GetProperty("found").GetBoolean());
    }

    [Fact]
    public async Task LabelsPage_RendersQrCopies_AndRequiresLogin()
    {
        var item = await CreateItemAsync();
        var client = await CreateLoggedInClientAsync("admin", "Admin@123");

        var response = await client.GetAsync($"/Items/Labels?ids={item.Id}&copies=2");
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(2, Regex.Matches(html, $"data-label-item=\"{item.Id}\"").Count);
        Assert.Contains(item.Code, html);
        Assert.Contains("<svg", html, StringComparison.OrdinalIgnoreCase);

        var anonymous = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var redirect = await anonymous.GetAsync($"/Items/Labels?ids={item.Id}");
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Contains("/Account/Login", redirect.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task DocumentForms_HaveBarcodeScanBar()
    {
        var client = await CreateLoggedInClientAsync("admin", "Admin@123");

        foreach (var url in new[] { "/StockDocuments/Create?type=Receipt", "/MaterialIssues/Create" })
        {
            var response = await client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync();

            Assert.Contains("data-scan-bar", html);
            Assert.Contains("data-scan-url", html);
            Assert.Contains("ResolveBarcode", html);
            Assert.Contains("barcodeScanModal", html);
        }
    }
}
