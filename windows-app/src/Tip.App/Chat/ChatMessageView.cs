using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Tip.Core.Chat;

namespace Tip.App.Chat;

/// <summary>Shows one message of a chat, and keeps it up to date as it changes, e.g. while the reply streams.</summary>
public sealed partial class ChatMessageView
{
    /// <summary>How often a streaming reply's Markdown is drawn again, so a fast stream doesn't redraw for every word.</summary>
    private static readonly TimeSpan RedrawInterval = TimeSpan.FromMilliseconds(80);

    private static readonly Brush UserBackground = Frozen(Color.FromRgb(0xE3, 0xEE, 0xFB));
    private static readonly Brush ErrorBackground = Frozen(Color.FromRgb(0xFD, 0xEC, 0xEC));
    private static readonly Brush PermissionBackground = Frozen(Color.FromRgb(0xFF, 0xF6, 0xDC));
    private static readonly Brush ToolBackground = Frozen(Color.FromArgb(0x0C, 0, 0, 0));
    private static readonly Brush ErrorForeground = Frozen(Color.FromRgb(0xA4, 0x26, 0x2C));

    private readonly ChatMessage _message;
    private readonly ChatConversation _chat;
    private readonly string _agentName;
    private readonly ContentControl _content = new() { Focusable = false };
    private readonly DispatcherTimer? _redraw;
    private RichTextBox? _markdown;
    private Panel? _permissionButtons;

    /// <summary>Whether a long message of yours shows all of it, kept when the message is drawn again.</summary>
    private bool _userExpanded;

    /// <summary>A message of yours longer than this many lines shows only these, with "Show more" under them.</summary>
    private const int CollapsedUserLines = 8;

    public ChatMessageView(ChatMessage message, ChatConversation chat, string agentName)
    {
        _message = message;
        _chat = chat;
        _agentName = agentName;
        Element = new Border { Margin = new Thickness(0, 0, 0, 10), Child = _content };

        if (message.Role == ChatRole.Assistant)
        {
            _redraw = new DispatcherTimer { Interval = RedrawInterval };
            _redraw.Tick += (_, _) =>
            {
                _redraw.Stop();
                DrawMarkdown();
            };
        }

        Build();
        message.PropertyChanged += OnMessageChanged;
    }

    public FrameworkElement Element { get; }

    public void Detach()
    {
        _message.PropertyChanged -= OnMessageChanged;
        _redraw?.Stop();
    }

    /// <summary>Allow and Deny only work between turns.</summary>
    public void UpdateRunning(bool isRunning)
    {
        if (_permissionButtons is not null)
        {
            _permissionButtons.IsEnabled = !isRunning;
        }
    }

