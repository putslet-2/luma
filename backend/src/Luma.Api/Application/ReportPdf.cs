using System.Globalization;
using Luma.Nutrition;
using Luma.Nutrition.Reports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Luma.Api.Application;

/// <summary>
/// The monthly report as a PDF (Premium), in the reader's language and units. It contains the same numbers as the
/// screen; nothing is calculated here.
/// QuestPDF is used under its Community licence (free for organisations under USD 1M annual revenue); check this before launch.
/// </summary>
public static class ReportPdf
{
    private const string Forest = "#2F7D6D";
    private const string Cream = "#FAF7F2";
    private const string Muted = "#5F6B67";

    static ReportPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Monthly(MonthlyReportResponse m, string language, MeasurementSystem units, DateOnly today)
    {
        var pt = ExplanationText.IsPortuguese(language);
        var culture = CultureInfo.GetCultureInfo(pt ? "pt-BR" : "en-GB");
        string T(string en, string ptText) => pt ? ptText : en;
        var r = m.Report;
        var monthName = new DateTime(r.From.Year, r.From.Month, 1).ToString(pt ? "MMMM 'de' yyyy" : "MMMM yyyy", culture);
        monthName = char.ToUpper(monthName[0], culture) + monthName[1..];
        var notRecorded = T("not recorded", "não registrado");

        string N(double? v, string unit, int decimals = 0) => v is { } x ? x.ToString(decimals == 0 ? "N0" : "N" + decimals, culture) + unit : notRecorded;
        string Kg(double? kg) => kg is null ? notRecorded : units == MeasurementSystem.Imperial ? N(kg * 2.20462262, " lb", 1) : N(kg, " kg", 1);
        string Cm(double? cm) => cm is null ? notRecorded : units == MeasurementSystem.Imperial ? N(cm / 2.54, " in", 1) : N(cm, " cm", 1);
        string Signed(double? v, Func<double?, string> format) => v is { } x ? (x > 0 ? "+" : x < 0 ? "−" : "") + format(Math.Abs(x)) : "—";
        string Day(DateOnly d) => d.ToString(pt ? "dd/MM" : "d MMM", culture);

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.PageColor(Cream);
            page.DefaultTextStyle(x => x.FontSize(10).FontColor("#1D1B20"));

            page.Header().Column(h =>
            {
                h.Item().Text("Luma").FontSize(22).Bold().FontColor(Forest);
                h.Item().Text(T($"Monthly report · {monthName}", $"Relatório mensal · {monthName}")).FontSize(14).SemiBold();
                if (r.IsPartial) h.Item().Text(T($"Up to {Day(today)} (the month isn't over yet)", $"Até {Day(today)} (o mês ainda não terminou)")).FontColor(Muted);
            });

            page.Content().PaddingVertical(12).Column(col =>
            {
                col.Spacing(10);

                void Section(string title, Action<ColumnDescriptor> body) => col.Item().PreventPageBreak().Background(Colors.White).Padding(10).Column(s =>
                {
                    s.Spacing(3);
                    s.Item().Text(title).FontSize(12).SemiBold().FontColor(Forest);
                    body(s);
                });

                void Row(ColumnDescriptor s, string label, string value) => s.Item().Row(row =>
                {
                    row.RelativeItem().Text(label).FontColor(Muted);
                    row.AutoItem().Text(value);
                });

                if (r.Highlights.Count > 0)
                    Section(T("This month", "Neste mês"), s => { foreach (var h in r.Highlights) s.Item().Text("• " + h.Text); });

                Section(T("Food", "Alimentação"), s =>
                {
                    var f = r.Food;
                    Row(s, T("Days logged", "Dias com registro"), $"{f.DaysLogged} / {r.DaysElapsed}");
                    Row(s, T("Average energy per logged day", "Energia média por dia registrado"), N(f.AverageCalories, " kcal"));
                    if (f.TargetCalories is { } target) Row(s, T("Daily target", "Meta diária"), N(target, " kcal"));
                    if (f.DaysWithinRange is { } inRange) Row(s, T("Days within your flexible range", "Dias dentro da faixa flexível"), inRange.ToString(culture));
                    Row(s, T("Average protein", "Proteína média"), N(f.AverageProteinGrams, " g"));
                    Row(s, T("Average fibre", "Fibras médias"), N(f.AverageFibreGrams, " g"));
                    Row(s, T("Average carbohydrate", "Carboidrato médio"), N(f.AverageCarbohydrateGrams, " g"));
                    Row(s, T("Average fat", "Gordura média"), N(f.AverageFatGrams, " g"));
                    if (f.EnergySplit is { } split)
                        Row(s, T("Energy from protein · carbohydrate · fat", "Energia de proteína · carboidrato · gordura"),
                            $"{split.ProteinPercent}% · {split.CarbohydratePercent}% · {split.FatPercent}%");
                });

                Section(T("Weight", "Peso"), s =>
                {
                    var w = r.Weight;
                    Row(s, T("Weigh-in days", "Dias com pesagem"), w.WeighInDays.ToString(culture));
                    Row(s, T("Average", "Média"), Kg(w.AverageKg));
                    Row(s, T("Change in the month", "Mudança no mês"), w.ChangeKg is null ? T("needs two weigh-ins", "precisa de duas pesagens") : Signed(w.ChangeKg, Kg));
                    if (m.Comparison?.AverageKgChange is { } d) Row(s, T("Average vs last month", "Média vs. mês anterior"), Signed(d, Kg));
                    s.Item().PaddingTop(4).Text(T("Weight goes up and down day to day, mostly with water. The trend over weeks is what counts.",
                        "O peso sobe e desce no dia a dia, principalmente por causa de água. O que conta é a tendência ao longo das semanas.")).FontSize(9).FontColor(Muted);
                });

                Section(T("Week by week", "Semana a semana"), s => s.Item().Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                    });
                    foreach (var head in new[] { T("Week", "Semana"), T("Days logged", "Dias c/ registro"), T("Avg energy", "Energia média"), T("Avg weight", "Peso médio"), T("Activity", "Atividade") })
                        t.Cell().PaddingBottom(4).Text(head).SemiBold();
                    foreach (var wk in m.Weeks)
                    {
                        t.Cell().Text($"{Day(wk.From)}–{Day(wk.To)}");
                        t.Cell().Text(wk.DaysLogged.ToString(culture));
                        t.Cell().Text(N(wk.AverageCalories, " kcal"));
                        t.Cell().Text(Kg(wk.AverageKg));
                        t.Cell().Text(N(wk.ActivityMinutes, " min"));
                    }
                }));

                Section(T("Activity and habits", "Atividade e hábitos"), s =>
                {
                    Row(s, T("Activity", "Atividade"), $"{N(r.Activity.TotalMinutes, " min")} · {r.Activity.ActiveDays} {T("day(s)", "dia(s)")}");
                    Row(s, T("Average water", "Água média"), N(r.Habits.AverageWaterMl, " ml"));
                    Row(s, T("Average sleep", "Sono médio"), r.Habits.AverageSleepMinutes is { } sl ? (sl % 60 == 0 ? $"{sl / 60} h" : $"{sl / 60} h {sl % 60} min") : notRecorded);
                    Row(s, T("Average steps", "Passos médios"), N(r.Habits.AverageSteps, ""));
                    Row(s, T("Academy lessons finished", "Lições da Academy concluídas"), r.LessonsFinished.ToString(culture));
                });

                if (r.Measurements.End is { } end)
                {
                    Section(T("Measurements", "Medidas"), s =>
                    {
                        var labels = new Dictionary<string, (string En, string Pt)>
                        {
                            ["waist"] = ("Waist", "Cintura"), ["hips"] = ("Hips", "Quadril"), ["neck"] = ("Neck", "Pescoço"),
                            ["chest"] = ("Chest", "Peito"), ["thigh"] = ("Thigh", "Coxa"), ["arm"] = ("Arm", "Braço"),
                        };
                        foreach (var field in MeasurementRecord.Fields)
                        {
                            if (end.Get(field) is not { } value) continue;
                            var change = r.Measurements.ChangeCm.TryGetValue(field, out var c) ? $" ({Signed(c, Cm)})" : "";
                            Row(s, pt ? labels[field].Pt : labels[field].En, Cm(value) + change);
                        }

                        s.Item().Text(T($"Latest: {Day(end.Date)}", $"Mais recente: {Day(end.Date)}")).FontSize(9).FontColor(Muted);
                    });
                }
            });

            page.Footer().Column(f =>
            {
                f.Item().Text(T(
                    "All values are estimates from your own entries and food databases. This report is for your information, not medical advice.",
                    "Todos os valores são estimativas a partir dos seus registros e de bases de alimentos. Este relatório é informativo, não um conselho médico.")).FontSize(8).FontColor(Muted);
                f.Item().AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
        })).GeneratePdf();
    }
}
