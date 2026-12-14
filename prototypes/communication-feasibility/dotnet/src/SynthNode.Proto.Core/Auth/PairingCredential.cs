using System.Security.Cryptography;

namespace SynthNode.Proto.Core.Auth;

/// <summary>
/// A random 256-bit pairing key shared between the desktop prototype and the in-game runtime.
/// The key is never logged; only a short SHA-256 fingerprint is shown.
/// </summary>
public sealed class PairingCredential
{
    public const int KeyBytes = 32;
    private readonly byte[] _key;

    private PairingCredential(byte[] key) => _key = key;

    public static PairingCredential Generate() => new(RandomNumberGenerator.GetBytes(KeyBytes));

    public static PairingCredential FromBase64(string b64)
    {
        var bytes = Convert.FromBase64String(b64);
        if (bytes.Length < KeyBytes) throw new ArgumentException("pairing key too short");
        return new PairingCredential(bytes);
    }

    internal ReadOnlySpan<byte> Key => _key;

    public string ToBase64() => Convert.ToBase64String(_key);

    /// <summary>First 8 bytes of SHA-256(key), hex. Safe to display; not usable to authenticate.</summary>
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(_key))[..16].ToLowerInvariant();

    public override string ToString() => $"PairingCredential(fp={Fingerprint})";

    /// <summary>Load the credential from local state, or create it if absent. File is user-only readable on Unix.</summary>
    public static PairingCredential LoadOrCreate(string path, bool rotate, out bool created)
    {
        created = false;
        if (!rotate && File.Exists(path))
            return FromBase64(File.ReadAllText(path).Trim());

        var cred = Generate();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, cred.ToBase64());
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, overwrite: true);
        created = true;
        return cred;
    }

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "SynthNode", "prototype", "pairing.key");
}
