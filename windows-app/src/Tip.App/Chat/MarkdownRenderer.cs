using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfTable = System.Windows.Documents.Table;
using WpfTableCell = System.Windows.Documents.TableCell;
using WpfTableRow = System.Windows.Documents.TableRow;

namespace Tip.App.Chat;

/// <summary>Turns an agent's Markdown reply into a document for a read-only RichTextBox, so it stays one selectable text.</summary>
public static class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseTaskLists()
        .Build();

    public static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, Courier New");

    private static readonly Brush CodeBackground = Frozen(Color.FromArgb(0x14, 0, 0, 0));
    private static readonly Brush QuoteBorder = Frozen(Color.FromArgb(0x40, 0, 0, 0));
    private static readonly Brush TableBorder = Frozen(Color.FromArgb(0x30, 0, 0, 0));

    public static FlowDocument Render(string markdown)
    {
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        foreach (var block in Markdown.Parse(markdown, Pipeline))
        {
            if (Convert(block) is { } converted)
            {
                document.Blocks.Add(converted);
            }
        }

        // The last block's bottom margin would leave a gap under the reply.
        if (document.Blocks.LastBlock is { } last)
        {
            last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
        }

        return document;
    }

    private static WpfBlock? Convert(MdBlock block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var title = MakeParagraph(heading.Inline);
                title.FontWeight = FontWeights.SemiBold;
                title.FontSize = heading.Level switch { 1 => 20, 2 => 17, 3 => 15, _ => 13 };
                title.Margin = new Thickness(0, 6, 0, 6);
                return title;

            case ParagraphBlock paragraph:
                return MakeParagraph(paragraph.Inline);

            case CodeBlock code: // Also fenced code blocks.
                return new Paragraph(new Run(code.Lines.ToString()))
                {
                    FontFamily = Monospace,
                    FontSize = 12,
                    Background = CodeBackground,
                    Padding = new Thickness(8, 6, 8, 6),
                };

            case ListBlock list:
                var items = new List
                {
                    MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 0, 0, 8),
                    Padding = new Thickness(20, 0, 0, 0),
                };
                if (list.IsOrdered && int.TryParse(list.OrderedStart, out var start) && start > 0)
                {
                    items.StartIndex = start;
                }

                foreach (var child in list.OfType<ListItemBlock>())
                {
                    var item = new ListItem();
                    AddChildren(item.Blocks, child);
                    if (item.Blocks.LastBlock is { } lastInItem)
                    {
                        lastInItem.Margin = new Thickness(0, 0, 0, 2);
                    }

                    items.ListItems.Add(item);
                }

                return items;

            case QuoteBlock quote:
                var section = new Section
                {
                    BorderBrush = QuoteBorder,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 0, 0, 0),
                    Margin = new Thickness(0, 0, 0, 8),
                    Foreground = SystemColors.GrayTextBrush,
                };
                AddChildren(section.Blocks, quote);
                return section;

            case ThematicBreakBlock:
                return new Paragraph
                {
                    BorderBrush = QuoteBorder,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Margin = new Thickness(0, 4, 0, 12),
                    FontSize = 2,
                };

            case Markdig.Extensions.Tables.Table table:
                return MakeTable(table);

            case HtmlBlock html:
                return new Paragraph(new Run(html.Lines.ToString()));

            case LinkReferenceDefinitionGroup:
                return null;

            case ContainerBlock container:
                var group = new Section();
                AddChildren(group.Blocks, container);
                return group;

            default:
                return null;
        }
    }

    private static void AddChildren(BlockCollection blocks, ContainerBlock container)
    {
        foreach (var child in container)
        {
            if (Convert(child) is { } converted)
            {
                blocks.Add(converted);
            }
        }
    }

    private static WpfTable MakeTable(Markdig.Extensions.Tables.Table table)
    {
        var result = new WpfTable
        {
            CellSpacing = 0,
            BorderBrush = TableBorder,
            BorderThickness = new Thickness(1, 1, 0, 0),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var columns = table.OfType<Markdig.Extensions.Tables.TableRow>().Select(r => r.Count).DefaultIfEmpty(0).Max();
        for (var i = 0; i < columns; i++)
        {
            result.Columns.Add(new TableColumn());
        }

        var group = new TableRowGroup();
        foreach (var row in table.OfType<Markdig.Extensions.Tables.TableRow>())
        {
            var wpfRow = new WpfTableRow();
            if (row.IsHeader)
            {
                wpfRow.FontWeight = FontWeights.SemiBold;
                wpfRow.Background = CodeBackground;
            }

            foreach (var cell in row.OfType<Markdig.Extensions.Tables.TableCell>())
            {
                var wpfCell = new WpfTableCell
                {
                    BorderBrush = TableBorder,
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    Padding = new Thickness(6, 3, 6, 3),
                };
                AddChildren(wpfCell.Blocks, cell);
                foreach (var block in wpfCell.Blocks)
                {
                    block.Margin = new Thickness(0);
                }

                wpfRow.Cells.Add(wpfCell);
            }

            group.Rows.Add(wpfRow);
        }

        result.RowGroups.Add(group);
        return result;
    }

    private static Paragraph MakeParagraph(ContainerInline? inlines)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
        AddInlines(paragraph.Inlines, inlines);
        return paragraph;
    }

    private static void AddInlines(InlineCollection target, ContainerInline? container)
    {
        if (container is null)
        {
            return;
        }

        foreach (var inline in container)
        {
            if (Convert(inline) is { } converted)
            {
                target.Add(converted);
            }
        }
    }

    private static WpfInline? Convert(MdInline inline)
    {
        switch (inline)
        {
            case LiteralInline literal:
                return new Run(literal.Content.ToString());

            case CodeInline code:
                return new Run(code.Content) { FontFamily = Monospace, Background = CodeBackground };

            case EmphasisInline emphasis:
                Span span = emphasis.DelimiterChar switch
                {
                    '~' => new Span { TextDecorations = TextDecorations.Strikethrough },
                    _ when emphasis.DelimiterCount >= 2 => new Bold(),
                    _ => new Italic(),
                };
                AddInlines(span.Inlines, emphasis);
                return span;

            case LinkInline { IsImage: true } image:
                var alt = new Span();
                AddInlines(alt.Inlines, image);
                return alt;

            case LinkInline link:
                var hyperlink = Link(link.Url);
                AddInlines(hyperlink.Inlines, link);
                if (hyperlink.Inlines.Count == 0)
                {
                    hyperlink.Inlines.Add(new Run(link.Url));
                }

                return hyperlink;

            case AutolinkInline autolink:
                var auto = Link(autolink.IsEmail ? "mailto:" + autolink.Url : autolink.Url);
                auto.Inlines.Add(new Run(autolink.Url));
                return auto;

            // Markdown joins a line that the next one continues into one line, with a space. Agents mean each line
            // as a line, e.g. an address or a short list without markers, so keep it, like the Mac app does.
            case LineBreakInline:
                return new LineBreak();

            case HtmlEntityInline entity:
                return new Run(entity.Transcoded.ToString());

            case HtmlInline html:
                return new Run(html.Tag);

            case TaskList task:
                return new Run(task.Checked ? "☑ " : "☐ ");

            case ContainerInline container:
                var group = new Span();
                AddInlines(group.Inlines, container);
                return group;

            default:
                return null;
        }
    }

    /// <summary>A link that opens in the browser. Only web and mail links, never a file or program.</summary>
    public static Hyperlink Link(string? url)
    {
        var hyperlink = new Hyperlink();
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto))
        {
            hyperlink.NavigateUri = uri;
            hyperlink.ToolTip = uri.ToString();
            hyperlink.Click += (_, _) => OpenUrl(uri);
        }

        return hyperlink;
    }

    public static void OpenUrl(Uri uri)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true,
            })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No browser. Nothing more to do from a link.
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
