using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Lyrics;

/// <summary>
/// Parses, offsets, serializes, and tracks active lines for LRC (standard and enhanced) time-synced lyrics.
/// App offset convention: +N ms = lyrics appear later, -N ms = lyrics appear earlier.
/// LRC [offset:] header convention is the inverse (+N = earlier, -N = later); any existing [offset:]
/// header is folded into timestamps on parse and removed so it is never written back out.
/// </summary>
public sealed partial class LrcParserService : ILrcParser
{
    // Matches one or more leading line timestamps: [mm:ss], [mm:ss.xx], [mm:ss.xxx], or [mm:ss:xx]
    private static readonly Regex LineTimestampRegex = new(
        @"\[(?<min>\d{1,3}):(?<sec>\d{2})(?:[\.:](?<frac>\d{1,3}))?\]",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    // Matches inline enhanced LRC timestamps: <mm:ss.xx>, <mm:ss.xxx>, or <mm:ss>
    private static readonly Regex InlineTimestampRegex = new(
        @"<(?<min>\d{1,3}):(?<sec>\d{2})(?:[\.:](?<frac>\d{1,3}))?>",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    // Matches metadata tags like [ar:Queen], [ti:Under Pressure], [offset:+300]
    private static readonly Regex MetadataTagRegex = new(
        @"^\s*\[(?<key>[a-zA-Z][a-zA-Z0-9_\-]*):(?<value>.*)\]\s*$",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    public LrcDocument Parse(string lrcText)
    {
        var doc = new LrcDocument();
        if (string.IsNullOrWhiteSpace(lrcText))
            return doc;

        var rawLines = lrcText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int? headerOffsetRawMs = null;
        var parsedEntries = new List<(TimeSpan Timestamp, int Order, string Text, List<LrcInlineSegment> InlineSegments)>();
        int orderCounter = 0;

        foreach (var rawLine in rawLines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            var trimmed = rawLine.Trim();

            // Check for leading timestamp(s) first so lines like [00:12.00] Text aren't mistaken for metadata
            var leadingTimestamps = ExtractLeadingTimestamps(trimmed, out string remainder);
            if (leadingTimestamps.Count > 0)
            {
                var (plainText, inlineSegments) = ParseInlineEnhancedText(remainder);
                foreach (var ts in leadingTimestamps)
                {
                    var clonedSegments = inlineSegments.Select(s => new LrcInlineSegment
                    {
                        Timestamp = s.Timestamp,
                        Text = s.Text
                    }).ToList();

                    parsedEntries.Add((ts, orderCounter++, plainText, clonedSegments));
                }
                continue;
            }

            // Otherwise check for metadata tag [key:value]
            var metaMatch = MetadataTagRegex.Match(trimmed);
            if (metaMatch.Success)
            {
                var key = metaMatch.Groups["key"].Value.Trim();
                var value = metaMatch.Groups["value"].Value.Trim();

                if (string.Equals(key, "offset", StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedHeaderOffset))
                    {
                        headerOffsetRawMs = parsedHeaderOffset;
                    }
                    // Intentionally do NOT add "offset" to MetadataTags so it is removed.
                }
                else
                {
                    doc.MetadataTags[key] = value;
                }
            }
        }

        // Fold any [offset:N] header into timestamps using app convention:
        // LRC [offset:+N] means lyrics appear earlier -> subtract N ms -> app FoldedOffsetMs = -N.
        // LRC [offset:-N] means lyrics appear later -> add N ms -> app FoldedOffsetMs = +N.
        int appFoldedOffsetMs = 0;
        if (headerOffsetRawMs.HasValue)
        {
            doc.HadOffsetHeader = true;
            appFoldedOffsetMs = -headerOffsetRawMs.Value;
            doc.FoldedOffsetMs = appFoldedOffsetMs;
        }

        var offsetDelta = TimeSpan.FromMilliseconds(appFoldedOffsetMs);

        var sortedLines = parsedEntries
            .Select(e =>
            {
                var shiftedTs = ClampNonNegative(e.Timestamp + offsetDelta);
                var shiftedInline = e.InlineSegments.Select(seg => new LrcInlineSegment
                {
                    Timestamp = seg.Timestamp.HasValue ? ClampNonNegative(seg.Timestamp.Value + offsetDelta) : null,
                    Text = seg.Text
                }).ToList();

                return (Timestamp: shiftedTs, e.Order, e.Text, InlineSegments: shiftedInline);
            })
            .OrderBy(e => e.Timestamp)
            .ThenBy(e => e.Order)
            .ToList();

        for (int i = 0; i < sortedLines.Count; i++)
        {
            var entry = sortedLines[i];
            doc.Lines.Add(new LrcLine
            {
                Index = i,
                Timestamp = entry.Timestamp,
                Text = entry.Text,
                InlineSegments = entry.InlineSegments
            });
        }

        return doc;
    }

    public LrcDocument ApplyOffset(LrcDocument document, int offsetMs)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new LrcDocument
        {
            FoldedOffsetMs = document.FoldedOffsetMs,
            HadOffsetHeader = document.HadOffsetHeader
        };

        foreach (var kvp in document.MetadataTags)
        {
            if (!string.Equals(kvp.Key, "offset", StringComparison.OrdinalIgnoreCase))
            {
                result.MetadataTags[kvp.Key] = kvp.Value;
            }
        }

        var delta = TimeSpan.FromMilliseconds(offsetMs);
        var shifted = document.Lines
            .Select((line, originalIndex) => (
                Timestamp: ClampNonNegative(line.Timestamp + delta),
                OriginalIndex: originalIndex,
                line.Text,
                InlineSegments: line.InlineSegments.Select(seg => new LrcInlineSegment
                {
                    Timestamp = seg.Timestamp.HasValue ? ClampNonNegative(seg.Timestamp.Value + delta) : null,
                    Text = seg.Text
                }).ToList()
            ))
            .OrderBy(x => x.Timestamp)
            .ThenBy(x => x.OriginalIndex)
            .ToList();

        for (int i = 0; i < shifted.Count; i++)
        {
            var item = shifted[i];
            result.Lines.Add(new LrcLine
            {
                Index = i,
                Timestamp = item.Timestamp,
                Text = item.Text,
                InlineSegments = item.InlineSegments
            });
        }

        return result;
    }

    public string Serialize(LrcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var sb = new StringBuilder();

        // Emit metadata tags (never emit [offset:])
        foreach (var kvp in document.MetadataTags)
        {
            if (string.Equals(kvp.Key, "offset", StringComparison.OrdinalIgnoreCase))
                continue;

            sb.Append('[').Append(kvp.Key).Append(':').Append(kvp.Value).AppendLine("]");
        }

        var orderedLines = document.Lines
            .Select((line, idx) => (Line: line, OriginalIndex: idx))
            .OrderBy(x => x.Line.Timestamp)
            .ThenBy(x => x.OriginalIndex);

        foreach (var entry in orderedLines)
        {
            var line = entry.Line;
            sb.Append('[').Append(FormatTimestamp(line.Timestamp)).Append(']');

            if (line.InlineSegments.Count > 0 && line.InlineSegments.Any(s => s.Timestamp.HasValue))
            {
                foreach (var seg in line.InlineSegments)
                {
                    if (seg.Timestamp.HasValue)
                    {
                        sb.Append('<').Append(FormatTimestamp(seg.Timestamp.Value)).Append('>');
                    }
                    sb.Append(seg.Text);
                }
            }
            else
            {
                sb.Append(line.Text);
            }

            sb.AppendLine();
        }

        return sb.ToString().TrimEnd('\r', '\n');
    }

    public bool IsTimeSynced(string? lyricsText)
    {
        if (string.IsNullOrWhiteSpace(lyricsText))
            return false;

        var lines = lyricsText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length < 7 || trimmed[0] != '[')
                continue;

            var match = LineTimestampRegex.Match(trimmed);
            if (match.Success && match.Index == 0)
                return true;
        }

