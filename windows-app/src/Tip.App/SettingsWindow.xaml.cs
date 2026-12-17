using System.Security;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Tip.Core;

namespace Tip.App;

/// <summary>Settings. Every change takes effect right away; there's nothing to save.</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly HotkeyListener _hotkey;
    private readonly IScriptLog _log;

    public SettingsWindow(SettingsService settings, HotkeyListener hotkey, IScriptLog log)
    {
        _settings = settings;
        _hotkey = hotkey;
        _log = log;
        InitializeComponent();

        ResetButton.Content = $"Use {Shortcut.Default}";
        ShowShortcut();
        StartAtSignInBox.IsChecked = StartAtSignIn.IsEnabled;

        // Reflect changes made elsewhere, e.g. in Task Manager, when the window comes back.
        Activated += (_, _) => StartAtSignInBox.IsChecked = StartAtSignIn.IsEnabled;
        Closed += (_, _) => _hotkey.Resume();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !ShortcutBox.IsKeyboardFocused)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private void ShowShortcut() => ShortcutBox.Text = _settings.Current.Shortcut.ToString();

    private void ShowMessage(string? message, bool isError = false)
    {
        ShortcutMessage.Text = message ?? "";
        ShortcutMessage.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        ShortcutMessage.Foreground = isError ? Brushes.Firebrick : SystemColors.GrayTextBrush;
    }

    private void OnShortcutBoxFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Otherwise pressing the current shortcut would open the tooltip instead of being recorded.
        _hotkey.Suspend();
        ShortcutBox.Text = "Press the new shortcut…";
        ShowMessage("Press Escape to keep the current one.");
    }

    private void OnShortcutBoxUnfocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        _hotkey.Resume();
        ShowShortcut();
    }

    private void OnShortcutBoxKeyDown(object sender, KeyEventArgs e)
    {
        var key = ShortcutKeys.PressedKey(e);
        var modifiers = ShortcutKeys.CurrentModifiers();

        // Tab still moves the focus, so the window works without a mouse.
        if (key == Key.Tab && modifiers is ShortcutModifiers.None or ShortcutModifiers.Shift)
        {
            return;
        }

        e.Handled = true;

        if (key == Key.Escape && modifiers == ShortcutModifiers.None)
        {
            StopRecording();
            ShowMessage(null);
            return;
        }

        if (ShortcutKeys.IsModifier(key))
        {
            // Show what's held so far, e.g. "Ctrl+Shift+…".
            var held = new Shortcut(modifiers, "").ToString();
            ShortcutBox.Text = held + "…";
            return;
        }

        var name = ShortcutKeys.KeyName(key);
        if (name is null)
        {
            ShowMessage($"{key} can't be used in a shortcut. Use a letter, a digit, F1 to F24, or Space.", isError: true);
            return;
        }

        var shortcut = new Shortcut(modifiers, name);
        if (shortcut.Problem is { } problem)
        {
            ShortcutBox.Text = shortcut.ToString();
            ShowMessage(problem, isError: true);
            return;
        }

        StopRecording(); // Resumes the old shortcut, which TryChangeShortcut then replaces.
        var error = _settings.TryChangeShortcut(shortcut);
        ShowShortcut();
        ShowMessage(error ?? $"Saved. Press {shortcut} to open the tooltip.", isError: error is not null);
    }

    private void OnResetClicked(object sender, RoutedEventArgs e)
    {
        var error = _settings.TryChangeShortcut(Shortcut.Default);
        ShowShortcut();
        ShowMessage(error ?? $"Saved. Press {Shortcut.Default} to open the tooltip.", isError: error is not null);
    }

    private void StopRecording()
    {
        // Move the focus off the box, which ends the recording (OnShortcutBoxUnfocused).
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, this);
    }

    private void OnStartAtSignInClicked(object sender, RoutedEventArgs e)
    {
        var enable = StartAtSignInBox.IsChecked == true;
        try
        {
            if (enable)
            {
                StartAtSignIn.Enable();
            }
            else
            {
                StartAtSignIn.Disable();
            }

            _log.Info(enable ? "Turned on starting at sign-in." : "Turned off starting at sign-in.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _log.Error($"Couldn't change starting at sign-in: {ex.Message}");
            MessageBox.Show(this, $"Couldn't change this setting: {ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        StartAtSignInBox.IsChecked = StartAtSignIn.IsEnabled;
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
