using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: 2A36BE0CFA980FA26609E693297ABFAE299C433F3717849AFCEEF982C845E5D7
    internal static class BuildVersion
    {
        internal const string Number = "1.1.2";
    }
}
