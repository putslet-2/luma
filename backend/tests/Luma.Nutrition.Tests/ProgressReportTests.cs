using Luma.Nutrition.Reports;

namespace Luma.Nutrition.Tests;

public class ProgressReportTests
{
    private static readonly DateOnly Monday = new(2026, 11, 9);
    private static readonly DateOnly Sunday = Monday.AddDays(6);

    private static FoodDay Food(int day, double kcal, double protein = 80, double carbs = 200, double fat = 60, double fibre = 20) =>
        new(Monday.AddDays(day), 3, kcal, protein, carbs, fat, fibre);

    private static ReportTarget Target => new(2000, 1900, 2100, 100, 25);

    private static IEnumerable<string> Codes(PeriodReport r) => r.Highlights.Select(h => h.Text.Code);

    [Fact]
    public void WeekStart_IsMonday()
    {
        Assert.Equal(Monday, ProgressReportCalculator.WeekStart(Monday));
        Assert.Equal(Monday, ProgressReportCalculator.WeekStart(Sunday));
        Assert.Equal(Monday, ProgressReportCalculator.WeekStart(Monday.AddDays(3)));
        Assert.Equal(Monday.AddDays(7), ProgressReportCalculator.WeekStart(Sunday.AddDays(1)));
    }

    [Fact]
    public void MonthRange_CoversTheWholeMonth_IncludingLeapFebruary()
    {
        Assert.Equal((new DateOnly(2028, 2, 1), new DateOnly(2028, 2, 29)), ProgressReportCalculator.MonthRange(2028, 2));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), ProgressReportCalculator.MonthRange(2026, 12));
    }

    [Fact]
    public void EmptyPeriod_ReportsNothingAsMissing_NotAsZero()
    {
        var r = ProgressReportCalculator.Period(new ReportData { Target = Target }, Monday, Sunday, Sunday);
        Assert.Equal(7, r.DaysElapsed);
        Assert.Equal(0, r.Food.DaysLogged);
        Assert.Null(r.Food.AverageCalories);
        Assert.Null(r.Food.AverageProteinGrams);
        Assert.Equal(0, r.Food.DaysWithinRange);
        Assert.Null(r.Weight.AverageKg);
        Assert.Null(r.Weight.ChangeKg);
        Assert.Null(r.Habits.AverageWaterMl);
        Assert.Null(r.Measurements.End);
        Assert.Contains("report_no_food_logged", Codes(r));
        Assert.Contains("report_no_weigh_ins", Codes(r));
        Assert.Contains("report_activity_none", Codes(r));
    }

    [Fact]
    public void Food_AveragesOnlyLoggedDays_AndCountsDaysInTheFlexibleRange()
    {
        var data = new ReportData
        {
            Target = Target,
            Food = [Food(0, 2000), Food(1, 1800), Food(2, 2200), Food(3, 2050), new FoodDay(Monday.AddDays(4), 0, 0, 0, 0, 0, 0)],
        };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(4, r.Food.DaysLogged); // the empty day doesn't count
        Assert.Equal(2013, r.Food.AverageCalories);
        Assert.Equal(2, r.Food.DaysWithinRange); // 2000 and 2050
        Assert.Contains("report_days_logged", Codes(r));
        Assert.Equal("4", r.Highlights.First(h => h.Text.Code == "report_days_logged").Text.Parameters["logged"]);
    }

    [Fact]
    public void Food_SeveralRowsForOneDay_AreAddedTogether()
    {
        var data = new ReportData { Food = [Food(0, 600), Food(0, 900)] };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(1, r.Food.DaysLogged);
        Assert.Equal(1500, r.Food.AverageCalories);
    }

    [Fact]
    public void NoAutomatedTarget_NeverComparesWithCalorieNumbers()
    {
        var r = ProgressReportCalculator.Period(new ReportData { Food = [Food(0, 2000), Food(1, 2000), Food(2, 2000)] }, Monday, Sunday, Sunday);
        Assert.Null(r.Food.DaysWithinRange);
        Assert.Null(r.Food.TargetCalories);
        Assert.DoesNotContain("report_days_in_range", Codes(r));
        Assert.DoesNotContain("report_protein_tip", Codes(r));
    }

    [Fact]
    public void EnergySplit_AddsUpTo100()
    {
        // 100 g protein = 400 kcal, 250 g carbs = 1000 kcal, 60 g fat = 540 kcal
        var r = ProgressReportCalculator.Period(new ReportData { Food = [Food(0, 1940, 100, 250, 60)] }, Monday, Sunday, Sunday);
        Assert.Equal(new MacroSplit(21, 51, 28), r.Food.EnergySplit);
    }

    [Theory]
    [InlineData(95, "report_protein_near_target", null)]
    [InlineData(60, "report_protein_tip", "nutrients-protein")]
    public void Protein_IsPraisedNearTheTarget_OrGetsAGentleTipWithALesson(double protein, string code, string? lesson)
    {
        var data = new ReportData { Target = Target, Food = [Food(0, 2000, protein), Food(1, 2000, protein), Food(2, 2000, protein)] };
        var h = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday).Highlights.Single(x => x.Text.Code.StartsWith("report_protein"));
        Assert.Equal(code, h.Text.Code);
        Assert.Equal(lesson, h.LessonId);
    }

    [Fact]
    public void ProteinTip_NeedsAtLeastThreeLoggedDays()
    {
        var data = new ReportData { Target = Target, Food = [Food(0, 2000, 40), Food(1, 2000, 40)] };
        Assert.DoesNotContain("report_protein_tip", Codes(ProgressReportCalculator.Period(data, Monday, Sunday, Sunday)));
    }

    [Fact]
    public void Weight_OneWeighIn_NeverShowsAChange()
    {
        var r = ProgressReportCalculator.Period(new ReportData { Weights = [new(Monday.AddDays(2), 80.4)] }, Monday, Sunday, Sunday);
        Assert.Equal(1, r.Weight.WeighInDays);
        Assert.Null(r.Weight.ChangeKg);
        Assert.Equal(80.4, r.Weight.AverageKg);
        var h = r.Highlights.Single(x => x.Text.Code == "report_one_weigh_in");
        Assert.Equal("progress-fluctuation", h.LessonId);
    }

    [Fact]
    public void Weight_SameDayWeighInsAreAveraged_AndChangeIsLastMinusFirstDay()
    {
        var data = new ReportData
        {
            Weights = [new(Monday, 81.0), new(Monday, 81.4), new(Monday.AddDays(4), 80.6), new(Monday.AddDays(-3), 82.0)],
        };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(2, r.Weight.WeighInDays);
        Assert.Equal(81.2, r.Weight.FirstKg);
        Assert.Equal(-0.6, r.Weight.ChangeKg);
        Assert.Equal(82.0, r.Weight.PreviousAverageKg); // the week before
        Assert.Equal(2, r.Weight.Points.Count);
        Assert.Contains("report_weight_is_a_trend", Codes(r));
    }

    [Fact]
    public void FutureDays_InTheCurrentWeek_AreNotCounted()
    {
        var wednesday = Monday.AddDays(2);
        var data = new ReportData { Food = [Food(0, 2000), Food(5, 2000)], Weights = [new(Monday.AddDays(5), 79)] };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, wednesday);
        Assert.True(r.IsPartial);
        Assert.Equal(3, r.DaysElapsed);
        Assert.Equal(1, r.Food.DaysLogged);
        Assert.Equal(0, r.Weight.WeighInDays);
    }

    [Fact]
    public void Habits_AverageEachHabitOverTheDaysItWasRecorded()
    {
        var data = new ReportData
        {
            Habits = [new(Monday, 2000, 420, null), new(Monday.AddDays(1), 1500, null, 8000), new(Monday.AddDays(2), null, null, null)],
        };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(2, r.Habits.DaysRecorded);
        Assert.Equal(1750, r.Habits.AverageWaterMl);
        Assert.Equal(2, r.Habits.WaterDays);
        Assert.Equal(420, r.Habits.AverageSleepMinutes);
        Assert.Equal(1, r.Habits.SleepDays);
        Assert.Equal(8000, r.Habits.AverageSteps);
    }

    [Fact]
    public void SleepTip_AppearsAfterThreeShortNights_WithTheSleepLesson()
    {
        var data = new ReportData { Habits = [new(Monday, null, 360, null), new(Monday.AddDays(1), null, 380, null), new(Monday.AddDays(2), null, 400, null)] };
        var h = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday).Highlights.Single(x => x.Text.Code == "report_sleep_tip");
        Assert.Equal("habits-sleep", h.LessonId);
    }

    [Fact]
    public void Measurements_ChangeIsAgainstTheLatestEarlierValueOfTheSamePart()
    {
        var data = new ReportData
        {
            Measurements =
            [
                new(Monday.AddDays(-20), 92, 104, null, null, null, null),
                new(Monday.AddDays(-5), null, 103, null, null, null, null),
                new(Monday.AddDays(3), 90.5, 102, null, null, null, 31),
            ],
        };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(-1.5, r.Measurements.ChangeCm["waist"]); // vs 92 (20 days ago): no waist 5 days ago
        Assert.Equal(-1.0, r.Measurements.ChangeCm["hips"]); // vs 103 (5 days ago)
        Assert.False(r.Measurements.ChangeCm.ContainsKey("arm")); // first arm measurement: no change yet
        Assert.Equal(Monday.AddDays(3), r.Measurements.End!.Date);
        Assert.Equal(Monday.AddDays(-5), r.Measurements.Start!.Date);
        Assert.Contains("report_waist_down", Codes(r));
    }

    [Fact]
    public void Measurements_OnlyOneEver_HasNoChangeAndNoStart()
    {
        var r = ProgressReportCalculator.Period(new ReportData { Measurements = [new(Monday, 90, null, null, null, null, null)] }, Monday, Sunday, Sunday);
        Assert.Empty(r.Measurements.ChangeCm);
        Assert.Null(r.Measurements.Start);
        Assert.NotNull(r.Measurements.End);
    }

    [Fact]
    public void Activity_AndLessons_AreCounted()
    {
        var data = new ReportData
        {
            Activities = [new(Monday, 30), new(Monday, 15), new(Monday.AddDays(3), 40)],
            LessonsFinished = [Monday, Monday.AddDays(1), Monday.AddDays(-1)],
        };
        var r = ProgressReportCalculator.Period(data, Monday, Sunday, Sunday);
        Assert.Equal(85, r.Activity.TotalMinutes);
        Assert.Equal(2, r.Activity.ActiveDays);
        Assert.Equal(2, r.LessonsFinished);
        Assert.Contains("report_activity", Codes(r));
        Assert.Contains("report_lessons", Codes(r));
    }

    [Fact]
    public void EveryHighlight_HasEnglishAndPortugueseText_AndLinksOnlyToRealLessons()
    {
        var catalog = Learning.AcademyCatalog.LoadEmbedded();
        var data = new ReportData
        {
            Target = Target,
            Food = [Food(0, 2000, 40, fibre: 5), Food(1, 2000, 40, fibre: 5), Food(2, 2000, 40, fibre: 5)],
            Weights = [new(Monday, 80)],
            Habits = [new(Monday, null, 300, null), new(Monday.AddDays(1), null, 300, null), new(Monday.AddDays(2), null, 300, null)],
            Measurements = [new(Monday.AddDays(-9), 95, null, null, null, null, null), new(Monday, 94, null, null, null, null, null)],
            LessonsFinished = [Monday],
            Activities = [new(Monday, 20)],
        };
        var reports = new[]
        {
            ProgressReportCalculator.Period(data, Monday, Sunday, Sunday),
            ProgressReportCalculator.Period(new ReportData(), Monday, Sunday, Sunday),
            ProgressReportCalculator.Period(data with { Weights = [new(Monday, 80), new(Monday.AddDays(1), 79.8)] }, Monday, Sunday, Sunday),
        };
        foreach (var h in reports.SelectMany(r => r.Highlights))
        {
            Assert.True(ExplanationText.HasTemplate(h.Text.Code), h.Text.Code);
            Assert.DoesNotContain("{", ExplanationText.Render(h.Text, "en"));
            Assert.DoesNotContain("{", ExplanationText.Render(h.Text, "pt-BR"));
            if (h.LessonId is not null) Assert.NotNull(catalog.Find(h.LessonId));
        }
    }

    [Fact]
    public void Highlights_NeverUseFailureWords()
    {
        var banned = new[] { "fail", "bad", "missed your", "should have", "falhou", "ruim" };
        foreach (var code in new[]
                 {
                     "report_no_food_logged", "report_days_logged", "report_days_in_range", "report_protein_near_target", "report_protein_tip",
                     "report_fibre_tip", "report_no_weigh_ins", "report_one_weigh_in", "report_weight_is_a_trend", "report_activity",
                     "report_activity_none", "report_sleep_tip", "report_waist_down", "report_lessons",
                 })
        {
            foreach (var lang in new[] { "en", "pt-BR" })
            {
                var text = ExplanationText.Render(new ExplanationItem(code), lang).ToLowerInvariant();
                Assert.All(banned, b => Assert.DoesNotContain(b, text));
            }
        }
    }

    [Fact]
    public void Days_HaveOneRowPerDay_WithNullsForMissingValues()
    {
        var data = new ReportData { Food = [Food(1, 1500)], Weights = [new(Monday.AddDays(1), 80), new(Monday.AddDays(1), 80.4)], Activities = [new(Monday.AddDays(1), 20)] };
        var days = ProgressReportCalculator.Days(data, Monday, Sunday);
        Assert.Equal(7, days.Count);
        Assert.Null(days[0].Calories);
        Assert.Null(days[0].WeightKg);
        Assert.Equal(1500, days[1].Calories);
        Assert.Equal(80.2, days[1].WeightKg);
        Assert.Equal(20, days[1].ActivityMinutes);
    }

    [Fact]
    public void Weeks_InAMonth_AreClippedToTheMonth_AndStopToday()
    {
        var (from, to) = ProgressReportCalculator.MonthRange(2026, 11); // starts on a Sunday
        var weeks = ProgressReportCalculator.Weeks(new ReportData(), from, to, new DateOnly(2026, 11, 11));
        Assert.Equal(new DateOnly(2026, 11, 1), weeks[0].From);
        Assert.Equal(new DateOnly(2026, 11, 1), weeks[0].To);
        Assert.Equal(new DateOnly(2026, 11, 9), weeks[^1].From);
        Assert.Equal(new DateOnly(2026, 11, 11), weeks[^1].To);
        Assert.Equal(3, weeks.Count);
    }

    [Fact]
    public void Trend_NeedsFourWeighInDaysOverTwoWeeks()
    {
        var from = Monday.AddDays(-27);
        var few = new ReportData { Weights = [new(Monday, 80), new(Monday.AddDays(1), 79.9), new(Monday.AddDays(2), 79.8), new(Monday.AddDays(3), 79.7)] };
        Assert.Null(ProgressReportCalculator.Trend(few, from, Sunday).TrendKgPerWeek); // one week only

        var enough = new ReportData { Weights = [new(from, 82), new(from.AddDays(7), 81.5), new(from.AddDays(14), 81), new(from.AddDays(21), 80.5)] };
        var t = ProgressReportCalculator.Trend(enough, from, Sunday);
        Assert.Equal(-0.5, t.TrendKgPerWeek);
        Assert.Equal(4, t.WeeklyAverages.Count);
    }

    [Fact]
    public void Trend_HasMeasurementSeriesOnlyForPartsThatWereMeasured()
    {
        var data = new ReportData { Measurements = [new(Monday, 90, null, null, null, null, null), new(Monday.AddDays(5), 89, 100, null, null, null, null)] };
        var t = ProgressReportCalculator.Trend(data, Monday, Sunday);
        Assert.Equal(2, t.Measurements["waist"].Count);
        Assert.Single(t.Measurements["hips"]);
        Assert.False(t.Measurements.ContainsKey("neck"));
    }

    [Fact]
    public void CompareMonths_ReturnsOneRowPerMonth_OldestFirst()
    {
        var today = new DateOnly(2026, 11, 11);
        var data = new ReportData
        {
            Food = [new(new DateOnly(2026, 9, 3), 2, 1800, 90, 200, 60, 20), new(new DateOnly(2026, 11, 2), 2, 2000, 100, 220, 65, 25)],
            Weights = [new(new DateOnly(2026, 9, 3), 82), new(new DateOnly(2026, 11, 2), 80)],
            Measurements = [new(new DateOnly(2026, 11, 2), 90, null, null, null, null, null)],
        };
        var rows = ProgressReportCalculator.CompareMonths(data, today, 3);
        Assert.Equal([9, 10, 11], rows.Select(r => r.Month));
        Assert.Equal(1800, rows[0].AverageCalories);
        Assert.Null(rows[1].AverageCalories); // nothing logged in October: missing, not zero
        Assert.Equal(80, rows[2].AverageKg);
        Assert.Equal(90, rows[2].WaistCm);
        Assert.Equal(12, ProgressReportCalculator.CompareMonths(data, today, 12).Count);
    }
}
