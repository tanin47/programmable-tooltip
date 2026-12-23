using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Tip.App.Native;
using Tip.Core;

namespace Tip.App;

/// <summary>A row in the tooltip.</summary>
public sealed record TipRow(TipItem Tip)
{
    public string Label => Tip.Label;

    /// <summary>An icon from Segoe Fluent Icons.</summary>
    public string Glyph => Tip.Type switch
    {
        TipType.Text => "", // Copy
        TipType.Url => "", // OpenInNewWindow
        TipType.Execute => "", // Play
        TipType.AiChat => "", // Message
        _ => "", // Warning
    };
}

/// <summary>
/// The tooltip: a borderless, topmost window next to the selection. Arrow keys move through the items, Enter picks
/// one, and Escape, or clicking elsewhere, closes it.
/// </summary>
public partial class TooltipWindow : Window
{
    /// <summary>The selection, caret or mouse, in physical screen pixels.</summary>
    private readonly Rect _anchor;

    /// <summary>
    /// How long to wait for the tips before showing "Loading…". Most scripts answer sooner, so the tooltip opens
    /// straight to the tips, without first showing "Loading…" and then changing size.
    /// </summary>
    private static readonly TimeSpan LoadingDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>How far the tooltip slides in from, toward the selection.</summary>
    private const double RevealSlide = 6;

    private DispatcherTimer? _loadingTimer;
    private bool _revealed;

    /// <summary>Whether the tooltip is above the selection, because there's no room below it.</summary>
    private bool _placedAbove;

    public TooltipWindow(Rect anchor)
    {
        _anchor = anchor;
        InitializeComponent();
        ApplyTheme(IsLightTheme());

        SourceInitialized += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => CloseBy(TooltipCloseReason.LostFocus);
        Closed += (_, _) => _loadingTimer?.Stop();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>The person picked an item with Enter or a click.</summary>
    public event EventHandler<TipItem>? Picked;

    public TooltipCloseReason? CloseReason { get; private set; }

    public void ShowLoading()
    {
        LoadingText.Visibility = Visibility.Visible;
        List.Visibility = Visibility.Collapsed;
        StatusText.Visibility = Visibility.Collapsed;

        if (!_revealed && _loadingTimer is null)
        {
            _loadingTimer = new DispatcherTimer(LoadingDelay, DispatcherPriority.Normal, (_, _) => Reveal(), Dispatcher);
        }
    }

    public void ShowTips(IReadOnlyList<TipItem> tips)
    {
        LoadingText.Visibility = Visibility.Collapsed;
        StatusText.Visibility = Visibility.Collapsed;
        List.Visibility = Visibility.Visible;
        List.ItemsSource = tips.Select(tip => new TipRow(tip)).ToList();
        List.SelectedIndex = 0;

        // Focus the selected row, so the arrow keys move from it.
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)
        {
            first.Focus();
        }

        Reveal();
    }

    /// <summary>A short message under the items, e.g. "Copied".</summary>
    public void ShowStatus(string message)
    {
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
        Reveal();
    }

    public void CloseBy(TooltipCloseReason reason)
    {
        if (CloseReason is not null)
        {
            return;
        }

        CloseReason = reason;
        Close();
    }

    /// <summary>
    /// Fades the tooltip in, sliding it a little away from the selection. It waits until the window has its size and
    /// place, so the tooltip doesn't visibly jump or resize as it opens.
    /// </summary>
    private void Reveal()
    {
        if (_revealed)
        {
            return;
        }

        _revealed = true;
        _loadingTimer?.Stop();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (CloseReason is not null)
            {
                return;
            }

            // Respect "Animation effects" being off in Windows' settings.
            if (!SystemParameters.ClientAreaAnimation)
            {
                Root.Opacity = 1;
                return;
            }

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(160);
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            RootOffset.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(_placedAbove ? RevealSlide : -RevealSlide, 0, duration) { EasingFunction = ease });
        });
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseBy(TooltipCloseReason.Dismissed);
                break;

            case Key.Enter:
                e.Handled = true;
                if (List.Visibility == Visibility.Visible && List.SelectedItem is TipRow row)
                {
                    Picked?.Invoke(this, row.Tip);
                }

                break;
        }
    }

    private void OnItemClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: TipRow row })
        {
            e.Handled = true;
            Picked?.Invoke(this, row.Tip);
        }
    }

    /// <summary>Below the anchor, or above it if there's no room below, and always on the anchor's screen.</summary>
    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out var window))
        {
            return;
        }

        var width = window.Right - window.Left;
        var height = window.Bottom - window.Top;

        var anchorPoint = new NativeMethods.POINT { X = (int)_anchor.Left, Y = (int)_anchor.Bottom };
        var monitor = NativeMethods.MonitorFromPoint(anchorPoint, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        var work = info.rcWork;

        // The window has a transparent margin around the visible box, for the shadow.
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var margin = (int)Math.Round(Root.Margin.Left * scale);
        var gap = (int)Math.Round(4 * scale);

        var x = (int)_anchor.Left - margin;
        var y = (int)_anchor.Bottom + gap - margin;
        _placedAbove = y + height > work.Bottom;
        if (_placedAbove)
        {
            y = (int)_anchor.Top - gap - height + margin;
        }

        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));

        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            x,
            y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    private static bool IsLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
    }

    private void ApplyTheme(bool light)
    {
        static SolidColorBrush Brush(uint argb) => new(Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

        Resources["TipBackground"] = Brush(light ? 0xFFF9F9F9u : 0xFF2C2C2Cu);
        Resources["TipBorder"] = Brush(light ? 0x1F000000u : 0x33FFFFFFu);
        Resources["TipForeground"] = Brush(light ? 0xFF1B1B1Bu : 0xFFF3F3F3u);
        Resources["TipMuted"] = Brush(light ? 0xFF5F5F5Fu : 0xFFB0B0B0u);
        Resources["TipHover"] = Brush(light ? 0x0F000000u : 0x14FFFFFFu);
        Resources["TipSelection"] = Brush(light ? 0xFF005FB8u : 0xFF60CDFFu);
        Resources["TipSelectionForeground"] = Brush(light ? 0xFFFFFFFFu : 0xFF000000u);
    }
}

public enum TooltipCloseReason
{
    /// <summary>Escape, or nothing left to show. Give the focus back to the app the person was using.</summary>
    Dismissed,

    /// <summary>The person clicked somewhere else, which now has the focus.</summary>
    LostFocus,

    /// <summary>Tip did what the item asked, e.g. opened a URL, which now has the focus.</summary>
    Done,

    /// <summary>The shortcut was pressed again, and a new tooltip replaces this one.</summary>
    Replaced,
}
