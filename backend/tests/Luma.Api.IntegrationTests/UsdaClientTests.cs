using System.Net;
using System.Text;
using Luma.Infrastructure.Foods;
using Luma.Nutrition.FoodLogging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Luma.Api.IntegrationTests;

/// <summary>USDA client mapping, against response shapes captured from the real API (no network).</summary>
public class UsdaClientTests
{
    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static (UsdaFoodDataCentralClient Client, StubHandler Handler) Client(string json)
    {
        var handler = new StubHandler(json);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.nal.usda.gov/fdc/v1/") };
        return (new UsdaFoodDataCentralClient(http, Options.Create(new UsdaOptions { ApiKey = "TEST" }), NullLogger<UsdaFoodDataCentralClient>.Instance), handler);
    }

    [Fact]
    public async Task FnddsPortions_IgnoreNumericModifierCodes()
    {
        var (client, _) = Client("""
            {"dataType":"Survey (FNDDS)","foodPortions":[
              {"gramWeight":118,"amount":null,"modifier":"90000","portionDescription":"Quantity not specified","measureUnit":{"name":"undetermined"}},
              {"gramWeight":158,"amount":null,"modifier":"10043","portionDescription":"1 cup, cooked","measureUnit":{"name":"undetermined"}}]}
            """);
        var portions = await client.GetPortionsAsync("2708408", default);
        Assert.Equal(["1 typical portion", "1 cup, cooked"], portions.Select(p => p.Description));
        Assert.Equal([118.0, 158.0], portions.Select(p => p.AmountInBaseUnit));
    }

    [Fact]
    public async Task SrLegacyPortions_UseAmountAndModifier()
    {
        var (client, _) = Client("""
            {"dataType":"SR Legacy","foodPortions":[
              {"gramWeight":150,"amount":1.0,"modifier":"cup, sliced","portionDescription":null,"measureUnit":{"name":"undetermined"}},
              {"gramWeight":110,"amount":1.0,"modifier":null,"portionDescription":null,"measureUnit":{"name":"RACC"}}]}
            """);
        var portions = await client.GetPortionsAsync("173944", default);
        Assert.Equal(["1 cup, sliced", "1 typical portion"], portions.Select(p => p.Description));
    }

    [Fact]
    public async Task BrandedDrink_IsPerMillilitre_WithServingAndBarcode()
    {
        var (client, handler) = Client("""
            {"foods":[{"fdcId":2098640,"description":"ORANGE JUICE","dataType":"Branded","brandOwner":"Prairie Farms Dairy, Inc.","brandName":"PRAIRIE FARMS",
              "gtinUpc":"072730292413","servingSize":240.0,"servingSizeUnit":"ml","householdServingFullText":"8 OZA",
              "foodNutrients":[{"nutrientNumber":"208","unitName":"KCAL","value":46},{"nutrientNumber":"203","unitName":"G","value":0.83},
                               {"nutrientNumber":"205","unitName":"G","value":10.83},{"nutrientNumber":"204","unitName":"G","value":0}]}]}
            """);
        var food = Assert.Single(await client.SearchAsync("orange juice", 5, default));
        Assert.Equal(BaseUnit.Millilitre, food.BaseUnit);
        Assert.Equal("PRAIRIE FARMS", food.Brand);
        Assert.Equal("072730292413", food.Barcode);
        Assert.Equal(46, food.NutrientsPer100[Luma.Infrastructure.Data.NutrientKind.EnergyKcal]);
        Assert.False(food.NutrientsPer100.ContainsKey(Luma.Infrastructure.Data.NutrientKind.Fibre)); // not reported → not invented
        Assert.Equal(240, Assert.Single(food.Portions).AmountInBaseUnit);
        Assert.Contains("api_key=TEST", handler.LastUri!.Query);
    }

    [Fact]
    public async Task FoodsWithoutEnergy_AreExcluded()
    {
        var (client, _) = Client("""{"foods":[{"fdcId":1,"description":"X","foodNutrients":[{"nutrientNumber":"203","unitName":"G","value":5}]}]}""");
        Assert.Empty(await client.SearchAsync("x", 5, default));
    }
}
