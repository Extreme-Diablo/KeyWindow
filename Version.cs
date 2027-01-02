using System.Reflection;

[assembly: AssemblyTitle("KeyWindow")]
[assembly: AssemblyProduct("KeyWindow")]
[assembly: AssemblyCopyright(KeyWindow.BuildVersion.Copyright)]
[assembly: AssemblyVersion(KeyWindow.BuildVersion.Number + ".0")]
[assembly: AssemblyFileVersion(KeyWindow.BuildVersion.Number)]
[assembly: AssemblyInformationalVersion(KeyWindow.BuildVersion.Number)]

namespace KeyWindow
{
    // build.ps1 updates the version and fingerprint together after a successful build.
    // Source SHA256: D9448CA5FB15FC88DD4D02B2429C1DE17C6A7630FDF1F46741B6EB1831A478CD
    internal static class BuildVersion
    {
        internal const string Copyright = "© 2026–2027 Extreme-Diablo";
        internal const string Number = "1.5.5";
    }
}
