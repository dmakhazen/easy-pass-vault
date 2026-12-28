using EasyPassVault.Core;

/// <summary>Closing by time without a window: the clock is a number that the test sets.</summary>
internal static class AutoCloseTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> test, string root, string password)
    {
        test("closing by time: warning, use, sleep, too late, another choice", () =>
        {
            long now = 5_000_000;
            void Pass(double seconds) => now += (long)(seconds * 1000);
            var idle = new IdleWatch(() => now);
            Pass(1e7); Check(idle is { State: IdleState.Off } && idle.Use(), "It counts though it is turned off");
            foreach (int minutes in IdleWatch.Choices.Skip(1))
            {
                idle.Minutes = minutes; idle.Restart();
                Pass(minutes * 60 - 30.001); Check(idle.State == IdleState.InUse, minutes + ": warned too early");
                Pass(0.001); Check(idle is { State: IdleState.Warning, SecondsLeft: 30 }, minutes + ": no warning 30 seconds before");
                Pass(0.5); Check(idle.SecondsLeft == 30, "Seconds are cut"); Pass(28.6); Check(idle is { State: IdleState.Warning, SecondsLeft: 1 }, "The last second: " + idle.SecondsLeft);
                Check(idle.Use() && idle.State == IdleState.InUse, "Using the program does not start the time again");
                Pass(minutes * 60); Check(idle.State == IdleState.Over && !idle.Use() && idle.State == IdleState.Over, minutes + ": a use after the time saves the vault");
            }
            // The computer slept for a night in the middle: no countdown begins afterwards.
            idle.Minutes = 60; idle.Restart(); Pass(600); idle.Use(); Pass(8 * 3600); Check(idle.State == IdleState.Over, "The sleep is not counted");
            idle.Restart(); Check(idle.State == IdleState.InUse, "Another vault gets the time of the last one");
            idle.Minutes = 0; Check(idle.State == IdleState.Off, "Turning it off");
            Check(new WindowLayout().AutoCloseMinutes == 0 && (new WindowLayout { AutoCloseMinutes = 7 }).Normalize(new(0, 0, 1920, 1080)).AutoCloseMinutes == 0 &&
                IdleWatch.Choices.All(choice => (new WindowLayout { AutoCloseMinutes = choice }).Normalize(new(0, 0, 1920, 1080)).AutoCloseMinutes == choice), "The setting is off by default, a foreign number means off");
            string file = Path.Combine(root, "auto-close.json"); WindowLayoutStore.Save(file, new WindowLayout { AutoCloseMinutes = 480 });
            Check(WindowLayoutStore.Load(file).AutoCloseMinutes == 480, "The setting is not remembered");
        });

        test("closing by time: the password of an open vault is checked without its file", () =>
        {
            string file = Path.Combine(root, "auto-close.kdbx");
            TestVault.Create(file, password).Dispose();
            using var vault = VaultSession.Open(file, password);
            File.Delete(file);
            Check(vault.IsMasterPassword(password), "The right password is refused");
            foreach (string wrong in new[] { "", " ", password + " ", password[..^1], password.ToLowerInvariant(), "другой пароль" }) Check(!vault.IsMasterPassword(wrong), "A wrong password is accepted");
        });
    }
}
