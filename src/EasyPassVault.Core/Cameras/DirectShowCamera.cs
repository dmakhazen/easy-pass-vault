using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace EasyPassVault.Core;

/// <summary>
/// The second way: DirectShow, the older part of Windows for cameras. Some drivers work only here.
/// https://learn.microsoft.com/windows/win32/directshow/using-the-sample-grabber
/// </summary>
public sealed class DirectShowCamera : ICamera
{
    private static readonly Guid VideoDevices = new("860bb310-5d01-11d0-bd3b-00a0c911ce86"), CapturePin = new("fb6c4281-0353-11d1-905f-0000c0cc16ba"),
        Video = new("73646976-0000-0010-8000-00aa00389b71"), Rgb32 = new("e436eb7e-524f-11ce-9f53-0020af0ba770"), VideoInfo = new("05589f80-c356-11ce-bf01-00aa0055595a");

    private readonly List<object> parts = [];
    private readonly PictureKeeper pictures = new();
    private IMediaControl? control;
    private byte[] pixels = [];
    private readonly int width, height;
    private readonly bool bottomUp;

    private DirectShowCamera(Action<DirectShowCamera, IGraphBuilder, ICaptureGraphBuilder2, IBaseFilter, IBaseFilter> connect)
    {
        try
        {
            var graph = Create<IGraphBuilder>("e436ebb3-524f-11ce-9f53-0020af0ba770");
            var builder = Create<ICaptureGraphBuilder2>("bf87b6e1-8c27-11d0-b3f0-00aa003761c5");
            Check(builder.SetFiltergraph(graph));
            var grabber = Create<ISampleGrabber>("c1f400a0-3f08-11d3-9f0b-006008039e37");
            var type = new MediaType { Major = Video, Sub = Rgb32, Format = VideoInfo };
            Check(grabber.SetMediaType(ref type));
            Check(graph.AddFilter((IBaseFilter)grabber, "Pictures"));
            var nowhere = Create<IBaseFilter>("c1f400a4-3f08-11d3-9f0b-006008039e37");
            Check(graph.AddFilter(nowhere, "Nowhere")); // Without it Windows would open a window of its own.
            connect(this, graph, builder, (IBaseFilter)grabber, nowhere);

            Check(grabber.GetConnectedMediaType(out var connected));
            try
            {
                if (connected.Format != VideoInfo || connected.FormatSize < 48 + 40) throw new CameraException(CameraProblem.Failed, "A picture without a size.");
                // VIDEOINFOHEADER: 48 bytes, then BITMAPINFOHEADER. Rows go from the bottom up when the height is positive.
                width = Marshal.ReadInt32(connected.FormatData, 48 + 4);
                int rows = Marshal.ReadInt32(connected.FormatData, 48 + 8);
                (height, bottomUp) = (Math.Abs(rows), rows > 0);
            }
            finally { Free(ref connected); }
            CameraSize.Check(width, height);
            pixels = new byte[width * height * 4];
            Check(grabber.SetBufferSamples(false));
            Check(grabber.SetCallback(pictures, 1));
            control = (IMediaControl)graph;
            Check(control.Run());
        }
        catch { Dispose(); throw; }
    }

    public static ICamera Open()
    {
        var devices = new List<IMoniker>();
        var list = (ICreateDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(new("62be5d10-60eb-11d0-bd3b-00a0c911ce86"), true)!)!;
        var category = VideoDevices;
        // S_FALSE (1) and no list: there are no cameras.
        if (list.CreateClassEnumerator(ref category, out var found, 0) == 0 && found is not null)
        {
            var next = new IMoniker[1];
            while (found.Next(1, next, 0) == 0) devices.Add(next[0]);
        }
        CameraException problem = new(CameraProblem.NotFound, "No cameras.");
        foreach (var device in devices)
            try
            {
                return new DirectShowCamera((camera, graph, builder, grabber, nowhere) =>
                {
                    var id = typeof(IBaseFilter).GUID;
                    device.BindToObject(null!, null, ref id, out object bound);
                    camera.parts.Add(bound);
                    var source = (IBaseFilter)bound;
                    Check(graph.AddFilter(source, "Camera"));
                    var (pin, media) = (CapturePin, Video);
                    ChooseSize(builder, source);
                    nint ids = Marshal.AllocCoTaskMem(32);
                    try
                    {
                        Marshal.StructureToPtr(pin, ids, false); Marshal.StructureToPtr(media, ids + 16, false);
                        Check(builder.RenderStream(ids, ids + 16, source, grabber, nowhere));
                    }
                    finally { Marshal.FreeCoTaskMem(ids); }
                });
            }
            catch (Exception ex) when (ex is CameraException or COMException or InvalidCastException or UnauthorizedAccessException or FileNotFoundException)
            { problem = ex as CameraException ?? CameraException.From(ex.HResult); }
        throw problem;
    }

