using System.Text;
using System.Text.RegularExpressions;
using SkillManager.Core.Models;

namespace SkillManager.Core.Services;

public sealed record ParsedSkillDocument(
    string Name,
    string Description,
    string Author,
    string Source,
    string Version,
    List<string> Tags,
    List<SkillRuleSection> Rules,
    int TotalTokens,
    int ActiveTokens
);

public static partial class SkillMarkdownParser
{
    public const string DisabledStartMarker = "<!-- ai-skill-manager:disabled";
    public const string DisabledEndMarker = "ai-skill-manager:end -->";

    public static ParsedSkillDocument Parse(string markdown, string fallbackName)
    {
        var normalized = markdown.Replace("\r\n", "\n");
        var (frontmatter, body) = SplitFrontmatter(normalized);

        var name = GetString(frontmatter, "name") ?? fallbackName;
        var description = GetString(frontmatter, "description") ?? ExtractFallbackDescription(body);
        var author = GetString(frontmatter, "author")
            ?? GetString(frontmatter, "creator")
            ?? GetString(frontmatter, "maintainer")
            ?? "Local / Unknown";
        var source = GetString(frontmatter, "source")
            ?? GetString(frontmatter, "repository")
            ?? GetString(frontmatter, "url")
            ?? string.Empty;
        var version = GetString(frontmatter, "version") ?? string.Empty;
        var tags = GetTags(frontmatter);

        var rules = ParseRuleSections(body);
        var totalTokens = EstimateTokens(normalized);
        var disabledTokens = rules.Where(r => !r.IsEnabled).Sum(r => r.EstimatedTokens);
        var activeTokens = Math.Max(0, totalTokens - disabledTokens);

        return new ParsedSkillDocument(
            Name: name,
            Description: description,
            Author: author,
            Source: source,
            Version: version,
            Tags: tags,
            Rules: rules,
            TotalTokens: totalTokens,
            ActiveTokens: activeTokens
        );
    }

    public static string ToggleRuleSection(string markdown, string sectionId, bool enable)
    {
        var hasCrlf = markdown.Contains("\r\n");
        var normalized = markdown.Replace("\r\n", "\n");
        var (frontmatterBlock, body) = SplitRawFrontmatterBlock(normalized);

        var chunks = SplitBodyIntoChunks(body);
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(frontmatterBlock))
        {
            sb.Append(frontmatterBlock);
        }

        foreach (var chunk in chunks)
        {
            if (chunk.SectionId == sectionId)
            {
                var content = UnwrapDisabledComment(chunk.RawText);
                if (enable)
                {
                    sb.Append(content);
                }
                else
                {
                    var trimmedEnd = content.TrimEnd('\n');
                    var trailingNewlines = content.Length - trimmedEnd.Length;
                    sb.Append(DisabledStartMarker).Append('\n');
                    sb.Append(trimmedEnd).Append('\n');
                    sb.Append(DisabledEndMarker);
                    sb.Append('\n', Math.Max(1, trailingNewlines));
                }
            }
            else
            {
                sb.Append(chunk.RawText);
            }
        }

