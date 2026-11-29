using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TailscaleClient.Core;
using Windows.Foundation;

namespace TailscaleClient.Views;

// Pings one device once per second and charts the latency, like the macOS client's Ping window.
public sealed partial class PingView : UserControl
{
    private enum PingPath { Direct, Relayed, PeerRelay, Local, Timeout, Error }

    private sealed record Sample(DateTime Time, double LatencyMs, PingPath Path, string Detail)
    {
        public bool Replied => Path is not (PingPath.Timeout or PingPath.Error);
    }

    private const int ChartCapacity = 60;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(3);

    private string _ip;
    private readonly List<Sample> _samples = [];
    private CancellationTokenSource _cts;
    private Sample _latest;

    // Session totals; the chart only shows the last ChartCapacity pings.
    private int _sent;
    private int _received;
    private double _min = double.MaxValue;
    private double _max;
    private double _sum;

    public bool IsRunning => _cts != null;

    public PingView()
    {
        InitializeComponent();
        ChartSubtitle.Text = $"· last {ChartCapacity} pings";
        PauseButton.IsEnabled = false;

        // Shapes drawn in code hold the old theme's brushes until they are drawn again.
        // Wait a tick so the probes have picked up the new theme.
        ActualThemeChanged += (s, e) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_latest != null)
            {
                UpdateSummary(_latest);
            }
            Redraw();
        });
    }

    // Points the view at another address. Pinging the same address again keeps the
    // session going, so the caller can refresh the device without losing the chart.
    public void SetTarget(string ip)
    {
        if (ip == _ip)
        {
            return;
        }

        Stop();
        _ip = ip;
        Reset();
        PauseButton.IsEnabled = ip != null;
    }

    private void UserControl_Unloaded(object sender, RoutedEventArgs e) => Stop();

    #region Pinging

    public void Start()
    {
        if (_cts != null || _ip == null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _ = RunAsync(_ip, _cts.Token);
        UpdateButton();
        if (_latest == null)
        {
            PathText.Text = "Waiting for the first reply…";
            Redraw();
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        UpdateButton();
        if (_latest == null)
        {
            PathText.Text = "Not started";
            Redraw();
        }
    }

    private void UpdateButton()
    {
        PauseIcon.Glyph = IsRunning ? "" : "";
        PauseText.Text = IsRunning ? "Pause" : _sent == 0 ? "Start" : "Resume";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PauseButton, PauseText.Text);

        // Only the call to action is accented; while running the button is secondary.
        if (IsRunning)
        {
            PauseButton.ClearValue(StyleProperty);
        }
        else
        {
            PauseButton.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        }
    }

    // Runs on the UI thread: every await resumes there, so samples can be added directly.
    private async Task RunAsync(string ip, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var stopwatch = Stopwatch.StartNew();
            Sample sample;
            try
            {
                var result = await API.PingAsync(ip, ReplyTimeout, token);
                sample = ToSample(result);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
                sample = new Sample(DateTime.Now, 0, PingPath.Error, "Can't reach the Tailscale service");
            }

            if (token.IsCancellationRequested)
            {
                return;
            }
            AddSample(sample);

            var wait = Interval - stopwatch.Elapsed;
            if (wait > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(wait, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private static Sample ToSample(Types.PingResult result)
    {
        var now = DateTime.Now;
        if (result == null)
        {
            return new Sample(now, 0, PingPath.Timeout, $"No reply within {ReplyTimeout.TotalSeconds:0} s");
        }
        if (!string.IsNullOrEmpty(result.Err))
        {
            return new Sample(now, 0, PingPath.Error, result.Err);
        }

        var latency = result.LatencySeconds * 1000;
        if (!string.IsNullOrEmpty(result.Endpoint))
        {
            return new Sample(now, latency, PingPath.Direct, $"Direct · {result.Endpoint}");
        }
        if (!string.IsNullOrEmpty(result.PeerRelay))
        {
            return new Sample(now, latency, PingPath.PeerRelay, $"Via peer relay · {result.PeerRelay}");
        }
        if (result.DERPRegionID != 0)
        {
            var region = string.IsNullOrEmpty(result.DERPRegionCode) ? result.DERPRegionID.ToString() : result.DERPRegionCode;
            return new Sample(now, latency, PingPath.Relayed, $"Relayed via DERP ({region})");
        }
        if (result.IsLocalIP)
        {
            return new Sample(now, latency, PingPath.Local, "This device");
        }
        return new Sample(now, latency, PingPath.Direct, "Direct");
    }

    private void AddSample(Sample sample)
    {
        _samples.Add(sample);
        if (_samples.Count > ChartCapacity)
        {
            _samples.RemoveAt(0);
        }

        _sent++;
        if (sample.Replied)
        {
            _received++;
            _min = Math.Min(_min, sample.LatencyMs);
            _max = Math.Max(_max, sample.LatencyMs);
            _sum += sample.LatencyMs;
        }

        UpdateSummary(sample);
        Redraw();
    }

    #endregion

    #region Text

    private static string FormatMs(double ms) => ms < 10 ? ms.ToString("0.0") : ms.ToString("0");

    private void UpdateSummary(Sample latest)
    {
        _latest = latest;
        var statusBrush = latest.Replied ? SecondaryProbe.Fill : CriticalProbe.Fill;
        PathIcon.Foreground = statusBrush;
        PathText.Foreground = statusBrush;

        if (latest.Replied)
        {
            LatencyText.Text = FormatMs(latest.LatencyMs);
            LatencyUnitText.Visibility = Visibility.Visible;
            PathIcon.Glyph = IsRelayed(latest) ? "" : "";
        }
        else
        {
            LatencyText.Text = "—";
            LatencyUnitText.Visibility = Visibility.Collapsed;
            PathIcon.Glyph = "";
        }
        PathText.Text = latest.Detail;
        ToolTipService.SetToolTip(PathText, latest.Detail);

        if (_received > 0)
        {
            MinText.Text = $"{FormatMs(_min)} ms";
            AvgText.Text = $"{FormatMs(_sum / _received)} ms";
            MaxText.Text = $"{FormatMs(_max)} ms";
        }
        else
        {
            MinText.Text = AvgText.Text = MaxText.Text = "—";
        }

        var lost = _sent - _received;
        LossText.Text = $"{lost * 100.0 / _sent:0.#}%";
        ToolTipService.SetToolTip(LossText, $"{lost} of {_sent} pings got no reply");
    }

    private void ResetClicked(object sender, RoutedEventArgs e) => Reset();

    private void Reset()
    {
        _samples.Clear();
        _latest = null;
        _sent = _received = 0;
        _min = double.MaxValue;
        _max = _sum = 0;

        LatencyText.Text = "—";
        LatencyUnitText.Visibility = Visibility.Visible;
        PathIcon.Glyph = "";
        PathIcon.Foreground = PathText.Foreground = SecondaryProbe.Fill;
        PathText.Text = IsRunning ? "Waiting for the next reply…" : "Not started";
        ToolTipService.SetToolTip(PathText, null);
        MinText.Text = AvgText.Text = MaxText.Text = LossText.Text = "—";
        ToolTipService.SetToolTip(LossText, null);
        HideHover();
        UpdateButton();
        Redraw();
    }

    private void PauseClicked(object sender, RoutedEventArgs e)
    {
        if (_cts == null)
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    #endregion

    #region Chart

    private const double AxisLabelWidth = 36;
    private const double PlotTop = 8;
    private const double PlotBottomPadding = 8;
    private const double PlotRightPadding = 6;

    private double _yMax = 10;
    private Rect _plot;

    // Steps of 1, 2 or 5 × 10^n so the axis reads in round numbers, with at most 4 intervals.
    private static double NiceStep(double max)
    {
        var raw = max / 4;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var factor in new[] { 1, 2, 5, 10 })
        {
            if (factor * magnitude >= raw)
            {
                return factor * magnitude;
            }
        }
        return 10 * magnitude;
    }

    private double XFor(int index) =>
        _plot.Right - (_samples.Count - 1 - index) * (_plot.Width / (ChartCapacity - 1));

    private double YFor(double ms) => _plot.Bottom - ms / _yMax * _plot.Height;

    private void ChartArea_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        ChartCanvas.Children.Clear();
        HoverCanvas.Children.Clear();
        HoverTip.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = _samples.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = IsRunning ? "Sending pings…" : "Press Start to ping this device once per second.";

        var width = ChartArea.ActualWidth;
        var height = ChartArea.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var accent = AccentProbe.Fill;
        var gridBrush = GridProbe.Fill;
        var labelBrush = LabelProbe.Fill;

        // Scale to the visible pings, with some headroom so the line never touches the top.
        var visibleMax = _samples.Where(s => s.Replied).Select(s => s.LatencyMs).DefaultIfEmpty(0).Max();
        var step = NiceStep(Math.Max(visibleMax * 1.15, 4));
        _yMax = Math.Ceiling(Math.Max(visibleMax * 1.15, 4) / step) * step;

        _plot = new Rect(AxisLabelWidth, PlotTop,
                         Math.Max(1, width - AxisLabelWidth - PlotRightPadding),
                         Math.Max(1, height - PlotTop - PlotBottomPadding));

        // Recessive horizontal grid with labels on the left.
        for (var value = 0.0; value <= _yMax + step / 2; value += step)
        {
            var y = Math.Round(YFor(value)) + 0.5;
            ChartCanvas.Children.Add(new Line
            {
                X1 = _plot.Left, X2 = _plot.Right, Y1 = y, Y2 = y,
                Stroke = gridBrush, StrokeThickness = 1,
            });

            var label = new TextBlock
            {
                Text = value == 0 ? "0" : $"{value:0.##} ms",
                FontSize = 11,
                Foreground = labelBrush,
                TextAlignment = TextAlignment.Right,
                Width = AxisLabelWidth - 6,
            };
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 8);
            ChartCanvas.Children.Add(label);
        }

        // Area under each run of replies; a lost ping breaks the run.
        foreach (var run in Runs((a, b) => true))
        {
            if (run.Count < 2)
            {
                continue;
            }
            var area = new Polygon { Fill = accent, Opacity = 0.12 };
            area.Points.Add(new Point(XFor(run[0]), _plot.Bottom));
            foreach (var i in run)
            {
                area.Points.Add(new Point(XFor(i), YFor(_samples[i].LatencyMs)));
            }
            area.Points.Add(new Point(XFor(run[^1]), _plot.Bottom));
            ChartCanvas.Children.Add(area);
        }

        // Lines: solid while direct, dashed while relayed. Consecutive runs share their
        // boundary point so the line stays continuous when the path changes.
        foreach (var run in Runs(SamePathStyle))
        {
            var line = new Polyline
            {
                Stroke = accent,
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };
            if (IsRelayed(_samples[run[0]]))
            {
                line.StrokeDashArray = [2, 1.5];
                line.StrokeDashCap = PenLineCap.Flat;
            }
            foreach (var i in run)
            {
                line.Points.Add(new Point(XFor(i), YFor(_samples[i].LatencyMs)));
            }
            if (run.Count == 1)
            {
                // A lone reply between two lost pings would otherwise be invisible.
                ChartCanvas.Children.Add(Dot(XFor(run[0]), YFor(_samples[run[0]].LatencyMs), 6, accent));
            }
            ChartCanvas.Children.Add(line);
        }

        // Lost pings sit on the baseline in the critical color; the legend and the
        // tooltip name them, so they don't rely on color alone.
        for (var i = 0; i < _samples.Count; i++)
        {
            if (_samples[i].Replied)
            {
                continue;
            }
            var mark = new Rectangle
            {
                Width = 8, Height = 8, RadiusX = 2, RadiusY = 2,
                Fill = CriticalProbe.Fill,
                Stroke = SurfaceProbe.Fill, StrokeThickness = 2,
            };
            Canvas.SetLeft(mark, XFor(i) - 4);
            Canvas.SetTop(mark, _plot.Bottom - 4);
            ChartCanvas.Children.Add(mark);
        }

        // Highlight the newest reply.
        var last = _samples.Count - 1;
        if (last >= 0 && _samples[last].Replied)
        {
            ChartCanvas.Children.Add(Dot(XFor(last), YFor(_samples[last].LatencyMs), 10, accent));
        }

        // The chart scrolls under a still pointer, so follow whatever is now beneath it.
        if (_hoverX is double hoverX)
        {
            ShowHover(hoverX);
        }
    }

    private Ellipse Dot(double x, double y, double size, Brush fill)
    {
        var dot = new Ellipse
        {
            Width = size, Height = size, Fill = fill,
            Stroke = SurfaceProbe.Fill, StrokeThickness = 2,
        };
        Canvas.SetLeft(dot, x - size / 2);
        Canvas.SetTop(dot, y - size / 2);
        return dot;
    }

    private static bool IsRelayed(Sample s) => s.Path is PingPath.Relayed or PingPath.PeerRelay;

    private static bool SamePathStyle(Sample a, Sample b) => IsRelayed(a) == IsRelayed(b);

    // Splits replies into runs of consecutive indexes. Lost pings always end a run;
    // `sameRun(a, b)` can end it earlier, in which case the next run starts at the
    // boundary point too.
    private IEnumerable<List<int>> Runs(Func<Sample, Sample, bool> sameRun)
    {
        List<int> current = null;
        for (var i = 0; i < _samples.Count; i++)
        {
            if (!_samples[i].Replied)
            {
                if (current != null)
                {
                    yield return current;
                }
                current = null;
                continue;
            }

            if (current != null && !sameRun(_samples[current[^1]], _samples[i]))
            {
                current.Add(i);
                yield return current;
                current = [i];
                continue;
            }

            current ??= [];
            current.Add(i);
        }
        if (current != null)
        {
            yield return current;
        }
    }

    #endregion

    #region Hover

    private double? _hoverX;

    private void ChartArea_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        _hoverX = e.GetCurrentPoint(ChartArea).Position.X;
        ShowHover(_hoverX.Value);
    }

    private void ShowHover(double x)
    {
        HoverCanvas.Children.Clear();
        HoverTip.Visibility = Visibility.Collapsed;
        if (_samples.Count == 0 || _plot.Width <= 1)
        {
            return;
        }

        var spacing = _plot.Width / (ChartCapacity - 1);
        var index = (int)Math.Round(_samples.Count - 1 - (_plot.Right - x) / spacing);
        if (index < 0 || index >= _samples.Count)
        {
            return;
        }

        var sample = _samples[index];
        var px = XFor(index);
        var py = sample.Replied ? YFor(sample.LatencyMs) : _plot.Bottom;

        HoverCanvas.Children.Add(new Line
        {
            X1 = Math.Round(px) + 0.5, X2 = Math.Round(px) + 0.5, Y1 = _plot.Top, Y2 = _plot.Bottom,
            Stroke = LabelProbe.Fill, StrokeThickness = 1, StrokeDashArray = [3, 3],
        });
        if (sample.Replied)
        {
            HoverCanvas.Children.Add(Dot(px, py, 10, AccentProbe.Fill));
        }

        HoverValue.Text = sample.Replied ? $"{FormatMs(sample.LatencyMs)} ms" : "No reply";
        HoverDetail.Text = $"{sample.Detail}\n{sample.Time:T}";
        HoverTip.Visibility = Visibility.Visible;
        HoverTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // Beside the point, flipped to the other side near the right edge, kept inside the chart.
        var tipWidth = HoverTip.DesiredSize.Width;
        var tipHeight = HoverTip.DesiredSize.Height;
        var left = px + 12 + tipWidth > ChartArea.ActualWidth ? px - 12 - tipWidth : px + 12;
        var top = Math.Clamp(py - tipHeight / 2, 0, Math.Max(0, ChartArea.ActualHeight - tipHeight));
        // A transform rather than Margin: DesiredSize includes the margin, which would
        // feed the previous position back into this calculation.
        HoverTip.RenderTransform = new TranslateTransform { X = Math.Max(0, left), Y = top };
    }

    private void ChartArea_PointerExited(object sender, PointerRoutedEventArgs e) => HideHover();

    private void HideHover()
    {
        _hoverX = null;
        HoverCanvas.Children.Clear();
        HoverTip.Visibility = Visibility.Collapsed;
    }

    #endregion
}
