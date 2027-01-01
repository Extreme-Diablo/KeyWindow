using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: 58A87BBE7A4B1A0B4D42C63A0F9BB7738D29A5484EC3EE220DA16D79A00810B0
    internal static class BuildVersion
    {
        internal const string Number = "1.4.5";
    }
}
