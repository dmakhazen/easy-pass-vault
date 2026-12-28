using System.IO;
using System.Reflection;
using EasyPassVault.Core;
using KeePassLib.Cryptography.KeyDerivation;

/// <summary>
/// Vaults for checks that are not about the key. The program protects the master password with 64 MB and three passes of Argon2id: that is
/// most of the time of the checks, three times for every save. Here the program creates the vault as always, then the file is written once
/// more with 1 MB and one pass and opened. The parameters are in the file, and the program keeps them when it saves.
/// Real ones stay where they matter: the first checks of the core, the files of former versions, the long run through the window, the times.
/// </summary>
internal static class TestVault
{
    private static readonly FieldInfo Database = typeof(VaultSession).GetField("database", BindingFlags.NonPublic | BindingFlags.Instance)!;

    public static VaultSession Create(string path, string password, AtomicVaultFile? writer = null)
    {
        using (var vault = VaultSession.Create(path, password, writer))
        {
            var db = (KeePassLib.PwDatabase)Database.GetValue(vault)!; var parameters = db.KdfParameters;
            // Nobody may weaken the real ones without noticing.
            if (parameters.GetUInt64(Argon2Kdf.ParamMemory, 0) != 64UL << 20 || parameters.GetUInt64(Argon2Kdf.ParamIterations, 0) != 3 || parameters.GetUInt32(Argon2Kdf.ParamParallelism, 0) != 2)
                throw new Exception("A new vault has other parameters of Argon2id than 64 MB, 3 passes and 2 threads.");
            parameters.SetUInt64(Argon2Kdf.ParamMemory, 1UL << 20);
            parameters.SetUInt64(Argon2Kdf.ParamIterations, 1);
            parameters.SetUInt32(Argon2Kdf.ParamParallelism, 1);
            using var file = File.Create(path);
            new KeePassLib.Serialization.KdbxFile(db).Save(file, db.RootGroup, KeePassLib.Serialization.KdbxFormat.Default, null);
        }
        return VaultSession.Open(path, password, writer);
    }
}
