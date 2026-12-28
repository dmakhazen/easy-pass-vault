using System.Runtime.InteropServices;

namespace EasyPassVault.Core;

/// <summary>
/// The first way: Media Foundation, a part of Windows. Only the calls that are needed are described here; the others hold the
/// place of the methods in between. https://learn.microsoft.com/windows/win32/medfound/source-reader
/// </summary>
public sealed class MediaFoundationCamera : ICamera
{
    private const int FirstVideoStream = unchecked((int)0xFFFFFFFC), ErrorFlag = 1, EndFlag = 2, NewTypeFlag = 0x20;
    private static readonly Guid SourceType = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3"), VideoDevice = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f"),
        EnableProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d"), MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
        Video = new("73646976-0000-0010-8000-00aa00389b71"), Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");

    private readonly IMFMediaSource? source;
    private IMFSourceReader? reader;
    private byte[] pixels = [];
    private int width, height, stride;

    private MediaFoundationCamera(IMFMediaSource? source, IMFSourceReader reader, bool chooseSize)
    {
        this.source = source;
        this.reader = reader;
        if (chooseSize) ChooseSize();
        Check(MFCreateMediaType(out var type));
        var wanted = (IMFAttributes)type;
        Set(wanted, MajorType, Video);
        Set(wanted, SubType, Rgb32);
        Check(reader.SetCurrentMediaType(FirstVideoStream, 0, type));
        ReadType();
    }

    public static ICamera Open()
    {
        Check(MFStartup(0x00020070, 1));
        try
        {
            Check(MFCreateAttributes(out var wanted, 1));
            Set(wanted, SourceType, VideoDevice);
            Check(MFEnumDeviceSources(wanted, out nint list, out int count));
            var devices = new List<IMFActivate>();
            for (int i = 0; i < count; i++)
            {
                nint device = Marshal.ReadIntPtr(list, i * nint.Size);
                devices.Add((IMFActivate)Marshal.GetObjectForIUnknown(device));
                Marshal.Release(device);
            }
            Marshal.FreeCoTaskMem(list);
            CameraException problem = new(CameraProblem.NotFound, "No cameras.");
            // A computer may have a camera that does not work besides one that does.
            foreach (var device in devices)
            {
                IMFMediaSource? source = null;
                try
                {
                    var id = typeof(IMFMediaSource).GUID;
                    Check(device.ActivateObject(ref id, out object activated));
                    source = (IMFMediaSource)activated;
                    Check(MFCreateSourceReaderFromMediaSource(source, WithProcessing(), out var reader));
                    return new MediaFoundationCamera(source, reader, chooseSize: true);
                }
                catch (Exception ex) when (ex is CameraException or COMException or InvalidCastException)
                {
                    problem = ex as CameraException ?? CameraException.From(ex.HResult);
                    source?.Shutdown();
                }
            }
            throw problem;
        }
        catch { MFShutdown(); throw; }
    }

    /// <summary>The same reading from a video file: the tests check it without a camera.</summary>
    public static ICamera OpenFile(string path)
    {
        Check(MFStartup(0x00020070, 1));
        try
        {
            Check(MFCreateSourceReaderFromURL(path, WithProcessing(), out var reader));
            return new MediaFoundationCamera(null, reader, chooseSize: false);
        }
        catch { MFShutdown(); throw; }
    }

    public CameraFrame? Read()
    {
        if (reader is null) return null;
        Check(reader.ReadSample(FirstVideoStream, 0, out _, out int flags, out _, out var sample));
        if ((flags & (ErrorFlag | EndFlag)) != 0) throw new CameraException(CameraProblem.Failed, "The stream ended.");
        if ((flags & NewTypeFlag) != 0) ReadType();
        if (sample is null) return null;
        try
        {
            Check(sample.ConvertToContiguousBuffer(out var buffer));
            try
            {
                if (buffer is IMF2DBuffer flat && flat.Lock2D(out nint top, out int pitch) >= 0)
                    try { Copy(top, pitch); } finally { flat.Unlock2D(); }
                else
                {
                    Check(buffer.Lock(out nint start, out _, out int length));
                    // Rows from the bottom up have a negative step: the first one is the last in the memory.
                    try { if (length < (long)Math.Abs(stride) * height) return null; Copy(stride < 0 ? start + (nint)(-stride) * (height - 1) : start, stride); } finally { buffer.Unlock(); }
                }
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }
        finally { Marshal.ReleaseComObject(sample); }
        return new(pixels, width, height);
    }

    private void Copy(nint top, int step)
    {
        for (int y = 0; y < height; y++) Marshal.Copy(top + (nint)step * y, pixels, y * width * 4, width * 4);
    }

    /// <summary>A dense QR code needs many points, but the largest size of a camera is often slow.</summary>
    private void ChooseSize()
    {
        IMFMediaType? best = null;
        double bestMark = double.MaxValue;
        for (int i = 0; i < 500 && reader!.GetNativeMediaType(FirstVideoStream, i, out var type) >= 0; i++)
        {
            var values = (IMFAttributes)type;
            if (Get(values, FrameSize) is not { } size) continue;
            long rate = Get(values, FrameRate) ?? 0;
            double mark = CameraSize.Mark((int)(size >> 32), (int)size, (int)rate == 0 ? 0 : (double)(rate >> 32) / (int)rate);
            if (mark < bestMark) (best, bestMark) = (type, mark);
        }
        if (best is not null) reader!.SetCurrentMediaType(FirstVideoStream, 0, best); // If it refuses, its usual size stays.
    }

    private void ReadType()
    {
        Check(reader!.GetCurrentMediaType(FirstVideoStream, out var type));
        var values = (IMFAttributes)type;
        long size = Get(values, FrameSize) ?? throw new CameraException(CameraProblem.Failed, "A picture without a size.");
        (width, height) = ((int)(size >> 32), (int)size);
        CameraSize.Check(width, height);
        var key = DefaultStride;
        stride = values.GetUINT32(ref key, out int step) >= 0 && step != 0 ? step : -width * 4;
        if (pixels.Length != width * height * 4) pixels = new byte[width * height * 4];
    }

    public void Cancel() => source?.Shutdown();

    public void Dispose()
    {
        if (reader is null) return;
        Array.Clear(pixels);
        source?.Shutdown();
        Marshal.ReleaseComObject(reader);
        if (source is not null) Marshal.ReleaseComObject(source);
        reader = null;
        MFShutdown();
    }

    private static IMFAttributes WithProcessing()
    {
        Check(MFCreateAttributes(out var settings, 1));
        var key = EnableProcessing;
        Check(settings.SetUINT32(ref key, 1));
        return settings;
    }

    private static void Set(IMFAttributes to, Guid key, Guid value) => Check(to.SetGUID(ref key, ref value));
    private static long? Get(IMFAttributes from, Guid key) => from.GetUINT64(ref key, out long value) >= 0 ? value : null;
    private static void Check(int result) { if (result < 0) throw CameraException.From(result); }

    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateAttributes(out IMFAttributes attributes, int size);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateMediaType(out IMFMediaType type);
    [DllImport("mf.dll", ExactSpelling = true)] private static extern int MFEnumDeviceSources(IMFAttributes attributes, out nint devices, out int count);
    [DllImport("mfreadwrite.dll", ExactSpelling = true)] private static extern int MFCreateSourceReaderFromMediaSource(IMFMediaSource source, IMFAttributes attributes, out IMFSourceReader reader);
    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes attributes, out IMFSourceReader reader);

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32(ref Guid key, out int value);
        [PreserveSig] int GetUINT64(ref Guid key, out long value);
        void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob();
        void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid key, int value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType; // Read and filled as IMFAttributes.

    [ComImport, Guid("7fee9e9a-4a89-47a6-899c-b6a53a70fb67"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFActivate
    {
        void A0(); void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9();
        void B0(); void B1(); void B2(); void B3(); void B4(); void B5(); void B6(); void B7(); void B8(); void B9();
        void C0(); void C1(); void C2(); void C3(); void C4(); void C5(); void C6(); void C7(); void C8(); void C9();
        [PreserveSig] int ActivateObject(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object activated);
    }

    [ComImport, Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaSource
    {
        void GetEvent(); void BeginGetEvent(); void EndGetEvent(); void QueueEvent();
        void GetCharacteristics(); void CreatePresentationDescriptor(); void Start(); void Stop(); void Pause();
        [PreserveSig] int Shutdown();
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        void GetStreamSelection(); void SetStreamSelection();
        [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType type);
        [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(int stream, nint reserved, IMFMediaType type);
        void SetCurrentPosition();
        [PreserveSig] int ReadSample(int stream, int control, out int actualStream, out int flags, out long time, out IMFSample? sample);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample
    {
        void A0(); void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9();
        void B0(); void B1(); void B2(); void B3(); void B4(); void B5(); void B6(); void B7(); void B8(); void B9();
        void C0(); void C1(); void C2(); void C3(); void C4(); void C5(); void C6(); void C7(); void C8(); void C9();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration();
        void GetBufferCount(); void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out nint start, out int capacity, out int length);
        [PreserveSig] int Unlock();
    }

    [ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMF2DBuffer
    {
        [PreserveSig] int Lock2D(out nint top, out int pitch);
        [PreserveSig] int Unlock2D();
    }
}

internal static class CameraSize
{
    /// <summary>The smaller, the better: near 1280 × 720 and at least 15 pictures a second.</summary>
    public static double Mark(int width, int height, double rate) =>
        width <= 0 || height <= 0 ? double.MaxValue : Math.Abs(width - 1280) + Math.Abs(height - 720) + (rate is > 0 and < 14 ? 3000 : 0);

    public static void Check(int width, int height)
    {
        if (width is < 16 or > 16384 || height is < 16 or > 16384 || (long)width * height > QrCodes.MaxPixels)
            throw new CameraException(CameraProblem.Failed, "An unexpected size of the picture.");
    }
}