    /// <summary>The same reading from a video file: the tests check it without a camera.</summary>
    public static ICamera OpenFile(string path) => new DirectShowCamera((camera, graph, builder, grabber, nowhere) =>
    {
        Check(graph.AddSourceFilter(path, "File", out var source));
        camera.parts.Add(source);
        Check(builder.RenderStream(0, 0, source, grabber, nowhere));
    });

    public CameraFrame? Read()
    {
        if (control is null || !pictures.Take(pixels, TimeSpan.FromSeconds(1))) return null;
        if (bottomUp) Turn(pixels, width * 4);
        return new(pixels, width, height);
    }

    private static void Turn(byte[] pixels, int row)
    {
        var line = new byte[row];
        for (int top = 0, bottom = pixels.Length - row; top < bottom; top += row, bottom -= row)
        {
            Buffer.BlockCopy(pixels, top, line, 0, row);
            Buffer.BlockCopy(pixels, bottom, pixels, top, row);
            Buffer.BlockCopy(line, 0, pixels, bottom, row);
        }
    }

    private static void ChooseSize(ICaptureGraphBuilder2 builder, IBaseFilter source)
    {
        var (pin, media, id) = (CapturePin, Video, typeof(IAMStreamConfig).GUID);
        if (builder.FindInterface(ref pin, ref media, source, ref id, out object? found) < 0 || found is not IAMStreamConfig sizes) return;
        try
        {
            if (sizes.GetNumberOfCapabilities(out int count, out int size) < 0 || size is < 0 or > 4096) return;
            nint limits = Marshal.AllocCoTaskMem(Math.Max(size, 128)), best = 0;
            try
            {
                double bestMark = double.MaxValue;
                for (int i = 0; i < Math.Min(count, 500); i++)
                {
                    if (sizes.GetStreamCaps(i, out nint pointer, limits) != 0) continue;
                    var type = Marshal.PtrToStructure<MediaType>(pointer);
                    double mark = double.MaxValue;
                    if (type.Format == VideoInfo && type.FormatSize >= 48 + 40)
                    {
                        long time = Marshal.ReadInt64(type.FormatData, 40); // In units of 100 nanoseconds.
                        mark = CameraSize.Mark(Marshal.ReadInt32(type.FormatData, 48 + 4), Math.Abs(Marshal.ReadInt32(type.FormatData, 48 + 8)), time > 0 ? 1e7 / time : 0);
                    }
                    if (mark < bestMark) { (pointer, best) = (best, pointer); bestMark = mark; }
                    if (pointer != 0) FreePointer(pointer);
                }
                if (best != 0) sizes.SetFormat(best); // If it refuses, its usual size stays.
            }
            finally { if (best != 0) FreePointer(best); Marshal.FreeCoTaskMem(limits); }
        }
        finally { Marshal.ReleaseComObject(found); }
    }

    public void Cancel() => pictures.Wake();

    public void Dispose()
    {
        control?.Stop();
        control = null;
        for (int i = parts.Count - 1; i >= 0; i--) Marshal.ReleaseComObject(parts[i]);
        parts.Clear();
        pictures.Clear();
        Array.Clear(pixels);
    }

    private T Create<T>(string id) where T : class
    {
        object part = Activator.CreateInstance(Type.GetTypeFromCLSID(new(id), true)!)!;
        parts.Add(part);
        return (T)part;
    }

    private static void FreePointer(nint pointer)
    {
        var type = Marshal.PtrToStructure<MediaType>(pointer);
        Free(ref type);
        Marshal.FreeCoTaskMem(pointer);
    }

    private static void Free(ref MediaType type)
    {
        if (type.FormatData != 0) Marshal.FreeCoTaskMem(type.FormatData);
        if (type.Owner != 0) Marshal.Release(type.Owner);
        type.FormatData = type.Owner = 0;
    }

