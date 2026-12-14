using System.Security.Cryptography;
using SynthNode.Application.Persistence;
using SynthNode.Application.Security;
using SynthNode.Protocol;

namespace SynthNode.Application.Runtime;

/// <summary>Desktop system identity: a persistent internal installation ID and an editable display ID.</summary>
public sealed class DesktopIdentity
{
    private readonly Database _db;

    public DesktopIdentity(Database db)
    {
        _db = db;
        InstallId = db.GetSetting("identity.installId") ?? "";
        if (!Validate.InstallId(InstallId))
        {
            InstallId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            db.SetSetting("identity.installId", InstallId);
        }
        SystemId = db.GetSetting("identity.systemId") ?? "";
        IsConfigured = Validate.SystemId(SystemId);
        if (!IsConfigured) SystemId = Generate();
    }

    /// <summary>Internal installation identity; bound into authentication. Not a credential.</summary>
    public string InstallId { get; }

    /// <summary>Human-readable display ID. Not a credential; changing it does not affect pairings.</summary>
    public string SystemId { get; private set; }

    public bool IsConfigured { get; private set; }

    public static string Generate() => "DESK-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3));

    public bool TrySetSystemId(string value, out string? error)
    {
        value = value.Trim();
        if (!Validate.SystemId(value))
        {
            error = "Use 1–32 characters: letters, digits, spaces, '_', '.', '-'; start with a letter or digit.";
            return false;
        }
        SystemId = value;
        IsConfigured = true;
        _db.SetSetting("identity.systemId", value);
        error = null;
        return true;
    }

    public DesktopIdentityInfo Info => new(InstallId, SystemId, typeof(DesktopIdentity).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
}

public sealed record PendingPairing(string GameInstallId, string GameSystemId, string KeyId, string? GameVersion, string? Platform, string? Origin, string Reason, DateTimeOffset At);

public sealed record PairingAttemptResult(bool Success, string Message);

/// <summary>
/// Persistent key-based pairing. The in-game runtime generates a 256-bit key and prints it as a
/// pairing code; the user types it into the desktop once. The desktop stores the key in the
/// protected credential store and only the key id and status in the database.
/// </summary>
public sealed class PairingService(Database db, ICredentialStore store, DesktopIdentity identity) : IAuthDirectory
{
    private readonly object _gate = new();
    private PendingPairing? _pending;

    public event Action? Changed;
    public event Action<string, string, string>? Activity; // severity, category, message

    public DesktopIdentityInfo DesktopIdentity => identity.Info;

    /// <summary>A runtime that connected but is not paired yet (or presents a different key).</summary>
    public PendingPairing? Pending { get { lock (_gate) return _pending; } }

    public PairingKey? LookupKey(string gameInstallId, string keyId)
    {
        var rec = db.ActivePairing(gameInstallId);
        if (rec is null) return null;
        var key = store.LoadPairingKey(gameInstallId, rec.KeyId);
        if (key is null)
        {
            Activity?.Invoke("warning", "pairing", $"The stored key for {rec.GameSystemId} could not be read (moved to another user or machine?). Pair again.");
            return null;
        }
        return key;
    }

    public bool IsRevoked(string gameInstallId, string keyId) => db.IsRevoked(gameInstallId, keyId);

    public void PairingRequired(HelloMessage hello, string? origin, string code, string message)
    {
        var rt = hello.Runtime!;
        var p = new PendingPairing(rt.GameInstallId, Validate.Display(rt.SystemId, 32), hello.KeyId!, Validate.Display(hello.Game?.Version, 16),
            Validate.Display(hello.Game?.Platform, 16), origin, code, DateTimeOffset.UtcNow);
        bool isNew;
        lock (_gate)
        {
            isNew = _pending is null || _pending.GameInstallId != p.GameInstallId || _pending.KeyId != p.KeyId;
            _pending = p;
        }
        if (isNew)
        {
            Activity?.Invoke(code == "key_changed" ? "warning" : "info", "pairing", code == "key_changed"
                ? $"Runtime {p.GameSystemId} presents a new pairing key (key id {p.KeyId}). Enter its pairing code to replace the old pairing."
                : $"Runtime {p.GameSystemId} is waiting for pairing (key id {p.KeyId}).");
            Changed?.Invoke();
        }
    }

    public void Rejected(HelloMessage? hello, string code, string message) =>
        Activity?.Invoke("warning", "auth", $"Runtime {(hello?.Runtime is { } r ? Validate.Display(r.SystemId, 32) : "connection")} rejected: {code} ({message}).");

    /// <summary>Accept a pairing code typed by the user. It must match the key of the runtime that is waiting.</summary>
    public PairingAttemptResult EnterCode(string code)
    {
        if (!PairingKey.TryParseCode(code, out var key, out var error)) return new(false, error!);
        var pending = Pending;
        if (pending is null)
            return new(false, "No runtime is waiting for pairing. Start it in Bitburner with: run synthnode/kernel.js");
        if (key!.KeyId != pending.KeyId)
            return new(false, $"This code does not match the runtime that is waiting (expected key id {pending.KeyId}, the code gives {key.KeyId}). Check for typos.");
        store.SavePairingKey(pending.GameInstallId, key);
        db.AddPairing(pending.GameInstallId, key.KeyId, pending.GameSystemId);
        lock (_gate) _pending = null;
        Activity?.Invoke("info", "pairing", $"Paired with game {pending.GameSystemId} (key id {key.KeyId}). The runtime will authenticate on its next attempt.");
        Changed?.Invoke();
        return new(true, "Paired. Waiting for the runtime to authenticate…");
    }

    public void MarkAuthenticated(string gameInstallId, string systemId)
    {
        var rec = db.ActivePairing(gameInstallId);
        if (rec is not null) db.TouchPairing(rec.Id, systemId);
        lock (_gate) if (_pending?.GameInstallId == gameInstallId) _pending = null;
        Changed?.Invoke();
    }

    /// <summary>Revoke the active pairing for a game: delete the stored key and refuse that key id.</summary>
    public bool Revoke(string gameInstallId)
    {
        var rec = db.ActivePairing(gameInstallId);
        if (rec is null) return false;
        db.SetPairingStatus(rec.Id, "revoked");
        store.Delete(CredentialStores.PairingName(gameInstallId, rec.KeyId));
        Activity?.Invoke("warning", "pairing", $"Pairing with {rec.GameSystemId} (key id {rec.KeyId}) was revoked.");
        Changed?.Invoke();
        return true;
    }

    public IReadOnlyList<PairingRecord> All() => db.AllPairings();
}
