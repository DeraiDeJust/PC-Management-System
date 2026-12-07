using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CafeManagement.Client.Views;

public partial class QuoteBubbleWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    public event Action? DismissRequested;
    private Window? _ownerWindow;

    public QuoteBubbleWindow()
    {
        InitializeComponent();
    }

    public void SetQuote(string text, string? author)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            QuoteTextBlock.Text = string.Empty;
        }
        else
        {
            var trimmed = text.Trim();
            QuoteTextBlock.Text = trimmed.StartsWith("\"") ? trimmed : $"\"{trimmed}\"";
        }

        if (string.IsNullOrWhiteSpace(author))
        {
            AuthorTextBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            var trimmedAuthor = author.Trim();
            AuthorTextBlock.Text = trimmedAuthor.StartsWith("—") || trimmedAuthor.StartsWith("-")
                ? trimmedAuthor
                : $"— {trimmedAuthor}";
            AuthorTextBlock.Visibility = Visibility.Visible;
        }
    }

    public void ShowQuote(string text, string? author, Window ownerWindow)
    {
        _ownerWindow = ownerWindow;
        SetQuote(text, author);
        UpdatePosition(ownerWindow);
        UpdateBubbleGeometry();

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));
            BeginAnimation(OpacityProperty, anim);
        }

        EnsureTopmost();
    }

    public void Dismiss()
    {
        if (!IsVisible) return;

        var anim = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(180));
        anim.Completed += (s, e) =>
        {
            Hide();
        };
        BeginAnimation(OpacityProperty, anim);
    }

    public void UpdatePosition(Window ownerWindow)
    {
        _ownerWindow = ownerWindow;
        if (!ownerWindow.IsVisible || ownerWindow.WindowState == WindowState.Minimized)
        {
            Hide();
            return;
        }

        var screenWidth = SystemParameters.PrimaryScreenWidth;
        var screenHeight = SystemParameters.PrimaryScreenHeight;

        Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var bubbleWidth = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        var bubbleHeight = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        if (bubbleWidth <= 0) bubbleWidth = 260;
        if (bubbleHeight <= 0) bubbleHeight = 70;

        // Position horizontally: centered relative to the floating owner window
        var left = ownerWindow.Left + (ownerWindow.ActualWidth - bubbleWidth) / 2.0;

        // Keep within screen edges with padding
        if (left + bubbleWidth > screenWidth - 10)
        {
            left = screenWidth - bubbleWidth - 10;
        }
        if (left < 10)
        {
            left = 10;
        }

        // Position vertically: placed right BELOW the floating owner window (gap of 3px)
        var top = ownerWindow.Top + ownerWindow.ActualHeight + 3;

        // If placing it below would clip beyond the bottom of the screen, adjust to fit on screen
        if (top + bubbleHeight > screenHeight - 10)
        {
            top = screenHeight - bubbleHeight - 10;
        }

        Left = left;
        Top = top;

        UpdateBubbleGeometry();
    }

    private void ContentContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBubbleGeometry();
    }

    public void UpdateBubbleGeometry()
    {
        var w = ContentContainer.ActualWidth;
        var h = ContentContainer.ActualHeight;

        if (w <= 0 || h <= 0)
        {
            ContentContainer.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            w = ContentContainer.DesiredSize.Width > 0 ? ContentContainer.DesiredSize.Width : 240;
            h = ContentContainer.DesiredSize.Height > 0 ? ContentContainer.DesiredSize.Height : 60;
        }

        const double r = 8.0;      // corner radius
        const double ah = 9.0;     // arrow height
        const double aw = 18.0;    // arrow base width
        const double strokeOffset = 0.75; // half stroke offset for crisp 1.5px rendering

        // Determine arrow apex horizontal position: aligns toward the owner window center
        double cx = w / 2.0;
        if (_ownerWindow != null && _ownerWindow.IsVisible)
        {
            var ownerCenter = _ownerWindow.Left + _ownerWindow.ActualWidth / 2.0;
            var bubbleLeft = this.Left + RootGrid.Margin.Left;
            var targetCx = ownerCenter - bubbleLeft;
            var minCx = r + aw / 2.0 + 4.0;
            var maxCx = w - r - aw / 2.0 - 4.0;
            if (maxCx > minCx)
            {
                cx = Math.Clamp(targetCx, minCx, maxCx);
            }
        }

        var geom = new PathGeometry();
        var fig = new PathFigure
        {
            StartPoint = new System.Windows.Point(cx - aw / 2.0, ah),
            IsClosed = true,
            IsFilled = true
        };

        // 1. Arrow up to apex
        fig.Segments.Add(new LineSegment(new System.Windows.Point(cx, strokeOffset), true));
        // 2. Arrow down to right base
        fig.Segments.Add(new LineSegment(new System.Windows.Point(cx + aw / 2.0, ah), true));
        // 3. Top edge to top-right corner
        fig.Segments.Add(new LineSegment(new System.Windows.Point(w - r, ah), true));
        // 4. Top-right arc
        fig.Segments.Add(new ArcSegment(new System.Windows.Point(w - strokeOffset, ah + r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true));
        // 5. Right edge down
        fig.Segments.Add(new LineSegment(new System.Windows.Point(w - strokeOffset, ah + h - r), true));
        // 6. Bottom-right arc
        fig.Segments.Add(new ArcSegment(new System.Windows.Point(w - r, ah + h - strokeOffset), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true));
        // 7. Bottom edge to bottom-left corner
        fig.Segments.Add(new LineSegment(new System.Windows.Point(r, ah + h - strokeOffset), true));
        // 8. Bottom-left arc
        fig.Segments.Add(new ArcSegment(new System.Windows.Point(strokeOffset, ah + h - r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true));
        // 9. Left edge up
        fig.Segments.Add(new LineSegment(new System.Windows.Point(strokeOffset, ah + r), true));
        // 10. Top-left arc
        fig.Segments.Add(new ArcSegment(new System.Windows.Point(r, ah), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, true));
        // 11. Connect back to arrow left base seamlessly
        fig.Segments.Add(new LineSegment(new System.Windows.Point(cx - aw / 2.0, ah), true));

        geom.Figures.Add(fig);
        BubblePath.Data = geom;
    }

    public void EnsureTopmost()
    {
        if (!IsVisible) return;

        try
        {
            Topmost = true;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
        }
        catch
        {
            // Ignore topmost enforcement errors
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DismissRequested?.Invoke();
        Dismiss();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                EnsureTopmost();
            }
            catch
            {
                // Ignore drag errors
            }
        }
    }
}
