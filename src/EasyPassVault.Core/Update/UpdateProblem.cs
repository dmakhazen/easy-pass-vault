namespace EasyPassVault.Core;

/// <summary>Why an update was not checked, not downloaded or not installed. In every case the installed program stays as it was.</summary>
public enum UpdateProblem
{
    /// <summary>GitHub does not answer: no network, a broken connection, a proxy.</summary>
    NoConnection,
    /// <summary>GitHub answers, but not with what is expected.</summary>
    BadAnswer,
    /// <summary>The connection broke before the whole file had come.</summary>
    Interrupted,
    /// <summary>The program has no public key: it cannot check signatures and installs nothing by itself.</summary>
    NoKey,
    /// <summary>The release has no signature of the author.</summary>
    NotSigned,
    /// <summary>The signature does not fit, or it was made for another version.</summary>
    BadSignature,
    /// <summary>The downloaded file is not the signed one.</summary>
    WrongFile,
    /// <summary>The archive has something that must not be there.</summary>
    BadArchive,
    /// <summary>The offered version is not newer than the installed one.</summary>
    NotNewer,
    NoAccess, NoSpace,
    /// <summary>The program runs a second time, or another window of it is updating right now.</summary>
    OtherWindow,
    /// <summary>The new program does not start on this computer.</summary>
    WontStart,
    /// <summary>Not a published program but a build for development: there is no single EXE to replace.</summary>
    NotPublished,
    Failed
}

public sealed class UpdateException(UpdateProblem problem, Exception? inner = null) : Exception("Update: " + problem, inner)
{
    public UpdateProblem Problem { get; } = problem;
    /// <summary>Bytes, for <see cref="UpdateProblem.NoSpace"/>.</summary>
    public long Needed { get; init; }
    public long Free { get; init; }

    private const int DiskFull = unchecked((int)0x80070070), HandleDiskFull = unchecked((int)0x80070027);

    /// <summary>What a failure of the disk means for the user.</summary>
    internal static UpdateException OfDisk(Exception ex) => ex switch
    {
        UpdateException known => known,
        UnauthorizedAccessException or System.Security.SecurityException => new(UpdateProblem.NoAccess, ex),
        IOException { HResult: DiskFull or HandleDiskFull } => new(UpdateProblem.NoSpace, ex),
        _ => new(UpdateProblem.Failed, ex)
    };
}
