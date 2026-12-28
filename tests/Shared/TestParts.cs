using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// How the runners divide their checks, for scripts/Test.ps1: "--list" names every check, "--part 2/5" runs the second of five parts,
/// "--count --part 2/5" only says how many these are, "--part alone" are those that measure something or need the memory for themselves and run without neighbours.
/// The parts are counted out in the order of the checks, so a new check is in one of them by itself.
/// </summary>
internal sealed class TestParts
{
    private readonly int number, count;
    private readonly bool onlyAlone;
    private readonly bool onlyCount;
    private int next, taken;
    /// <summary>Nothing is run: the checks are only named or counted.</summary>
    public bool OnlyList { get; }
    public bool Names => OnlyList && !onlyCount;

    public TestParts(string[] args)
    {
        onlyCount = args.Contains("--count");
        OnlyList = onlyCount || args.Contains("--list");
        if (args is not [.., "--part", var part]) return;
        if (part == "alone") { onlyAlone = true; return; }
        int[] numbers = part.Split('/').Select(int.Parse).ToArray();
        if (numbers is not [>= 1, >= 1] || numbers[0] > numbers[1]) throw new ArgumentException("--part 2/5, not " + part);
        (number, count) = (numbers[0], numbers[1]);
    }

    /// <summary>Whether the check is run here. Those that go on with the file of the former ones are "chained" and stay together, in the first part.</summary>
    public bool Take(string name, bool chained = false, bool alone = false, int size = 1)
    {
        if (Names) { Console.WriteLine("CHECK " + name); return false; }
        bool here = onlyAlone || alone && count > 0 ? onlyAlone && alone : count == 0 || (chained ? number == 1 : next++ % count == count - number);
        if (here) taken += size;
        return here && !onlyCount;
    }

    /// <summary>At the end of a runner that was only asked.</summary>
    public void TellCount() { if (onlyCount) Console.WriteLine("COUNT " + taken); }

    /// <summary>Something could not be checked on this computer. scripts/Test.ps1 shows it at the end, so the reason is in Russian.</summary>
    public static void Skip(string reason) => Console.WriteLine("SKIP " + reason);

    /// <summary>The folder for the files of this process: scripts/Test.ps1 gives every part its own.</summary>
    public static string Folder(string usual) =>
        Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("EPV_TEST_FOLDER") is { Length: > 0 } own ? own : usual, Guid.NewGuid().ToString("N")));
}

/// <summary>
/// A limit for the speed of the program that does not depend on what else the computer does: the time the processor spent on this thread.
/// The time on the clock has a limit too, ten times as long: waiting for something would not be seen otherwise.
/// </summary>
internal sealed class Effort
{
    private long processor = Now();
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public long Milliseconds => Now() - processor;
    public bool Under(int limit) => Milliseconds < limit && clock.ElapsedMilliseconds < 10L * limit;
    public void Restart() { processor = Now(); clock.Restart(); }
    public override string ToString() => $"{Milliseconds} ms of the processor, {clock.ElapsedMilliseconds} ms";

    private static long Now()
    {
        if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user)) throw new System.ComponentModel.Win32Exception();
        return (kernel + user) / 10_000;
    }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetThreadTimes(nint thread, out long created, out long ended, out long kernel, out long user);
}
