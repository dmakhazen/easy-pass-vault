namespace EasyPassVault.Core;

/// <summary>One picture of the camera: blue, green, red and an unused byte for every point, from the top row. In memory only.</summary>
public sealed record CameraFrame(byte[] Pixels, int Width, int Height);

public enum CameraProblem { NotFound, NotAllowed, Busy, Failed }

/// <summary>The camera did not turn on or stopped. The text of the inner exception is for developers and is not shown.</summary>
public sealed class CameraException(CameraProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public CameraProblem Problem => problem;

    /// <summary>What the codes of Windows mean. The same ones come from all three ways to reach the camera.</summary>
    public static CameraException From(int code) => new((uint)code switch
    {
        0x80070005 => CameraProblem.NotAllowed, // E_ACCESSDENIED: turned off in the privacy settings of Windows.
        0xC00D3704 or 0xC00D3EA3 or 0x800705AA or 0x80070020 or 0x800700AA or 0x80040217 or 0x8007001F => CameraProblem.Busy,
        // MF_E_HW_MFT_FAILED_START_STREAMING, MF_E_VIDEO_RECORDING_DEVICE_PREEMPTED, no resources, sharing violation, busy, VFW_E_CANNOT_CONNECT, a device that does not work now.
        0xC00D3EA2 or 0xC00D36D5 or 0x80070490 => CameraProblem.NotFound, // MF_E_VIDEO_RECORDING_DEVICE_INVALIDATED, MF_E_NOT_FOUND, not found.
        _ => CameraProblem.Failed
    }, $"The camera answered 0x{code:X8}.");
}

/// <summary>
/// A camera that is on. Every way to reach it is a class of its own, and the tests have one with drawn pictures.
/// All calls but Cancel come from one thread.
/// </summary>
public interface ICamera : IDisposable
{
    /// <summary>Waits for the next picture; null when none came for a moment. The next call may use the same memory again.</summary>
    CameraFrame? Read();

    /// <summary>From another thread: a call of Read that waits must return soon.</summary>
    void Cancel();

    /// <summary>The texts of the QR codes in a picture. <paramref name="grey"/>: one byte per point, 255 is white.</summary>
    IReadOnlyList<string> ReadCodes(byte[] grey, int width, int height) => QrCodes.ReadFrame(grey, width, height);
}

/// <summary>
/// Reads the camera on a thread of its own until it is stopped. The pictures go to the screen and to the search for QR codes
/// and nowhere else; their memory is cleared at the end. The callbacks come from other threads and may be on their way when
/// Stop is called, so the caller looks at <see cref="IsStopped"/> after switching to its own thread.
/// </summary>
public sealed class CameraScanner
{
    private static Task previous = Task.CompletedTask; // The camera is given to the next scanner only after the last one let it go.
    private readonly Action<CameraFrame> show;
    private readonly Action<IReadOnlyList<string>> found;
    private readonly Action<CameraProblem> failed;
    private readonly object gate = new();
    private ICamera? camera;
    private Task cancelling = Task.CompletedTask;
    private volatile bool stopped;

    public bool IsStopped => stopped;
    /// <summary>Done when the camera is off.</summary>
    public Task Finished { get; }

    /// <param name="show">Called for every picture; the memory is valid only during the call.</param>
    public CameraScanner(Func<ICamera> open, Action<CameraFrame> show, Action<IReadOnlyList<string>> found, Action<CameraProblem> failed)
    {
        (this.show, this.found, this.failed) = (show, found, failed);
        var before = previous;
        previous = Finished = Task.Factory.StartNew(() =>
        {
            before.Wait(TimeSpan.FromSeconds(10));
            if (!stopped) Run(open);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Turns the camera off and does not wait for it.</summary>
    public void Stop()
    {
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            if (camera is { } running) cancelling = Task.Run(() => { try { running.Cancel(); } catch (Exception ex) when (IsExpected(ex)) { } });
        }
    }

    private void Run(Func<ICamera> open)
    {
        ICamera? opened = null;
        byte[] grey = [], pixels = [];
        Task search = Task.CompletedTask;
        try
        {
            opened = open();
            lock (gate) camera = opened;
            var silence = System.Diagnostics.Stopwatch.StartNew();
            while (!stopped)
            {
                var frame = opened.Read();
                if (stopped) break;
                if (frame is null)
                {
                    if (silence.Elapsed > TimeSpan.FromSeconds(12)) throw new CameraException(CameraProblem.Failed, "The camera gives no pictures.");
                    continue;
                }
                silence.Restart();
                pixels = frame.Pixels;
                show(frame);
                if (!search.IsCompleted) continue;
                search.GetAwaiter().GetResult();
                int width = frame.Width, height = frame.Height;
                if (grey.Length != width * height) grey = new byte[width * height];
                ToGrey(frame, grey);
                search = Task.Run(() => { if (opened.ReadCodes(grey, width, height) is { Count: > 0 } texts && !stopped) found(texts); });
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (!stopped) { stopped = true; failed((ex as CameraException ?? CameraException.From(ex.HResult)).Problem); }
        }
        finally
        {
            stopped = true;
            try { search.Wait(); } catch (AggregateException) { }
            // The call that stops the camera comes from another thread: it must not reach a camera that is already closed.
            Task last;
            lock (gate) (camera, last) = (null, cancelling);
            last.Wait();
            try { opened?.Dispose(); } catch (Exception ex) when (IsExpected(ex)) { }
            Array.Clear(grey); Array.Clear(pixels);
        }
    }

    // A driver may answer with anything; the program must go on. Only the kind of the problem is told, nothing is logged.
    private static bool IsExpected(Exception ex) => ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private static void ToGrey(CameraFrame frame, byte[] grey)
    {
        var pixels = frame.Pixels;
        for (int i = 0, from = 0; i < grey.Length; i++, from += 4) grey[i] = (byte)((pixels[from] * 29 + pixels[from + 1] * 150 + pixels[from + 2] * 77) >> 8);
    }
}