        var result = sb.ToString();
        return hasCrlf ? result.Replace("\n", "\r\n") : result;
    }

    public static int EstimateTokens(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        int cjkChars = 0;
        int otherChars = 0;
        foreach (var ch in text)
        {
            if ((ch >= 0xAC00 && ch <= 0xD7A3) || // Hangul Syllables
                (ch >= 0x3130 && ch <= 0x318F) || // Hangul Compatibility Jamo
                (ch >= 0x4E00 && ch <= 0x9FFF) || // CJK Unified Ideographs
                (ch >= 0x3040 && ch <= 0x30FF))   // Hiragana / Katakana
            {
                cjkChars++;
            }
            else
            {
                otherChars++;
            }
        }

        return (int)Math.Ceiling(cjkChars / 1.6 + otherChars / 4.0);
    }

    private static (Dictionary<string, object> Map, string Body) SplitFrontmatter(string normalized)
    {
        var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            return (map, normalized);
        }

        var endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (endIdx < 0)
        {
            if (normalized.EndsWith("\n---", StringComparison.Ordinal))
            {
                endIdx = normalized.Length - 4;
            }
            else
            {
                return (map, normalized);
            }
        }

        var yaml = normalized[4..endIdx];
        var bodyStart = Math.Min(normalized.Length, endIdx + 5);
        var body = normalized[bodyStart..];

        var lines = yaml.Split('\n');
        string? currentListKey = null;
        string? currentMultilineKey = null;
        var multilineBuffer = new StringBuilder();

        void FlushMultiline()
        {
            if (currentMultilineKey != null)
            {
                map[currentMultilineKey] = multilineBuffer.ToString().Trim();
                multilineBuffer.Clear();
                currentMultilineKey = null;
            }
        }

        foreach (var rawLine in lines)
        {
            if (currentMultilineKey != null)
            {
                if (rawLine.StartsWith("  ", StringComparison.Ordinal) || rawLine.StartsWith("\t", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(rawLine))
                {
                    multilineBuffer.AppendLine(rawLine.Trim());
                    continue;
                }
                FlushMultiline();
            }

            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (currentListKey != null && trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                if (map[currentListKey] is List<string> list)
                {
                    list.Add(Unquote(trimmed[2..].Trim()));
                }
                continue;
            }

            // Support nested metadata block keys (e.g., metadata:\n  author: claudekit)
            if ((rawLine.StartsWith("  ", StringComparison.Ordinal) || rawLine.StartsWith("\t", StringComparison.Ordinal))
                && trimmed.Contains(':'))
            {
                var nestedColon = trimmed.IndexOf(':');
                if (nestedColon > 0)
                {
                    var nestedKey = trimmed[..nestedColon].Trim();
                    var nestedVal = Unquote(trimmed[(nestedColon + 1)..].Trim());
                    if (!string.IsNullOrEmpty(nestedVal) && !map.ContainsKey(nestedKey))
                    {
                        map[nestedKey] = nestedVal;
                    }
                    continue;
                }
            }

            currentListKey = null;
            var colonIdx = trimmed.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            var key = trimmed[..colonIdx].Trim();
            var value = trimmed[(colonIdx + 1)..].Trim();

            if (value is "|" or ">" or "|-" or ">-")
            {
                currentMultilineKey = key;
                multilineBuffer.Clear();
            }
            else if (string.IsNullOrEmpty(value))
            {
                currentListKey = key;
                map[key] = new List<string>();
            }
            else if (value.StartsWith('[') && value.EndsWith(']'))
            {
                var inner = value[1..^1];
                var items = inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(Unquote)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToList();
                map[key] = items;
            }
            else
            {
                map[key] = Unquote(value);
            }
        }

        FlushMultiline();
        return (map, body);
    }

    private static (string FrontmatterBlock, string Body) SplitRawFrontmatterBlock(string normalized)
    {
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            return (string.Empty, normalized);
        }

        var endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (endIdx < 0)
        {
            return (string.Empty, normalized);
        }

        var splitAt = endIdx + 5;
        return (normalized[..splitAt], normalized[splitAt..]);
    }

    private sealed record BodyChunk(string? SectionId, string RawText, string? Heading, int HeadingLevel, bool IsEnabled);

    private static List<BodyChunk> SplitBodyIntoChunks(string body)
    {
        var chunks = new List<BodyChunk>();
        var lines = body.Split('\n');

        // Determine target heading level: prefer ## (level 2), fallback to ### (level 3) or # (level 1)
        int targetLevel = 2;
        bool hasH2 = lines.Any(l => HeadingH2Regex().IsMatch(l));
        if (!hasH2)
        {
            bool hasH3 = lines.Any(l => HeadingH3Regex().IsMatch(l));
            targetLevel = hasH3 ? 3 : 1;
        }

        var buffer = new StringBuilder();
        string? currentHeading = null;
        int currentLevel = targetLevel;
        bool currentEnabled = true;
        bool insideDisabledComment = false;
        int sectionIndex = 0;

        void FlushBuffer()
        {
            if (buffer.Length == 0)
            {
                return;
            }
            string? id = currentHeading != null ? $"sec-{sectionIndex++}" : null;
            chunks.Add(new BodyChunk(id, buffer.ToString(), currentHeading, currentLevel, currentEnabled));
            buffer.Clear();
        }

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var suffix = i < lines.Length - 1 ? "\n" : string.Empty;

            if (line.Trim() == DisabledStartMarker)
            {
                // Peek next non-empty line to see if it starts a target heading
                var nextHeadingLine = FindNextHeadingLine(lines, i + 1, targetLevel);
                if (nextHeadingLine.HasValue)
                {
                    FlushBuffer();
                    insideDisabledComment = true;
                    currentHeading = nextHeadingLine.Value.Heading;
                    currentLevel = nextHeadingLine.Value.Level;
                    currentEnabled = false;
                    buffer.Append(line).Append(suffix);
                    continue;
                }
            }

            if (insideDisabledComment)
            {
                buffer.Append(line).Append(suffix);
                if (line.Trim() == DisabledEndMarker)
                {
                    insideDisabledComment = false;
                    FlushBuffer();
                    currentHeading = null;
                    currentEnabled = true;
                }
                continue;
            }

            var headingMatch = MatchHeading(line, targetLevel);
            if (headingMatch.HasValue)
            {
                FlushBuffer();
                currentHeading = headingMatch.Value.Heading;
                currentLevel = headingMatch.Value.Level;
                currentEnabled = true;
            }

            buffer.Append(line).Append(suffix);
        }

        FlushBuffer();
        return chunks;
    }

    private static List<SkillRuleSection> ParseRuleSections(string body)
    {
        var chunks = SplitBodyIntoChunks(body);
        var rules = new List<SkillRuleSection>();

        foreach (var chunk in chunks)
        {
            if (chunk.SectionId == null || chunk.Heading == null)
            {
                continue;
            }

            var cleanBlock = UnwrapDisabledComment(chunk.RawText);
            var summary = ExtractSectionSummary(cleanBlock);
            rules.Add(new SkillRuleSection
            {
                Id = chunk.SectionId,
                Heading = chunk.Heading,
                HeadingLevel = chunk.HeadingLevel,
                Summary = summary,
                RawBlock = cleanBlock.Trim(),
                IsEnabled = chunk.IsEnabled,
                EstimatedTokens = EstimateTokens(cleanBlock)
            });
        }

        if (rules.Count == 0 && !string.IsNullOrWhiteSpace(body))
        {
            rules.Add(new SkillRuleSection
            {
                Id = "sec-0",
                Heading = "전체 지침 본문",
                HeadingLevel = 1,
                Summary = ExtractFallbackDescription(body),
                RawBlock = body.Trim(),
                IsEnabled = !body.TrimStart().StartsWith(DisabledStartMarker, StringComparison.Ordinal),
                EstimatedTokens = EstimateTokens(body)
            });
        }

        return rules;
    }

    private static string UnwrapDisabledComment(string raw)
    {
        var trimmed = raw.TrimStart();
        if (!trimmed.StartsWith(DisabledStartMarker, StringComparison.Ordinal))
        {
            return raw;
        }

        var startIdx = raw.IndexOf(DisabledStartMarker, StringComparison.Ordinal);
        var afterStart = raw.IndexOf('\n', startIdx);
        if (afterStart < 0)
        {
            return raw;
        }

        var endIdx = raw.LastIndexOf(DisabledEndMarker, StringComparison.Ordinal);
        if (endIdx < 0 || endIdx <= afterStart)
        {
            return raw;
        }

        var inner = raw[(afterStart + 1)..endIdx];
        var trailing = raw[(endIdx + DisabledEndMarker.Length)..];
        return inner.TrimEnd('\n') + (string.IsNullOrEmpty(trailing) ? "\n" : trailing);
    }

    private static (string Heading, int Level)? FindNextHeadingLine(string[] lines, int startIdx, int targetLevel)
    {
        for (int i = startIdx; i < Math.Min(lines.Length, startIdx + 3); i++)
        {
            var trimmed = lines[i].Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }
            return MatchHeading(lines[i], targetLevel);
        }
        return null;
    }

    private static (string Heading, int Level)? MatchHeading(string line, int targetLevel)
    {
        if (targetLevel == 2)
        {
            var m = HeadingH2Regex().Match(line);
            if (m.Success) return (m.Groups[1].Value.Trim(), 2);
        }
        else if (targetLevel == 3)
        {
            var m = HeadingH3Regex().Match(line);
            if (m.Success) return (m.Groups[1].Value.Trim(), 3);
        }
        else
        {
            var m = HeadingH1Regex().Match(line);
            if (m.Success) return (m.Groups[1].Value.Trim(), 1);
        }
        return null;
    }

    private static string ExtractSectionSummary(string sectionText)
    {
        var lines = sectionText.Split('\n')
            .Skip(1) // Skip heading line
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("```") && !l.StartsWith("---"))
            .Take(2)
            .ToArray();

        var joined = string.Join(" ", lines);
        joined = MarkdownCleanupRegex().Replace(joined, string.Empty).Trim();
        if (joined.Length > 140)
        {
            joined = joined[..137] + "...";
        }
        return string.IsNullOrWhiteSpace(joined) ? "세부 지침 섹션" : joined;
    }

    private static string ExtractFallbackDescription(string body)
    {
        var lines = body.Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#') && !l.StartsWith("```") && !l.StartsWith("<!--"))
            .Take(2)
            .ToArray();

        var joined = MarkdownCleanupRegex().Replace(string.Join(" ", lines), string.Empty).Trim();
        if (joined.Length > 180)
        {
            joined = joined[..177] + "...";
        }
        return string.IsNullOrWhiteSpace(joined) ? "설명이 등록되지 않은 스킬입니다." : joined;
    }

    private static string? GetString(Dictionary<string, object> map, string key)
    {
        if (map.TryGetValue(key, out var val) && val is string s && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }
        return null;
    }

    private static List<string> GetTags(Dictionary<string, object> map)
    {
        if (!map.TryGetValue("tags", out var val))
        {
            return new List<string>();
        }
        if (val is List<string> list)
        {
            return list;
        }
        if (val is string s)
        {
            return s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }
        return new List<string>();
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 &&
            ((value.StartsWith('"') && value.EndsWith('"')) || (value.StartsWith('\'') && value.EndsWith('\''))))
        {
            return value[1..^1];
        }
        return value;
    }

    [GeneratedRegex(@"^#\s+(.+)$")]
    private static partial Regex HeadingH1Regex();

    [GeneratedRegex(@"^##\s+(.+)$")]
    private static partial Regex HeadingH2Regex();

    [GeneratedRegex(@"^###\s+(.+)$")]
    private static partial Regex HeadingH3Regex();

    [GeneratedRegex(@"[*_`>#]")]
    private static partial Regex MarkdownCleanupRegex();
}
