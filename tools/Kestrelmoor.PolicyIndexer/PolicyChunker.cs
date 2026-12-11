using System.Text;
using System.Text.RegularExpressions;

namespace Kestrelmoor.PolicyIndexer;

/// <summary>One searchable piece of a policy: a single "## section" of one document.</summary>
public sealed record PolicyChunk(string Id, string Title, string Policy, string Section, string Content, string Url);

/// <summary>
/// Splits a policy markdown file into one chunk per "## " section.
/// The policies are short, so a section is the natural unit: it keeps a table
/// (limits, excesses) together with its heading, which is what the agent cites.
/// </summary>
public static partial class PolicyChunker
{
    public static IReadOnlyList<PolicyChunk> Chunk(string fileName, string markdown, string urlBase)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var policy = lines.FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim()
                     ?? Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');
        var reference = lines.FirstOrDefault(l => l.Contains("Policy wording reference"))?.Trim('*', ' ') ?? "";

        var chunks = new List<PolicyChunk>();
        var section = "Overview";
        var body = new StringBuilder();
        var baseId = KeyChars().Replace(Path.GetFileNameWithoutExtension(fileName), "-").ToLowerInvariant();
        var url = $"{urlBase.TrimEnd('/')}/{fileName}";

        void Flush()
        {
            var text = body.ToString().Trim();
            if (text.Length == 0) return;
            var content = $"{policy}\n{reference}\n\n## {section}\n\n{text}".Replace("\\|", "|");
            chunks.Add(new PolicyChunk($"{baseId}-{chunks.Count:D2}", $"{policy}: {section}", policy, section, content, url));
            body.Clear();
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("# ") || line.Contains("Policy wording reference")) continue;
            if (line.StartsWith("## "))
            {
                Flush();
                section = line[3..].Trim();
                continue;
            }
            body.AppendLine(line);
        }
        Flush();
        return chunks;
    }

    [GeneratedRegex("[^A-Za-z0-9_-]")]
    private static partial Regex KeyChars();
}
