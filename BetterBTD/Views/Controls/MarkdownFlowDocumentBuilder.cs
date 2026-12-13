using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;

namespace BetterBTD.Views.Controls;

public static class MarkdownFlowDocumentBuilder
{
    private static readonly FontFamily CodeFontFamily = new("Consolas, Cascadia Mono, Courier New");
    private static readonly Regex HeadingRegex = new(@"^\s{0,3}(#{1,6})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex ThematicBreakRegex = new(@"^\s{0,3}(?:(\*\s*){3,}|(-\s*){3,}|(_\s*){3,})$", RegexOptions.Compiled);
    private static readonly Regex FenceStartRegex = new(@"^\s{0,3}(`{3,}|~{3,})(.*)$", RegexOptions.Compiled);
    private static readonly Regex UnorderedListRegex = new(@"^(\s*)([-*+])\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex OrderedListRegex = new(@"^(\s*)(\d+)[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TaskListPrefixRegex = new(@"^\[([ xX])\]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex BareUrlRegex = new(@"^https?://[^\s<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TableSeparatorCellRegex = new(@"^:?-{3,}:?$", RegexOptions.Compiled);

    public static FlowDocument Build(string? markdown, Action<Uri>? onLinkNavigate = null)
    {
        var navigateHandler = onLinkNavigate ?? OpenExternalUri;
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            LineHeight = 20,
            TextAlignment = TextAlignment.Left
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");

        if (string.IsNullOrWhiteSpace(markdown))
        {
            return document;
        }

        var normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        ParseBlocks(lines, 0, lines.Length, document.Blocks, navigateHandler);

        return document;
    }

    internal static bool IsAllowedExternalUri(Uri? uri)
    {
        return uri is not null &&
               uri.IsAbsoluteUri &&
               (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

    private static void ParseBlocks(
        string[] lines,
        int startIndex,
        int endIndex,
        BlockCollection targetBlocks,
        Action<Uri> onLinkNavigate)
    {
        var index = startIndex;
        while (index < endIndex)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                index++;
                continue;
            }

            if (TryParseFencedCodeBlock(lines, ref index, endIndex, out var codeBlock))
            {
                targetBlocks.Add(codeBlock);
                continue;
            }

            if (TryParseHeading(line, onLinkNavigate, out var headingBlock))
            {
                targetBlocks.Add(headingBlock);
                index++;
                continue;
            }

            if (ThematicBreakRegex.IsMatch(line))
            {
                targetBlocks.Add(CreateThematicBreak());
                index++;
                continue;
            }

            if (IsBlockQuoteLine(line))
            {
                targetBlocks.Add(ParseBlockQuote(lines, ref index, endIndex, onLinkNavigate));
                continue;
            }

            if (TryParseTable(lines, ref index, endIndex, onLinkNavigate, out var tableBlock))
            {
                targetBlocks.Add(tableBlock);
                continue;
            }

            if (TryMatchListItem(line, out _, out _, out _, out _))
            {
                targetBlocks.Add(ParseList(lines, ref index, endIndex, onLinkNavigate));
                continue;
            }

            targetBlocks.Add(ParseParagraph(lines, ref index, endIndex, onLinkNavigate));
        }
    }

    private static bool TryParseFencedCodeBlock(
        string[] lines,
        ref int index,
        int endIndex,
        [NotNullWhen(true)] out Block? block)
    {
        var match = FenceStartRegex.Match(lines[index]);
        if (!match.Success)
        {
            block = null;
            return false;
        }

        var fenceMarker = match.Groups[1].Value;
        var fenceChar = fenceMarker[0];
        var fenceLength = fenceMarker.Length;

        index++;
        var codeLines = new List<string>();
        while (index < endIndex)
        {
            var current = lines[index];
            if (IsClosingFence(current, fenceChar, fenceLength))
            {
                index++;
                break;
            }

            codeLines.Add(current);
            index++;
        }

        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 4, 0, 10),
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            FontFamily = CodeFontFamily,
            FontSize = 12,
            LineHeight = 18
        };
        paragraph.SetResourceReference(Block.BackgroundProperty, "ControlFillColorSecondaryBrush");
        paragraph.SetResourceReference(Block.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
        paragraph.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");

        for (var i = 0; i < codeLines.Count; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            paragraph.Inlines.Add(new Run(codeLines[i]));
        }

        block = paragraph;
        return true;
    }

    private static bool IsClosingFence(string line, char fenceChar, int minLength)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < minLength)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (ch != fenceChar)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseHeading(string line, Action<Uri> onLinkNavigate, [NotNullWhen(true)] out Block? block)
    {
        var match = HeadingRegex.Match(line);
        if (!match.Success)
        {
            block = null;
            return false;
        }

        var level = match.Groups[1].Value.Length;
        var content = match.Groups[2].Value.Trim();
        content = TrimTrailingHeadingHashes(content);

        var (fontSize, topMargin, bottomMargin, showUnderline) = level switch
        {
            1 => (18.0, 12.0, 8.0, true),
            2 => (16.0, 12.0, 6.0, true),
            3 => (14.5, 10.0, 6.0, false),
            4 => (13.5, 8.0, 4.0, false),
            5 => (13.0, 8.0, 4.0, false),
            _ => (12.5, 6.0, 4.0, false)
        };

        var paragraph = new Paragraph
        {
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, topMargin, 0, bottomMargin),
            LineHeight = fontSize + 6
        };
        paragraph.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");

        if (showUnderline)
        {
            paragraph.Padding = new Thickness(0, 0, 0, 4);
            paragraph.BorderThickness = new Thickness(0, 0, 0, 1);
            paragraph.SetResourceReference(Block.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
        }

        AppendInlines(paragraph.Inlines, content, onLinkNavigate);
        block = paragraph;
        return true;
    }

    private static string TrimTrailingHeadingHashes(string text)
    {
        var trimmed = text.TrimEnd();
        var hashIndex = trimmed.Length;
        while (hashIndex > 0 && trimmed[hashIndex - 1] == '#')
        {
            hashIndex--;
        }

        if (hashIndex < trimmed.Length && (hashIndex == 0 || char.IsWhiteSpace(trimmed[hashIndex - 1])))
        {
            return trimmed[..hashIndex].TrimEnd();
        }

        return trimmed;
    }

    private static Block CreateThematicBreak()
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 8, 0, 8),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1,
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        paragraph.SetResourceReference(Block.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
        return paragraph;
    }

    private static bool IsBlockQuoteLine(string line)
    {
        var trimmedStart = line.TrimStart();
        return trimmedStart.StartsWith('>');
    }

    private static Block ParseBlockQuote(
        string[] lines,
        ref int index,
        int endIndex,
        Action<Uri> onLinkNavigate)
    {
        var innerLines = new List<string>();
        while (index < endIndex && IsBlockQuoteLine(lines[index]))
        {
            var trimmedStart = lines[index].TrimStart();
            var content = trimmedStart.Length > 1 ? trimmedStart[1..] : string.Empty;
            if (content.StartsWith(' '))
            {
                content = content[1..];
            }

            innerLines.Add(content);
            index++;
        }

        var section = new Section
        {
            Margin = new Thickness(0, 4, 0, 8),
            Padding = new Thickness(10, 4, 8, 4),
            BorderThickness = new Thickness(3, 0, 0, 0)
        };
        section.SetResourceReference(Block.BackgroundProperty, "ControlFillColorSecondaryBrush");
        section.SetResourceReference(Block.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
        section.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");

        var innerArray = innerLines.ToArray();
        ParseBlocks(innerArray, 0, innerArray.Length, section.Blocks, onLinkNavigate);
        return section;
    }

    private static bool TryParseTable(
        string[] lines,
        ref int index,
        int endIndex,
        Action<Uri> onLinkNavigate,
        [NotNullWhen(true)] out Block? block)
    {
        if (index + 1 >= endIndex || !lines[index].Contains('|'))
        {
            block = null;
            return false;
        }

        var headerCells = SplitTableRow(lines[index]);
        var separatorCells = SplitTableRow(lines[index + 1]);
        if (headerCells.Count == 0 || separatorCells.Count != headerCells.Count)
        {
            block = null;
            return false;
        }

        var alignments = new List<TextAlignment>(separatorCells.Count);
        foreach (var cell in separatorCells)
        {
            var trimmed = cell.Trim();
            if (!TableSeparatorCellRegex.IsMatch(trimmed))
            {
                block = null;
                return false;
            }

            var startsColon = trimmed.StartsWith(':');
            var endsColon = trimmed.EndsWith(':');
            alignments.Add(startsColon && endsColon
                ? TextAlignment.Center
                : endsColon
                    ? TextAlignment.Right
                    : TextAlignment.Left);
        }

        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 4, 0, 10),
            BorderThickness = new Thickness(1)
        };
        table.SetResourceReference(Block.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");

        for (var c = 0; c < headerCells.Count; c++)
        {
            table.Columns.Add(new TableColumn());
        }

        var headerGroup = new TableRowGroup();
        var headerRow = new TableRow();
        headerRow.SetResourceReference(TableRow.BackgroundProperty, "ControlFillColorSecondaryBrush");
        for (var c = 0; c < headerCells.Count; c++)
        {
            var cellParagraph = new Paragraph
            {
                Margin = new Thickness(0),
                FontWeight = FontWeights.SemiBold,
                TextAlignment = alignments[c]
            };
            AppendInlines(cellParagraph.Inlines, headerCells[c].Trim(), onLinkNavigate);
            var cell = new TableCell(cellParagraph)
            {
                Padding = new Thickness(8, 5, 8, 5),
                BorderThickness = new Thickness(0, 0, c < headerCells.Count - 1 ? 1 : 0, 1)
            };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
            headerRow.Cells.Add(cell);
        }

        headerGroup.Rows.Add(headerRow);
        table.RowGroups.Add(headerGroup);

        index += 2;
        var bodyGroup = new TableRowGroup();
        while (index < endIndex && !string.IsNullOrWhiteSpace(lines[index]) && lines[index].Contains('|'))
        {
            if (IsBlockBoundary(lines, index, endIndex, allowTable: false))
            {
                break;
            }

            var rowCells = SplitTableRow(lines[index]);
            var row = new TableRow();
            for (var c = 0; c < headerCells.Count; c++)
            {
                var cellText = c < rowCells.Count ? rowCells[c].Trim() : string.Empty;
                var cellParagraph = new Paragraph
                {
                    Margin = new Thickness(0),
                    TextAlignment = alignments[c]
                };
                AppendInlines(cellParagraph.Inlines, cellText, onLinkNavigate);
                var cell = new TableCell(cellParagraph)
                {
                    Padding = new Thickness(8, 5, 8, 5),
                    BorderThickness = new Thickness(0, 0, c < headerCells.Count - 1 ? 1 : 0, 1)
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "ControlStrokeColorSecondaryBrush");
                row.Cells.Add(cell);
            }

            bodyGroup.Rows.Add(row);
            index++;
        }

        if (bodyGroup.Rows.Count > 0)
        {
            table.RowGroups.Add(bodyGroup);
        }

        block = table;
        return true;
    }

    private static List<string> SplitTableRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|') && !trimmed.EndsWith(@"\|", StringComparison.Ordinal))
        {
            trimmed = trimmed[..^1];
        }

        var cells = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '\\' && i + 1 < trimmed.Length && trimmed[i + 1] == '|')
            {
                current.Append('|');
                i++;
                continue;
            }

