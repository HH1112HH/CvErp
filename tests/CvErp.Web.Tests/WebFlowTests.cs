using System.Net;
using System.Text.RegularExpressions;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class WebFlowTests : IntegrationTestBase
{
    public WebFlowTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Anonymous_Dashboard_RedirectsToLogin()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/Dashboard");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task WarehouseUser_CanOpenStockDocuments_ButCannotOpenUsers()
    {
        var client = await CreateLoggedInClientAsync("kho", "Kho@123");

        var stockDocuments = await client.GetAsync("/StockDocuments");
        Assert.Equal(HttpStatusCode.OK, stockDocuments.StatusCode);

        var users = await client.GetAsync("/Users");
        Assert.Equal(HttpStatusCode.Redirect, users.StatusCode);
        Assert.Contains("AccessDenied", users.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task CreateProductionOrder_SnapshotsBom_AndLaterBomEditDoesNotChangeIt()
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, 5m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();

        int bomId;
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var bom = new Bom
            {
                Code = Unique("TST-BOM"),
                Name = "BOM snapshot test",
                FinishedGoodItemId = finished.Id,
                Version = "1.0",
                IsActive = true,
                Lines =
                {
                    new BomLine
                    {
                        ComponentItemId = component.Id,
                        QuantityPerUnit = 1.2m,
                        ScrapPercent = 2m
                    }
                }
            };
            db.Boms.Add(bom);
            await db.SaveChangesAsync();
            bomId = bom.Id;
        }

        var client = await CreateLoggedInClientAsync("admin", "Admin@123");

        var createPage = await client.GetAsync("/ProductionOrders/Create");
        createPage.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await createPage.Content.ReadAsStringAsync());

        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FinishedGoodItemId"] = finished.Id.ToString(),
            ["OutputWarehouseId"] = warehouse.Id.ToString(),
            ["PlannedQuantity"] = "10",
            ["StartDate"] = "2026-12-01",
            ["DueDate"] = "2026-12-15",
            ["Note"] = "HTTP snapshot test",
            ["__RequestVerificationToken"] = token
        });

        var response = await client.PostAsync("/ProductionOrders/Create", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var location = response.Headers.Location!.OriginalString;
        var orderId = int.Parse(location.Split('/').Last());

        const decimal expectedQuantity = 12.24m;

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var material = await db.ProductionOrderMaterials.AsNoTracking()
                .SingleAsync(x => x.ProductionOrderId == orderId);
            Assert.Equal(component.Id, material.ItemId);
            Assert.Equal(expectedQuantity, material.StandardQuantity);

            var bomLine = await db.BomLines.SingleAsync(x => x.BomId == bomId);
            bomLine.QuantityPerUnit = 99m;
            await db.SaveChangesAsync();
        }

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var material = await db.ProductionOrderMaterials.AsNoTracking()
                .SingleAsync(x => x.ProductionOrderId == orderId);
            Assert.Equal(expectedQuantity, material.StandardQuantity);
        }
    }

    private async Task<HttpClient> CreateLoggedInClientAsync(string username, string password)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var loginPage = await client.GetAsync("/Account/Login");
        loginPage.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());

        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Password"] = password,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = token
        });

        var response = await client.PostAsync("/Account/Login", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Dashboard", response.Headers.Location!.OriginalString);

        return client;
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = Regex.Match(html, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Không tìm thấy antiforgery token trên trang.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
