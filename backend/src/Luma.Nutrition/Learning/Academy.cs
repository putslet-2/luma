using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Luma.Nutrition.Learning;

/// <summary>Text in English and Brazilian Portuguese. Both are required.</summary>
public sealed record LocalText([property: JsonPropertyName("en")] string En, [property: JsonPropertyName("pt-BR")] string Pt)
{
    public string In(string language) => language == "pt-BR" ? Pt : En;
}

/// <summary>A list of texts in both languages (paragraphs, key points, quiz options).</summary>
public sealed record LocalList([property: JsonPropertyName("en")] IReadOnlyList<string> En, [property: JsonPropertyName("pt-BR")] IReadOnlyList<string> Pt)
{
    public IReadOnlyList<string> In(string language) => language == "pt-BR" ? Pt : En;
}

/// <param name="Answer">Index of the correct option. Never sent to the app before the person answers.</param>
public sealed record QuizQuestion(LocalText Question, LocalList Options, int Answer, LocalText Explanation);

/// <param name="Reviewed">False until a registered dietitian has reviewed the text. The app says so on the lesson.</param>
public sealed record Lesson(
    string Id, int Minutes, LocalText Title, LocalText Summary, LocalList Body, LocalList KeyPoints, IReadOnlyList<QuizQuestion> Quiz, bool Reviewed = false);

public sealed record AcademyModule(string Id, int Order, string Icon, LocalText Title, LocalText Summary, IReadOnlyList<Lesson> Lessons);

/// <summary>
/// Luma Academy: short lessons with optional quizzes. The content ships with the API (embedded JSON files, one per module),
/// so it is versioned with the code and the quiz is scored on the server. Progress is stored per user; content is not.
/// </summary>
public sealed class AcademyCatalog
{
    public const int MaxQuestionsPerLesson = 5;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    public AcademyCatalog(IEnumerable<AcademyModule> modules)
    {
        Modules = modules.OrderBy(m => m.Order).ToList();
        Lessons = Modules.SelectMany(m => m.Lessons).ToList();
        var problems = Validate(Modules);
        if (problems.Count > 0) throw new InvalidOperationException("Academy content is invalid:\n" + string.Join("\n", problems));
        _byId = Lessons.ToDictionary(l => l.Id);
        _moduleOf = Modules.SelectMany(m => m.Lessons.Select(l => (l.Id, m))).ToDictionary(x => x.Id, x => x.m);
    }

    private readonly Dictionary<string, Lesson> _byId;
    private readonly Dictionary<string, AcademyModule> _moduleOf;

    public IReadOnlyList<AcademyModule> Modules { get; }

    /// <summary>All lessons in reading order (module order, then lesson order).</summary>
    public IReadOnlyList<Lesson> Lessons { get; }

    public Lesson? Find(string id) => _byId.GetValueOrDefault(id);
    public AcademyModule ModuleOf(string lessonId) => _moduleOf[lessonId];

    /// <summary>Loads the module files embedded in this assembly (Learning/Content/*.json).</summary>
    public static AcademyCatalog LoadEmbedded()
    {
        var assembly = typeof(AcademyCatalog).Assembly;
        var modules = assembly.GetManifestResourceNames()
            .Where(n => n.Contains(".Learning.Content.") && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => Read(assembly, n))
            .ToList();
        return new AcademyCatalog(modules);
    }

    private static AcademyModule Read(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<AcademyModule>(stream, Json) ?? throw new InvalidOperationException($"{name} is empty");
    }

    /// <summary>Every problem in the content, so a broken lesson fails the build's tests and the API's start-up, not a user.</summary>
    public static List<string> Validate(IReadOnlyList<AcademyModule> modules)
    {
        var problems = new List<string>();
        var ids = new HashSet<string>();
        void Text(string where, LocalText? t)
        {
            if (t is null || string.IsNullOrWhiteSpace(t.En) || string.IsNullOrWhiteSpace(t.Pt)) problems.Add($"{where}: needs English and Portuguese text");
        }

        void List(string where, LocalList? l, bool sameLength)
        {
            if (l is null || l.En is not { Count: > 0 } || l.Pt is not { Count: > 0 }) { problems.Add($"{where}: needs English and Portuguese items"); return; }
            if (l.En.Concat(l.Pt).Any(string.IsNullOrWhiteSpace)) problems.Add($"{where}: has an empty item");
            if (sameLength && l.En.Count != l.Pt.Count) problems.Add($"{where}: English and Portuguese must have the same number of items");
        }

        if (modules.Select(m => m.Order).Distinct().Count() != modules.Count) problems.Add("module order numbers must be unique");
        foreach (var m in modules)
        {
            if (string.IsNullOrWhiteSpace(m.Id) || !ids.Add(m.Id)) problems.Add($"module '{m.Id}': id missing or repeated");
            Text($"module {m.Id} title", m.Title);
            Text($"module {m.Id} summary", m.Summary);
            if (m.Lessons is not { Count: > 0 }) { problems.Add($"module {m.Id}: has no lessons"); continue; }
            foreach (var l in m.Lessons)
            {
                var at = $"lesson {l.Id}";
                if (string.IsNullOrWhiteSpace(l.Id) || l.Id.Length > 64 || !ids.Add(l.Id)) problems.Add($"{at}: id missing, too long or repeated");
                if (l.Minutes is < 1 or > 15) problems.Add($"{at}: minutes must be 1–15");
                Text($"{at} title", l.Title);
                Text($"{at} summary", l.Summary);
                List($"{at} body", l.Body, sameLength: true);
                List($"{at} key points", l.KeyPoints, sameLength: true);
                if (l.Quiz is null) { problems.Add($"{at}: quiz must be a list (empty for none)"); continue; }
                if (l.Quiz.Count > MaxQuestionsPerLesson) problems.Add($"{at}: at most {MaxQuestionsPerLesson} questions");
                for (var i = 0; i < l.Quiz.Count; i++)
                {
                    var q = l.Quiz[i];
                    Text($"{at} question {i + 1}", q.Question);
                    Text($"{at} question {i + 1} explanation", q.Explanation);
                    List($"{at} question {i + 1} options", q.Options, sameLength: true);
                    if (q.Options?.En is { } en && (en.Count < 2 || en.Count > 4)) problems.Add($"{at} question {i + 1}: needs 2–4 options");
                    if (q.Options?.En is { } opts && (q.Answer < 0 || q.Answer >= opts.Count)) problems.Add($"{at} question {i + 1}: answer is not one of the options");
                    if (q.Options?.En is { } o && o.Distinct().Count() != o.Count) problems.Add($"{at} question {i + 1}: options repeat");
                }
            }
        }

        return problems;
    }
}

/// <param name="Correct">Whether each answer was right, in question order.</param>
public sealed record QuizScore(int Score, int Total, IReadOnlyList<bool> Correct);

public static class QuizScorer
{
    /// <summary>
    /// Scores the answers (option indexes, one per question, in order). Returns null when the answers don't fit the quiz
    /// (wrong count or an index outside the options), so a client can never record a score it didn't earn.
    /// </summary>
    public static QuizScore? Score(Lesson lesson, IReadOnlyList<int>? answers)
    {
        var quiz = lesson.Quiz;
        answers ??= [];
        if (answers.Count != quiz.Count) return null;
        for (var i = 0; i < quiz.Count; i++)
            if (answers[i] < 0 || answers[i] >= quiz[i].Options.En.Count) return null;
        var correct = quiz.Select((q, i) => answers[i] == q.Answer).ToList();
        return new QuizScore(correct.Count(c => c), quiz.Count, correct);
    }
}
