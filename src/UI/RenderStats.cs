using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// 0.31 render statistics of the main viewport for the frame profiler and the tour log: draw calls,
/// objects and primitives of the visible pass and of the shadow passes (RenderingServer viewport
/// render info), plus the measured render time on the CPU (render thread) and the GPU.
/// <see cref="Sample"/> reads the values of the last drawn frame; call it a few times a second.
/// </summary>
public static class RenderStats
{
    public static int DrawCalls, Objects, ShadowDrawCalls, ShadowObjects;
    public static long Primitives, ShadowPrimitives;
    /// <summary>Total over all passes (Performance monitor; includes canvas).</summary>
    public static int TotalDrawCalls, TotalObjects;
    public static long TotalPrimitives;
    public static double CpuMs, GpuMs;
    static bool _measuring;

    /// <summary>Starts or stops measuring the render time of <paramref name="vp"/> (costs a GPU timestamp query per frame).</summary>
    public static void Measure(Viewport vp, bool on)
    {
        if (vp == null || _measuring == on) return;
        _measuring = on;
        RenderingServer.ViewportSetMeasureRenderTime(vp.GetViewportRid(), on);
        if (!on) CpuMs = GpuMs = 0;
    }

    public static void Sample(Viewport vp)
    {
        if (vp == null) return;
        var rid = vp.GetViewportRid();
        const RenderingServer.ViewportRenderInfoType visible = RenderingServer.ViewportRenderInfoType.Visible;
        const RenderingServer.ViewportRenderInfoType shadow = RenderingServer.ViewportRenderInfoType.Shadow;
        DrawCalls = (int)RenderingServer.ViewportGetRenderInfo(rid, visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
        Objects = (int)RenderingServer.ViewportGetRenderInfo(rid, visible, RenderingServer.ViewportRenderInfo.ObjectsInFrame);
        Primitives = RenderingServer.ViewportGetRenderInfo(rid, visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame);
        ShadowDrawCalls = (int)RenderingServer.ViewportGetRenderInfo(rid, shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
        ShadowObjects = (int)RenderingServer.ViewportGetRenderInfo(rid, shadow, RenderingServer.ViewportRenderInfo.ObjectsInFrame);
        ShadowPrimitives = RenderingServer.ViewportGetRenderInfo(rid, shadow, RenderingServer.ViewportRenderInfo.PrimitivesInFrame);
        TotalDrawCalls = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        TotalObjects = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        TotalPrimitives = (long)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        if (_measuring)
        {
            CpuMs = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid) + RenderingServer.GetFrameSetupTimeCpu();
            GpuMs = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
        }
    }

    /// <summary>Millions with one decimal below 10 M ("3,2 Mio"), thousands otherwise.</summary>
    public static string Count(long n) =>
        n >= 1_000_000 ? (n / 1e6).ToString(n < 10_000_000 ? "0.0" : "0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " Mio"
        : UiTheme.Number((int)n);
}
