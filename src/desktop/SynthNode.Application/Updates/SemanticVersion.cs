using System.Globalization;
using System.Text.RegularExpressions;

namespace SynthNode.Application.Updates;

/// <summary>
/// A release version of the form <c>MAJOR.MINOR.PATCH[-prerelease][+build]</c>, ordered by the
/// Semantic Versioning 2.0.0 precedence rules. Build metadata is accepted and ignored. Release tags
/// may carry a leading <c>v</c> (for example <c>v0.2.1</c>).
/// </summary>
public sealed partial record SemanticVersion(int Major, int Minor, int Patch, string? Prerelease = null) : IComparable<SemanticVersion>
{
    [GeneratedRegex(@"^v?(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$")]
    private static partial Regex Pattern();

    /// <summary>The <c>MAJOR.MINOR.PATCH</c> part, which is also the version in the installer's file name.</summary>
    public string Core => $"{Major}.{Minor}.{Patch}";

    public bool IsPrerelease => Prerelease is not null;

    public override string ToString() => Prerelease is null ? Core : $"{Core}-{Prerelease}";

    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrEmpty(text) || text.Length > 128) return false;
        var m = Pattern().Match(text);
        if (!m.Success) return false;
        var pre = m.Groups[4].Success ? m.Groups[4].Value : null;
        // SemVer forbids leading zeros in numeric pre-release identifiers.
        if (pre is not null && pre.Split('.').Any(id => id.Length > 1 && id[0] == '0' && id.All(char.IsAsciiDigit))) return false;
        version = new SemanticVersion(
            int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
            pre);
        return true;
    }

    public static SemanticVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' is not a version of the form MAJOR.MINOR.PATCH[-prerelease].");

    /// <summary>The version of a .NET assembly (its first three parts), as set by the build's <c>Version</c> property.</summary>
    public static SemanticVersion FromAssembly(System.Reflection.Assembly assembly)
    {
        var v = assembly.GetName().Version ?? new Version(0, 0, 0);
        return new SemanticVersion(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (Prerelease is null) return other.Prerelease is null ? 0 : 1; // a release ranks above its pre-releases
        if (other.Prerelease is null) return -1;
        var a = Prerelease.Split('.');
        var b = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var an = a[i].All(char.IsAsciiDigit);
            var bn = b[i].All(char.IsAsciiDigit);
            if (an && bn)
            {
                // Compare numerically without overflow: longer (no leading zeros) means larger.
                c = a[i].Length.CompareTo(b[i].Length);
                if (c == 0) c = string.CompareOrdinal(a[i], b[i]);
            }
            else if (an) c = -1;
            else if (bn) c = 1;
            else c = string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool operator >(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) <= 0;
}
