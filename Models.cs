using System.Collections.Generic;

namespace EDAEnvironmentManager
{
    public class EdaManifest
    {
        public string ManifestVersion { get; set; } = "1.0";
        public List<EdaTool> Tools { get; set; } = new();
        public List<EdaExtension> Extensions { get; set; } = new();
    }

    public class EdaTool
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public string WhereCommand { get; set; } = "";
        public string Executable { get; set; } = "";
        public string MinimumApprovedVersion { get; set; } = "";
        public string MaximumApprovedVersion { get; set; } = "";
        public string VersionArguments { get; set; } = "";
        public string FolderPattern { get; set; } = "";
        public string RelativeExecutablePath { get; set; } = "";
        public List<string> SearchRoots { get; set; } = new();
        public List<string> CommonPaths { get; set; } = new();
        public List<string> ExpectedPaths { get; set; } = new();
        public SmokeTestSettings? SmokeTest { get; set; }
        public RemediationSettings? Remediation { get; set; }
        public ComponentActions Actions { get; set; } = new();
    }

    public class EdaExtension
    {
        public string Name { get; set; } = "";
        public string InstallationName { get; set; } = "";
        public string Type { get; set; } = "";
        public string Editor { get; set; } = "";
        public string ExtensionId { get; set; } = "";
        public List<string> ApprovedExtensions { get; set; } = new();
        public bool CheckEnabled { get; set; }
        public SmokeTestSettings? SmokeTest { get; set; }
        public ComponentActions Actions { get; set; } = new();
    }

    public class SmokeTestSettings
    {
        public bool Enabled { get; set; }
        public string Method { get; set; } = "";
        public string TestFile { get; set; } = "";
        public string ExpectedOutput { get; set; } = "";
        public bool RequireUserConfirmation { get; set; }
        public string Entity { get; set; } = "";
        public string Standard { get; set; } = "08";
        public string Source { get; set; } = "";
        public string WaveformFormat { get; set; } = "";
        public List<string> ExpectedSignals { get; set; } = new();
        public string ExpectedLanguage { get; set; } = "";
        public List<string> ExpectedExtensions { get; set; } = new();
        public bool RequireGrammar { get; set; }
    }

    public class RemediationSettings
    {
        public string Method { get; set; } = "";
        public string PackageId { get; set; } = "";
        public string Version { get; set; } = "";
        public string DownloadUrl { get; set; } = "";
        public List<string> Instructions { get; set; } = new();
    }

    public class ComponentActions
    {
        public bool AllowRemediate { get; set; } = true;
        public bool AllowSmokeTest { get; set; } = true;
    }

    public class ToolApprovalResult
    {
        public string? InstalledPath { get; set; }
        public string Version { get; set; } = "Not Available";
        public bool Approved { get; set; }
        public string InstallationStatus { get; set; } = "Not Installed";
        public string Reason { get; set; } = "";
    }
}