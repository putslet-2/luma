using System.Text.RegularExpressions;

namespace Luma.Nutrition.Learning;

/// <summary>
/// Lets the AI Coach point to Academy lessons without trusting it with links. The model is asked to end its reply with
/// one line such as <c>LESSONS: nutrients-protein, meals-plate</c>. This class removes that line and keeps only ids
/// that exist in the catalogue (at most <see cref="MaxLessons"/>), so a made-up id can never reach the app.
/// </summary>
public static partial class CoachLessonLinks
{
    public const int MaxLessons = 2;

    public static (string Text, IReadOnlyList<string> LessonIds) Extract(string reply, AcademyCatalog catalog)
    {
        var lines = reply.Replace("\r\n", "\n").Split('\n');
        var ids = new List<string>();
        var kept = new List<string>();
        foreach (var line in lines)
        {
            var m = MarkerLine().Match(line);
            if (!m.Success)
            {
                kept.Add(line);
                continue;
            }

            foreach (var raw in Separators().Split(m.Groups[1].Value))
            {
                var id = raw.Trim().Trim('`', '*', '.', '[', ']', '(', ')').ToLowerInvariant();
                if (id.Length > 0 && catalog.Find(id) is not null && !ids.Contains(id)) ids.Add(id);
            }
        }

        var text = string.Join('\n', kept).Trim();
        return (text, ids.Take(MaxLessons).ToList());
    }

    /// <summary>The lesson list given to the model: one "id: title" line per lesson in the reader's language.</summary>
    public static string PromptList(AcademyCatalog catalog, string language) =>
        string.Join('\n', catalog.Lessons.Select(l => $"{l.Id}: {l.Title.In(language)}"));

    [GeneratedRegex(@"^\s*[*_`]*\s*LESSONS?\s*[*_`]*\s*:\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerLine();

    [GeneratedRegex(@"[,;\s]+")]
    private static partial Regex Separators();
}
