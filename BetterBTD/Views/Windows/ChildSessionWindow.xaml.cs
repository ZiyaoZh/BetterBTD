using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using BetterBTD.Models.ChildSession;
using BetterBTD.Services.ChildSession;
using BetterBTD.ViewModels;

namespace BetterBTD.Views.Windows;

public partial class ChildSessionWindow : Window
{
    private const double NormalWidth = 1280;
    private const double NormalHeight = 754;
    private const double SmallWidth = 640;
    private const double SmallHeight = 394;
    private const double AspectRatio = 16.0 / 9.0;
    private const int WmSizing = 0x0214;
    private const int WmszLeft = 1;
    private const int WmszRight = 2;
    private const int WmszTop = 3;
    private const int WmszTopLeft = 4;
    private const int WmszTopRight = 5;
    private const int WmszBottom = 6;
    private const int WmszBottomLeft = 7;
    private const int WmszBottomRight = 8;

    private readonly ChildSessionService _service;
    private readonly ChildSessionWindowViewModel _viewModel;
    private HwndSource? _hwndSource;
    private bool _allowClose;
    private bool _isSmallWindowMode;
    private bool _suppressPositionSave;

    internal ChildSessionWindow(ChildSessionService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        InitializeComponent();
        DataContext = _viewModel = new ChildSessionWindowViewModel(service, this, ToggleSmallWindowMode);
        RdpHostElement.Child = service.RdpHost;
        Topmost = service.TopmostEnabled;
        RestoreSavedPosition(isSmallWindow: false);
    }

    public void AllowClose()
    {
        _allowClose = true;
    }

    private void ToggleSmallWindowMode()
    {
        SaveCurrentPosition();
        _isSmallWindowMode = !_isSmallWindowMode;
        _viewModel.SetSmallWindowModeState(_isSmallWindowMode);

        _suppressPositionSave = true;
        try
        {
            if (WindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Normal;
            }

            Width = _isSmallWindowMode ? SmallWidth : NormalWidth;
            Height = _isSmallWindowMode ? SmallHeight : NormalHeight;
            RestoreSavedPosition(_isSmallWindowMode);
        }
        finally
        {
            _suppressPositionSave = false;
        }
    }

    private void RestoreSavedPosition(bool isSmallWindow)
    {
        var saved = isSmallWindow ? _service.SmallWindowPosition : _service.NormalWindowPosition;
        if (saved is null)
        {
            return;
        }

        _suppressPositionSave = true;
        try
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var (clampedLeft, clampedTop) = ClampToVirtualScreen(saved.Left, saved.Top, Width, Height);
            Left = clampedLeft;
            Top = clampedTop;
        }
        finally
        {
            _suppressPositionSave = false;
        }
    }

    private void SaveCurrentPosition()
    {
        if (_suppressPositionSave || !IsLoaded || WindowState != WindowState.Normal)
        {
            return;
        }

        if (double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        _service.SaveWindowPosition(_isSmallWindowMode, (int)Math.Round(Left), (int)Math.Round(Top));
    }

    private static (double Left, double Top) ClampToVirtualScreen(
        double left,
        double top,
        double width,
        double height)
    {
        var minLeft = SystemParameters.VirtualScreenLeft;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxLeft = minLeft + Math.Max(0, SystemParameters.VirtualScreenWidth - Math.Min(width, 200));
        var maxTop = minTop + Math.Max(0, SystemParameters.VirtualScreenHeight - Math.Min(height, 120));
        return (
            Math.Clamp(left, minLeft, maxLeft),
            Math.Clamp(top, minTop, maxTop));
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _hwndSource?.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmSizing && _service.KeepAspectRatio && lParam != nint.Zero)
        {
            var rect = Marshal.PtrToStructure<NativeRect>(lParam);
            var chromeWidth = Math.Max(0, (int)Math.Round(ActualWidth - RdpHostElement.ActualWidth));
            var chromeHeight = Math.Max(0, (int)Math.Round(ActualHeight - RdpHostElement.ActualHeight));
            var edge = wParam.ToInt32();

            var contentWidth = Math.Max(160, (rect.Right - rect.Left) - chromeWidth);
            var contentHeight = Math.Max(90, (rect.Bottom - rect.Top) - chromeHeight);

            if (edge is WmszTop or WmszBottom)
            {
                var targetWidth = (int)Math.Round(contentHeight * AspectRatio) + chromeWidth;
                rect.Right = rect.Left + targetWidth;
            }
            else
            {
                var targetHeight = (int)Math.Round(contentWidth / AspectRatio) + chromeHeight;
                if (edge is WmszTopLeft or WmszTopRight)
                {
                    rect.Top = rect.Bottom - targetHeight;
                }
                else
                {
                    rect.Bottom = rect.Top + targetHeight;
                }
            }

            Marshal.StructureToPtr(rect, lParam, fDeleteOld: false);
            handled = true;
            return new nint(1);
        }

        return nint.Zero;
    }

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        SaveCurrentPosition();
    }

    private void OnMoreOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.ContextMenu is { } menu)
        {
            menu.DataContext = DataContext;
            menu.PlacementTarget = element;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        SaveCurrentPosition();
        if (_allowClose || Application.Current?.Dispatcher.HasShutdownStarted == true)
        {
            return;
        }

        e.Cancel = true;
        Hide();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        SaveCurrentPosition();
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        RdpHostElement.Child = null;
        _viewModel.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
