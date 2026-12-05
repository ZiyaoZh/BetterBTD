using Btd6.AutoVision;
using BetterBTD.Services.Tasks.CaptureAnalysis;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BetterBTD.Helpers.Extensions;
using BetterBTD.Models;
using BetterBTD.Models.ScriptExecution;
using BetterBTD.Services;
using BetterBTD.Services.Start.Capture;
using Fischless.GameCapture;
using OpenCvSharp;
using UiFluentWindow = Wpf.Ui.Controls.FluentWindow;
using WpfRect = System.Windows.Rect;
using Size = OpenCvSharp.Size;

namespace BetterBTD.Views.Windows;

public partial class CaptureTestWindow : UiFluentWindow
{
    private readonly LocalizationService _localizationService = LocalizationService.Instance;
    private readonly CaptureTestStageStateDisplayService _captureTestStageStateDisplayService = CaptureTestStageStateDisplayService.Instance;
    private VisionSnapshot? _vision;
    private bool _reading;
    private IGameCapture? _capture;
    private Size _cachedFrameSize;
    private readonly Stopwatch _captureStatsUpdateTimer = new();
    private readonly Stopwatch _ocrStatsUpdateTimer = new();
    private long _captureElapsedMilliseconds;
    private long _transferElapsedMilliseconds;
    private long _ocrElapsedMilliseconds;
    private long _captureCount;
    private long _changedFrameCount;
    private long _unchangedFrameCount;
    private long _unchangedFrameStreak;
    private string _captureModeName = "Unknown";
    private string? _lastError;
    private string? _lastOcrError;
    private string? _windowDisplayName;
    private bool _lastCaptureFailed = true;
    private bool _lastOcrFailed = true;
    private int _lastFrameWidth;
    private int _lastFrameHeight;
    private GameStageStateSnapshot? _lastStageStateSnapshot;
    private ulong? _lastFrameSignature;
    private ulong _currentFrameSignature;
    public CaptureTestWindow()
    {
        InitializeComponent();
        _localizationService.LanguageChanged += OnLanguageChanged;
        ApplyLocalization();
        Closed += OnClosed;
    }

    public void StartCapture(nint hWnd, GameCaptureOptions options, string? windowDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (hWnd == nint.Zero)
        {
            throw new ArgumentException("The selected window handle is invalid.", nameof(hWnd));
        }

        _windowDisplayName = windowDisplayName;
        _captureModeName = options.CaptureModeName;
        ResetCaptureDiagnostics();
        _captureStatsUpdateTimer.Restart();
        _ocrStatsUpdateTimer.Restart();
        ApplyLocalization();

        _capture = GameCaptureFactory.Create(ParseCaptureMode(options.CaptureModeName));
        try
        {
            _capture.Start(hWnd, new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["autoFixWin11BitBlt"] = options.AutoFixWin11BitBlt
            });
        }
        catch (Exception ex)
        {
            _lastError = ex.ToString();
            _lastCaptureFailed = true;
            EmptyStateTextBlock.Text = _lastError;
            EmptyStateTextBlock.Visibility = Visibility.Visible;
            CaptureStatsTextBlock.Text = $"{_localizationService.T("CaptureTest.Mode")}: {_captureModeName} | {_localizationService.T("CaptureTest.StartFailed")}";
            UpdateOcrStatsText(failed: true, force: true);
            throw;
        }

