using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace gmd.Utils;

// Build contains build time and version information (do not move file)
static class Build
{
    // Do not change or move these values, they are used by CI/CD (see .github/workflows/release.yml)
    static readonly string CiCdBuildTimeText = "BUILD_TIME";
    static readonly string CiCdBuildShaText = "BUILD_SHA";

    // The major.minor of the next release, which dev's previews carry too. The release workflow
    // raises MinorVersion on dev right after each release (see .github/workflows/release.yml), and
    // refuses a release not above the latest one; a new major is raised by hand, as to 2.0. It
    // finds both with sed, so keep them written as 'public const int MajorVersion = <n>;' and
    // 'MinorVersion = <n>;'.
    public const int MajorVersion = 1;
    public const int MinorVersion = 24;

    // Base build time (currently start of project)
    const string BaseBuildTimeText = "2022-10-30T00:00:00Z";
    const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";

    public static bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    public static bool IsLinux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
    public static bool IsMacOS = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    public static Version Version()
    {
        // The version is always increasing using the base build time for last 2 version numbers
        (int daysSinceBase, int minutesSinceMidnight) = GetTimeSinceBaseTime(Time());

        // Return version based on major version and time diff between first and latest build
        return new Version(MajorVersion, MinorVersion, daysSinceBase, minutesSinceMidnight);
    }

    public static DateTime GetBuildTime(string versionText)
    {
        if (!System.Version.TryParse(versionText, out var version))
            return DateTime.MinValue;
        return GetBuildTime(version);
    }

    public static DateTime GetBuildTime(Version version)
    {
        if (!TryParseDateTime(BaseBuildTimeText, out var baseBuildTime))
            return DateTime.MinValue;

        return baseBuildTime.AddDays(version.Build).AddMinutes(version.Revision);
    }

    public static DateTime Time()
    {
        if (TryParseDateTime(CiCdBuildTimeText, out var ciCdBuildTime))
        { // The CI/DI build script injected the build time, lets use that
            return ciCdBuildTime;
        }

        var assemblyBuildTimeText = AssemblyVersionBuildTime();
        if (TryParseDateTime(assemblyBuildTimeText, out var assemblyBuildTime))
        { // The build time form the assembly (SourceRevisionId field in .csproj file)
            return assemblyBuildTime;
        }

        return default;
    }

    public static string Sha() => CiCdBuildShaText.Sid();

    // The whole sha of the commit CI built, or "" for any other build. Recognized by its form rather
    // than by comparing with the placeholder, since CI's sed replaces the placeholder wherever it is
    // in this file, so the comparison would compare the sha with itself.
    public static string CommitSha() => IsSha(CiCdBuildShaText) ? CiCdBuildShaText : "";

    internal static bool IsSha(string text) => text.Length == 40 && text.All(char.IsAsciiHexDigitLower);

    // A build run from its build folder, not a release: its assembly, gmd.dll, is a file, where a
    // release is a single file with the assembly inside it, which .NET gives no location. Not read
    // off the command line, where .NET had the assembly however gmd was started until .NET 11, which
    // has the program there, nor by looking for a gmd.dll beside the program, which a stray file
    // would answer, and a release taken for a dev build never updates.
#pragma warning disable IL3000 // An assembly in a single file has no location: just what is asked
    public static bool IsDevInstance() => typeof(Build).Assembly.Location != "" || IsDotNet();
#pragma warning restore IL3000

    static bool IsDotNet()
    {
        var thisPath = Environment.ProcessPath ?? "gmd";
        return Path.GetFileNameWithoutExtension(thisPath) == "dotnet";
    }

    // The two last version numbers, i.e. the days since the base build time and the minutes since
    // midnight of the build day, both in UTC, so every machine computes the version the release was
    // tagged with. Takes the build time so it can be tested with a time of its own.
    internal static (int, int) GetTimeSinceBaseTime(DateTime cbt)
    {
        if (!TryParseDateTime(BaseBuildTimeText, out var baseBuildTime))
            return (0, 0);

        // A build time that is not known is 'default', i.e. long before the base time. Both version
        // numbers would then be negative, which Version() cannot express, so report it as the base
        // time, i.e. version 'x.y.0.0'.
        if (cbt < baseBuildTime)
            return (0, 0);

        // Calculate days since first build and current build
        var timeSinceBase = cbt - baseBuildTime;
        var daysSinceBase = (int)timeSinceBase.TotalDays;

        // Calculate in minutes for build time after midnight of the build date
        var minutesSinceMidnight = (int)(cbt - cbt.Date).TotalMinutes;

        return (daysSinceBase, minutesSinceMidnight);
    }

    // The times are UTC ('Z') and must stay UTC. Parsed with the default style, .NET converts them to
    // local time, and the version then depends on the time zone of the machine computing it: the
    // release tag is computed on CI, which runs UTC, so a gmd east of UTC took itself for newer than
    // a later release, and one west of UTC kept being offered its own.
    internal static bool TryParseDateTime(string text, out DateTime dateTime) =>
        DateTime.TryParseExact(
            text,
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal,
            out dateTime
        );

    static string AssemblyVersionBuildTime()
    {
        const string BuildVersionMetadataPrefix = "+build";

        var attribute = Assembly.GetEntryAssembly()!.GetCustomAttribute<AssemblyInformationalVersionAttribute>();

        if (attribute?.InformationalVersion != null)
        {
            var value = attribute.InformationalVersion;
            var index = value.IndexOf(BuildVersionMetadataPrefix);
            if (index > 0)
            {
                value = value[(index + BuildVersionMetadataPrefix.Length)..];
                return value;
            }
        }

        return "";
    }
}