    private static void Check(int result) { if (result < 0) throw CameraException.From(result); }

    /// <summary>Windows calls it for every picture on its own thread. Only the last picture is kept.</summary>
    private sealed class PictureKeeper : ISampleGrabberCB
    {
        private byte[] last = [];
        private bool fresh, awake;

        public int SampleCB(double time, nint sample) => 0;

        public int BufferCB(double time, nint buffer, int length)
        {
            lock (this)
            {
                if (length is <= 0 or > 256 * 1024 * 1024) return 0;
                if (last.Length != length) last = new byte[length];
                Marshal.Copy(buffer, last, 0, length);
                fresh = true;
                Monitor.PulseAll(this);
            }
            return 0;
        }

        public bool Take(byte[] target, TimeSpan wait)
        {
            lock (this)
            {
                if (!fresh && !awake) Monitor.Wait(this, wait);
                if (!fresh || last.Length < target.Length) return false;
                Buffer.BlockCopy(last, 0, target, 0, target.Length);
                fresh = false;
                return true;
            }
        }

        public void Wake() { lock (this) { awake = true; Monitor.PulseAll(this); } }
        public void Clear() { lock (this) { Array.Clear(last); fresh = false; } }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MediaType
    {
        public Guid Major, Sub;
        public int FixedSize, Compressed, SampleSize;
        public Guid Format;
        public nint Owner;
        public int FormatSize;
        public nint FormatData;
    }

    [ComImport, Guid("29840822-5b84-11d0-bd3b-00a0c911ce86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICreateDevEnum { [PreserveSig] int CreateClassEnumerator(ref Guid category, out IEnumMoniker? list, int flags); }

    [ComImport, Guid("56a86895-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBaseFilter;

    [ComImport, Guid("56a868a9-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphBuilder
    {
        [PreserveSig] int AddFilter(IBaseFilter filter, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void RemoveFilter(); void EnumFilters(); void FindFilterByName(); void ConnectDirect(); void Reconnect(); void Disconnect(); void SetDefaultSyncSource();
        void Connect(); void Render(); void RenderFile();
        [PreserveSig] int AddSourceFilter([MarshalAs(UnmanagedType.LPWStr)] string path, [MarshalAs(UnmanagedType.LPWStr)] string name, out IBaseFilter filter);
    }

    [ComImport, Guid("93e5a4e0-2d50-11d2-abfa-00a0c9c6e38d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureGraphBuilder2
    {
        [PreserveSig] int SetFiltergraph(IGraphBuilder graph);
        void GetFiltergraph(); void SetOutputFileName();
        [PreserveSig] int FindInterface(ref Guid category, ref Guid type, IBaseFilter filter, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
        [PreserveSig] int RenderStream(nint category, nint type, [MarshalAs(UnmanagedType.IUnknown)] object source, IBaseFilter middle, IBaseFilter end);
    }

    [ComImport, Guid("c6e13340-30ac-11d0-a18c-00a0c9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAMStreamConfig
    {
        [PreserveSig] int SetFormat(nint type);
        void GetFormat();
        [PreserveSig] int GetNumberOfCapabilities(out int count, out int size);
        [PreserveSig] int GetStreamCaps(int index, out nint type, nint limits);
    }

    [ComImport, Guid("56a868b1-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IMediaControl
    {
        [PreserveSig] int Run();
        [PreserveSig] int Pause();
        [PreserveSig] int Stop();
    }

    [ComImport, Guid("6b652fff-11fe-4fce-92ad-0266b5d7c78f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISampleGrabber
    {
        void SetOneShot();
        [PreserveSig] int SetMediaType(ref MediaType type);
        [PreserveSig] int GetConnectedMediaType(out MediaType type);
        [PreserveSig] int SetBufferSamples([MarshalAs(UnmanagedType.Bool)] bool on);
        void GetCurrentBuffer(); void GetCurrentSample();
        [PreserveSig] int SetCallback(ISampleGrabberCB callback, int method);
    }

    [ComImport, Guid("0579154a-2b53-4994-b0d0-e773148eff85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISampleGrabberCB
    {
        [PreserveSig] int SampleCB(double time, nint sample);
        [PreserveSig] int BufferCB(double time, nint buffer, int length);
    }
}
