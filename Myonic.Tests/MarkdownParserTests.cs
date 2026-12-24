using Myonic.Core.Formatting;

namespace Myonic.Tests;

public class MarkdownParserTests
{
    [Fact]
    public void Parse_RealAiResponse_ConvertsHeadingsBulletsBoldAndItalicWithoutRawSyntax()
    {
        const string markdown = """
            # Аналитический отчет о тренировочном прогрессе

            ## 1. Общая картина прогресса
            * **Регулярность и объем:** За последние 90 дней всего 2 занятия.
            * **Вес тела:** *Примечание: данные содержат ошибки.*

            ## 2. Статус целей
            * **Жим лёжа:**
              * *Статус:* В процессе.
            """;

        var blocks = MarkdownParser.Parse(markdown);

        Assert.Equal(MarkdownBlockKind.Heading1, blocks[0].Kind);
        Assert.Equal("Аналитический отчет о тренировочном прогрессе", blocks[0].Spans[0].Text);

        Assert.Equal(MarkdownBlockKind.Heading2, blocks[1].Kind);
        Assert.Equal("1. Общая картина прогресса", blocks[1].Spans[0].Text);

        var bullet1 = blocks[2];
        Assert.Equal(MarkdownBlockKind.BulletItem, bullet1.Kind);
        Assert.Equal(0, bullet1.IndentLevel);
        Assert.Equal("•", bullet1.Prefix);
        Assert.True(bullet1.Spans[0].IsBold);
        Assert.Equal("Регулярность и объем:", bullet1.Spans[0].Text);
        Assert.False(bullet1.Spans[1].IsBold);
        Assert.Contains("За последние 90 дней", bullet1.Spans[1].Text);

        var bullet2 = blocks[3];
        Assert.Contains(bullet2.Spans, s => s.IsItalic && s.Text.Contains("Примечание"));
        Assert.DoesNotContain(bullet2.Spans, s => s.Text.Contains('*'));

        var nested = blocks[6];
        Assert.Equal(MarkdownBlockKind.BulletItem, nested.Kind);
        Assert.Equal(1, nested.IndentLevel);
        Assert.Equal("◦", nested.Prefix);
        Assert.True(nested.Spans[0].IsItalic);
        Assert.Equal("Статус:", nested.Spans[0].Text);
    }

    [Fact]
    public void Parse_CodeBlockQuoteDividerAndSnakeCase_HandlesProperly()
    {
        const string markdown = """
            > Не работай до отказа.

            ---

            Используйте `gemini_4_hydrogen` или model_name_v2.

            ```
            4 x 8 @ 80 kg
            ```
            """;

        var blocks = MarkdownParser.Parse(markdown);

        Assert.Equal(4, blocks.Count);
        Assert.Equal(MarkdownBlockKind.Quote, blocks[0].Kind);
        Assert.Equal(MarkdownBlockKind.Divider, blocks[1].Kind);

        Assert.Equal(MarkdownBlockKind.Paragraph, blocks[2].Kind);
        Assert.Contains(blocks[2].Spans, s => s.IsCode && s.Text == "gemini_4_hydrogen");
        Assert.Contains(blocks[2].Spans, s => !s.IsItalic && s.Text.Contains("model_name_v2"));

        Assert.Equal(MarkdownBlockKind.CodeBlock, blocks[3].Kind);
        Assert.Equal("4 x 8 @ 80 kg", blocks[3].Spans[0].Text);
    }
}
