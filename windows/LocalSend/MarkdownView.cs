using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace LocalSend;

/// <summary>Shows release notes with native controls. It never executes HTML, loads images or opens links.</summary>
internal static class MarkdownView
{
    private static readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    public static FrameworkElement Render(string? markdown)
    {
        FrameworkElement content = string.IsNullOrWhiteSpace(markdown)
            ? Ui.Text(App.Core.T["No release notes were provided."], "Secondary")
            : Blocks(Markdown.Parse(markdown, pipeline));
        content.MaxWidth = 760;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        return content;
    }

    private static StackPanel Blocks(ContainerBlock blocks)
    {
        var panel = Ui.Column(8);
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ListBlock list:
                    var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        var marker = Ui.Text(list.IsOrdered ? $"{number++}." : "•");
                        marker.VerticalAlignment = VerticalAlignment.Top;
                        panel.Children.Add(Ui.Fill(1, 6, marker, Blocks(item)));
                    }
                    break;
                case QuoteBlock quote:
                    panel.Children.Add(new Border
                    {
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(12, 0, 0, 0),
                        BorderBrush = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
                        Child = Blocks(quote),
                    });
                    break;
                case CodeBlock code:
                    var lines = Ui.Text(code.Lines.ToString(), selectable: true);
                    lines.FontFamily = new FontFamily("Consolas");
                    panel.Children.Add(lines);
                    break;
                case LeafBlock { Inline: { } inline } leaf:
                    var text = Ui.Text("", selectable: true);
                    if (leaf is HeadingBlock heading)
                    {
                        text.FontWeight = FontWeights.SemiBold;
                        text.FontSize = Math.Max(16, 26 - heading.Level * 2);
                    }
                    AddInlines(text.Inlines, inline);
                    panel.Children.Add(text);
                    break;
            }
        }
        return panel;
    }

    private static void AddInlines(InlineCollection target, ContainerInline container)
    {
        foreach (var item in container)
        {
            switch (item)
            {
                case LiteralInline literal:
                    target.Add(new Run { Text = literal.Content.ToString() });
                    break;
                case HtmlEntityInline entity:
                    target.Add(new Run { Text = entity.Transcoded.ToString() });
                    break;
                case CodeInline code:
                    target.Add(new Run { Text = code.Content, FontFamily = new FontFamily("Consolas") });
                    break;
                case LineBreakInline { IsHard: true }:
                    target.Add(new LineBreak());
                    break;
                case LineBreakInline:
                    target.Add(new Run { Text = " " });
                    break;
                case AutolinkInline url:
                    target.Add(new Run { Text = url.Url });
                    break;
                case ContainerInline nested:
                    var span = new Span();
                    if (nested is EmphasisInline emphasis)
                    {
                        if (emphasis.DelimiterCount >= 2)
                        {
                            span.FontWeight = FontWeights.Bold;
                        }
                        if (emphasis.DelimiterCount % 2 == 1)
                        {
                            span.FontStyle = Windows.UI.Text.FontStyle.Italic;
                        }
                    }
                    AddInlines(span.Inlines, nested);
                    target.Add(span);
                    break;
            }
        }
    }
}
