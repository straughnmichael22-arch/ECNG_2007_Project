using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace EDAEnvironmentManager
{
    /// <summary>
    /// Executes remediation operations and uses AuditService on demand
    /// to verify whether tools or extensions are installed/approved.
    /// </summary>
    internal sealed class RemediationService
    {
        private readonly AuditService auditService;

        public RemediationService()
            : this(null)
        {
        }

        public RemediationService(AuditService? auditService)
        {
            this.auditService = auditService ?? new AuditService();
        }

        public async Task<bool> InstallExtensionAsync(string extensionId)
        {
            string resolvedId = string.IsNullOrWhiteSpace(extensionId)
                ? "teros-technology.teroshdl"
                : extensionId.Trim();

            try
            {
                string codeCli = ResolveVsCodeCliPath();
                var psi = new ProcessStartInfo
                {
                    FileName = codeCli,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                psi.ArgumentList.Add("--install-extension");
                psi.ArgumentList.Add(resolvedId);

                using Process? process = Process.Start(psi);
                if (process == null)
                    return false;

                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                await Task.WhenAll(outputTask, errorTask);
                return process.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        public async Task<(int ExitCode, string Output)> InstallWingetPackageAsync(
            string packageId,
            string version,
            Action<string>? outputReceived = null)
        {
            if (string.IsNullOrWhiteSpace(packageId))
                throw new ArgumentException("WinGet package ID is required.", nameof(packageId));

            var startInfo = new ProcessStartInfo
            {
                FileName = "winget.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            startInfo.ArgumentList.Add("install");
            startInfo.ArgumentList.Add("--id");
            startInfo.ArgumentList.Add(packageId.Trim());
            startInfo.ArgumentList.Add("--exact");

            if (!string.IsNullOrWhiteSpace(version))
            {
                startInfo.ArgumentList.Add("--version");
                startInfo.ArgumentList.Add(version.Trim());
            }

            startInfo.ArgumentList.Add("--silent");
            startInfo.ArgumentList.Add("--accept-package-agreements");
            startInfo.ArgumentList.Add("--accept-source-agreements");

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
                throw new InvalidOperationException("Windows could not start WinGet.");

            var outputLines = new List<string>();
            Task outputTask = ReadOutputAsync(process.StandardOutput, "", outputLines, outputReceived);
            Task errorTask = ReadOutputAsync(process.StandardError, "[Error] ", outputLines, outputReceived);
            Task exitTask = process.WaitForExitAsync();
            await Task.WhenAll(outputTask, errorTask, exitTask);

            return (process.ExitCode, string.Join(Environment.NewLine, outputLines));
        }

        public ToolApprovalResult VerifyToolInstallation(EdaTool tool)
        {
            RefreshProcessPath();
            return auditService.EvaluateToolApproval(tool);
        }

        public async Task<(bool Approved, string? InstalledPath, string Version, string DisplayName)>
            VerifyExtensionInstallationAsync(
                EdaExtension extension,
                int maxRetries = 3,
                int delayMs = 350)
        {
            RefreshProcessPath();
            var result = auditService.EvaluateExtensionApproval(extension);

            for (int attempt = 0; attempt < maxRetries && !result.Approved; attempt++)
            {
                await Task.Delay(delayMs);
                result = auditService.EvaluateExtensionApproval(extension);
            }

            return result;
        }

        private static async Task ReadOutputAsync(
            StreamReader reader,
            string prefix,
            List<string> outputLines,
            Action<string>? outputReceived)
        {
            while (true)
            {
                string? line = await reader.ReadLineAsync();
                if (line == null)
                    break;

                if (!string.IsNullOrWhiteSpace(line))
                {
                    string formattedLine = prefix + line;
                    lock (outputLines)
                        outputLines.Add(formattedLine);
                    outputReceived?.Invoke(formattedLine);
                }
            }
        }

        public static void RefreshProcessPath()
        {
            string machinePath = Environment.GetEnvironmentVariable(
                "Path", EnvironmentVariableTarget.Machine) ?? "";
            string userPath = Environment.GetEnvironmentVariable(
                "Path", EnvironmentVariableTarget.User) ?? "";

            string combinedPath = string.Join(";",
                (machinePath + ";" + userPath)
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase));

            Environment.SetEnvironmentVariable(
                "Path", combinedPath, EnvironmentVariableTarget.Process);
        }

        public static string ResolveVsCodeCliPath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates =
            {
                Path.Combine(localAppData, "Programs", "Microsoft VS Code", "bin", "code.cmd"),
                Path.Combine(programFiles, "Microsoft VS Code", "bin", "code.cmd"),
                "code.cmd",
                "code"
            };

            foreach (string candidate in candidates)
            {
                if (!candidate.Contains(Path.DirectorySeparatorChar) || File.Exists(candidate))
                    return candidate;
            }

            return "code";
        }

        public static EdaExtension BuildTerosExtensionTarget(EdaExtension source)
        {
            var approved = new List<string> { "teros-technology.teroshdl" };
            if (source.ApprovedExtensions != null)
            {
                foreach (string id in source.ApprovedExtensions)
                {
                    if (!string.IsNullOrWhiteSpace(id) &&
                        !approved.Contains(id, StringComparer.OrdinalIgnoreCase))
                        approved.Add(id);
                }
            }

            return new EdaExtension
            {
                Name = string.IsNullOrWhiteSpace(source.Name) ? "Approved VHDL Extensions" : source.Name,
                InstallationName = string.IsNullOrWhiteSpace(source.InstallationName) ? "TerosHDL" : source.InstallationName,
                Type = string.IsNullOrWhiteSpace(source.Type) ? "vscode-extension" : source.Type,
                Editor = string.IsNullOrWhiteSpace(source.Editor) ? "Visual Studio Code" : source.Editor,
                ExtensionId = "teros-technology.teroshdl",
                ApprovedExtensions = approved,
                CheckEnabled = true,
                Actions = source.Actions ?? new ComponentActions(),
                SmokeTest = source.SmokeTest
            };
        }

        public static string BuildManualInstructions(EdaTool tool)
        {
            var lines = new List<string> { $"Follow these steps to install {tool.Name}:" };
            List<string> instructions = tool.Remediation?.Instructions ?? new List<string>();

            if (instructions.Count == 0)
            {
                instructions = new List<string>
                {
                    $"Download and install {tool.Name} from its official source.",
                    "Ensure the executable is available on PATH or in a standard installation folder.",
                    "Confirm installation to continue to the smoke test."
                };
            }

            for (int i = 0; i < instructions.Count; i++)
                lines.Add($"{i + 1}.  {instructions[i]}");

            if (!string.IsNullOrWhiteSpace(tool.Remediation?.DownloadUrl))
                lines.Add("Official Website / Download URL:\n" + tool.Remediation.DownloadUrl +
                          "\n\nWould you like to open the download page in your browser now?");
            return string.Join(Environment.NewLine + Environment.NewLine, lines);
        }
    }
}