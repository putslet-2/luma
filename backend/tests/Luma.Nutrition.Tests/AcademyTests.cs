using Luma.Nutrition.Learning;
using Xunit;

namespace Luma.Nutrition.Tests;

public class AcademyTests
{
    private static readonly AcademyCatalog Catalog = AcademyCatalog.LoadEmbedded();

    [Fact]
    public void ShippedContent_IsValid_SixModulesOfFiveLessons()
    {
        Assert.Empty(AcademyCatalog.Validate(Catalog.Modules));
        Assert.Equal(6, Catalog.Modules.Count);
        Assert.All(Catalog.Modules, m => Assert.Equal(5, m.Lessons.Count));
        Assert.Equal(30, Catalog.Lessons.Count);
        Assert.Equal(["basics", "nutrients", "meals", "tracking", "habits", "progress"], Catalog.Modules.Select(m => m.Id));
    }

    [Fact]
    public void EveryLesson_HasAQuiz_AndIsMarkedUnreviewed()
    {
        Assert.All(Catalog.Lessons, l =>
        {
            Assert.InRange(l.Quiz.Count, 1, AcademyCatalog.MaxQuestionsPerLesson);
            Assert.False(l.Reviewed); // until a registered dietitian has checked the text
        });
    }

    [Fact]
    public void CorrectAnswersAreSpreadAcrossPositions()
    {
        // A quiz where the answer is always "A" teaches nothing.
        var answers = Catalog.Lessons.SelectMany(l => l.Quiz).Select(q => q.Answer).ToList();
        var mostCommon = answers.GroupBy(a => a).Max(g => g.Count());
        Assert.True(mostCommon <= answers.Count / 2, $"{mostCommon} of {answers.Count} correct answers are in the same position");
    }

    [Theory]
    [InlineData("basics-calories")]
    [InlineData("basics-deficit")]
    [InlineData("nutrients-protein")]
    [InlineData("nutrients-carbohydrates")]
    [InlineData("nutrients-fat")]
    [InlineData("nutrients-fibre")]
    [InlineData("tracking-how")]
    [InlineData("progress-fluctuation")]
    public void LessonsLinkedFromTheApp_Exist(string id) => Assert.NotNull(Catalog.Find(id));

    [Fact]
    public void Content_NeverPromisesResultsOrUsesShamingWords()
    {
        string[] banned = ["guarantee", "garantid", "miracle", "milagr", "detox", "cheat meal", "fail ", "lazy", "preguiç"];
        foreach (var l in Catalog.Lessons)
        {
            var text = string.Join(" ", l.Body.En.Concat(l.Body.Pt).Concat(l.KeyPoints.En).Concat(l.KeyPoints.Pt)).ToLowerInvariant();
            foreach (var word in banned) Assert.False(text.Contains(word), $"{l.Id} contains '{word}'");
        }
    }

    [Fact]
    public void EmotionalEatingLesson_PointsToProfessionalSupport()
    {
        var l = Catalog.Find("habits-emotions")!;
        Assert.Contains(l.Body.En, p => p.Contains("doctor") && p.Contains("dietitian"));
        Assert.Contains(l.Body.Pt, p => p.Contains("médico") && p.Contains("nutricionista"));
    }

    // ------------------------------------------------------------------ scoring

    private static Lesson Lesson(params int[] answers) => new(
        "x", 3, new("t", "t"), new("s", "s"), new(["b"], ["b"]), new(["k"], ["k"]),
        answers.Select(a => new QuizQuestion(new("q", "q"), new(["a", "b", "c"], ["a", "b", "c"]), a, new("e", "e"))).ToList());

    [Fact]
    public void Score_CountsCorrectAnswers_InOrder()
    {
        var score = QuizScorer.Score(Lesson(0, 2, 1), [0, 1, 1])!;
        Assert.Equal(2, score.Score);
        Assert.Equal(3, score.Total);
        Assert.Equal([true, false, true], score.Correct);
    }

    [Theory]
    [InlineData(new int[0])]          // missing answers
    [InlineData(new[] { 0, 1 })]      // too few
    [InlineData(new[] { 0, 1, 2, 0 })] // too many
    [InlineData(new[] { 0, 1, 3 })]   // not an option
    [InlineData(new[] { 0, -1, 2 })]  // negative
    public void Score_RejectsAnswersThatDontFitTheQuiz(int[] answers) => Assert.Null(QuizScorer.Score(Lesson(0, 2, 1), answers));

    [Fact]
    public void Score_ALessonWithoutQuiz_NeedsNoAnswers()
    {
        var s = QuizScorer.Score(Lesson(), null)!;
        Assert.Equal(0, s.Total);
        Assert.Null(QuizScorer.Score(Lesson(), [0]));
    }

    // ------------------------------------------------------------------ validation catches mistakes

    [Fact]
    public void Validate_FindsMissingTranslationsBadAnswersAndRepeatedIds()
    {
        var good = Lesson(1);
        var missingPt = good with { Id = "a", Title = new("Title", "") };
        var badAnswer = good with { Id = "b", Quiz = [new(new("q", "q"), new(["a", "b"], ["a", "b"]), 5, new("e", "e"))] };
        var mismatched = good with { Id = "c", KeyPoints = new(["one", "two"], ["um"]) };
        var repeated = good with { Id = "a" };
        var module = new AcademyModule("m", 1, "bolt", new("M", "M"), new("S", "S"), [missingPt, badAnswer, mismatched, repeated]);

        var problems = AcademyCatalog.Validate([module]);
        Assert.Contains(problems, p => p.Contains("lesson a title"));
        Assert.Contains(problems, p => p.Contains("lesson b question 1: answer is not one of the options"));
        Assert.Contains(problems, p => p.Contains("lesson c key points: English and Portuguese must have the same number"));
        Assert.Contains(problems, p => p.Contains("lesson a: id missing, too long or repeated"));
        Assert.Throws<InvalidOperationException>(() => new AcademyCatalog([module]));
    }
}