        CompositionTarget.Rendering += OnRendering;
    }

    private async void OnRendering(object? sender, EventArgs e)
    {
        if (_capture is null || _reading)
        {
            return;
        }

        Mat? capturedFrame = null;
        var captureStopwatch = Stopwatch.StartNew();
        try
        {
            capturedFrame = _capture.Capture();
        }
        catch (Exception ex)
        {
            captureStopwatch.Stop();
            _lastError = ex.ToString();
            _lastCaptureFailed = true;
            EmptyStateTextBlock.Text = _lastError;
            EmptyStateTextBlock.Visibility = Visibility.Visible;
            UpdateStatsText(failed: true);
            UpdateOcrStatsText(failed: true);
            return;
        }

        using (capturedFrame)
        {
            captureStopwatch.Stop();
            _captureElapsedMilliseconds += captureStopwatch.ElapsedMilliseconds;

            if (capturedFrame is null || capturedFrame.Empty())
            {
                _lastCaptureFailed = true;
                EmptyStateTextBlock.Visibility = Visibility.Visible;
                EmptyStateTextBlock.Text = string.IsNullOrWhiteSpace(_lastError)
                    ? _localizationService.T("CaptureTest.WaitingOrFailed")
                    : _lastError;
                UpdateStatsText(failed: true);
                UpdateOcrStatsText(failed: true);
                CaptureOverlayCanvas.Children.Clear();
                return;
            }

            _lastError = null;
            _lastCaptureFailed = false;
            EmptyStateTextBlock.Visibility = Visibility.Collapsed;
            _captureCount++;
            _lastFrameWidth = capturedFrame.Width;
            _lastFrameHeight = capturedFrame.Height;
            UpdateFrameDiagnostics(capturedFrame);
            _reading = true;
            try
            {
                await ReadVisionAsync(capturedFrame);
                if (_capture is null)
                {
                    return;
                }
            }
            finally
            {
                _reading = false;
            }

            var transferStopwatch = Stopwatch.StartNew();
            if (_cachedFrameSize != capturedFrame.Size() || DisplayCaptureResultImage.Source is not WriteableBitmap bitmap)
            {
                DisplayCaptureResultImage.Source = capturedFrame.ToWriteableBitmap();
                _cachedFrameSize = capturedFrame.Size();
            }
            else
            {
                capturedFrame.UpdateWriteableBitmap(bitmap);
            }

            transferStopwatch.Stop();
            _transferElapsedMilliseconds += transferStopwatch.ElapsedMilliseconds;

            UpdateStatsText(failed: false, width: capturedFrame.Width, height: capturedFrame.Height);
            UpdateOcrStatsText(_lastOcrFailed);
            UpdateOverlayRegions(capturedFrame);
        }
    }

    private double AverageMilliseconds(long totalMilliseconds)
    {
        return _captureCount == 0 ? 0d : totalMilliseconds / (double)_captureCount;
    }

    private async Task ReadVisionAsync(Mat frame)
    {
        var timer = Stopwatch.StartNew();
        var capturedAt = DateTimeOffset.UtcNow;
        try
        {
            _vision = await Task.Run(() => AutoVisionFrames.Read(frame));
            _lastStageStateSnapshot = GameStageStateService.FromVision(_vision, capturedAt);
            _lastOcrFailed = false;
            _lastOcrError = null;
        }
        catch (Exception ex)
        {
            _vision = null;
            _lastStageStateSnapshot = null;
            _lastOcrFailed = true;
            _lastOcrError = ex.Message;
        }
        finally
        {
            _ocrElapsedMilliseconds += timer.ElapsedMilliseconds;
        }
    }

    private void ApplyLocalization()
    {
        var title = _localizationService.T("CaptureTest.WindowTitle");
        Title = title;
        TestTitleBar.Title = title;

        var targetLabel = _localizationService.T("CaptureTest.TargetWindow");
        CaptureTargetTextBlock.Text = string.IsNullOrWhiteSpace(_windowDisplayName)
            ? targetLabel
            : $"{targetLabel}: {_windowDisplayName}";

        if (string.IsNullOrWhiteSpace(_lastError))
        {
            EmptyStateTextBlock.Text = _localizationService.T("CaptureTest.WaitingOrFailed");
        }

        UpdateStatsText(_lastCaptureFailed, _lastFrameWidth, _lastFrameHeight, force: true);
        UpdateOcrStatsText(_lastOcrFailed, force: true);
    }

    private void UpdateStatsText(bool failed, int width = 0, int height = 0, bool force = false)
    {
        if (!force && _captureStatsUpdateTimer.IsRunning && _captureStatsUpdateTimer.ElapsedMilliseconds < 250)
        {
            return;
        }

        _captureStatsUpdateTimer.Restart();
        var modeLabel = _localizationService.T("CaptureTest.Mode");
        var changedSamplesLabel = _localizationService.T("CaptureTest.ChangedSamples");
        var unchangedSamplesLabel = _localizationService.T("CaptureTest.UnchangedSamples");
        var unchangedStreakLabel = _localizationService.T("CaptureTest.UnchangedStreak");
        CaptureStatsTextBlock.Text = failed
            ? $"{modeLabel}: {_captureModeName} | {_localizationService.T("CaptureTest.CaptureFailedRecent")}"
            : $"{modeLabel}: {_captureModeName} | {_localizationService.T("CaptureTest.FrameSize")}: {width}x{height} | " +
              $"{_localizationService.T("CaptureTest.AvgCapture")}: {AverageMilliseconds(_captureElapsedMilliseconds):F2} ms | " +
              $"{_localizationService.T("CaptureTest.AvgDisplay")}: {AverageMilliseconds(_transferElapsedMilliseconds):F2} ms | " +
              $"{_localizationService.T("CaptureTest.AvgTotal")}: {AverageMilliseconds(_captureElapsedMilliseconds + _transferElapsedMilliseconds):F2} ms | " +
              $"{_localizationService.T("CaptureTest.SampleCount")}: {_captureCount} | " +
              $"{changedSamplesLabel}: {_changedFrameCount} | " +
              $"{unchangedSamplesLabel}: {_unchangedFrameCount} | " +
              $"{unchangedStreakLabel}: {_unchangedFrameStreak} | " +
              $"Sig: 0x{_currentFrameSignature:X16}";
    }

    private void UpdateOcrStatsText(bool failed, bool force = false)
    {
        if (!force && _ocrStatsUpdateTimer.IsRunning && _ocrStatsUpdateTimer.ElapsedMilliseconds < 250)
        {
            return;
        }

        _ocrStatsUpdateTimer.Restart();
        var displayModel = _captureTestStageStateDisplayService.Build(
            _localizationService,
            failed,
            _lastOcrError,
            _lastStageStateSnapshot,
            AverageMilliseconds(_ocrElapsedMilliseconds),
            _vision);

        StageStateDetailsTextBlock.Text = displayModel.SummaryText + Environment.NewLine + displayModel.DetailsText;
    }

    private void UpdateOverlayRegions(Mat frame)
    {
        CaptureOverlayCanvas.Children.Clear();
        if (_vision is null || CaptureOverlayCanvas.ActualWidth <= 0 || CaptureOverlayCanvas.ActualHeight <= 0)
        {
            return;
        }

        var image = CalculateDisplayedFrameBounds(frame.Width, frame.Height, CaptureOverlayCanvas.ActualWidth, CaptureOverlayCanvas.ActualHeight);
        foreach (var control in _vision.Controls)
        {
            var bounds = control.Bounds;
            var x = image.Left + bounds.X * image.Width / 1920;
            var y = image.Top + bounds.Y * image.Height / 1080;
            var rectangle = new Rectangle
            {
                Width = bounds.Width * image.Width / 1920,
                Height = bounds.Height * image.Height / 1080,
                Stroke = control.CanClick ? Brushes.LimeGreen : Brushes.Goldenrod,
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(rectangle, x);
            Canvas.SetTop(rectangle, y);
            CaptureOverlayCanvas.Children.Add(rectangle);
            var label = new TextBlock
            {
                Text = CaptureTestStageStateDisplayService.DescribeControl(control),
                Foreground = Brushes.White,
                Background = Brushes.Black,
                FontSize = 10,
                MaxWidth = image.Width,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, Math.Max(image.Top, y - 13));
            CaptureOverlayCanvas.Children.Add(label);
        }
    }

    private static WpfRect CalculateDisplayedFrameBounds(int frameWidth, int frameHeight, double containerWidth, double containerHeight)
    {
        var scale = Math.Min(containerWidth / frameWidth, containerHeight / frameHeight);
        var width = frameWidth * scale;
        var height = frameHeight * scale;
        var x = (containerWidth - width) / 2d;
        var y = (containerHeight - height) / 2d;
        return new WpfRect(x, y, width, height);
    }

    private void ResetCaptureDiagnostics()
    {
        _cachedFrameSize = default;
        _captureElapsedMilliseconds = 0;
        _transferElapsedMilliseconds = 0;
        _ocrElapsedMilliseconds = 0;
        _captureCount = 0;
        _changedFrameCount = 0;
        _unchangedFrameCount = 0;
        _unchangedFrameStreak = 0;
        _lastFrameSignature = null;
        _currentFrameSignature = 0;
        _lastError = null;
        _lastOcrError = null;
        _lastCaptureFailed = true;
        _lastOcrFailed = true;
        _lastFrameWidth = 0;
        _lastFrameHeight = 0;
        _lastStageStateSnapshot = null;
        _vision = null;
    }

    private void UpdateFrameDiagnostics(Mat capturedFrame)
    {
        var signature = ComputeFrameSignature(capturedFrame);
        if (_lastFrameSignature.HasValue)
        {
            if (_lastFrameSignature.Value == signature)
            {
                _unchangedFrameCount++;
                _unchangedFrameStreak++;
            }
            else
            {
                _changedFrameCount++;
                _unchangedFrameStreak = 0;
            }
        }

        _lastFrameSignature = signature;
        _currentFrameSignature = signature;
    }

    private static unsafe ulong ComputeFrameSignature(Mat frame)
    {
        var bytesPerPixel = frame.ElemSize();
        var rowStep = Math.Max(1, frame.Rows / 32);
        var colStep = Math.Max(1, frame.Cols / 32);
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;

        var hash = offsetBasis;
        hash = (hash ^ (uint)frame.Rows) * prime;
        hash = (hash ^ (uint)frame.Cols) * prime;
        hash = (hash ^ (uint)bytesPerPixel) * prime;

        var basePtr = (byte*)frame.Data.ToPointer();
        var stride = frame.Step();

        for (var row = 0; row < frame.Rows; row += rowStep)
        {
            var rowPtr = basePtr + row * stride;
            for (var col = 0; col < frame.Cols; col += colStep)
            {
                var pixelPtr = rowPtr + col * bytesPerPixel;
                for (var channel = 0; channel < bytesPerPixel; channel++)
                {
                    hash ^= pixelPtr[channel];
                    hash *= prime;
                }
            }
        }

        return hash;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(ApplyLocalization);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _localizationService.LanguageChanged -= OnLanguageChanged;
        CompositionTarget.Rendering -= OnRendering;
        DisplayCaptureResultImage.Source = null;
        _capture?.Stop();
        _capture?.Dispose();
        _capture = null;
        ResetCaptureDiagnostics();
        _captureStatsUpdateTimer.Stop();
        _ocrStatsUpdateTimer.Stop();
        CaptureOverlayCanvas.Children.Clear();
    }

    private static CaptureModes ParseCaptureMode(string captureModeName)
    {
        if (string.IsNullOrWhiteSpace(captureModeName) ||
            !Enum.TryParse<CaptureModes>(captureModeName, true, out var captureMode))
        {
            throw new ArgumentOutOfRangeException(nameof(captureModeName), captureModeName, "Unsupported capture mode.");
        }

        return captureMode;
    }
}
