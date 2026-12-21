using System.Windows;
using Tip.Core;
using Forms = System.Windows.Forms;

namespace Tip.App;

/// <summary>The icon in the notification area, with Tip's menu. It's how Tip shows it's running.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _hint;
    private readonly IScriptLog _log;

    /// <summary>What clicking the last notification does, if anything.</summary>
    private Action? _onNotificationClicked;

    /// <param name="checkForUpdates">Null in a build that doesn't update itself.</param>
    public TrayIcon(IScriptLog log, Action openSettings, Action? checkForUpdates)
    {
        _log = log;

        _hint = new Forms.ToolStripMenuItem { Enabled = false };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(_hint);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Settings…", null, (_, _) => openSettings());
        menu.Items.Add("Open the provider script folder", null, (_, _) => AppPaths.OpenFolder(AppPaths.ProviderFolder));
        menu.Items.Add("Install the example provider script", null, (_, _) => InstallExampleProvider());
        menu.Items.Add("Show log", null, (_, _) => AppPaths.OpenFolder(AppPaths.LogFolder));
        if (checkForUpdates is not null)
        {
            menu.Items.Add("Check for Updates…", null, (_, _) => checkForUpdates());
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Programmable Tooltip", null, (_, _) => Application.Current.Shutdown());

        using var iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            Text = "Programmable Tooltip",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => openSettings();
        _icon.BalloonTipClicked += (_, _) => _onNotificationClicked?.Invoke();
        _icon.BalloonTipClosed += (_, _) => _onNotificationClicked = null;
    }

    /// <summary>Shows the current shortcut, or that there's none, at the top of the menu.</summary>
    public void ShowShortcut(Shortcut? shortcut) =>
        _hint.Text = shortcut is null
            ? "No shortcut: choose one in Settings"
            : $"Select text and press {shortcut}";

    public void ShowNotification(string title, string message, bool warning = false, Action? onClick = null)
    {
        _onNotificationClicked = onClick;
        _icon.ShowBalloonTip(5000, title, message, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    private void InstallExampleProvider()
    {
        if (ProviderScriptFiles.Existing() is { } existing)
        {
            MessageBox.Show(
                $"You already have a provider script:\n\n{existing}\n\nTip won't replace it. Rename or move it "
                    + "first if you want the example.",
                "Programmable Tooltip",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var destination = ProviderScriptFiles.InstallExample();
        _log.Info($"Installed the example provider script at {destination}.");
        ShowNotification("Example installed", $"Select some text and try it. Edit {destination} to make it yours.");
        AppPaths.OpenFolder(AppPaths.ProviderFolder);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
