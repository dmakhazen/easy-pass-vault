namespace EasyPassVault.Core;

public enum IdleState { Off, InUse, Warning, Over }

/// <summary>
/// How long the program has not been used and when the vault has to be closed. The clock counts milliseconds and goes on while
/// the computer sleeps; it is not the time of day, so setting the clock of Windows changes nothing.
/// Nothing is counted down: the state follows from the time of the last use, so after a sleep it is right at once.
/// </summary>
public sealed class IdleWatch(Func<long> clock)
{
    /// <summary>The choices of the setting; 0 is never.</summary>
    public static readonly int[] Choices = [0, 15, 60, 480, 1440];
    public const int WarningSeconds = 30;

    private long last = clock();

    public int Minutes { get; set; }

    private long Left => last + Minutes * 60_000L - clock();

    public IdleState State => Minutes <= 0 ? IdleState.Off : Left switch { <= 0 => IdleState.Over, <= WarningSeconds * 1000 => IdleState.Warning, _ => IdleState.InUse };

    /// <summary>Whole seconds until the vault is closed, for the warning: 30 … 1.</summary>
    public int SecondsLeft => (int)Math.Clamp((Left + 999) / 1000, 0, WarningSeconds);

    /// <summary>The program is used. False when it is too late: the time ran out before, for example while the computer slept.</summary>
    public bool Use()
    {
        if (State == IdleState.Over) return false;
        last = clock();
        return true;
    }

    /// <summary>Another vault was opened or the setting was changed: the time starts again whatever it was.</summary>
    public void Restart() => last = clock();
}
