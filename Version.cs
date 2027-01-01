using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: 75F5944B72052F8EB5BC5DD7104B3222F61365E19FE4D237ECE6259169583040
    internal static class BuildVersion
    {
        internal const string Number = "1.4.6";
    }
}
