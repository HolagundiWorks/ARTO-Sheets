using System.Globalization;
using SkiaSharp;

namespace Arto.Sheets;

/// <summary>Issues sheets: a PDF of each and one of the set, in a folder for the revision inside the project.</summary>
public static class Publisher
{
    /// <summary>The revision that follows the latest one issued: R00, R01 and on.</summary>
    public static string Next(IEnumerable<Sheet> sheets)
    {
        var highest = sheets.SelectMany(s => s.Revisions)
            .Select(r => r.Code.StartsWith('R') && int.TryParse(r.Code[1..], CultureInfo.InvariantCulture, out var n) ? n : -1)
            .DefaultIfEmpty(-1).Max();
        return $"R{highest + 1:00}";
    }

    public static (Issue Issue, IReadOnlyList<string> Warnings) Issue(ProjectFolder project, Composer composer,
        IReadOnlyList<Sheet> sheets, string revision, string note, DateTime date)
    {
        if (sheets.Count == 0) throw new InvalidOperationException("There are no sheets to issue.");
        revision = revision.Trim().ToUpperInvariant();
        if (revision.Length is 0 or > 10 || revision.Any(c => !char.IsLetterOrDigit(c) && c is not ('-' or '.')))
            throw new InvalidOperationException("Give a revision such as R01 or A.");
        if (sheets.Any(s => s.Revisions.Any(r => r.Code == revision)))
            throw new InvalidOperationException($"Revision {revision} has been issued for one of these sheets already.");
        var day = date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var marked = sheets.Select(s => s with { Revisions = [.. s.Revisions, new(revision, day, note.Trim())] }).ToList();

        // Built aside and moved into place, so a failed issue leaves nothing half made.
        var issues = Path.Combine(project.Folder, "Issues");
        Directory.CreateDirectory(issues);
        var name = $"{revision} {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        var target = Path.Combine(issues, name);
        for (var i = 2; Directory.Exists(target); i++) target = Path.Combine(issues, $"{name} ({i})");
        var making = Path.Combine(issues, "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(making);
        var warnings = new List<string>();
        var files = new List<string>();
        try
        {
            foreach (var sheet in marked)
            {
                var file = Safe($"{sheet.Number} {sheet.Title} {revision}") + ".pdf";
                if (files.Contains(file, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException($"Two sheets would be written as {file}.");
                warnings.AddRange(Write(Path.Combine(making, file), composer, [sheet]).Select(w => $"{sheet.Number}: {w}"));
                files.Add(file);
            }
            var title = composer.Plate(marked[0]).Info.GetValueOrDefault("project.name", "") is { Length: > 0 } called ? called : new DirectoryInfo(project.Folder).Name;
            var set = Safe($"{title} set {revision}") + ".pdf";
            Write(Path.Combine(making, set), composer, marked);
            files.Add(set);
            Directory.Move(making, target);
        }
        catch
        {
            Directory.Delete(making, true);
            throw;
        }
        var issue = new Issue(revision, day, note.Trim(), marked.Select(s => s.Number).ToList(),
            Path.GetRelativePath(project.Folder, target), files);
        project.Record(issue, marked);
        return (issue, warnings);
    }

    private static IReadOnlyList<string> Write(string path, Composer composer, IReadOnlyList<Sheet> sheets)
    {
        var warnings = new List<string>();
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var document = SKDocument.CreatePdf(stream) ?? throw new IOException("The PDF could not be started.");
        foreach (var sheet in sheets)
        {
            var (width, height) = Composer.Page(sheet.Paper, sheet.Portrait);
            var canvas = document.BeginPage(width, height);
            warnings.AddRange(composer.Draw(canvas, sheet));
            document.EndPage();
        }
        document.Close();
        return warnings;
    }

    private static string Safe(string name)
    {
        var clean = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        return clean.Length > 100 ? clean[..100] : clean;
    }
}
