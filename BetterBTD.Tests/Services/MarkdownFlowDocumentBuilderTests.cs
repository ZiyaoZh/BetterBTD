using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using BetterBTD.Views.Controls;

namespace BetterBTD.Tests.Services;

public sealed class MarkdownFlowDocumentBuilderTests
{
    [Fact]
    public void Build_HeadingsAndInlineFormatting_ProducesStructuredFlowDocument()
    {
        RunInSta(() =>
        {
            const string markdown = """
                # Release v0.2.0
                ## Highlights
                ### Details

                Supports **bold**, *italic*, ***both***, ~~strike~~, `inline_code`, and snake_case_name plus \*escaped\*.
                """;

            var document = MarkdownFlowDocumentBuilder.Build(markdown);
            var blocks = document.Blocks.ToList();

            Assert.Equal(4, blocks.Count);
            var h1 = Assert.IsType<Paragraph>(blocks[0]);
            var h2 = Assert.IsType<Paragraph>(blocks[1]);
            var h3 = Assert.IsType<Paragraph>(blocks[2]);
            Assert.True(h1.FontSize > h2.FontSize);
            Assert.True(h2.FontSize > h3.FontSize);
            Assert.Equal(FontWeights.SemiBold, h1.FontWeight);
            Assert.Equal("Release v0.2.0", GetPlainText(h1));

            var body = Assert.IsType<Paragraph>(blocks[3]);
            var inlines = body.Inlines.ToList();
            Assert.Contains(inlines, inline => inline is Bold bold && GetPlainText(bold) == "bold");
            Assert.Contains(inlines, inline => inline is Italic italic && GetPlainText(italic) == "italic");
            Assert.Contains(inlines, inline => inline is Bold bold && bold.Inlines.FirstInline is Italic && GetPlainText(bold) == "both");
            Assert.Contains(inlines, inline => inline is Span span && span.TextDecorations == TextDecorations.Strikethrough && GetPlainText(span) == "strike");
            Assert.Contains(inlines, inline => inline is Span span && span.FontFamily.Source.Contains("Consolas", StringComparison.OrdinalIgnoreCase) && GetPlainText(span) == "inline_code");
            Assert.Contains("snake_case_name", GetPlainText(body));
            Assert.Contains("*escaped*", GetPlainText(body));
            Assert.DoesNotContain(inlines, inline => inline is Italic italic && GetPlainText(italic) == "case");
        });
    }

    [Fact]
    public void Build_LinksAndUnsafeSchemes_AllowsOnlyHttpAndHttps()
    {
        RunInSta(() =>
        {
            const string markdown = """
                See [GitHub](https://github.com/ZiyaoZh/BetterBTD), <https://example.com/docs>, and https://example.com/changelog.
                Unsafe [file](file:///C:/Windows/notepad.exe) and [script](javascript:alert(1)).
                """;

            var document = MarkdownFlowDocumentBuilder.Build(markdown);
            var paragraph = Assert.IsType<Paragraph>(Assert.Single(document.Blocks));
            var hyperlinks = paragraph.Inlines.OfType<Hyperlink>().ToList();

            Assert.Equal(3, hyperlinks.Count);
            Assert.Equal(new Uri("https://github.com/ZiyaoZh/BetterBTD"), hyperlinks[0].NavigateUri);
            Assert.Equal("GitHub", GetPlainText(hyperlinks[0]));
            Assert.Equal(new Uri("https://example.com/docs"), hyperlinks[1].NavigateUri);
            Assert.Equal(new Uri("https://example.com/changelog"), hyperlinks[2].NavigateUri);

            var fullText = GetPlainText(paragraph);
            Assert.Contains("file", fullText);
            Assert.Contains("script", fullText);
        });
    }

    [Fact]
    public void Build_ListsTaskListsCodeBlocksQuotesAndTables_RendersExpectedBlocks()
    {
        RunInSta(() =>
        {
            const string markdown = """
                - [x] Done item
                - [ ] Todo item
                  - Nested bullet

                1. First step
                2. Second step

                > Quoted note line

                ```powershell
                dotnet build
                dotnet test
                ```

                ---

                | Item | Status |
                | --- | :---: |
                | Markdown | Ready |
                """;

            var document = MarkdownFlowDocumentBuilder.Build(markdown);
            var blocks = document.Blocks.ToList();

            Assert.Equal(6, blocks.Count);

            var unorderedList = Assert.IsType<List>(blocks[0]);
            Assert.Equal(TextMarkerStyle.Disc, unorderedList.MarkerStyle);
            Assert.Equal(2, unorderedList.ListItems.Count);
            var firstItem = unorderedList.ListItems.FirstListItem;
            Assert.NotNull(firstItem);
            Assert.Contains("☑ Done item", GetPlainText(firstItem));
            var secondItem = unorderedList.ListItems.ElementAt(1);
            var secondItemFirstBlock = secondItem.Blocks.FirstBlock;
            Assert.NotNull(secondItemFirstBlock);
            Assert.Contains("☐ Todo item", GetPlainText(secondItemFirstBlock));
            Assert.Contains(secondItem.Blocks, block => block is List);

            var orderedList = Assert.IsType<List>(blocks[1]);
            Assert.Equal(TextMarkerStyle.Decimal, orderedList.MarkerStyle);
            Assert.Equal(2, orderedList.ListItems.Count);

            var quoteSection = Assert.IsType<Section>(blocks[2]);
            Assert.Contains("Quoted note line", GetPlainText(quoteSection));

            var codeParagraph = Assert.IsType<Paragraph>(blocks[3]);
            Assert.Contains("Consolas", codeParagraph.FontFamily.Source, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("dotnet build", GetPlainText(codeParagraph));
            Assert.Contains("dotnet test", GetPlainText(codeParagraph));

            var ruleParagraph = Assert.IsType<Paragraph>(blocks[4]);
            Assert.Equal(new Thickness(0, 0, 0, 1), ruleParagraph.BorderThickness);

            var table = Assert.IsType<Table>(blocks[5]);
            Assert.Equal(2, table.Columns.Count);
            Assert.Equal(2, table.RowGroups.Count);
            var cell0Block = table.RowGroups[1].Rows[0].Cells[0].Blocks.FirstBlock;
            var cell1Block = table.RowGroups[1].Rows[0].Cells[1].Blocks.FirstBlock;
            Assert.NotNull(cell0Block);
            Assert.NotNull(cell1Block);
            Assert.Equal("Markdown", GetPlainText(cell0Block));
            Assert.Equal("Ready", GetPlainText(cell1Block));
        });
    }

    [Fact]
    public void Build_PlainTextAndMalformedMarkdown_DegradesGracefullyWithoutThrowing()
    {
        RunInSta(() =>
        {
            const string markdown = """
                普通纯文本第一行
                普通纯文本第二行

                Unclosed **bold and [broken]( and ```code
                still readable
                """;

            var document = MarkdownFlowDocumentBuilder.Build(markdown);
            var text = new TextRange(document.ContentStart, document.ContentEnd).Text;

            Assert.Contains("普通纯文本第一行", text);
            Assert.Contains("普通纯文本第二行", text);
            Assert.Contains("Unclosed **bold", text);
            Assert.Contains("still readable", text);
        });
    }

    private static string GetPlainText(TextElement element)
    {
        return new TextRange(element.ContentStart, element.ContentEnd).Text.Trim();
    }

    private static void RunInSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA test timed out.");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
