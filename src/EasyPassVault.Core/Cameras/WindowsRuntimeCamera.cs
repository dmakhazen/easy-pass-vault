using System.Reflection;
using System.Runtime.Loader;

namespace EasyPassVault.Core;

/// <summary>
/// The third way: the cameras of Windows Runtime. .NET knows them only with a library of Microsoft that the user downloads, so
/// the program is built without it and calls it by names.
/// https://learn.microsoft.com/windows/uwp/audio-video-camera/process-media-frames-with-mediaframereader
/// </summary>
public sealed class WindowsRuntimeCamera : ICamera
{
    private static readonly object Gate = new();
    private static Assembly? loaded; // Stays until the program is closed: .NET cannot unload it. The files can be deleted.

    private readonly Assembly library;
    private object? capture, reader;
    private byte[] pixels = [];
    private volatile bool cancelled;

    private WindowsRuntimeCamera(Assembly library) => this.library = library;

    public static ICamera Open(string libraryPath, string runtimePath, IDisposable files)
    {
        try
        {
            var camera = new WindowsRuntimeCamera(Load(libraryPath, runtimePath, files));
            try { camera.Start(); return camera; }
            catch { camera.Dispose(); throw; }
        }
        // The real reason is inside: every call by name is wrapped.
        catch (Exception ex) when (ex.GetBaseException() is not CameraException) { throw CameraException.From(ex.GetBaseException().HResult); }
        catch (Exception ex) when (ex is not CameraException) { throw ex.GetBaseException(); }
    }

