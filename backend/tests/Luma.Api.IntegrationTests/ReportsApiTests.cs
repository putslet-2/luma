using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class ReportsApiTests(LumaApiFactory api)
{
    // The test clock's today is Wednesday 2026-11-11; its week starts on Monday 2026-11-09.
    private DateOnly Today => api.Clock.Today;
    private DateOnly Monday => Today.AddDays(-(((int)Today.DayOfWeek + 6) % 7));

    private async Task<HttpClient> UserWithProfileAsync()
    {
        var c = await api.NewUserAsync();
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(Today), Json)).EnsureSuccessStatusCode();
        return c;
    }

    private static async Task<Guid> BananaAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/foods/search?q=banana", Json)).EnumerateArray().First().GetProperty("id").GetGuid();

    private static async Task LogAsync(HttpClient c, DateOnly date, Guid food, int grams = 100) =>
        (await c.PostAsJsonAsync("/api/meals", new { date, mealType = "Lunch", items = new[] { new { foodId = food, grams } } }, Json)).EnsureSuccessStatusCode();

    private static Task<HttpResponseMessage> Habits(HttpClient c, DateOnly date, object body) => c.PutAsJsonAsync($"/api/habits/{date:yyyy-MM-dd}", body, Json);

    private static Task<HttpResponseMessage> Measure(HttpClient c, DateOnly date, object body) => c.PutAsJsonAsync($"/api/body-measurements/{date:yyyy-MM-dd}", body, Json);

    private static async Task<JsonElement> Get(HttpClient c, string url) => await c.GetFromJsonAsync<JsonElement>(url, Json);

    // ------------------------------------------------------------ habits

    [Fact]
    public async Task Habits_AreSavedPerDay_NullMeansNotRecorded_AndAllNullRemovesTheDay()
    {
        var c = await api.NewUserAsync();
        var res = await Habits(c, Today, new { waterMl = 1500, sleepMinutes = 420, steps = (int?)null });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var day = await Get(c, $"/api/habits/{Today:yyyy-MM-dd}");
        Assert.Equal(1500, day.GetProperty("waterMl").GetInt32());
        Assert.Equal(JsonValueKind.Null, day.GetProperty("steps").ValueKind);

        await Habits(c, Today, new { waterMl = 2000, sleepMinutes = 420, steps = 6000 }); // replaces, never duplicates
        Assert.Single((await Get(c, "/api/habits")).EnumerateArray());
        Assert.Equal(6000, (await Get(c, $"/api/habits/{Today:yyyy-MM-dd}")).GetProperty("steps").GetInt32());

        await Habits(c, Today, new { waterMl = (int?)null, sleepMinutes = (int?)null, steps = (int?)null });
        Assert.Empty((await Get(c, "/api/habits")).EnumerateArray());
        var empty = await Get(c, $"/api/habits/{Today:yyyy-MM-dd}");
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("waterMl").ValueKind);
    }

    [Theory]
    [InlineData(-1, 400, 5000)]
    [InlineData(20000, 400, 5000)]
    [InlineData(1500, 1500, 5000)]
    [InlineData(1500, 400, 200000)]
    public async Task Habits_OutOfRange_AreRejected(int water, int sleep, int steps)
    {
        var c = await api.NewUserAsync();
        var res = await Habits(c, Today, new { waterMl = water, sleepMinutes = sleep, steps });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("habit_out_of_range", await res.Content.ReadAsStringAsync());
        Assert.Empty((await Get(c, "/api/habits")).EnumerateArray());
    }

    [Fact]
    public async Task Habits_AndMeasurements_CantBeForFarFutureDates()
    {
        var c = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await Habits(c, Today.AddDays(1), new { waterMl = 500 })).StatusCode); // time zones: tomorrow in UTC is fine
        Assert.Equal(HttpStatusCode.BadRequest, (await Habits(c, Today.AddDays(3), new { waterMl = 500 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Measure(c, Today.AddDays(3), new { unit = "Metric", waist = 90 })).StatusCode);
    }

    [Fact]
    public async Task HomeShowsTodaysHabits()
    {
        var c = await UserWithProfileAsync();
        await Habits(c, Today, new { waterMl = 1200, steps = 4000 });
        var habits = (await Get(c, $"/api/dashboard?date={Today:yyyy-MM-dd}")).GetProperty("home").GetProperty("habitsToday");
        Assert.Equal(1200, habits.GetProperty("waterMl").GetInt32());
        Assert.Equal(JsonValueKind.Null, habits.GetProperty("sleepMinutes").ValueKind);
    }

    // ------------------------------------------------------------ measurements

    [Fact]
    public async Task Measurements_AreStoredInCm_InchesAreConverted_AndADayCanBeReplacedOrDeleted()
    {
        var c = await api.NewUserAsync();
        var res = await Measure(c, Today, new { unit = "Imperial", waist = 35.5, hips = 40 });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var m = (await Get(c, "/api/body-measurements")).EnumerateArray().Single();
        Assert.Equal(90.2, m.GetProperty("waistCm").GetDouble());
        Assert.Equal(101.6, m.GetProperty("hipsCm").GetDouble());

        await Measure(c, Today, new { unit = "Metric", waist = 89 });
        m = (await Get(c, "/api/body-measurements")).EnumerateArray().Single();
        Assert.Equal(89, m.GetProperty("waistCm").GetDouble());
        Assert.Equal(JsonValueKind.Null, m.GetProperty("hipsCm").ValueKind); // the day is replaced as a whole

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/body-measurements/{Today:yyyy-MM-dd}")).StatusCode);
        Assert.Empty((await Get(c, "/api/body-measurements")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/api/body-measurements/{Today:yyyy-MM-dd}")).StatusCode);
    }

    [Fact]
    public async Task Measurements_EmptyOrImplausible_AreRejected_SayingWhichPart()
    {
        var c = await api.NewUserAsync();
        var empty = await Measure(c, Today, new { unit = "Metric" });
        Assert.Contains("measurement_empty", await empty.Content.ReadAsStringAsync());
        var typo = await Measure(c, Today, new { unit = "Metric", waist = 800, neck = 38 });
        Assert.Equal(HttpStatusCode.BadRequest, typo.StatusCode);
        var body = await typo.Content.ReadAsStringAsync();
        Assert.Contains("measurement_out_of_range", body);
        Assert.Contains("waist", body);
        Assert.DoesNotContain("neck", body);
    }

    // ------------------------------------------------------------ weekly report

    [Fact]
    public async Task WeeklyReport_EmptyWeek_ShowsMissingDataAsMissing()
    {
        var c = await UserWithProfileAsync();
        var w = await Get(c, "/api/reports/weekly");
        var r = w.GetProperty("report");
        Assert.Equal(Monday, DateOnly.Parse(r.GetProperty("from").GetString()!));
        Assert.True(r.GetProperty("isPartial").GetBoolean());
        Assert.Equal(3, r.GetProperty("daysElapsed").GetInt32()); // Monday to Wednesday
        Assert.Equal(JsonValueKind.Null, r.GetProperty("food").GetProperty("averageCalories").ValueKind);
        Assert.Equal(JsonValueKind.Null, r.GetProperty("weight").GetProperty("changeKg").ValueKind);
        Assert.Equal(7, w.GetProperty("days").GetArrayLength());
        var codes = r.GetProperty("highlights").EnumerateArray().Select(h => h.GetProperty("code").GetString()).ToList();
        Assert.Contains("report_no_food_logged", codes);
        Assert.Equal(JsonValueKind.Null, w.GetProperty("nextWeekStart").ValueKind); // this week: nothing after it
    }

    [Fact]
    public async Task WeeklyReport_UsesTheRealEntries_AndRendersInTheRequestLanguage()
    {
        var c = await UserWithProfileAsync();
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR");
        var banana = await BananaAsync(c);
        await LogAsync(c, Monday, banana, 200);
        await LogAsync(c, Monday.AddDays(1), banana, 100);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = Monday, weight = 80.0, unit = "Metric" }, Json);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = Monday.AddDays(2), weight = 79.6, unit = "Metric" }, Json);
        await c.PostAsJsonAsync("/api/activity-entries", new { date = Monday, activityType = "walk", minutes = 30 }, Json);
        await Habits(c, Monday, new { waterMl = 1800 });

        var w = await Get(c, $"/api/reports/weekly?weekStart={Monday.AddDays(2):yyyy-MM-dd}"); // any day in the week works
        var r = w.GetProperty("report");
        var food = r.GetProperty("food");
        Assert.Equal(2, food.GetProperty("daysLogged").GetInt32());
        var day0 = w.GetProperty("days")[0].GetProperty("calories").GetInt32();
        var day1 = w.GetProperty("days")[1].GetProperty("calories").GetInt32();
        Assert.Equal(Math.Round((day0 + day1) / 2.0, MidpointRounding.AwayFromZero), food.GetProperty("averageCalories").GetInt32(), 1);
        Assert.True(day0 > day1);
        Assert.Equal(-0.4, r.GetProperty("weight").GetProperty("changeKg").GetDouble());
        Assert.Equal(30, r.GetProperty("activity").GetProperty("totalMinutes").GetInt32());
        Assert.Equal(1800, r.GetProperty("habits").GetProperty("averageWaterMl").GetInt32());
        Assert.Contains(r.GetProperty("highlights").EnumerateArray(), h => h.GetProperty("text").GetString() == "Você registrou refeições em 2 de 3 dias.");
    }

    [Fact]
    public async Task WeeklyReport_MacroDetailIsPremium_CaloriesProteinAndFibreAreFree()
    {
        var c = await UserWithProfileAsync();
        await LogAsync(c, Monday, await BananaAsync(c));

        var free = await Get(c, "/api/reports/weekly");
        Assert.True(free.GetProperty("macroDetailLocked").GetBoolean());
        var food = free.GetProperty("report").GetProperty("food");
        Assert.NotEqual(JsonValueKind.Null, food.GetProperty("averageProteinGrams").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, food.GetProperty("averageFibreGrams").ValueKind);
        Assert.Equal(JsonValueKind.Null, food.GetProperty("averageCarbohydrateGrams").ValueKind);
        Assert.Equal(JsonValueKind.Null, food.GetProperty("energySplit").ValueKind);
        Assert.Equal(JsonValueKind.Null, free.GetProperty("days")[0].GetProperty("carbohydrateGrams").ValueKind);

        await api.MakePremiumAsync(c);
        var premium = await Get(c, "/api/reports/weekly");
        Assert.False(premium.GetProperty("macroDetailLocked").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, premium.GetProperty("report").GetProperty("food").GetProperty("energySplit").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, premium.GetProperty("days")[0].GetProperty("carbohydrateGrams").ValueKind);
    }

    [Fact]
    public async Task WeeklyReport_FutureWeek_IsRejected_AndPreviousWeekLinkStopsAtTheFirstEntry()
    {
        var c = await UserWithProfileAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/api/reports/weekly?weekStart={Monday.AddDays(7):yyyy-MM-dd}")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Get(c, "/api/reports/weekly")).GetProperty("previousWeekStart").ValueKind); // no data at all

        await c.PostAsJsonAsync("/api/weight-entries", new { date = Monday.AddDays(-10), weight = 81.0, unit = "Metric" }, Json);
        var w = await Get(c, "/api/reports/weekly");
        Assert.Equal(Monday.AddDays(-7), DateOnly.Parse(w.GetProperty("previousWeekStart").GetString()!));
        var last = await Get(c, $"/api/reports/weekly?weekStart={Monday.AddDays(-7):yyyy-MM-dd}");
        Assert.Equal(Monday, DateOnly.Parse(last.GetProperty("nextWeekStart").GetString()!));
    }

    [Fact]
    public async Task Reports_DontCompareWithCaloriesForPeopleWithoutAnAutomatedTarget()
    {
        var c = await api.NewUserAsync();
        (await c.PutAsJsonAsync("/api/profile", Profiles.Metric(Today, ["EatingDisorderHistory"]), Json)).EnsureSuccessStatusCode();
        await LogAsync(c, Monday, await BananaAsync(c));
        var food = (await Get(c, "/api/reports/weekly")).GetProperty("report").GetProperty("food");
        Assert.Equal(JsonValueKind.Null, food.GetProperty("targetCalories").ValueKind);
        Assert.Equal(JsonValueKind.Null, food.GetProperty("daysWithinRange").ValueKind);
    }

    // ------------------------------------------------------------ monthly report, trends, comparisons

    [Fact]
    public async Task MonthlyReport_ThisAndLastMonthAreFree_OlderMonthsArePremium()
    {
        var c = await UserWithProfileAsync();
        var m = await Get(c, "/api/reports/monthly");
        Assert.Equal("2026-11", m.GetProperty("month").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/reports/monthly?month=2026-10")).StatusCode);
        var old = await c.GetAsync("/api/reports/monthly?month=2026-09");
        Assert.Equal(HttpStatusCode.Forbidden, old.StatusCode);
        Assert.Contains("premium_required", await old.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/reports/monthly?month=2026-12")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/reports/monthly?month=nov")).StatusCode);

        await api.MakePremiumAsync(c);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/reports/monthly?month=2026-09")).StatusCode);
    }

    [Fact]
    public async Task MonthlyReport_ComparesWithLastMonth_OnlyWhenLastMonthHasData()
    {
        var c = await UserWithProfileAsync();
        await c.PostAsJsonAsync("/api/weight-entries", new { date = new DateOnly(2026, 11, 2), weight = 80.0, unit = "Metric" }, Json);
        var m = await Get(c, "/api/reports/monthly?month=2026-11");
        Assert.Equal(JsonValueKind.Null, m.GetProperty("comparison").ValueKind);
        Assert.Equal(JsonValueKind.Null, m.GetProperty("previous").ValueKind);
        Assert.Equal(3, m.GetProperty("weeks").GetArrayLength()); // Nov 1 (a Sunday), Nov 2-8, Nov 9-11

        await c.PostAsJsonAsync("/api/weight-entries", new { date = new DateOnly(2026, 10, 10), weight = 81.0, unit = "Metric" }, Json);
        m = await Get(c, "/api/reports/monthly?month=2026-11");
        Assert.Equal(-1.0, m.GetProperty("comparison").GetProperty("averageKgChange").GetDouble());
        Assert.Equal(81.0, m.GetProperty("previous").GetProperty("weight").GetProperty("averageKg").GetDouble());
    }

    [Fact]
    public async Task Trends_30And90DaysAreFree_LongerArePremium()
    {
        var c = await UserWithProfileAsync();
        foreach (var (days, kg) in new[] { (21, 82.0), (14, 81.6), (7, 81.1), (0, 80.7) })
            await c.PostAsJsonAsync("/api/weight-entries", new { date = Today.AddDays(-days), weight = kg, unit = "Metric" }, Json);
        await Measure(c, Today.AddDays(-14), new { unit = "Metric", waist = 92 });
        await Measure(c, Today, new { unit = "Metric", waist = 90.5 });

        var t = await Get(c, "/api/reports/trends?days=30");
        Assert.Equal(4, t.GetProperty("dailyWeights").GetArrayLength());
        Assert.True(t.GetProperty("trendKgPerWeek").GetDouble() < 0);
        Assert.Equal(2, t.GetProperty("measurements").GetProperty("waist").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/reports/trends?days=90")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/reports/trends?days=365")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/reports/trends?days=45")).StatusCode);

        await api.MakePremiumAsync(c);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/reports/trends?days=365")).StatusCode);
    }

    [Fact]
    public async Task MonthComparison_IsPremium_AndHasOneRowPerMonth()
    {
        var c = await UserWithProfileAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/reports/compare?months=3")).StatusCode);
        await api.MakePremiumAsync(c);
        await c.PostAsJsonAsync("/api/weight-entries", new { date = new DateOnly(2026, 9, 15), weight = 82.0, unit = "Metric" }, Json);
        var rows = (await Get(c, "/api/reports/compare?months=6")).GetProperty("rows");
        Assert.Equal(6, rows.GetArrayLength());
        Assert.Equal(11, rows[5].GetProperty("month").GetInt32());
        Assert.Equal(82.0, rows[3].GetProperty("averageKg").GetDouble());
        Assert.Equal(JsonValueKind.Null, rows[4].GetProperty("averageKg").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/reports/compare?months=5")).StatusCode);
    }

    [Fact]
    public async Task MonthlyPdf_IsPremium_AndIsARealPdfInTheReadersLanguage()
    {
        var c = await UserWithProfileAsync();
        await c.PostAsJsonAsync("/api/weight-entries", new { date = Today, weight = 80.0, unit = "Metric" }, Json);
        var free = await c.GetAsync("/api/reports/monthly/pdf");
        Assert.Equal(HttpStatusCode.Forbidden, free.StatusCode);
        Assert.False((await Get(c, "/api/reports/monthly")).GetProperty("pdfAvailable").GetBoolean());

        await api.MakePremiumAsync(c);
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR");
        var res = await c.GetAsync("/api/reports/monthly/pdf?month=2026-11");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/pdf", res.Content.Headers.ContentType!.MediaType);
        Assert.Equal("luma-report-2026-11.pdf", res.Content.Headers.ContentDisposition!.FileNameStar ?? res.Content.Headers.ContentDisposition.FileName);
        var bytes = await res.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 2000);
        Assert.True((await Get(c, "/api/reports/monthly")).GetProperty("pdfAvailable").GetBoolean());
    }

    // ------------------------------------------------------------ privacy and access

    [Fact]
    public async Task Reports_HabitsAndMeasurements_NeedHealthConsent()
    {
        var c = await api.NewUserAsync(healthConsent: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/reports/weekly")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Habits(c, Today, new { waterMl = 500 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/body-measurements")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/reports/monthly")).StatusCode);
    }

    [Fact]
    public async Task EachPerson_SeesOnlyTheirOwnHabitsMeasurementsAndReports()
    {
        var a = await UserWithProfileAsync();
        await Habits(a, Today, new { waterMl = 2500 });
        await Measure(a, Today, new { unit = "Metric", waist = 88 });
        await a.PostAsJsonAsync("/api/weight-entries", new { date = Today, weight = 70.0, unit = "Metric" }, Json);

        var b = await UserWithProfileAsync();
        Assert.Empty((await Get(b, "/api/habits")).EnumerateArray());
        Assert.Empty((await Get(b, "/api/body-measurements")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/api/body-measurements/{Today:yyyy-MM-dd}")).StatusCode);
        var r = (await Get(b, "/api/reports/weekly")).GetProperty("report");
        Assert.Equal(0, r.GetProperty("weight").GetProperty("weighInDays").GetInt32());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("habits").GetProperty("averageWaterMl").ValueKind);
        Assert.Single((await Get(a, "/api/body-measurements")).EnumerateArray()); // a's data untouched
    }

    [Fact]
    public async Task HabitsAndMeasurements_AreExported_AndDeletedWithTheAccount()
    {
        var c = await api.NewUserAsync();
        await Habits(c, Today, new { sleepMinutes = 450 });
        await Measure(c, Today, new { unit = "Metric", waist = 91 });
        var export = await Get(c, "/api/me/export");
        Assert.Equal(450, export.GetProperty("habitEntries")[0].GetProperty("sleepMinutes").GetInt32());
        Assert.Equal(91, export.GetProperty("bodyMeasurements")[0].GetProperty("waistCm").GetDouble());

        var userId = Guid.Parse(export.GetProperty("account").GetProperty("id").GetString()!);
        Assert.True((await DeleteAccountAsync(c)).IsSuccessStatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.HabitEntries.AnyAsync(h => h.UserId == userId));
        Assert.False(await db.BodyMeasurements.AnyAsync(m => m.UserId == userId));
    }
}
