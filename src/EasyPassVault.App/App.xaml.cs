using System.Windows;
using EasyPassVault.Core;
namespace EasyPassVault.App;
public partial class App : Application
{
    /// <summary>What an update tells the program it starts: see UpdateInstaller.</summary>
    internal static string[] Arguments { get; private set; } = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        // Lets CI verify the self-contained host without opening a desktop window,
        // reading user data, or registering anything in Windows.
        if (e.Args.SequenceEqual(new[] { "--verify-startup" }))
        {
            _ = typeof(EasyPassVault.Core.VaultSession).Assembly.GetName();
            Shutdown(0); return;
        }
        // The new program, started from the folder of the update: it takes the place of the former one, starts it from there and closes.
        if (e.Args is [UpdateInstaller.FinishArgument, var old, var program] && int.TryParse(old, out int id) && Environment.ProcessPath is { } self)
        {
            Shutdown(UpdateInstaller.Finish(id, program, self) is null ? 0 : 1); return;
        }
        Arguments = e.Args;
        base.OnStartup(e);
    }
}