    /// <summary>Loads the library from memory, so its files are not held.</summary>
    internal static Assembly Load(string libraryPath, string runtimePath, IDisposable files)
    {
        using (files)
        lock (Gate)
        {
            if (loaded is not null) return loaded;
            var context = new AssemblyLoadContext("camera");
            context.LoadFromStream(new MemoryStream(File.ReadAllBytes(runtimePath), writable: false));
            return loaded = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(libraryPath), writable: false));
        }
    }

    private void Start()
    {
        const string capturing = "Windows.Media.Capture.", framing = "Windows.Media.Capture.Frames.";
        var groups = (System.Collections.IEnumerable)Await(TypeOf(framing + "MediaFrameSourceGroup"), null, "FindAllAsync")!;
        CameraException problem = new(CameraProblem.NotFound, "No cameras.");
        foreach (object group in groups)
        {
            // Kinds: 1 is a usual camera. Infrared and depth cameras do not see a phone.
            if (!((System.Collections.IEnumerable)Get(group, "SourceInfos")!).Cast<object>().Any(IsColor)) continue;
            try
            {
                object settings = Activator.CreateInstance(TypeOf(capturing + "MediaCaptureInitializationSettings"))!;
                Set(settings, "SourceGroup", group);
                Set(settings, "StreamingCaptureMode", 2); // Video without sound.
                Set(settings, "MemoryPreference", 1); // Pictures in the usual memory.
                capture = Activator.CreateInstance(TypeOf(capturing + "MediaCapture"))!;
                Await(capture.GetType(), capture, "InitializeAsync", settings);
                object source = ((System.Collections.IEnumerable)Get(capture, "FrameSources")!).Cast<object>().Select(pair => Get(pair, "Value")!).First(value => IsColor(Get(value, "Info")!));
                ChooseSize(source);
                reader = Await(capture.GetType(), capture, "CreateFrameReaderAsync", source, "BGRA8")!;
                object status = Await(reader.GetType(), reader, "StartAsync")!;
                if (Convert.ToInt32(status) != 0) throw new CameraException(Convert.ToInt32(status) == 4 ? CameraProblem.Busy : CameraProblem.Failed, "The reader did not start."); // 4: ExclusiveControlNotAvailable.
                return;
            }
            catch (Exception ex)
            {
                problem = ex.GetBaseException() as CameraException ?? CameraException.From(ex.GetBaseException().HResult);
                Close();
            }
        }
        throw problem;

        static bool IsColor(object info) => Convert.ToInt32(Get(info, "SourceKind")) == 1;
    }

    private void ChooseSize(object source)
    {
        object? best = null;
        double bestMark = double.MaxValue;
        foreach (object format in (System.Collections.IEnumerable)Get(source, "SupportedFormats")!)
        {
            object size = Get(format, "VideoFormat")!, rate = Get(format, "FrameRate")!;
            uint below = Convert.ToUInt32(Get(rate, "Denominator"));
            double mark = CameraSize.Mark(Convert.ToInt32(Get(size, "Width")), Convert.ToInt32(Get(size, "Height")), below == 0 ? 0 : Convert.ToUInt32(Get(rate, "Numerator")) / (double)below);
            if (mark < bestMark) (best, bestMark) = (format, mark);
        }
        if (best is null) return;
        try { Await(source.GetType(), source, "SetFormatAsync", best); } catch (Exception ex) when (ex is CameraException or TargetInvocationException) { } // Its usual size stays.
    }

    public CameraFrame? Read()
    {
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (!cancelled && wait.ElapsedMilliseconds < 1000)
        {
            using var frame = Call(reader!, "TryAcquireLatestFrame") as IDisposable;
            if (frame is not null && Get(frame, "VideoMediaFrame") is { } video && Get(video, "SoftwareBitmap") is IDisposable bitmap)
                using (bitmap) return Copy(bitmap);
            Thread.Sleep(15);
        }
        return null;
    }

    private CameraFrame Copy(object bitmap)
    {
        const int bgra = 87, ignoreAlpha = 2;
        var type = bitmap.GetType();
        object plain = bitmap;
        if (Convert.ToInt32(Get(bitmap, "BitmapPixelFormat")) != bgra)
        {
            var convert = type.GetMethods(BindingFlags.Public | BindingFlags.Static).First(method => method.Name == "Convert" && method.GetParameters().Length == 3);
            var kinds = convert.GetParameters();
            plain = convert.Invoke(null, [bitmap, Enum.ToObject(kinds[1].ParameterType, bgra), Enum.ToObject(kinds[2].ParameterType, ignoreAlpha)])!;
        }
        try
        {
            int width = Convert.ToInt32(Get(plain, "PixelWidth")), height = Convert.ToInt32(Get(plain, "PixelHeight"));
            CameraSize.Check(width, height);
            if (pixels.Length != width * height * 4) pixels = new byte[width * height * 4];
            var wrap = TypeOf("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions").GetMethod("AsBuffer", [typeof(byte[])])!;
            type.GetMethod("CopyToBuffer")!.Invoke(plain, [wrap.Invoke(null, [pixels])]);
            return new(pixels, width, height);
        }
        finally { if (!ReferenceEquals(plain, bitmap)) (plain as IDisposable)?.Dispose(); }
    }

    public void Cancel() => cancelled = true;

    private void Close()
    {
        (reader as IDisposable)?.Dispose();
        (capture as IDisposable)?.Dispose();
        reader = capture = null;
    }

    public void Dispose()
    {
        Close();
        Array.Clear(pixels);
    }

    // ----- Calls by names -----

    private Type TypeOf(string name) => library.GetType(name, throwOnError: true)!;
    private static object? Get(object from, string name) => from.GetType().GetProperty(name)!.GetValue(from);
    private static object? Call(object of, string name) => of.GetType().GetMethod(name, Type.EmptyTypes)!.Invoke(of, null);

    private static void Set(object to, string name, object value)
    {
        var property = to.GetType().GetProperty(name)!;
        property.SetValue(to, property.PropertyType.IsEnum ? Enum.ToObject(property.PropertyType, value) : value);
    }

    /// <summary>Calls a method that works in the background and waits for its result.</summary>
    private object? Await(Type type, object? target, string name, params object[] with)
    {
        var method = type.GetMethods().First(method => method.Name == name && method.GetParameters() is var kinds && kinds.Length == with.Length && kinds.Zip(with).All(pair => pair.First.ParameterType.IsInstanceOfType(pair.Second)));
        object operation = method.Invoke(target, with)!;
        var state = TypeOf("Windows.Foundation.IAsyncInfo");
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            int status = Convert.ToInt32(state.GetProperty("Status")!.GetValue(operation)); // 0 works, 1 is done, 2 was cancelled, 3 failed.
            if (status == 1) return method.ReturnType.GetMethod("GetResults")!.Invoke(operation, null);
            if (status == 3) throw CameraException.From(((Exception)state.GetProperty("ErrorCode")!.GetValue(operation)!).HResult);
            if (status == 2 || cancelled || wait.Elapsed > TimeSpan.FromSeconds(30)) throw new CameraException(CameraProblem.Failed, "The camera did not answer.");
            Thread.Sleep(10);
        }
    }
}
