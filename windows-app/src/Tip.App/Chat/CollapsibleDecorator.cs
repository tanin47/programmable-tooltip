using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tip.App.Chat;

/// <summary>
/// Shows only the first <see cref="CollapsedLines"/> lines of its child's text until it's expanded, and says when the
/// child is taller than that, e.g. to offer "Show more". It works it out at every layout, so it follows the window's width.
/// </summary>
public sealed class CollapsibleDecorator : Decorator
{
    private bool _isExpanded;

    public CollapsibleDecorator() => ClipToBounds = true;

    public int CollapsedLines { get; init; } = 8;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            _isExpanded = value;
            InvalidateMeasure();
        }
    }

    /// <summary>Whether the child is taller than <see cref="CollapsedLines"/> lines, whether or not it's expanded.</summary>
    public bool IsOverflowing { get; private set; }

    public event EventHandler? OverflowChanged;

    private double CollapsedHeight
    {
        get
        {
            var font = (FontFamily)GetValue(TextElement.FontFamilyProperty);
            var size = (double)GetValue(TextElement.FontSizeProperty);
            return Math.Ceiling(CollapsedLines * font.LineSpacing * size);
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null)
        {
            return default;
        }

        Child.Measure(new Size(constraint.Width, double.PositiveInfinity));
        var full = Child.DesiredSize;
        var collapsed = CollapsedHeight;

        // A little slack, so a message that just fits isn't cut by rounding.
        var overflowing = full.Height > collapsed + 1;
        if (overflowing != IsOverflowing)
        {
            IsOverflowing = overflowing;
            // Not during layout: the handler shows or hides a button, which needs another layout pass.
            Dispatcher.InvokeAsync(() => OverflowChanged?.Invoke(this, EventArgs.Empty));
        }

        var height = overflowing && !_isExpanded ? collapsed : full.Height;
        return new Size(full.Width, Math.Min(height, constraint.Height));
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        // Lay the child out at its full height; ClipToBounds hides what doesn't fit.
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, Math.Max(arrangeSize.Height, Child.DesiredSize.Height)));
        return arrangeSize;
    }
}