            if (trimmed[i] == '|')
            {
                cells.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(trimmed[i]);
        }

        cells.Add(current.ToString());
        return cells;
    }

    private static List ParseList(
        string[] lines,
        ref int index,
        int endIndex,
        Action<Uri> onLinkNavigate)
    {
        TryMatchListItem(lines[index], out var baseIndent, out var isOrdered, out var startIndex, out _);
        return ParseListAtIndent(lines, ref index, endIndex, baseIndent, isOrdered, startIndex, 0, onLinkNavigate);
    }

    private static List ParseListAtIndent(
        string[] lines,
        ref int index,
        int endIndex,
        int baseIndent,
        bool isOrdered,
        int startIndex,
        int depth,
        Action<Uri> onLinkNavigate)
    {
        var list = new List
        {
            Margin = depth == 0 ? new Thickness(0, 2, 0, 8) : new Thickness(0, 2, 0, 2),
            Padding = new Thickness(20, 0, 0, 0),
            MarkerStyle = isOrdered
                ? TextMarkerStyle.Decimal
                : depth switch
                {
                    0 => TextMarkerStyle.Disc,
                    1 => TextMarkerStyle.Circle,
                    _ => TextMarkerStyle.Square
                }
        };

        if (isOrdered && startIndex > 0)
        {
            list.StartIndex = startIndex;
        }

        while (index < endIndex)
        {
            if (string.IsNullOrWhiteSpace(lines[index]))
            {
                // Peek ahead to see if the list continues after a single blank line
                if (index + 1 < endIndex &&
                    TryMatchListItem(lines[index + 1], out var nextIndent, out var nextOrdered, out _, out _) &&
                    nextIndent >= baseIndent &&
                    (nextIndent > baseIndent || nextOrdered == isOrdered))
                {
                    index++;
                    continue;
                }

                break;
            }

            if (!TryMatchListItem(lines[index], out var itemIndent, out var itemOrdered, out var itemNumber, out var itemContent))
            {
                break;
            }

            if (itemIndent < baseIndent)
            {
                break;
            }

            if (itemIndent == baseIndent && itemOrdered != isOrdered)
            {
                break;
            }

            if (itemIndent > baseIndent)
            {
                var nestedList = ParseListAtIndent(
                    lines,
                    ref index,
                    endIndex,
                    itemIndent,
                    itemOrdered,
                    itemNumber,
                    depth + 1,
                    onLinkNavigate);

                if (list.ListItems.LastListItem is { } parentItem)
                {
                    parentItem.Blocks.Add(nestedList);
                }
                else
                {
                    var wrapperItem = new ListItem();
                    wrapperItem.Blocks.Add(nestedList);
                    list.ListItems.Add(wrapperItem);
                }

                continue;
            }

            index++;
            var itemParagraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 3)
            };

            var taskMatch = TaskListPrefixRegex.Match(itemContent);
            if (taskMatch.Success)
            {
                var isChecked = !string.Equals(taskMatch.Groups[1].Value, " ", StringComparison.Ordinal);
                itemParagraph.Inlines.Add(new Run(isChecked ? "☑ " : "☐ "));
                itemContent = taskMatch.Groups[2].Value;
            }

            AppendInlines(itemParagraph.Inlines, itemContent, onLinkNavigate);

            // Collect indented continuation lines belonging to this list item
            while (index < endIndex && !string.IsNullOrWhiteSpace(lines[index]))
            {
                if (TryMatchListItem(lines[index], out _, out _, out _, out _) ||
                    IsBlockBoundary(lines, index, endIndex, allowTable: true))
                {
                    break;
                }

                var leadingSpaces = CountLeadingSpaces(lines[index]);
                if (leadingSpaces <= baseIndent)
                {
                    break;
                }

                itemParagraph.Inlines.Add(new LineBreak());
                AppendInlines(itemParagraph.Inlines, lines[index].Trim(), onLinkNavigate);
                index++;
            }

            var listItem = new ListItem(itemParagraph);
            list.ListItems.Add(listItem);
        }

        return list;
    }

    private static bool TryMatchListItem(
        string line,
        out int indent,
        out bool isOrdered,
        out int number,
        out string content)
    {
        var unorderedMatch = UnorderedListRegex.Match(line);
        if (unorderedMatch.Success)
        {
            indent = ComputeIndentWidth(unorderedMatch.Groups[1].Value);
            isOrdered = false;
            number = 1;
            content = unorderedMatch.Groups[3].Value;
            return true;
        }

        var orderedMatch = OrderedListRegex.Match(line);
        if (orderedMatch.Success)
        {
            indent = ComputeIndentWidth(orderedMatch.Groups[1].Value);
            isOrdered = true;
            number = int.TryParse(orderedMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 1;
            content = orderedMatch.Groups[3].Value;
            return true;
        }

        indent = 0;
        isOrdered = false;
        number = 1;
        content = string.Empty;
        return false;
    }

    private static int ComputeIndentWidth(string whitespace)
    {
        var width = 0;
        foreach (var ch in whitespace)
        {
            width += ch == '\t' ? 4 : 1;
        }

        return width;
    }

    private static int CountLeadingSpaces(string line)
    {
        var count = 0;
        foreach (var ch in line)
        {
            if (ch == ' ')
            {
                count++;
            }
            else if (ch == '\t')
            {
                count += 4;
            }
            else
            {
                break;
            }
        }

        return count;
    }

    private static Block ParseParagraph(
        string[] lines,
        ref int index,
        int endIndex,
        Action<Uri> onLinkNavigate)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 8)
        };

        var isFirstLine = true;
        while (index < endIndex && !string.IsNullOrWhiteSpace(lines[index]))
        {
            if (!isFirstLine && IsBlockBoundary(lines, index, endIndex, allowTable: true))
            {
                break;
            }

            if (!isFirstLine)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            AppendInlines(paragraph.Inlines, lines[index].TrimEnd(), onLinkNavigate);
            isFirstLine = false;
            index++;
        }

        return paragraph;
    }

    private static bool IsBlockBoundary(string[] lines, int index, int endIndex, bool allowTable)
    {
        var line = lines[index];
        if (FenceStartRegex.IsMatch(line) ||
            HeadingRegex.IsMatch(line) ||
            ThematicBreakRegex.IsMatch(line) ||
            IsBlockQuoteLine(line) ||
            TryMatchListItem(line, out _, out _, out _, out _))
        {
            return true;
        }

        if (allowTable && index + 1 < endIndex && line.Contains('|'))
        {
            var headerCells = SplitTableRow(line);
            var separatorCells = SplitTableRow(lines[index + 1]);
            if (headerCells.Count > 0 &&
                separatorCells.Count == headerCells.Count &&
                separatorCells.All(cell => TableSeparatorCellRegex.IsMatch(cell.Trim())))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendInlines(
        InlineCollection target,
        string text,
        Action<Uri> onLinkNavigate)
    {
        var plainBuffer = new StringBuilder();
        var index = 0;

        void FlushPlain()
        {
            if (plainBuffer.Length > 0)
            {
                target.Add(new Run(plainBuffer.ToString()));
                plainBuffer.Clear();
            }
        }

        while (index < text.Length)
        {
            var ch = text[index];

            // Backslash escape
            if (ch == '\\' && index + 1 < text.Length && IsEscapablePunctuation(text[index + 1]))
            {
                plainBuffer.Append(text[index + 1]);
                index += 2;
                continue;
            }

            // Inline code
            if (ch == '`' && TryParseInlineCode(text, ref index, out var codeSpan))
            {
                FlushPlain();
                target.Add(codeSpan);
                continue;
            }

            // Image syntax: ![alt](url) -> graceful link or alt text
            if (ch == '!' && index + 1 < text.Length && text[index + 1] == '[' &&
                TryParseLinkOrImage(text, ref index, isImage: true, onLinkNavigate, out var imageInline))
            {
                FlushPlain();
                target.Add(imageInline);
                continue;
            }

            // Link syntax: [label](url)
            if (ch == '[' && TryParseLinkOrImage(text, ref index, isImage: false, onLinkNavigate, out var linkInline))
            {
                FlushPlain();
                target.Add(linkInline);
                continue;
            }

            // Autolink: <https://...>
            if (ch == '<' && TryParseAutoLink(text, ref index, onLinkNavigate, out var autoLink))
            {
                FlushPlain();
                target.Add(autoLink);
                continue;
            }

            // Bare URL: https://... or http://...
            if ((ch == 'h' || ch == 'H') &&
                (index == 0 || !char.IsLetterOrDigit(text[index - 1])) &&
                TryParseBareUrl(text, ref index, onLinkNavigate, out var bareUrlInline))
            {
                FlushPlain();
                target.Add(bareUrlInline);
                continue;
            }

            // Strikethrough: ~~text~~
            if (ch == '~' && TryParseDelimitedSpan(text, ref index, "~~", out var strikeInner))
            {
                FlushPlain();
                var span = new Span
                {
                    TextDecorations = TextDecorations.Strikethrough
                };
                AppendInlines(span.Inlines, strikeInner, onLinkNavigate);
                target.Add(span);
                continue;
            }

            // Bold + Italic: ***text*** or ___text___
            if ((ch == '*' || ch == '_') &&
                TryParseEmphasis(text, ref index, ch, 3, out var boldItalicInner))
            {
                FlushPlain();
                var bold = new Bold();
                var italic = new Italic();
                AppendInlines(italic.Inlines, boldItalicInner, onLinkNavigate);
                bold.Inlines.Add(italic);
                target.Add(bold);
                continue;
            }

            // Bold: **text** or __text__
            if ((ch == '*' || ch == '_') &&
                TryParseEmphasis(text, ref index, ch, 2, out var boldInner))
            {
                FlushPlain();
                var bold = new Bold();
                AppendInlines(bold.Inlines, boldInner, onLinkNavigate);
                target.Add(bold);
                continue;
            }

            // Italic: *text* or _text_
            if ((ch == '*' || ch == '_') &&
                TryParseEmphasis(text, ref index, ch, 1, out var italicInner))
            {
                FlushPlain();
                var italic = new Italic();
                AppendInlines(italic.Inlines, italicInner, onLinkNavigate);
                target.Add(italic);
                continue;
            }

            plainBuffer.Append(ch);
            index++;
        }

        FlushPlain();
    }

    private static bool IsEscapablePunctuation(char ch)
    {
        return ch is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')'
            or '#' or '+' or '-' or '.' or '!' or '|' or '~' or '>' or '<';
    }

    private static bool TryParseInlineCode(string text, ref int index, [NotNullWhen(true)] out Inline? inline)
    {
        var tickCount = 0;
        while (index + tickCount < text.Length && text[index + tickCount] == '`')
        {
            tickCount++;
        }

        var marker = new string('`', tickCount);
        var contentStart = index + tickCount;
        var closeIndex = text.IndexOf(marker, contentStart, StringComparison.Ordinal);
        while (closeIndex >= 0)
        {
            var afterClose = closeIndex + tickCount;
            if (afterClose >= text.Length || text[afterClose] != '`')
            {
                var codeText = text[contentStart..closeIndex];
                if (codeText.Length >= 2 && codeText[0] == ' ' && codeText[^1] == ' ' && !string.IsNullOrWhiteSpace(codeText))
                {
                    codeText = codeText[1..^1];
                }

                var span = new Span(new Run(codeText))
                {
                    FontFamily = CodeFontFamily,
                    FontSize = 12
                };
                span.SetResourceReference(TextElement.BackgroundProperty, "ControlFillColorSecondaryBrush");
                inline = span;
                index = afterClose;
                return true;
            }

            closeIndex = text.IndexOf(marker, afterClose, StringComparison.Ordinal);
        }

        inline = null;
        return false;
    }

    private static bool TryParseLinkOrImage(
        string text,
        ref int index,
        bool isImage,
        Action<Uri> onLinkNavigate,
        [NotNullWhen(true)] out Inline? inline)
    {
        var bracketStart = isImage ? index + 1 : index;
        var closeBracket = FindMatchingBracket(text, bracketStart);
        if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(')
        {
            inline = null;
            return false;
        }

        var closeParen = FindMatchingParenthesis(text, closeBracket + 1);
        if (closeParen < 0)
        {
            inline = null;
            return false;
        }

        var label = text[(bracketStart + 1)..closeBracket];
        var rawDestination = text[(closeBracket + 2)..closeParen].Trim();
        var urlText = ExtractLinkDestination(rawDestination);

        index = closeParen + 1;

        if (Uri.TryCreate(urlText, UriKind.Absolute, out var uri) && IsAllowedExternalUri(uri))
        {
            var hyperlink = CreateHyperlink(uri, onLinkNavigate);
            if (isImage)
            {
                var displayLabel = string.IsNullOrWhiteSpace(label) ? uri.AbsoluteUri : label;
                hyperlink.Inlines.Add(new Run(displayLabel));
            }
            else if (string.IsNullOrEmpty(label))
            {
                hyperlink.Inlines.Add(new Run(uri.AbsoluteUri));
            }
            else
            {
                AppendInlines(hyperlink.Inlines, label, onLinkNavigate);
            }

            inline = hyperlink;
            return true;
        }

        var fallbackText = string.IsNullOrEmpty(label) ? urlText : label;
        inline = new Run(fallbackText);
        return true;
    }

    private static int FindMatchingBracket(string text, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '[')
            {
                depth++;
            }
            else if (text[i] == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static int FindMatchingParenthesis(string text, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string ExtractLinkDestination(string rawDestination)
    {
        if (string.IsNullOrWhiteSpace(rawDestination))
        {
            return string.Empty;
        }

        if (rawDestination.StartsWith('<'))
        {
            var endAngle = rawDestination.IndexOf('>');
            if (endAngle > 1)
            {
                return rawDestination[1..endAngle].Trim();
            }
        }

        var whitespaceIndex = rawDestination.IndexOfAny([' ', '\t']);
        return whitespaceIndex > 0 ? rawDestination[..whitespaceIndex] : rawDestination;
    }

    private static bool TryParseAutoLink(
        string text,
        ref int index,
        Action<Uri> onLinkNavigate,
        [NotNullWhen(true)] out Inline? inline)
    {
        var closeAngle = text.IndexOf('>', index + 1);
        if (closeAngle <= index + 1)
        {
            inline = null;
            return false;
        }

        var candidate = text[(index + 1)..closeAngle].Trim();
        if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && IsAllowedExternalUri(uri))
        {
            var hyperlink = CreateHyperlink(uri, onLinkNavigate);
            hyperlink.Inlines.Add(new Run(candidate));
            inline = hyperlink;
            index = closeAngle + 1;
            return true;
        }

        inline = null;
        return false;
    }

    private static bool TryParseBareUrl(
        string text,
        ref int index,
        Action<Uri> onLinkNavigate,
        [NotNullWhen(true)] out Inline? inline)
    {
        var match = BareUrlRegex.Match(text[index..]);
        if (!match.Success)
        {
            inline = null;
            return false;
        }

        var candidate = TrimTrailingUrlPunctuation(match.Value);
        if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && IsAllowedExternalUri(uri))
        {
            var hyperlink = CreateHyperlink(uri, onLinkNavigate);
            hyperlink.Inlines.Add(new Run(candidate));
            inline = hyperlink;
            index += candidate.Length;
            return true;
        }

        inline = null;
        return false;
    }

    private static string TrimTrailingUrlPunctuation(string url)
    {
        var end = url.Length;
        while (end > 0)
        {
            var last = url[end - 1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?')
            {
                end--;
                continue;
            }

            if (last == ')' && CountChar(url, end, ')') > CountChar(url, end, '('))
            {
                end--;
                continue;
            }

            if (last == ']' && CountChar(url, end, ']') > CountChar(url, end, '['))
            {
                end--;
                continue;
            }

            break;
        }

        return url[..end];
    }

    private static int CountChar(string value, int length, char target)
    {
        var count = 0;
        for (var i = 0; i < length; i++)
        {
            if (value[i] == target)
            {
                count++;
            }
        }

        return count;
    }

    private static bool TryParseDelimitedSpan(string text, ref int index, string delimiter, out string innerText)
    {
        if (!text.AsSpan(index).StartsWith(delimiter, StringComparison.Ordinal))
        {
            innerText = string.Empty;
            return false;
        }

        var contentStart = index + delimiter.Length;
        if (contentStart >= text.Length || char.IsWhiteSpace(text[contentStart]))
        {
            innerText = string.Empty;
            return false;
        }

        var closeIndex = text.IndexOf(delimiter, contentStart, StringComparison.Ordinal);
        if (closeIndex <= contentStart || char.IsWhiteSpace(text[closeIndex - 1]))
        {
            innerText = string.Empty;
            return false;
        }

        innerText = text[contentStart..closeIndex];
        index = closeIndex + delimiter.Length;
        return true;
    }

    private static bool TryParseEmphasis(
        string text,
        ref int index,
        char markerChar,
        int markerLength,
        out string innerText)
    {
        var marker = new string(markerChar, markerLength);
        if (!text.AsSpan(index).StartsWith(marker, StringComparison.Ordinal))
        {
            innerText = string.Empty;
            return false;
        }

        // For underscore emphasis, avoid matching inside snake_case identifiers
        if (markerChar == '_' && index > 0 && char.IsLetterOrDigit(text[index - 1]))
        {
            innerText = string.Empty;
            return false;
        }

        var contentStart = index + markerLength;
        if (contentStart >= text.Length || char.IsWhiteSpace(text[contentStart]) || text[contentStart] == markerChar)
        {
            innerText = string.Empty;
            return false;
        }

        var searchFrom = contentStart;
        while (searchFrom < text.Length)
        {
            var closeIndex = text.IndexOf(marker, searchFrom, StringComparison.Ordinal);
            if (closeIndex < 0)
            {
                break;
            }

            var afterClose = closeIndex + markerLength;
            var validClosingBoundary = closeIndex > contentStart &&
                                       !char.IsWhiteSpace(text[closeIndex - 1]) &&
                                       (markerChar != '_' || afterClose >= text.Length || !char.IsLetterOrDigit(text[afterClose]));

            if (validClosingBoundary)
            {
                innerText = text[contentStart..closeIndex];
                index = afterClose;
                return true;
            }

            searchFrom = closeIndex + 1;
        }

        innerText = string.Empty;
        return false;
    }

    private static Hyperlink CreateHyperlink(Uri uri, Action<Uri> onLinkNavigate)
    {
        var hyperlink = new Hyperlink
        {
            NavigateUri = uri,
            ToolTip = uri.AbsoluteUri
        };
        hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        hyperlink.RequestNavigate += (_, e) =>
        {
            if (IsAllowedExternalUri(e.Uri))
            {
                onLinkNavigate(e.Uri);
                e.Handled = true;
            }
        };
        return hyperlink;
    }

    private static void OpenExternalUri(Uri uri)
    {
        if (!IsAllowedExternalUri(uri))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Win32Exception)
        {
            // Best-effort browser launch from dialog links.
        }
        catch (InvalidOperationException)
        {
            // Best-effort browser launch from dialog links.
        }
    }
}
