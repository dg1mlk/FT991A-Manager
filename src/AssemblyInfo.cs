using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("FT-991A Manager")]
[assembly: AssemblyDescription("Sichern, Bearbeiten und Live-Bedienung des Yaesu FT-991A über CAT")]
[assembly: AssemblyCompany("DG1MLK")]
[assembly: AssemblyProduct("FT-991A Manager")]
[assembly: AssemblyCopyright("Copyright © 2026 DG1MLK · Apache-2.0")]
[assembly: AssemblyTrademark("Yaesu und FT-991A sind Marken der Yaesu Musen Co., Ltd. – kein offizielles Yaesu-Produkt")]
[assembly: ComVisible(false)]
[assembly: Guid("6f3d2a6e-8b1c-4f6e-9a57-2e1c0d991a01")]
[assembly: AssemblyVersion(Ft991aBackup.AppInfo.Version)]
[assembly: AssemblyFileVersion(Ft991aBackup.AppInfo.Version)]
[assembly: AssemblyInformationalVersion(Ft991aBackup.AppInfo.Version)]

namespace Ft991aBackup
{
    public static class AppInfo
    {
        /// <summary>Programmversion – Schema 0.0.01, 0.0.02, … – beim Release hier und im Git-Tag (v0.0.02) anheben.</summary>
        public const string Version = "0.0.01";
        public const string Name = "FT-991A Manager";
        public const string GitHubOwner = "dg1mlk";
        public const string GitHubRepo = "FT991A-Manager";
        public const string RepoUrl = "https://github.com/" + GitHubOwner + "/" + GitHubRepo;
    }
}