    private void OnMessageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_message.Role == ChatRole.Assistant && e.PropertyName == nameof(ChatMessage.Text))
        {
            if (!_redraw!.IsEnabled)
            {
                _redraw.Start();
            }

            return;
        }

        Build();
    }

    private void Build()
    {
        _permissionButtons = null;
        _content.Content = _message.Role switch
        {
            ChatRole.User => UserView(),
            ChatRole.Assistant => AssistantView(),
            ChatRole.Error => ErrorView(),
            ChatRole.Permission => PermissionView(),
            ChatRole.Tool => ToolView(),
            _ => StatusView(),
        };
        UpdateRunning(_chat.IsRunning);
    }

    private Border UserView()
    {
        var text = new CollapsibleDecorator
        {
            CollapsedLines = CollapsedUserLines,
            IsExpanded = _userExpanded,
            Child = SelectableText(_message.Text),
        };

        var toggle = LinkButton(ShowMoreGlyph, "Show more");
        // A TextBox draws its text 2 pixels in from its left edge.
        toggle.Margin = new Thickness(TextBoxInset, 4, 0, 0);
        toggle.Visibility = Visibility.Collapsed;
        void ShowToggle()
        {
            toggle.Visibility = text.IsOverflowing ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = text.IsExpanded
                ? IconAndText(ShowLessGlyph, "Show less")
                : IconAndText(ShowMoreGlyph, "Show more");
            AutomationProperties.SetName(toggle, text.IsExpanded ? "Show less of your message" : "Show all of your message");
        }

        text.OverflowChanged += (_, _) => ShowToggle();
        toggle.Click += (_, _) =>
        {
            text.IsExpanded = _userExpanded = !text.IsExpanded;
            ShowToggle();
        };

        var panel = new StackPanel();
        panel.Children.Add(text);
        panel.Children.Add(toggle);
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(48, 0, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(8),
            Background = UserBackground,
            Child = panel,
        };
    }

    private StackPanel AssistantView()
    {
        _markdown = new RichTextBox
        {
            IsReadOnly = true,
            IsDocumentEnabled = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Focusable = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        DrawMarkdown();

        var copy = LinkButton(CopyGlyph, "Copy");
        // Line up with the reply's text, which a RichTextBox draws a few pixels in from its edge.
        copy.Margin = new Thickness(RichTextBoxInset, 8, 0, 0);
        copy.ToolTip = "Copy the reply";
        AutomationProperties.SetName(copy, "Copy the reply");
        copy.Click += (_, _) =>
        {
            if (Copy(_message.Text))
            {
                copy.Content = IconAndText(CopiedGlyph, "Copied");
            }
        };

        var panel = new StackPanel();
        panel.Children.Add(_markdown);
        panel.Children.Add(copy);
        return panel;
    }

    private void DrawMarkdown()
    {
        if (_markdown is not null)
        {
            _markdown.Document = FollowFont(MarkdownRenderer.Render(_message.Text), _markdown);
        }
    }

    private Border ErrorView()
    {
        var panel = new StackPanel();
        panel.Children.Add(LinkedText(_message.Text, ErrorForeground));
        if (_message.NeedsLogin && _chat.Agent is { } agent)
        {
            var login = new Button
            {
                Content = $"Log in to {agent.DisplayName()}",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(10, 3, 10, 3),
            };
            login.Click += async (_, _) => await _chat.LogInAsync();
            panel.Children.Add(login);
        }

        return new Border
        {
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(6),
            Background = ErrorBackground,
            Child = panel,
        };
    }

    private FrameworkElement StatusView() => LinkedText(_message.Text, SystemColors.GrayTextBrush);

    private Border PermissionView()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = $"{_agentName} needs your permission to:",
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        foreach (var request in _message.PermissionRequests)
        {
            panel.Children.Add(new TextBlock
            {
                Text = request.Summary,
                Margin = new Thickness(0, 8, 0, 2),
                TextWrapping = TextWrapping.Wrap,
            });
            if (request.Detail.Length > 0)
            {
                panel.Children.Add(CodeText(request.Detail, maxHeight: 160));
            }
        }

        switch (_message.PermissionAnswer)
        {
            case null:
                var allow = new Button { Content = "Allow", MinWidth = 72, Padding = new Thickness(10, 3, 10, 3) };
                var deny = new Button
                {
                    Content = "Deny",
                    MinWidth = 72,
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(10, 3, 10, 3),
                };
                allow.Click += async (_, _) => await _chat.AllowAsync(_message);
                deny.Click += (_, _) => _chat.Deny(_message);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                buttons.Children.Add(allow);
                buttons.Children.Add(deny);
                _permissionButtons = buttons;
                panel.Children.Add(buttons);
                break;

            case PermissionAnswer.Allowed:
                panel.Children.Add(Muted("Allowed"));
                break;

            case PermissionAnswer.Denied:
                panel.Children.Add(Muted("Denied. Reply to say what to do instead."));
                break;
        }

        return new Border
        {
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(6),
            Background = PermissionBackground,
            Child = panel,
        };
    }

    private Expander ToolView()
    {
        var call = _message.ToolCall!;
        var state = call.Output is null ? " …" : call.IsError ? " (failed)" : "";
        var header = new TextBlock
        {
            Text = call.Summary + state,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = call.IsError ? ErrorForeground : SystemColors.GrayTextBrush,
        };

        var details = new StackPanel { Margin = new Thickness(18, 4, 0, 0) };
        if (call.Input.Length > 0)
        {
            details.Children.Add(CodeText(call.Input, maxHeight: 160));
        }

        if (call.Output is { } output)
        {
            var result = CodeText(output.Length == 0 ? "(No output)" : output, maxHeight: 240);
            result.Margin = new Thickness(0, 6, 0, 0);
            details.Children.Add(result);
        }

        // Keep it open or closed across updates, e.g. when its output arrives.
        var wasExpanded = _content.Content is Expander { IsExpanded: true };
        return new Expander
        {
            Header = header,
            Content = details,
            IsExpanded = wasExpanded,
            Padding = new Thickness(6, 3, 6, 3),
            Background = ToolBackground,
        };
    }

    /// <summary>Text you can select and copy, in a borderless read-only box.</summary>
    private static TextBox SelectableText(string text) => new()
    {
        Text = text,
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Padding = new Thickness(0),
    };

    private static TextBox CodeText(string text, double maxHeight)
    {
        var box = SelectableText(text);
        box.FontFamily = MarkdownRenderer.Monospace;
        box.FontSize = 12;
        box.Padding = new Thickness(6, 4, 6, 4);
        box.Background = ToolBackground;
        box.MaxHeight = maxHeight;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        return box;
    }

    /// <summary>Selectable text whose web addresses open in the browser, e.g. where to install an agent.</summary>
    private static RichTextBox LinkedText(string text, Brush foreground)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        var last = 0;
        foreach (Match match in UrlPattern().Matches(text))
        {
            var url = match.Value.TrimEnd('.', ',', ')', ';', ':');
            paragraph.Inlines.Add(new Run(text[last..match.Index]));
            var link = MarkdownRenderer.Link(url);
            link.Inlines.Add(new Run(url));
            paragraph.Inlines.Add(link);
            last = match.Index + url.Length;
        }

        paragraph.Inlines.Add(new Run(text[last..]));
        var box = new RichTextBox
        {
            IsReadOnly = true,
            IsDocumentEnabled = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = foreground,
            Padding = new Thickness(0),
        };
        box.Document = FollowFont(new FlowDocument(paragraph) { PagePadding = new Thickness(0) }, box);
        return box;
    }

    /// <summary>Shows the document in the window's font, which a FlowDocument doesn't always pick up from its box.</summary>
    private static FlowDocument FollowFont(FlowDocument document, Control box)
    {
        document.SetBinding(FlowDocument.FontFamilyProperty, new Binding(nameof(Control.FontFamily)) { Source = box });
        document.SetBinding(FlowDocument.FontSizeProperty, new Binding(nameof(Control.FontSize)) { Source = box });
        return document;
    }

    private static TextBlock Muted(string text) => new()
    {
        Text = text,
        Margin = new Thickness(0, 8, 0, 0),
        TextWrapping = TextWrapping.Wrap,
        Foreground = SystemColors.GrayTextBrush,
    };

    /// <summary>Copy and CheckMark in Segoe Fluent Icons, which Windows 11 has, and Segoe MDL2 Assets on Windows 10.</summary>
    private const string CopyGlyph = "\uE8C8";

    private const string CopiedGlyph = "\uE73E";

    /// <summary>ChevronDown and ChevronUp.</summary>
    private const string ShowMoreGlyph = "\uE70D";

    private const string ShowLessGlyph = "\uE70E";

    /// <summary>
    /// How far in from its left edge a RichTextBox draws its text. It sets its document's PagePadding to 5,0,5,0
    /// whatever the document asks for, and Padding = 0 doesn't remove it.
    /// </summary>
    private const double RichTextBoxInset = 5;

    /// <summary>How far in from its left edge a TextBox draws its text, even with no padding.</summary>
    private const double TextBoxInset = 2;

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static StackPanel IconAndText(string glyph, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = 12,
            Margin = new Thickness(0, 1, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private static Button LinkButton(string glyph, string text) => new()
    {
        Content = IconAndText(glyph, text),
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 2, 0, 0),
        Padding = new Thickness(0),
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Foreground = SystemColors.GrayTextBrush,
        Cursor = System.Windows.Input.Cursors.Hand,
        FontSize = 12,
    };

    private static bool Copy(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
            return true;
        }
        catch (COMException)
        {
            // The clipboard is busy. The button doesn't say "Copied", so you can try again.
            return false;
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    [GeneratedRegex(@"https?://[^\s<>""']+")]
    private static partial Regex UrlPattern();
}