        return false;
    }

    public int GetActiveLineIndex(LrcDocument document, TimeSpan playbackPosition, int previewOffsetMs = 0)
    {
        if (document == null || document.Lines.Count == 0)
            return -1;

        var offset = TimeSpan.FromMilliseconds(previewOffsetMs);
        int activeIndex = -1;

        for (int i = 0; i < document.Lines.Count; i++)
        {
            var effectiveTs = ClampNonNegative(document.Lines[i].Timestamp + offset);
            if (effectiveTs <= playbackPosition)
            {
                activeIndex = i;
            }
            else
            {
                break;
            }
        }

        return activeIndex;
    }

    /// <summary>
    /// Formats a TimeSpan as mm:ss.xx (centiseconds, clamped >= 00:00.00).
    /// </summary>
    public static string FormatTimestamp(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
            ts = TimeSpan.Zero;

        // Round total milliseconds to nearest 10 ms (centisecond)
        long totalCentiseconds = (long)Math.Round(ts.TotalMilliseconds / 10.0, MidpointRounding.AwayFromZero);
        long centiseconds = totalCentiseconds % 100;
        long totalSeconds = totalCentiseconds / 100;
        long seconds = totalSeconds % 60;
        long minutes = totalSeconds / 60;

        return string.Create(CultureInfo.InvariantCulture, $"{minutes:D2}:{seconds:D2}.{centiseconds:D2}");
    }

    private static List<TimeSpan> ExtractLeadingTimestamps(string line, out string remainder)
    {
        var timestamps = new List<TimeSpan>();
        int pos = 0;

        while (pos < line.Length)
        {
            while (pos < line.Length && char.IsWhiteSpace(line[pos]))
                pos++;

            if (pos >= line.Length || line[pos] != '[')
                break;

            var match = LineTimestampRegex.Match(line, pos);
            if (!match.Success || match.Index != pos)
                break;

            if (TryParseTimestampGroups(match, out var ts))
            {
                timestamps.Add(ts);
                pos = match.Index + match.Length;
            }
            else
            {
                break;
            }
        }

        remainder = pos < line.Length ? line[pos..].TrimStart() : string.Empty;
        return timestamps;
    }

    private static (string PlainText, List<LrcInlineSegment> Segments) ParseInlineEnhancedText(string content)
    {
        var matches = InlineTimestampRegex.Matches(content);
        if (matches.Count == 0)
            return (content, new List<LrcInlineSegment>());

        var segments = new List<LrcInlineSegment>();
        var plainBuilder = new StringBuilder(content.Length);
        int cursor = 0;

        for (int i = 0; i < matches.Count; i++)
        {
            var match = matches[i];

            // Leading text before the first inline timestamp
            if (match.Index > cursor)
            {
                var leading = content[cursor..match.Index];
                segments.Add(new LrcInlineSegment { Timestamp = null, Text = leading });
                plainBuilder.Append(leading);
            }

            int textStart = match.Index + match.Length;
            int textEnd = (i + 1 < matches.Count) ? matches[i + 1].Index : content.Length;
            var segText = textEnd > textStart ? content[textStart..textEnd] : string.Empty;

            TryParseTimestampGroups(match, out var segTs);
            segments.Add(new LrcInlineSegment
            {
                Timestamp = segTs,
                Text = segText
            });
            plainBuilder.Append(segText);
            cursor = textEnd;
        }

        return (plainBuilder.ToString(), segments);
    }

    private static bool TryParseTimestampGroups(Match match, out TimeSpan timestamp)
    {
        timestamp = TimeSpan.Zero;

        if (!int.TryParse(match.Groups["min"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int min))
            return false;
        if (!int.TryParse(match.Groups["sec"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sec))
            return false;

        int ms = 0;
        var fracGroup = match.Groups["frac"];
        if (fracGroup.Success && fracGroup.Length > 0)
        {
            var fracStr = fracGroup.Value;
            if (!int.TryParse(fracStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fracVal))
                return false;

            ms = fracStr.Length switch
            {
                1 => fracVal * 100,
                2 => fracVal * 10,
                3 => fracVal,
                _ => fracVal
            };
        }

        timestamp = new TimeSpan(0, 0, min, sec, ms);
        return true;
    }

    private static TimeSpan ClampNonNegative(TimeSpan ts) => ts < TimeSpan.Zero ? TimeSpan.Zero : ts;
}
