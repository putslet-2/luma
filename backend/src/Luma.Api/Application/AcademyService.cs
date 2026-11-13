using Luma.Infrastructure.Data;
using Luma.Nutrition.Learning;
using Microsoft.EntityFrameworkCore;

namespace Luma.Api.Application;

/// <param name="BestScore">Best quiz result so far; null when the lesson has no quiz or isn't finished.</param>
public sealed record LessonSummary(
    string Id, string Title, string Summary, int Minutes, int QuestionCount, bool Completed, int? BestScore, bool Reviewed);

public sealed record ModuleSummary(string Id, string Icon, string Title, string Summary, int CompletedLessons, int TotalLessons, IReadOnlyList<LessonSummary> Lessons);

/// <param name="NextLessonId">The first lesson not finished yet, in reading order; null when everything is done.</param>
public sealed record AcademyOverview(int CompletedLessons, int TotalLessons, string? NextLessonId, IReadOnlyList<ModuleSummary> Modules);

/// <summary>A quiz question as the app sees it before answering: no correct answer, no explanation.</summary>
public sealed record QuizQuestionView(string Question, IReadOnlyList<string> Options);

public sealed record LessonProgressView(DateTimeOffset CompletedAt, int? BestScore, int? LastScore, int? QuizTotal, int Attempts);

public sealed record LessonView(
    string Id, string ModuleId, string ModuleTitle, string Title, string Summary, int Minutes,
    IReadOnlyList<string> Body, IReadOnlyList<string> KeyPoints, IReadOnlyList<QuizQuestionView> Quiz,
    bool Reviewed, LessonProgressView? Progress, string? PreviousLessonId, string? NextLessonId);

public sealed record CompleteLessonRequest
{
    /// <summary>One option index per question, in order. Empty or missing for lessons without a quiz.</summary>
    public List<int>? Answers { get; init; }
}

/// <param name="CorrectOption">Shown after answering, with the explanation, so every question teaches something.</param>
public sealed record QuizAnswerResult(bool Correct, int YourOption, int CorrectOption, string Explanation);

public sealed record CompleteLessonResponse(string LessonId, int? Score, int? Total, IReadOnlyList<QuizAnswerResult> Answers, LessonProgressView Progress, string? NextLessonId);

/// <summary>
/// Luma Academy. Content comes from <see cref="AcademyCatalog"/>; only progress is stored. Everything here is free for
/// every plan: essential education is never behind the paywall.
/// </summary>
public sealed class AcademyService(LumaDbContext db, AcademyCatalog catalog, TimeProvider clock, IAuditLog audit)
{
    public async Task<AcademyOverview> OverviewAsync(Guid userId, string language, CancellationToken ct)
    {
        var progress = await ProgressAsync(userId, ct);
        var modules = catalog.Modules.Select(m =>
        {
            var lessons = m.Lessons.Select(l =>
            {
                var p = progress.GetValueOrDefault(l.Id);
                return new LessonSummary(l.Id, l.Title.In(language), l.Summary.In(language), l.Minutes, l.Quiz.Count, p is not null, p?.BestScore, l.Reviewed);
            }).ToList();
            return new ModuleSummary(m.Id, m.Icon, m.Title.In(language), m.Summary.In(language), lessons.Count(l => l.Completed), lessons.Count, lessons);
        }).ToList();
        return new AcademyOverview(progress.Count(p => catalog.Find(p.Key) is not null), catalog.Lessons.Count, NextUnfinished(progress, null), modules);
    }

