using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Luma.Nutrition.Learning;
using Microsoft.EntityFrameworkCore;
using static Luma.Api.IntegrationTests.LumaApiFactory;

namespace Luma.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class AcademyApiTests(LumaApiFactory api)
{
    private static readonly AcademyCatalog Catalog = AcademyCatalog.LoadEmbedded();

    private static int[] Right(string lessonId) => Catalog.Find(lessonId)!.Quiz.Select(q => q.Answer).ToArray();

    private static int[] Wrong(string lessonId) => Catalog.Find(lessonId)!.Quiz.Select(q => (q.Answer + 1) % q.Options.En.Count).ToArray();

    private static Task<HttpResponseMessage> Complete(HttpClient c, string id, int[]? answers) =>
        c.PostAsJsonAsync($"/api/learn/lessons/{id}/complete", new { answers }, Json);

    private static async Task<JsonElement> Overview(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/learn/modules", Json);

    [Fact]
    public async Task Overview_ListsSixModulesAndThirtyLessons_StartingAtTheFirst()
    {
        var c = await api.NewUserAsync();
        var o = await Overview(c);
        Assert.Equal(30, o.GetProperty("totalLessons").GetInt32());
        Assert.Equal(0, o.GetProperty("completedLessons").GetInt32());
        Assert.Equal("basics-calories", o.GetProperty("nextLessonId").GetString());
        var modules = o.GetProperty("modules");
        Assert.Equal(6, modules.GetArrayLength());
        Assert.Equal("Energy basics", modules[0].GetProperty("title").GetString());
        var lesson = modules[0].GetProperty("lessons")[0];
        Assert.Equal("What is a calorie?", lesson.GetProperty("title").GetString());
        Assert.Equal(2, lesson.GetProperty("questionCount").GetInt32());
        Assert.False(lesson.GetProperty("completed").GetBoolean());
        Assert.False(lesson.GetProperty("reviewed").GetBoolean());
    }

    [Fact]
    public async Task Lesson_IsInTheRequestLanguage_AndNeverRevealsAnswers()
    {
        var c = await api.NewUserAsync();
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR");
        var res = await c.GetAsync("/api/learn/lessons/nutrients-protein");
        var raw = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.DoesNotContain("\"answer\"", raw);
        Assert.DoesNotContain("explanation", raw);
        var lesson = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("Proteína", lesson.GetProperty("title").GetString());
        Assert.Equal("Nutrientes", lesson.GetProperty("moduleTitle").GetString());
        Assert.Equal(3, lesson.GetProperty("quiz")[0].GetProperty("options").GetArrayLength());
        Assert.Equal("basics-estimates", lesson.GetProperty("previousLessonId").GetString()); // crosses module boundaries
        Assert.Equal("nutrients-carbohydrates", lesson.GetProperty("nextLessonId").GetString());
        Assert.Equal(JsonValueKind.Null, lesson.GetProperty("progress").ValueKind);
    }

    [Fact]
    public async Task FirstAndLastLessons_HaveNoNeighbourBeyondTheEnds()
    {
        var c = await api.NewUserAsync();
        var first = await c.GetFromJsonAsync<JsonElement>("/api/learn/lessons/basics-calories", Json);
        var last = await c.GetFromJsonAsync<JsonElement>("/api/learn/lessons/progress-maintenance", Json);
        Assert.Equal(JsonValueKind.Null, first.GetProperty("previousLessonId").ValueKind);
        Assert.Equal(JsonValueKind.Null, last.GetProperty("nextLessonId").ValueKind);
    }

    [Fact]
    public async Task UnknownLesson_Is404()
    {
        var c = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/learn/lessons/not-a-lesson")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Complete(c, "not-a-lesson", [])).StatusCode);
    }

    [Fact]
    public async Task Completing_ScoresOnTheServer_ExplainsEveryAnswer_AndMovesToTheNextLesson()
    {
        var c = await api.NewUserAsync();
        var answers = Right("basics-calories");
        answers[1] = (answers[1] + 1) % 3; // one wrong
        var res = await Complete(c, "basics-calories", answers);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(1, body.GetProperty("score").GetInt32());
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        var results = body.GetProperty("answers");
        Assert.True(results[0].GetProperty("correct").GetBoolean());
        Assert.False(results[1].GetProperty("correct").GetBoolean());
        Assert.Equal(Right("basics-calories")[1], results[1].GetProperty("correctOption").GetInt32());
        Assert.Equal(answers[1], results[1].GetProperty("yourOption").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(results[1].GetProperty("explanation").GetString()));
        Assert.Equal("basics-balance", body.GetProperty("nextLessonId").GetString());

        var o = await Overview(c);
        Assert.Equal(1, o.GetProperty("completedLessons").GetInt32());
        Assert.Equal("basics-balance", o.GetProperty("nextLessonId").GetString());
        var lesson = o.GetProperty("modules")[0].GetProperty("lessons")[0];
        Assert.True(lesson.GetProperty("completed").GetBoolean());
        Assert.Equal(1, lesson.GetProperty("bestScore").GetInt32());
        Assert.Equal(1, o.GetProperty("modules")[0].GetProperty("completedLessons").GetInt32());
    }

    [Fact]
    public async Task AnyScoreFinishesTheLesson_RetriesKeepTheBestScoreAndTheFirstCompletionDate()
    {
        var c = await api.NewUserAsync();
        await Complete(c, "nutrients-fat", Wrong("nutrients-fat"));
        var first = await c.GetFromJsonAsync<JsonElement>("/api/learn/lessons/nutrients-fat", Json);
        Assert.Equal(0, first.GetProperty("progress").GetProperty("bestScore").GetInt32()); // finished, even with 0 right

        api.Clock.Now = api.Clock.Now.AddHours(1);
        try
        {
            await Complete(c, "nutrients-fat", Right("nutrients-fat"));
            await Complete(c, "nutrients-fat", Wrong("nutrients-fat"));
        }
        finally
        {
            api.Clock.Now = api.Clock.Now.AddHours(-1);
        }

        var p = (await c.GetFromJsonAsync<JsonElement>("/api/learn/lessons/nutrients-fat", Json)).GetProperty("progress");
        Assert.Equal(2, p.GetProperty("bestScore").GetInt32());
        Assert.Equal(0, p.GetProperty("lastScore").GetInt32());
        Assert.Equal(3, p.GetProperty("attempts").GetInt32());
        Assert.Equal(first.GetProperty("progress").GetProperty("completedAt").GetDateTimeOffset(), p.GetProperty("completedAt").GetDateTimeOffset());
        Assert.Equal(1, (await Overview(c)).GetProperty("completedLessons").GetInt32());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 0, 1, 2 })]
    [InlineData(new[] { 0, 9 })]
    public async Task AnswersThatDontFitTheQuiz_AreRejected_AndNothingIsSaved(int[]? answers)
    {
        var c = await api.NewUserAsync();
        var res = await Complete(c, "basics-calories", answers);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("quiz_answers_invalid", await res.Content.ReadAsStringAsync());
        Assert.Equal(0, (await Overview(c)).GetProperty("completedLessons").GetInt32());
    }

    [Fact]
    public async Task Progress_IsPrivate_ToEachPerson()
    {
        var a = await api.NewUserAsync();
        await Complete(a, "basics-calories", Right("basics-calories"));
        var b = await api.NewUserAsync();
        var o = await Overview(b);
        Assert.Equal(0, o.GetProperty("completedLessons").GetInt32());
        Assert.Equal(JsonValueKind.Null, (await b.GetFromJsonAsync<JsonElement>("/api/learn/lessons/basics-calories", Json)).GetProperty("progress").ValueKind);
    }

    [Fact]
    public async Task Academy_NeedsSignIn_ButNotHealthConsentOrPremium()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/learn/modules")).StatusCode);
        var c = await api.NewUserAsync(healthConsent: false); // Free plan, no profile, no health consent
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/learn/modules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Complete(c, "basics-calories", Right("basics-calories"))).StatusCode);
    }

    [Fact]
    public async Task FinishingTheSameLessonTwiceAtOnce_KeepsOneRecord()
    {
        var c = await api.NewUserAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Complete(c, "habits-sleep", Right("habits-sleep"))));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var p = (await c.GetFromJsonAsync<JsonElement>("/api/learn/lessons/habits-sleep", Json)).GetProperty("progress");
        Assert.Equal(4, p.GetProperty("attempts").GetInt32());
        Assert.Equal(1, (await Overview(c)).GetProperty("completedLessons").GetInt32());
    }

    [Fact]
    public async Task NextLesson_SkipsFinishedOnes_AndIsNullWhenEverythingIsDone()
    {
        var c = await api.NewUserAsync();
        await Complete(c, "basics-balance", Right("basics-balance"));
        var body = await (await Complete(c, "basics-calories", Right("basics-calories"))).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("basics-target", body.GetProperty("nextLessonId").GetString()); // basics-balance already done

        foreach (var l in Catalog.Lessons) await Complete(c, l.Id, Right(l.Id));
        var o = await Overview(c);
        Assert.Equal(30, o.GetProperty("completedLessons").GetInt32());
        Assert.Equal(JsonValueKind.Null, o.GetProperty("nextLessonId").ValueKind);
    }

    [Fact]
    public async Task Progress_IsExported_AndDeletedWithTheAccount()
    {
        var c = await api.NewUserAsync();
        await Complete(c, "tracking-how", Right("tracking-how"));
        var export = await c.GetFromJsonAsync<JsonElement>("/api/me/export", Json);
        var row = export.GetProperty("lessonProgress").EnumerateArray().Single();
        Assert.Equal("tracking-how", row.GetProperty("lessonId").GetString());
        Assert.Equal(2, row.GetProperty("bestScore").GetInt32());

        var userId = Guid.Parse(export.GetProperty("account").GetProperty("id").GetString()!);
        Assert.True((await DeleteAccountAsync(c)).IsSuccessStatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.LessonProgress.AnyAsync(p => p.UserId == userId));
    }
}
