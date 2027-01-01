using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: 91F1F818B5853B8A06910BBD4779A8BD0E91954D73EEED432768DD98E970AF93
    internal static class BuildVersion
    {
        internal const string Number = "1.4.9";
    }
}