    public async Task<LessonView> LessonAsync(Guid userId, string lessonId, string language, CancellationToken ct)
    {
        var lesson = catalog.Find(lessonId) ?? throw new ApiException(404, "lesson_not_found");
        var module = catalog.ModuleOf(lesson.Id);
        var p = await db.LessonProgress.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId && x.LessonId == lesson.Id, ct);
        var index = IndexOf(lesson.Id);
        return new LessonView(
            lesson.Id, module.Id, module.Title.In(language), lesson.Title.In(language), lesson.Summary.In(language), lesson.Minutes,
            lesson.Body.In(language), lesson.KeyPoints.In(language),
            lesson.Quiz.Select(q => new QuizQuestionView(q.Question.In(language), q.Options.In(language))).ToList(),
            lesson.Reviewed, p is null ? null : View(p),
            index > 0 ? catalog.Lessons[index - 1].Id : null,
            index < catalog.Lessons.Count - 1 ? catalog.Lessons[index + 1].Id : null);
    }

    /// <summary>
    /// Marks a lesson finished and scores its quiz on the server. Any score finishes the lesson (a quiz is practice, not a
    /// test to pass); the best score is kept and retries are allowed.
    /// </summary>
    public async Task<CompleteLessonResponse> CompleteAsync(Guid userId, string lessonId, CompleteLessonRequest r, string language, CancellationToken ct)
    {
        var lesson = catalog.Find(lessonId) ?? throw new ApiException(404, "lesson_not_found");
        var score = QuizScorer.Score(lesson, r.Answers) ?? throw new ApiException(400, "quiz_answers_invalid", extensions: new Dictionary<string, object?> { ["questions"] = lesson.Quiz.Count });

        var progress = await SaveAsync(userId, lesson, score, ct);

        var answers = lesson.Quiz.Select((q, i) => new QuizAnswerResult(score.Correct[i], r.Answers![i], q.Answer, q.Explanation.In(language))).ToList();
        var all = await ProgressAsync(userId, ct);
        return new CompleteLessonResponse(
            lesson.Id, lesson.Quiz.Count > 0 ? score.Score : null, lesson.Quiz.Count > 0 ? score.Total : null, answers, View(progress), NextUnfinished(all, lesson.Id));
    }

    /// <summary>
    /// Records an attempt. The first finish inserts the row; later ones update it in one SQL statement, so two devices
    /// finishing at the same moment can't lose an attempt or overwrite a better score.
    /// </summary>
    private async Task<LessonProgress> SaveAsync(Guid userId, Lesson lesson, QuizScore score, CancellationToken ct)
    {
        var hasQuiz = lesson.Quiz.Count > 0;
        var now = clock.GetUtcNow();
        var mine = db.LessonProgress.Where(x => x.UserId == userId && x.LessonId == lesson.Id);
        if (!await mine.AnyAsync(ct))
        {
            var p = new LessonProgress
            {
                UserId = userId, LessonId = lesson.Id, CompletedAt = now, Attempts = 1,
                BestScore = hasQuiz ? score.Score : null, LastScore = hasQuiz ? score.Score : null, QuizTotal = hasQuiz ? score.Total : null,
            };
            db.LessonProgress.Add(p);
            audit.Record(userId, "academy.lesson_completed", nameof(LessonProgress), p.Id);
            try
            {
                await db.SaveChangesAsync(ct);
                return p;
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear(); // another device inserted it first: count this attempt as an update
            }
        }

        if (hasQuiz)
        {
            await mine.ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Attempts, x => x.Attempts + 1)
                .SetProperty(x => x.LastScore, score.Score)
                .SetProperty(x => x.QuizTotal, score.Total)
                .SetProperty(x => x.BestScore, x => x.BestScore == null || x.BestScore < score.Score ? score.Score : x.BestScore)
                .SetProperty(x => x.UpdatedAt, now), ct);
        }
        else
        {
            await mine.ExecuteUpdateAsync(u => u.SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.UpdatedAt, now), ct);
        }

        return await mine.AsNoTracking().SingleAsync(ct);
    }

    private async Task<Dictionary<string, LessonProgress>> ProgressAsync(Guid userId, CancellationToken ct) =>
        await db.LessonProgress.AsNoTracking().Where(x => x.UserId == userId).ToDictionaryAsync(x => x.LessonId, ct);

    /// <summary>The first unfinished lesson after <paramref name="after"/> (wrapping round), or from the start.</summary>
    private string? NextUnfinished(IReadOnlyDictionary<string, LessonProgress> done, string? after)
    {
        var lessons = catalog.Lessons;
        var start = after is null ? 0 : IndexOf(after) + 1;
        for (var i = 0; i < lessons.Count; i++)
        {
            var l = lessons[(start + i) % lessons.Count];
            if (!done.ContainsKey(l.Id)) return l.Id;
        }

        return null;
    }

    private int IndexOf(string lessonId)
    {
        for (var i = 0; i < catalog.Lessons.Count; i++)
            if (catalog.Lessons[i].Id == lessonId) return i;
        return -1;
    }

    private static LessonProgressView View(LessonProgress p) => new(p.CompletedAt, p.BestScore, p.LastScore, p.QuizTotal, p.Attempts);
}
