using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: B8DE838A27A48AB63C97395F11261700498B09BA986D83C5308C5BBC25E77ECC
    internal static class BuildVersion
    {
        internal const string Number = "1.5.1";
    }
}
