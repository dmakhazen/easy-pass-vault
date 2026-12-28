using System.Runtime.InteropServices;
using System.Text;

namespace EasyPassVault.Core;

/// <summary>
/// The fourth way: OpenCV, downloaded by the user. It has its own search for QR codes, which reads some that ZXing does not.
/// The C functions are those of OpenCvSharp: https://github.com/shimat/opencvsharp/tree/4.14.0.20261127/src/OpenCvSharpExtern
/// </summary>
public sealed class OpenCvCamera : ICamera
{
    private const int DirectShow = 700, MediaFoundation = 1400, WidthOption = 3, HeightOption = 4, ThreeBytes = 16, OneByte = 0;

    private readonly Functions cv;
    private nint capture, picture, detector;
    private byte[] pixels = [], row = [];

    private OpenCvCamera(Functions cv) => this.cv = cv;

    /// <param name="files">Holds the checked files until the library is unloaded.</param>
    public static ICamera Open(string path, IDisposable files) => Start(path, files, (cv, made) =>
    {
        foreach (int way in new[] { MediaFoundation, DirectShow })
        {
            cv.Check(cv.CaptureDevice(0, way, out nint capture));
            cv.Check(cv.CaptureIsOpened(capture, out int opened));
            if (opened != 0)
            {
                cv.CaptureSet(capture, WidthOption, 1280, out _);
                cv.CaptureSet(capture, HeightOption, 720, out _);
                return capture;
            }
            cv.CaptureDelete(capture);
        }
        // OpenCV does not tell why.
        throw new CameraException(CameraProblem.Failed, "OpenCV did not open the camera.");
    });

    /// <summary>The same reading from a video file: the tests check it without a camera.</summary>
    public static ICamera OpenFile(string path, IDisposable files, string video) => Start(path, files, (cv, made) =>
    {
        cv.Check(cv.CaptureFile(Encoding.UTF8.GetBytes(video + "\0"), 0, out nint capture));
        cv.Check(cv.CaptureIsOpened(capture, out int opened));
        if (opened != 0) return capture;
        cv.CaptureDelete(capture);
        throw new CameraException(CameraProblem.Failed, "OpenCV did not open the file.");
    });

    private static OpenCvCamera Start(string path, IDisposable files, Func<Functions, OpenCvCamera, nint> open)
    {
        Functions functions;
        try { functions = new Functions(path, files); }
        catch (Exception ex) { files.Dispose(); throw ex is CameraException ? ex : new CameraException(CameraProblem.Failed, "The library was not loaded.", ex); }
        var camera = new OpenCvCamera(functions);
        try
        {
            camera.capture = open(functions, camera);
            functions.Check(functions.MatNew(out camera.picture));
            functions.Check(functions.DetectorNew(out camera.detector));
            return camera;
        }
        catch { camera.Dispose(); throw; }
    }

    public CameraFrame? Read()
    {
        cv.Check(cv.CaptureRead(capture, picture, out int got));
        if (got == 0) return null;
        cv.Check(cv.MatRows(picture, out int height));
        cv.Check(cv.MatCols(picture, out int width));
        cv.Check(cv.MatType(picture, out int type));
        CameraSize.Check(width, height);
        if (type is not (ThreeBytes or OneByte)) throw new CameraException(CameraProblem.Failed, "An unexpected kind of picture.");
        int bytes = type == ThreeBytes ? 3 : 1;
        if (pixels.Length != width * height * 4) pixels = new byte[width * height * 4];
        if (row.Length != width * bytes) row = new byte[width * bytes];
        for (int y = 0, to = 0; y < height; y++)
        {
            cv.Check(cv.MatPointer(picture, y, 0, out nint line));
            Marshal.Copy(line, row, 0, row.Length);
            for (int x = 0; x < row.Length; x += bytes, to += 4)
                (pixels[to], pixels[to + 1], pixels[to + 2], pixels[to + 3]) = bytes == 3 ? (row[x], row[x + 1], row[x + 2], (byte)255) : (row[x], row[x], row[x], (byte)255);
        }
        return new(pixels, width, height);
    }

    public IReadOnlyList<string> ReadCodes(byte[] grey, int width, int height) =>
        ReadOwn(grey, width, height) is { } text ? [text] : QrCodes.ReadFrame(grey, width, height);

    private string? ReadOwn(byte[] grey, int width, int height)
    {
        nint image = 0, input = 0, corners = 0, text = 0;
        var pinned = GCHandle.Alloc(grey, GCHandleType.Pinned);
        try
        {
            cv.Check(cv.MatOver(height, width, OneByte, pinned.AddrOfPinnedObject(), width, out image));
            cv.Check(cv.InputNew(image, out input));
            corners = cv.PointsNew();
            text = cv.TextNew();
            if (cv.DetectorRead(detector, input, corners, 0, text) == 0 && cv.TextSize(text) is > 0 and < 8192 and var size)
            {
                var bytes = new byte[size];
                Marshal.Copy(cv.TextPointer(text), bytes, 0, bytes.Length);
                return Encoding.UTF8.GetString(bytes);
            }
        }
        finally
        {
            if (text != 0) cv.TextDelete(text);
            if (corners != 0) cv.PointsDelete(corners);
            if (input != 0) cv.InputDelete(input);
            if (image != 0) cv.MatDelete(image);
            pinned.Free();
        }
        return null;
    }

