using System.Reflection;
using System.Windows;
using Tip.Core;
using Forms = System.Windows.Forms;

namespace Tip.App;

/// <summary>The icon in the notification area, with Tip's menu. It's how Tip shows it's running.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly IScriptLog _log;

    public TrayIcon(string shortcutName, IScriptLog log)
    {
        _log = log;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem($"Select text and press {shortcutName}") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Open the provider script folder", null, (_, _) => AppPaths.OpenFolder(AppPaths.ProviderFolder));
        menu.Items.Add("Install the example provider script", null, (_, _) => InstallExampleProvider());
        menu.Items.Add("Show log", null, (_, _) => AppPaths.OpenFolder(AppPaths.LogFolder));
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
    }

    public void ShowNotification(string title, string message, bool warning = false) =>
        _icon.ShowBalloonTip(5000, title, message, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    private void InstallExampleProvider()
    {
        var existing = ProviderLocator.ScriptNames
            .Select(name => Path.Combine(AppPaths.ProviderFolder, name))
            .FirstOrDefault(File.Exists);
        if (existing is not null)
        {
            MessageBox.Show(
                $"You already have a provider script:\n\n{existing}\n\nTip won't replace it. Rename or move it "
                    + "first if you want the example.",
                "Programmable Tooltip",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        Directory.CreateDirectory(AppPaths.ProviderFolder);
        var destination = Path.Combine(AppPaths.ProviderFolder, "provider.ps1");
        using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tip.App.ExampleProvider.ps1")!)
        using (var file = File.Create(destination))
        {
            source.CopyTo(file);
        }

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
