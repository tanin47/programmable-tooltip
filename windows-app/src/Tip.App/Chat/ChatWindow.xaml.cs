using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tip.Core;
using Tip.Core.Chat;

namespace Tip.App.Chat;

/// <summary>A window with one chat. Closing it stops the turn that's running.</summary>
public partial class ChatWindow : Window
{
    private readonly ChatConversation _chat;
    private readonly IScriptLog _log;
    private readonly Dictionary<ChatMessage, ChatMessageView> _views = [];

    /// <summary>Keep showing the end of the chat as it grows, unless you scrolled up to read.</summary>
    private bool _followsEnd = true;

    public ChatWindow(ChatConversation chat, IScriptLog log)
    {
        InitializeComponent();
        _chat = chat;
        _log = log;
        Title = chat.Title;

        AgentBar.Visibility = chat.Agent is null ? Visibility.Collapsed : Visibility.Visible;
        PermissionModeBox.Visibility = chat.SupportsPermissions ? Visibility.Visible : Visibility.Collapsed;
        foreach (var mode in ChatPermissionModes.All)
        {
            PermissionModeBox.Items.Add(new ComboBoxItem
            {
                Content = mode.DisplayName(),
                Tag = mode,
                ToolTip = $"{mode.Explanation()} A new mode applies from your next message.",
            });
        }

        PermissionModeBox.SelectedIndex = ChatPermissionModes.All.ToList().IndexOf(chat.PermissionMode);

        chat.Messages.CollectionChanged += OnMessagesChanged;
        chat.PropertyChanged += OnChatChanged;
        foreach (var message in chat.Messages)
        {
            AddView(message, MessageList.Children.Count);
        }

        SourceInitialized += (_, _) => CenterOnPointerScreen();
        Loaded += async (_, _) =>
        {
            UpdateState();
            Input.Focus();
            await chat.StartAsync();
        };
        Closed += (_, _) => chat.Stop();
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                AddView((ChatMessage)e.NewItems![0]!, e.NewStartingIndex);
                break;

            case NotifyCollectionChangedAction.Replace:
                RemoveView((ChatMessage)e.OldItems![0]!);
                AddView((ChatMessage)e.NewItems![0]!, e.NewStartingIndex);
                break;

            default:
                foreach (var view in _views.Values)
                {
                    view.Detach();
                }

                _views.Clear();
                MessageList.Children.Clear();
                foreach (var message in _chat.Messages)
                {
                    AddView(message, MessageList.Children.Count);
                }

                break;
        }

        UpdateState();
    }

    private void AddView(ChatMessage message, int index)
    {
        var view = new ChatMessageView(message, _chat, AgentName);
        _views[message] = view;
        MessageList.Children.Insert(Math.Min(index, MessageList.Children.Count), view.Element);
    }

    private void RemoveView(ChatMessage message)
    {
        if (_views.Remove(message, out var view))
        {
            view.Detach();
            MessageList.Children.Remove(view.Element);
        }
    }

    private string AgentName => _chat.Agent?.DisplayName() ?? "The agent";

    private void OnChatChanged(object? sender, PropertyChangedEventArgs e) => UpdateState();

    private void UpdateState()
    {
        AccountText.Text = _chat.AccountSummary;
        var model = _chat.ModelName;
        if (_chat.AsksForFastMode)
        {
            model += _chat.IsFastModeOff ? " · Fast mode off" : " · Fast";
        }

        ModelText.Text = model;
        AccountText.Foreground = _chat.Account is ChatAccountStatus.NotInstalled or ChatAccountStatus.LoggedOut
            ? Brushes.Firebrick
            : SystemColors.ControlTextBrush;

        LoadingText.Text = _chat.LoadingText ?? (_chat.IsLoggingIn ? "Waiting for you to log in…" : "");
        LoadingText.Visibility = LoadingText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        SendButton.Content = _chat.IsRunning ? "Stop" : "Send";
        SendButton.IsEnabled = _chat.IsRunning || _chat.CanSend(Input.Text);
        foreach (var view in _views.Values)
        {
            view.UpdateRunning(_chat.IsRunning);
        }
    }

    private void OnPermissionModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PermissionModeBox.SelectedItem is ComboBoxItem { Tag: ChatPermissionMode mode })
        {
            _chat.PermissionMode = mode;
        }
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e)
    {
        InputHint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SendButton.IsEnabled = _chat.IsRunning || _chat.CanSend(Input.Text);
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            Send();
        }
    }

    private void OnSendClicked(object sender, RoutedEventArgs e)
    {
        if (_chat.IsRunning)
        {
            _chat.Stop();
        }
        else
        {
            Send();
        }
    }

    private void Send()
    {
        if (_chat.Send(Input.Text))
        {
            Input.Clear();
            _followsEnd = true;
            Scroller.ScrollToEnd();
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0)
        {
            // You scrolled. Follow the end again once you're back at it.
            _followsEnd = Scroller.VerticalOffset >= Scroller.ScrollableHeight - 8;
        }
        else if (_followsEnd)
        {
            Scroller.ScrollToEnd();
        }
    }

    /// <summary>Puts the window in the middle of the screen with the mouse pointer, where you were working.</summary>
    private void CenterOnPointerScreen()
    {
        try
        {
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = (area.Left / dpi.DpiScaleX) + (((area.Width / dpi.DpiScaleX) - Width) / 2);
            Top = (area.Top / dpi.DpiScaleY) + (((area.Height / dpi.DpiScaleY) - Height) / 2);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            _log.Error($"Couldn't place the chat window: {e.Message}");
        }
    }
}
