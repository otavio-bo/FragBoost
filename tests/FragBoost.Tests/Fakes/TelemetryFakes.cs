using System.Globalization;
using FragBoost.Telemetry;

namespace FragBoost.Tests.Fakes;

/// <summary>PresentMon de mentira: grava um CSV no formato do PresentMon 2.x com os frametimes pedidos.</summary>
public sealed class FakeFrameCapture : IFrameCapture
{
    public string? UnavailableReason { get; set; }

    /// <summary>Frametimes (ms) do cs2.exe na próxima gravação.</summary>
    public IReadOnlyList<double> Frames { get; set; } = Enumerable.Repeat(5.0, 1000).ToList();

    /// <summary>Se definido, a gravação só termina quando este Task terminar.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<CaptureRequest> Requests { get; } = [];

    public IReadOnlyList<double> LiveFrames { get; set; } = [];

    public async Task RecordAsync(CaptureRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Directory.CreateDirectory(Path.GetDirectoryName(request.OutputCsv)!);
        await using (var writer = new StreamWriter(request.OutputCsv))
        {
            await writer.WriteLineAsync("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsRenderPresentLatency,MsUntilDisplayed,MsPCLatency,MsBetweenAppStart,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,MsAnimationError,AnimationTime,MsAllInputToPhotonLatency,MsClickToPhotonLatency");
            await writer.WriteLineAsync("dwm.exe,1200,0x1,DXGI,1,0,0,Composed: Flip,0.1,NA,16.6,16.6,0.1,1,1,NA,16.6,1,15,0,1,1,0,0,0,NA,NA");
            foreach (var ms in Frames)
            {
                var v = ms.ToString(CultureInfo.InvariantCulture);
                await writer.WriteLineAsync($"cs2.exe,8012,0x2,DXGI,0,512,1,Hardware: Independent Flip,0.2,NA,{v},{v},0.2,2,3,NA,{v},3,1,0.5,2,2,0,0,0,NA,NA");
            }
        }

        if (Gate is not null)
        {
            await Gate.Task.WaitAsync(cancellationToken);
        }
    }

    public async Task RunLiveAsync(string processName, Action<double> onFrame, CancellationToken cancellationToken)
    {
        foreach (var ms in LiveFrames)
        {
            onFrame(ms);
        }

        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // parado
        }
    }
}

public sealed class FakeSensorService : ISensorService
{
    public SensorReading Reading { get; set; } = new(CpuUsagePercent: 40, GpuUsagePercent: 90, RamUsedGb: 8, RamTotalGb: 16);

    public SensorReading Read() => Reading;

    public void Dispose()
    {
    }
}
