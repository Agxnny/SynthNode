using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using SynthNode.Protocol;

namespace SynthNode.Application.Security;

/// <summary>
/// Protected storage for pairing keys, separate from the database and from exported configuration.
/// Keys are never written to logs, diagnostics or the database.
/// </summary>
public interface ICredentialStore
{
    string Description { get; }
    void Save(string name, byte[] secret);
    byte[]? Load(string name);
    void Delete(string name);
}

public static class CredentialStores
{
    public static ICredentialStore CreateDefault(string directory) =>
        OperatingSystem.IsWindows() ? new DpapiCredentialStore(directory) : new FileCredentialStore(directory);

    public static string PairingName(string gameInstallId, string keyId) => $"pairing-{gameInstallId}-{keyId}";

    public static void SavePairingKey(this ICredentialStore store, string gameInstallId, PairingKey key) =>
        store.Save(PairingName(gameInstallId, key.KeyId), key.ExportForStorage());

    public static PairingKey? LoadPairingKey(this ICredentialStore store, string gameInstallId, string keyId)
    {
        var bytes = store.Load(PairingName(gameInstallId, keyId));
        if (bytes is null || bytes.Length != PairingKey.KeyBytes) return null;
        var key = PairingKey.FromBytes(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        return key.KeyId == keyId ? key : null;
    }
}

internal static class SafeName
{
    public static string Check(string name) =>
        name.Length is > 0 and <= 120 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? name : throw new ArgumentException("invalid credential name");
}

/// <summary>Windows: DPAPI (current user scope) with application entropy.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore(string directory) : ICredentialStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SynthNode credential store v1");
    public string Description => "Windows Data Protection API (current user)";

    public void Save(string name, byte[] secret)
    {
        Directory.CreateDirectory(directory);
        var data = ProtectedData.Protect(secret, Entropy, DataProtectionScope.CurrentUser);
        AtomicFile.Write(Path.Combine(directory, SafeName.Check(name) + ".dpapi"), data);
    }

    public byte[]? Load(string name)
    {
        var path = Path.Combine(directory, SafeName.Check(name) + ".dpapi");
        if (!File.Exists(path)) return null;
        try { return ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { return null; } // copied from another user or machine: re-pairing required
    }

    public void Delete(string name)
    {
        var path = Path.Combine(directory, SafeName.Check(name) + ".dpapi");
        if (File.Exists(path)) File.Delete(path);
    }
}

/// <summary>
/// Linux/macOS fallback: a user-only (0600) file in a user-only (0700) directory. Not encrypted at
/// rest; platform keychains (Secret Service, macOS Keychain) are a documented follow-up.
/// </summary>
public sealed class FileCredentialStore(string directory) : ICredentialStore
{
    public string Description => "user-only file (0600); platform keychain integration pending";

    public void Save(string name, byte[] secret)
    {
        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        AtomicFile.Write(Path.Combine(directory, SafeName.Check(name) + ".key"), secret, userOnly: true);
    }

    public byte[]? Load(string name)
    {
        var path = Path.Combine(directory, SafeName.Check(name) + ".key");
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public void Delete(string name)
    {
        var path = Path.Combine(directory, SafeName.Check(name) + ".key");
        if (File.Exists(path)) File.Delete(path);
    }
}

internal static class AtomicFile
{
    public static void Write(string path, byte[] data, bool userOnly = false)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        if (userOnly && !OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
    }
}
