using System.Reflection;

[assembly: AssemblyTitle("Campfire")]
[assembly: AssemblyProduct("Campfire")]
[assembly: AssemblyVersion(Campfire.BuildInfo.Version+".0")]
[assembly: AssemblyFileVersion(Campfire.BuildInfo.Version+".0")]
[assembly: AssemblyInformationalVersion(Campfire.BuildInfo.Version+"-preview")]

namespace Campfire {
  internal static class BuildInfo {
    internal const string Version="0.10.0";
    internal const string SightMod="1.0.0.4";
    internal const string TraceMod="1.0.0.5";
    internal const string GuideMod="1.0.0.6";
    internal const string DecisionMod="1.0.0.7";
    internal const string RoamMod="1.0.0.8";
  }
}
