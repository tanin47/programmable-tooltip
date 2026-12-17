using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using Tip.Core;
using Tip.Core.Chat;

namespace Tip.App;

/// <summary>Settings. Every change takes effect right away; there's nothing to save.</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly HotkeyListener _hotkey;
    private readonly BuiltInTipStore _builtInTips;
    private readonly IScriptLog _log;

    public SettingsWindow(SettingsService settings, HotkeyListener hotkey, BuiltInTipStore builtInTips, IScriptLog log)
    {
        _settings = settings;
        _hotkey = hotkey;
        _builtInTips = builtInTips;
        _log = log;
        InitializeComponent();
        ShowBuiltInTips();
        ProviderFolderBox.Text = AppPaths.ProviderFolder;
        AiInstructionBox.Text = AiInstruction;
        ShowProviderState();

        ResetButton.Content = $"Use {Shortcut.Default}";
        ShowShortcut();
        StartAtSignInBox.IsChecked = StartAtSignIn.IsEnabled;

        // Reflect changes made elsewhere, e.g. in Task Manager, when the window comes back.
        Activated += (_, _) =>
        {
            StartAtSignInBox.IsChecked = StartAtSignIn.IsEnabled;
            ShowProviderState(); // The person may have just written or fixed the script.
        };
        Closed += (_, _) => _hotkey.Resume();

        // KeyDown rather than PreviewKeyDown: an open drop-down, or the shortcut box, uses Escape first.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    public void ShowTab(SettingsTab tab) => Tabs.SelectedItem = tab switch
    {
        SettingsTab.BuiltInTips => BuiltInTipsTab,
        SettingsTab.ProgrammableTips => ProgrammableTipsTab,
        _ => GeneralTab,
    };

    /// <summary>An instruction to paste into an AI agent so it writes or changes the provider script.</summary>
    private static string AiInstruction =>
        "Read https://github.com/tanin47/programmable-tooltip/blob/main/PROVIDER_SCRIPT.md and follow it to write a "
            + "provider script for Programmable Tooltip on Windows. Windows differs from the Mac as described in "
            + "https://github.com/tanin47/programmable-tooltip/blob/main/windows-app/README.md#provider-scripts-on-windows "
            + $"- in particular, the script goes in {AppPaths.ProviderFolder}, for example as provider.ps1 or "
            + "provider.py.\n\n"
            + "[Insert what you want like]\n\n"
            + "[For any selected text, offer \"Translate to Japanese\". When I pick it, translate the text with "
            + "https://api.mymemory.translated.net/get and show the Japanese translation in the tooltip.]";

    /// <summary>Shows whether there's a provider script, and whether Tip can run it, as the tooltip would find it.</summary>
    private void ShowProviderState()
    {
        var resolution = new ProviderLocator(AppPaths.ProviderFolder, new SystemCommandLookup()).Resolve([]);
        string? script = null;
        switch (resolution)
        {
            case ProviderResolution.NotFound:
                ShowProviderState(
                    "You don't have a provider script yet. Write one, ask an AI agent to (see below), or start from "
                        + "the example, which shows a few kinds of tips.",
                    ProviderStateLook.Missing);
                break;

            case ProviderResolution.Unrunnable unrunnable:
                script = unrunnable.ScriptPath;
                ShowProviderState($"Tip can't run your provider script. {unrunnable.Reason}", ProviderStateLook.Problem);
                break;

            case ProviderResolution.Runnable runnable:
                script = runnable.ScriptPath;
                var runsWith = runnable.Command.FileName == runnable.ScriptPath
                    ? ""
                    : $" with {runnable.Command.FileName}";
                ShowProviderState(
                    $"Tip runs {runnable.ScriptPath}{runsWith}. If its tips don't look right, check the log.",
                    ProviderStateLook.Fine);
                break;
        }

        InstallExampleButton.Visibility = resolution is ProviderResolution.NotFound
            ? Visibility.Visible
            : Visibility.Collapsed;
        EditProviderButton.Visibility = script is not null && ProviderScriptFiles.CanEdit(script)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private enum ProviderStateLook
    {
        Missing,
        Problem,
        Fine,
    }

    private void ShowProviderState(string text, ProviderStateLook look)
    {
        ProviderStateText.Text = text;
        var (background, border) = look switch
        {
            ProviderStateLook.Missing => (Color.FromRgb(0xFF, 0xF4, 0xE5), Color.FromRgb(0xF0, 0xA0, 0x30)),
            ProviderStateLook.Problem => (Color.FromRgb(0xFD, 0xEC, 0xEC), Color.FromRgb(0xD1, 0x34, 0x38)),
            _ => (Color.FromRgb(0xEE, 0xF6, 0xEE), Color.FromRgb(0x6B, 0xB3, 0x6B)),
        };
        ProviderStateBox.Background = new SolidColorBrush(background);
        ProviderStateBox.BorderBrush = new SolidColorBrush(border);
    }

    private void OnOpenProviderFolderClicked(object sender, RoutedEventArgs e) =>
        AppPaths.OpenFolder(AppPaths.ProviderFolder);

    private void OnCopyProviderFolderClicked(object sender, RoutedEventArgs e) => Copy(AppPaths.ProviderFolder);

    private void OnInstallExampleClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = ProviderScriptFiles.InstallExample();
            _log.Info($"Installed the example provider script at {path}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _log.Error($"Couldn't install the example provider script: {ex.Message}");
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        ShowProviderState();
    }

    private void OnEditProviderClicked(object sender, RoutedEventArgs e)
    {
        if (ProviderScriptFiles.Existing() is { } script)
        {
            try
            {
                ProviderScriptFiles.OpenInEditor(script);
            }
            catch (Win32Exception ex)
            {
                _log.Error($"Couldn't open {script} in Notepad: {ex.Message}");
            }
        }
    }

    private void OnShowLogClicked(object sender, RoutedEventArgs e) => AppPaths.OpenFolder(AppPaths.LogFolder);

    private void OnCheckProviderClicked(object sender, RoutedEventArgs e) => ShowProviderState();

    private void OnCopyInstructionClicked(object sender, RoutedEventArgs e)
    {
        if (!Copy(AiInstruction))
        {
            return;
        }

        CopyInstructionButton.Content = "Copied";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CopyInstructionButton.Content = "Copy the instruction";
        };
        timer.Start();
    }

    private bool Copy(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
            return true;
        }
        catch (COMException ex)
        {
            _log.Error($"Couldn't copy: {ex.Message}");
            MessageBox.Show(this, "The clipboard is busy. Please try again.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void OnLinkClicked(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        e.Handled = true;
    }

    private void ShowBuiltInTips(string? selectId = null)
    {
        var tips = _builtInTips.Tips
            .Select(tip => new BuiltInTipViewModel(tip, _builtInTips.Save, FindAgents, _log))
            .ToList();
        TipList.ItemsSource = tips;
        TipList.SelectedItem = tips.FirstOrDefault(t => t.Tip.Id == selectId) ?? tips.FirstOrDefault();
    }

    private void OnTipSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var selected = TipList.SelectedItem as BuiltInTipViewModel;
        (TipDetails.DataContext as BuiltInTipViewModel)?.ForgetAgentDetails();
        TipDetails.DataContext = selected;
        selected?.LoadAgentDetails();
        TipDetails.Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
        NoSelection.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddUrlClicked(object sender, RoutedEventArgs e) => Add(BuiltInTipKind.Url);

    private void OnAddPowerShellClicked(object sender, RoutedEventArgs e) => Add(BuiltInTipKind.Execute);

    private void OnAddAiChatClicked(object sender, RoutedEventArgs e) => Add(BuiltInTipKind.AiChat);

    /// <summary>Looks for the agents again each time, so one installed while Settings is open is found.</summary>
    private static AgentLocator FindAgents() => new(AgentSearchPaths.FromEnvironment(), new SystemAgentFiles());

    private void OnChooseFolderClicked(object sender, RoutedEventArgs e)
    {
        if (TipDetails.DataContext is not BuiltInTipViewModel tip)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the folder to run the agent in" };
        if (tip.HasFolder && Directory.Exists(tip.Folder))
        {
            dialog.InitialDirectory = tip.Folder;
        }

        if (dialog.ShowDialog(this) == true)
        {
            tip.Folder = dialog.FolderName;
        }
    }

    private void OnUseDefaultFolderClicked(object sender, RoutedEventArgs e)
    {
        if (TipDetails.DataContext is BuiltInTipViewModel tip)
        {
            tip.Folder = "";
        }
    }

    private void OnCheckAgentAgainClicked(object sender, RoutedEventArgs e) =>
        (TipDetails.DataContext as BuiltInTipViewModel)?.LoadAgentDetails();

    private void Add(BuiltInTipKind kind)
    {
        var tip = BuiltInTip.New(kind);
        _builtInTips.Save(tip);
        _log.Info($"Added the built-in tip \"{tip.Name}\".");
        ShowBuiltInTips(tip.Id);
        TipList.ScrollIntoView(TipList.SelectedItem);
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (TipList.SelectedItem is not BuiltInTipViewModel { CanDelete: true } selected)
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"Delete the tip \"{selected.Name}\"?",
            Title,
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question,
            MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var index = TipList.SelectedIndex;
        _builtInTips.Delete(selected.Tip.Id);
        _log.Info($"Deleted the built-in tip \"{selected.Name}\".");
        ShowBuiltInTips();
        TipList.SelectedIndex = Math.Min(index, TipList.Items.Count - 1);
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

public enum SettingsTab
{
    General,
    BuiltInTips,
    ProgrammableTips,
}
