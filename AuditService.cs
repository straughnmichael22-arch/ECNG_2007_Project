using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EDAEnvironmentManager
{
    // Contains the existing environment detection and approval logic.
    // This service does not depend on WinForms and can be tested independently.
    public class AuditService
    {
        private List<string> FindExecutables(EdaTool tool)
        {
            List<string> foundPaths = new List<string>();

            string whereCommand = !string.IsNullOrWhiteSpace(tool.WhereCommand)
                ? tool.WhereCommand
                : tool.Executable;

            if (!string.IsNullOrWhiteSpace(whereCommand))
            {
                foreach (string commandPath in FindUsingWhere(whereCommand))
                    foundPaths.AddRange(ResolveWhereResult(commandPath, tool));
            }

            foundPaths.AddRange(FindUsingManifest(tool));

            return foundPaths
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private List<string> ResolveWhereResult(
            string commandPath,
            EdaTool tool)
        {
            List<string> paths = new List<string>();

            if (string.IsNullOrWhiteSpace(commandPath) ||
                string.IsNullOrWhiteSpace(tool.Executable))
            {
                return paths;
            }

            if (string.Equals(
                Path.GetFileName(commandPath),
                tool.Executable,
                StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(commandPath))
                    paths.Add(commandPath);

                return paths;
            }

            string? commandDirectory =
                Path.GetDirectoryName(commandPath);

            if (string.IsNullOrWhiteSpace(commandDirectory))
                return paths;

            DirectoryInfo containingDirectory =
                new DirectoryInfo(commandDirectory);

            DirectoryInfo? installDirectory =
                string.Equals(
                    containingDirectory.Name,
                    "bin",
                    StringComparison.OrdinalIgnoreCase)
                    ? containingDirectory.Parent
                    : containingDirectory;

            if (installDirectory == null)
                return paths;

            string resolvedExecutable = Path.Combine(
                installDirectory.FullName,
                tool.Executable
            );

            if (File.Exists(resolvedExecutable))
                paths.Add(resolvedExecutable);

            return paths;
        }

        private string? FindExecutable(EdaTool tool)
        {
            return FindExecutables(tool).FirstOrDefault();
        }

        private List<string> FindUsingWhere(string executable)
        {
            List<string> paths = new List<string>();

            try
            {
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = "where.exe",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                startInfo.ArgumentList.Add(executable);

                using Process? process = Process.Start(startInfo);

                if (process == null)
                    return paths;

                Task<string> outputTask =
                    process.StandardOutput.ReadToEndAsync();

                Task<string> errorTask =
                    process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(5000))
                {
                    process.Kill(true);
                    return paths;
                }

                string output = outputTask.GetAwaiter().GetResult();
                _ = errorTask.GetAwaiter().GetResult();

                foreach (string line in output.Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = line.Trim();

                    if (File.Exists(candidate))
                        paths.Add(candidate);
                }
            }
            catch
            {
            }

            return paths;
        }

        private List<string> FindUsingManifest(EdaTool tool)
        {
            List<string> paths = new List<string>();

            if (tool.CommonPaths != null)
            {
                foreach (string path in tool.CommonPaths)
                    paths.AddRange(ExpandManifestPath(path));
            }

            if (tool.ExpectedPaths != null)
            {
                foreach (string path in tool.ExpectedPaths)
                    paths.AddRange(ExpandManifestPath(path));
            }

            if (tool.SearchRoots != null)
            {
                foreach (string rootPath in tool.SearchRoots)
                {
                    try
                    {
                        string root =
                            Environment.ExpandEnvironmentVariables(rootPath);

                        if (!Directory.Exists(root))
                            continue;

                        string relativePath =
                            tool.RelativeExecutablePath ?? "";

                        if (string.IsNullOrWhiteSpace(tool.FolderPattern))
                        {
                            string directPath =
                                Path.Combine(root, relativePath);

                            if (File.Exists(directPath))
                                paths.Add(directPath);

                            continue;
                        }

                        foreach (string folder in
                            Directory.EnumerateDirectories(
                                root,
                                tool.FolderPattern))
                        {
                            string candidate =
                                Path.Combine(folder, relativePath);

                            if (File.Exists(candidate))
                                paths.Add(candidate);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return paths;
        }

        private List<string> ExpandManifestPath(string manifestPath)
        {
            List<string> results = new List<string>();

            try
            {
                string expanded =
                    Environment.ExpandEnvironmentVariables(manifestPath);

                if (!expanded.Contains('*') && !expanded.Contains('?'))
                {
                    if (File.Exists(expanded))
                        results.Add(expanded);

                    return results;
                }

                string? root = Path.GetPathRoot(expanded);

                if (string.IsNullOrWhiteSpace(root))
                    return results;

                string remainder = expanded.Substring(root.Length);

                string[] segments = remainder.Split(
                    new[]
                    {
                        Path.DirectorySeparatorChar,
                        Path.AltDirectorySeparatorChar
                    },
                    StringSplitOptions.RemoveEmptyEntries
                );

                List<string> currentPaths = new List<string> { root };

                for (int i = 0; i < segments.Length; i++)
                {
                    bool finalSegment = i == segments.Length - 1;
                    List<string> nextPaths = new List<string>();

                    foreach (string current in currentPaths)
                    {
                        if (!Directory.Exists(current))
                            continue;

                        try
                        {
                            IEnumerable<string> matches = finalSegment
                                ? Directory.EnumerateFiles(current, segments[i])
                                : Directory.EnumerateDirectories(current, segments[i]);

                            nextPaths.AddRange(matches);
                        }
                        catch
                        {
                        }
                    }

                    currentPaths = nextPaths;

                    if (currentPaths.Count == 0)
                        break;
                }

                results.AddRange(currentPaths.Where(File.Exists));
            }
            catch
            {
            }

            return results;
        }

        public ToolApprovalResult EvaluateToolApproval(EdaTool tool)
        {
            List<string> candidates = FindExecutables(tool);

            string? installedPath = null;
            string version = "Not Available";
            bool approved = false;

            bool checkVersion =
                !string.IsNullOrWhiteSpace(tool.MinimumApprovedVersion) ||
                !string.IsNullOrWhiteSpace(tool.MaximumApprovedVersion);

            foreach (string candidate in candidates)
            {
                if (!checkVersion)
                {
                    installedPath = candidate;
                    version = "Not Checked";
                    approved = true;
                    break;
                }

                string candidateVersion = GetToolVersion(tool, candidate);

                if (candidateVersion != "Unknown" &&
                    IsVersionApproved(
                        candidateVersion,
                        tool.MinimumApprovedVersion,
                        tool.MaximumApprovedVersion))
                {
                    installedPath = candidate;
                    version = candidateVersion;
                    approved = true;
                    break;
                }

                if (installedPath == null)
                {
                    installedPath = candidate;
                    version = candidateVersion;
                }
            }

            string reason = "";

            if (installedPath == null)
            {
                reason =
                    "Executable was not found in PATH or the manifest search locations.";
            }
            else if (checkVersion && version == "Unknown")
            {
                reason =
                    "The executable was found, but its version could not be retrieved.";
            }
            else if (checkVersion && !approved)
            {
                reason = GetVersionApprovalReason(
                    version,
                    tool.MinimumApprovedVersion,
                    tool.MaximumApprovedVersion
                );
            }

            return new ToolApprovalResult
            {
                InstalledPath = installedPath,
                Version = version,
                Approved = approved,
                InstallationStatus = installedPath == null
                    ? "Not Installed"
                    : "Detected",
                Reason = reason
            };
        }

        private string GetToolVersion(EdaTool tool, string path)
        {
            try
            {
                if (string.Equals(
                    tool.Type,
                    "vscode",
                    StringComparison.OrdinalIgnoreCase))
                {
                    FileVersionInfo info =
                        FileVersionInfo.GetVersionInfo(path);

                    string? fileVersion = info.FileVersion;

                    if (!string.IsNullOrWhiteSpace(fileVersion) &&
                        Version.TryParse(fileVersion, out _))
                    {
                        return fileVersion;
                    }

                    return "Unknown";
                }

                string arguments = tool.VersionArguments ?? "";

                bool supportsVersionCommand =
                    string.Equals(tool.Type, "ghdl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(tool.Type, "vivado", StringComparison.OrdinalIgnoreCase);

                if (supportsVersionCommand &&
                    !string.IsNullOrWhiteSpace(arguments))
                {
                    string output =
                        RunVersionCommand(path, arguments);

                    string parsedVersion =
                        ParseToolVersion(tool.Type, output);

                    if (parsedVersion != "Unknown")
                        return parsedVersion;
                }

                FileVersionInfo fallbackInfo =
                    FileVersionInfo.GetVersionInfo(path);

                string? fallbackVersion = fallbackInfo.FileVersion;

                if (!string.IsNullOrWhiteSpace(fallbackVersion) &&
                    Version.TryParse(fallbackVersion, out _))
                {
                    return fallbackVersion;
                }
            }
            catch
            {
            }

            return "Unknown";
        }

        private string ParseToolVersion(string toolType, string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return "Unknown";

            Match match;

            if (string.Equals(
                toolType,
                "ghdl",
                StringComparison.OrdinalIgnoreCase))
            {
                match = Regex.Match(
                    output,
                    @"(?i)\bGHDL\s+v?(\d+(?:\.\d+){1,3})"
                );
            }
            else if (string.Equals(
                toolType,
                "vivado",
                StringComparison.OrdinalIgnoreCase))
            {
                match = Regex.Match(output, @"\b(\d{4}\.\d+)\b");
            }
            else
            {
                match = Regex.Match(
                    output,
                    @"\b(\d+(?:\.\d+){1,3})\b"
                );
            }

            return match.Success
                ? match.Groups[1].Value
                : "Unknown";
        }

        private string RunVersionCommand(
            string executablePath,
            string arguments)
        {
            try
            {
                bool isBatchFile =
                    executablePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                    executablePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

                ProcessStartInfo startInfo;

                if (isBatchFile)
                {
                    startInfo = new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/d /s /c \"\"" + executablePath +
                                    "\" " + arguments + "\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                }
                else
                {
                    startInfo = new ProcessStartInfo
                    {
                        FileName = executablePath,
                        Arguments = arguments,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                }

                using Process? process = Process.Start(startInfo);

                if (process == null)
                    return "";

                Task<string> outputTask =
                    process.StandardOutput.ReadToEndAsync();

                Task<string> errorTask =
                    process.StandardError.ReadToEndAsync();

                if (!process.WaitForExit(15000))
                {
                    process.Kill(true);
                    return "";
                }

                string output = outputTask.GetAwaiter().GetResult();
                string error = errorTask.GetAwaiter().GetResult();

                return output + Environment.NewLine + error;
            }
            catch
            {
                return "";
            }
        }

        private bool IsVersionApproved(
            string installedVersion,
            string minimumVersion,
            string maximumVersion)
        {
            if (!Version.TryParse(installedVersion, out Version? installed))
                return false;

            if (!string.IsNullOrWhiteSpace(minimumVersion))
            {
                if (!Version.TryParse(minimumVersion, out Version? minimum) ||
                    installed.CompareTo(minimum) < 0)
                {
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(maximumVersion))
            {
                if (!Version.TryParse(maximumVersion, out Version? maximum) ||
                    installed.CompareTo(maximum) > 0)
                {
                    return false;
                }
            }

            return true;
        }

        private string GetVersionApprovalReason(
            string installedVersion,
            string minimumVersion,
            string maximumVersion)
        {
            if (!Version.TryParse(installedVersion, out Version? installed))
                return "The detected version number could not be interpreted.";

            if (!string.IsNullOrWhiteSpace(minimumVersion))
            {
                if (!Version.TryParse(minimumVersion, out Version? minimum))
                    return "The minimum approved version in the manifest is invalid.";

                if (installed.CompareTo(minimum) < 0)
                {
                    return $"Version is below the minimum approved version ({minimumVersion}).";
                }
            }

            if (!string.IsNullOrWhiteSpace(maximumVersion))
            {
                if (!Version.TryParse(maximumVersion, out Version? maximum))
                    return "The maximum approved version in the manifest is invalid.";

                if (installed.CompareTo(maximum) > 0)
                {
                    return $"Version is above the maximum approved version ({maximumVersion}).";
                }
            }

            return "Version is within the approved range.";
        }

        public (bool Approved, string? InstalledPath, string Version, string DisplayName) EvaluateExtensionApproval(
            EdaExtension extension)
        {
            string extensionsRoot = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.UserProfile),
                ".vscode",
                "extensions"
            );

            string extensionsJsonPath = Path.Combine(
                extensionsRoot,
                "extensions.json"
            );

            List<string> candidateIds = new List<string>();
            if (!string.IsNullOrWhiteSpace(extension.ExtensionId))
            {
                candidateIds.Add(extension.ExtensionId.Trim());
            }

            if (extension.ApprovedExtensions != null)
            {
                foreach (string approvedId in extension.ApprovedExtensions)
                {
                    if (!string.IsNullOrWhiteSpace(approvedId) &&
                        !candidateIds.Contains(approvedId.Trim(), StringComparer.OrdinalIgnoreCase))
                    {
                        candidateIds.Add(approvedId.Trim());
                    }
                }
            }

            if (candidateIds.Count == 0 || !File.Exists(extensionsJsonPath))
                return (false, null, "Not Available", extension.Name);

            try
            {
                using var stream = new FileStream(
                    extensionsJsonPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite
                );
                using var reader = new StreamReader(stream, Encoding.UTF8);
                string jsonContent = reader.ReadToEnd();

                using JsonDocument document = JsonDocument.Parse(jsonContent);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    return (false, null, "Not Available", extension.Name);

                List<JsonElement> entries = document.RootElement.EnumerateArray().ToList();

                // Check candidate IDs in priority order (ExtensionId first, then ApprovedExtensions)
                foreach (string targetId in candidateIds)
                {
                    foreach (JsonElement entry in entries)
                    {
                        if (!entry.TryGetProperty("identifier", out JsonElement identifierElement) ||
                            !identifierElement.TryGetProperty("id", out JsonElement idElement))
                        {
                            continue;
                        }

                        string? entryId = idElement.GetString();
                        if (!string.Equals(entryId, targetId, StringComparison.OrdinalIgnoreCase))
                            continue;

                        string? relativeLocation =
                            entry.TryGetProperty("relativeLocation", out JsonElement relElement)
                                ? relElement.GetString()
                                : null;

                        if (string.IsNullOrWhiteSpace(relativeLocation))
                            continue;

                        string fullPath = Path.GetFullPath(
                            Path.Combine(extensionsRoot, relativeLocation)
                        );

                        if (!Directory.Exists(fullPath))
                            continue;

                        string? entryVersion =
                            entry.TryGetProperty("version", out JsonElement versionElement)
                                ? versionElement.GetString()
                                : null;

                        string version = !string.IsNullOrWhiteSpace(entryVersion)
                            ? entryVersion
                            : "Unknown";

                        return (true, fullPath, version, GetExtensionDisplayName(targetId));
                    }
                }
            }
            catch
            {
            }

            return (false, null, "Not Available", extension.Name);
        }

        public string GetExtensionDisplayName(string extensionId)
        {
            if (string.Equals(
                extensionId,
                "teros-technology.teroshdl",
                StringComparison.OrdinalIgnoreCase))
                return "TerosHDL";

            if (string.Equals(
                extensionId,
                "p2l2.vhdl-by-hgb",
                StringComparison.OrdinalIgnoreCase))
                return "VHDL by HGB";

            if (string.Equals(
                extensionId,
                "rjyoung.vscode-modern-vhdl-support",
                StringComparison.OrdinalIgnoreCase))
                return "Modern VHDL Support";

            if (string.Equals(
                extensionId,
                "vhdlwhiz.vhdl-by-vhdlwhiz",
                StringComparison.OrdinalIgnoreCase))
                return "VHDL by VHDLwhiz";

            return extensionId;
        }
    }
}