    public void Cancel() { } // OpenCV itself gives up waiting for a picture after some seconds.

    public void Dispose()
    {
        if (detector != 0) cv.DetectorDelete(detector);
        if (picture != 0) cv.MatDelete(picture);
        if (capture != 0) { cv.CaptureRelease(capture); cv.CaptureDelete(capture); }
        detector = picture = capture = 0;
        Array.Clear(pixels); Array.Clear(row);
        cv.Dispose();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NewCall(out nint made);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeleteCall(nint item);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NumberCall(nint item, out int number);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceCall(int device, int way, out nint made);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FileCall(byte[] path, int way, out nint made);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetCall(nint item, int option, double value, out int done);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadCall(nint item, nint picture, out int got);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PointerCall(nint item, int row, int column, out nint pointer);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int OverCall(int rows, int columns, int type, nint data, nint step, out nint made);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int WrapCall(nint item, out nint made);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DecodeCall(nint detector, nint input, nint corners, nint straight, nint text);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CountCall(int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint MakeCall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DropCall(nint item);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint OfCall(nint item);

    /// <summary>The library in memory. After Dispose its files can be deleted.</summary>
    private sealed class Functions : IDisposable
    {
        private readonly IDisposable files;
        private nint library;
        public readonly NewCall MatNew, DetectorNew;
        public readonly DeleteCall MatDelete, DetectorDelete, CaptureDelete, CaptureRelease, InputDelete;
        public readonly NumberCall MatRows, MatCols, MatType, CaptureIsOpened;
        public readonly DeviceCall CaptureDevice;
        public readonly FileCall CaptureFile;
        public readonly SetCall CaptureSet;
        public readonly ReadCall CaptureRead;
        public readonly PointerCall MatPointer;
        public readonly OverCall MatOver;
        public readonly WrapCall InputNew;
        public readonly DecodeCall DetectorRead;
        public readonly MakeCall TextNew, PointsNew;
        public readonly DropCall TextDelete, PointsDelete;
        public readonly OfCall TextPointer, TextSize;

        public Functions(string path, IDisposable files)
        {
            this.files = files;
            library = NativeLibrary.Load(path);
            try
            {
                MatNew = Get<NewCall>("core_Mat_new1"); MatOver = Get<OverCall>("core_Mat_new8"); MatDelete = Get<DeleteCall>("core_Mat_delete");
                MatRows = Get<NumberCall>("core_Mat_rows"); MatCols = Get<NumberCall>("core_Mat_cols"); MatType = Get<NumberCall>("core_Mat_type"); MatPointer = Get<PointerCall>("core_Mat_ptr2d");
                InputNew = Get<WrapCall>("core_InputArray_new_byMat"); InputDelete = Get<DeleteCall>("core_InputArray_delete");
                CaptureDevice = Get<DeviceCall>("videoio_VideoCapture_new3"); CaptureFile = Get<FileCall>("videoio_VideoCapture_new2"); CaptureIsOpened = Get<NumberCall>("videoio_VideoCapture_isOpened");
                CaptureSet = Get<SetCall>("videoio_VideoCapture_set"); CaptureRead = Get<ReadCall>("videoio_VideoCapture_read_Mat");
                CaptureRelease = Get<DeleteCall>("videoio_VideoCapture_release"); CaptureDelete = Get<DeleteCall>("videoio_VideoCapture_delete");
                DetectorNew = Get<NewCall>("objdetect_QRCodeDetector_new"); DetectorDelete = Get<DeleteCall>("objdetect_QRCodeDetector_delete"); DetectorRead = Get<DecodeCall>("objdetect_QRCodeDetector_detectAndDecode");
                TextNew = Get<MakeCall>("string_new1"); TextDelete = Get<DropCall>("string_delete"); TextPointer = Get<OfCall>("string_c_str"); TextSize = Get<OfCall>("string_size");
                PointsNew = Get<MakeCall>("vector_Point2f_new1"); PointsDelete = Get<DropCall>("vector_Point2f_delete");
                // Threads of its own would hold the library until the program is closed, and it could not be deleted after the import.
                Check(Get<CountCall>("core_setNumThreads")(1));
            }
            catch { NativeLibrary.Free(library); library = 0; throw; }
        }

        private T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

        public void Check(int status) { if (status != 0) throw new CameraException(CameraProblem.Failed, "OpenCV stopped with an error."); }

        public void Dispose()
        {
            if (library != 0) NativeLibrary.Free(library);
            library = 0;
            files.Dispose();
        }
    }
}
