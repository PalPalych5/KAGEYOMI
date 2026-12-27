using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

namespace Kageyomi.App.Diagnostics;

public sealed record SkiaBackendSnapshot(
    bool IsHardwareAccelerated,
    string BackendName,
    long ResourceCacheLimitBytes,
    int ResourceCacheCount,
    long ResourceCacheBytes,
    string DeviceInfo,
    double RenderScaling,
    int SurfaceWidth,
    int SurfaceHeight);

internal sealed class RenderBackendProbe : Control
{
    private readonly object _sync = new();
    private readonly List<double> _renderIntervalsMs = [with(2048)];
    private readonly List<double> _renderOpDurationMs = [with(2048)];
    private readonly List<double> _gpuFlushMs = [with(2048)];
    private TaskCompletionSource<long>? _pending;
    private long _lastRenderTimestamp;
    private bool _recording;
    private SkiaBackendSnapshot? _latestSnapshot;

    public bool MeasureGpuFlush { get; set; }

    public RenderBackendProbe()
    {
        Width = 1;
        Height = 1;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        IsHitTestVisible = false;
        Opacity = 0.004; // Non-zero so compositor does not cull the 1x1 probe.
    }

    public SkiaBackendSnapshot? LatestSnapshot
    {
        get
        {
            lock (_sync)
                return _latestSnapshot;
        }
    }

    public void StartRecording()
    {
        lock (_sync)
        {
            _renderIntervalsMs.Clear();
            _renderOpDurationMs.Clear();
            _gpuFlushMs.Clear();
            _lastRenderTimestamp = 0;
            _recording = true;
        }
    }

    public (double[] IntervalsMs, double[] OpDurationsMs, double[] GpuFlushMs, SkiaBackendSnapshot? Snapshot) StopRecording()
    {
        lock (_sync)
        {
            _recording = false;
            return (_renderIntervalsMs.ToArray(), _renderOpDurationMs.ToArray(), _gpuFlushMs.ToArray(), _latestSnapshot);
        }
    }

    public void RequestSample() => InvalidateVisual();

    public Task<long> SampleNextDrawAsync()
    {
        if (_pending is not null) return _pending.Task;
        var next = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = next;
        RequestSample();
        return next.Task;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.Custom(new ProbeDrawOperation(this, new Rect(0, 0, Math.Max(1, Bounds.Width), Math.Max(1, Bounds.Height)), MeasureGpuFlush,
            TopLevel.GetTopLevel(this)?.RenderScaling ?? 1, _pending));
        _pending = null;
    }

    private void OnRenderThreadTick(long startTs, long endTs, double flushMs, SkiaBackendSnapshot snapshot)
    {
        lock (_sync)
        {
            _latestSnapshot = snapshot;
            if (!_recording)
                return;

            if (_lastRenderTimestamp != 0)
            {
                var intervalMs = (startTs - _lastRenderTimestamp) * 1000.0 / Stopwatch.Frequency;
                if (intervalMs > 0 && intervalMs < 5000)
                    _renderIntervalsMs.Add(intervalMs);
            }

            _lastRenderTimestamp = startTs;
            var opMs = (endTs - startTs) * 1000.0 / Stopwatch.Frequency;
            _renderOpDurationMs.Add(opMs);
            if (flushMs >= 0)
                _gpuFlushMs.Add(flushMs);
        }
    }

    private sealed class ProbeDrawOperation(RenderBackendProbe owner, Rect bounds, bool measureFlush,
        double scaling, TaskCompletionSource<long>? pending) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public void Dispose() { }

        public bool Equals(ICustomDrawOperation? other) => false;

        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            var startTs = Stopwatch.GetTimestamp();
            var isGpu = false;
            var backend = "Unknown";
            long limit = 0;
            var count = 0;
            long used = 0;
            var deviceInfo = "N/A";
            var w = 0;
            var h = 0;
            var flushMs = -1.0;

            var leaseFeature = context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
            if (leaseFeature is not null)
            {
                using var lease = leaseFeature.Lease();
                var gr = lease.GrContext;
                if (gr is not null)
                {
                    isGpu = true;
                    backend = gr.Backend.ToString();
                    if (measureFlush)
                    {
                        var f0 = Stopwatch.GetTimestamp();
                        gr.Flush(submit: true);
                        var f1 = Stopwatch.GetTimestamp();
                        flushMs = (f1 - f0) * 1000.0 / Stopwatch.Frequency;
                    }
                    limit = gr.GetResourceCacheLimit();
                    gr.GetResourceCacheUsage(out count, out used);
                    deviceInfo = $"GrContext(MaxRes={gr.MaxRenderTargetSize}, MaxTex={gr.MaxTextureSize})";
                }
                else
                {
                    isGpu = false;
                    backend = "Software (Skia CPU)";
                    deviceInfo = "GrContext is null";
                }

                var canvas = lease.SkCanvas;
                if (canvas is not null)
                {
                    var info = canvas.DeviceClipBounds;
                    w = info.Width;
                    h = info.Height;
                }
            }

            var endTs = Stopwatch.GetTimestamp();
            var snapshot = new SkiaBackendSnapshot(isGpu, backend, limit, count, used, deviceInfo, scaling, w, h);
            owner.OnRenderThreadTick(startTs, endTs, flushMs, snapshot);
            pending?.TrySetResult(endTs);
        }
    }
}
