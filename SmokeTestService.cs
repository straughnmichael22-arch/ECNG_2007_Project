using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace EDAEnvironmentManager
{
    /// <summary>
    /// Executes the non-UI portions of the tool smoke tests and can query AuditService
    /// on demand to verify tool or extension installation/approval state.
    /// </summary>
    internal sealed class SmokeTestService
    {
        private readonly AuditService auditService;

        public SmokeTestService()
            : this(null)
        {
        }

        public SmokeTestService(AuditService? auditService)
        {
            this.auditService = auditService ?? new AuditService();
        }

        public (bool Approved, string? ResolvedPath, string Message) EnsureToolApproved(
            EdaTool tool,
            string? fallbackExecutablePath = null)
        {
            ToolApprovalResult approval = auditService.EvaluateToolApproval(tool);

            if (approval.Approved &&
                !string.IsNullOrWhiteSpace(approval.InstalledPath) &&
                File.Exists(approval.InstalledPath))
            {
                return (true, approval.InstalledPath, "Approved via AuditService.");
            }

            if (!string.IsNullOrWhiteSpace(fallbackExecutablePath) &&
                File.Exists(fallbackExecutablePath))
            {
                return (true, fallbackExecutablePath, "Using resolved executable path.");
            }

            string reason = string.IsNullOrWhiteSpace(approval.Reason)
                ? $"{tool.Name} is not approved or its executable could not be found."
                : approval.Reason;

            return (false, null, reason);
        }

        public (bool Approved, string? ResolvedFolder, string Message) EnsureExtensionApproved(
            EdaExtension extension,
            string? fallbackExtensionFolder = null)
        {
            var approval = auditService.EvaluateExtensionApproval(extension);

            if (approval.Approved &&
                !string.IsNullOrWhiteSpace(approval.InstalledPath) &&
                Directory.Exists(approval.InstalledPath))
            {
                return (true, approval.InstalledPath, "Extension approved via AuditService.");
            }

            if (!string.IsNullOrWhiteSpace(fallbackExtensionFolder) &&
                Directory.Exists(fallbackExtensionFolder))
            {
                return (true, fallbackExtensionFolder, "Using resolved extension folder.");
            }

            return (
                false,
                null,
                $"Approved extension for '{extension.Name}' was not found."
            );
        }

        public (bool Success, string Details) ExecuteVivadoSmokeTest(
            SmokeTestSettings settings,
            string executablePath)
        {
            string testDirectory = Path.Combine(
                AppContext.BaseDirectory,
                "SmokeTests",
                "Vivado",
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")
            );

            Directory.CreateDirectory(testDirectory);

            string testFileName = Path.GetFileName(settings.TestFile);
            string testFilePath = Path.Combine(testDirectory, testFileName);
            string runnerPath = Path.Combine(testDirectory, "run_vivado_smoke_test.cmd");
            string logPath = Path.Combine(testDirectory, "vivado_output.log");

            string tclSource =
                "puts \"" + settings.ExpectedOutput + "\"\n" +
                "exit 0\n";

            File.WriteAllText(testFilePath, tclSource, new UTF8Encoding(false));

            string runnerSource =
                "@echo off\r\n" +
                "call \"" + executablePath + "\" " +
                "-mode batch " +
                "-source \"" + testFilePath + "\" " +
                "-nolog -nojournal\r\n" +
                "exit /b %errorlevel%\r\n";

            File.WriteAllText(runnerPath, runnerSource, new UTF8Encoding(false));

            var result = RunVivadoBatchCommand(runnerPath, testDirectory);
            File.WriteAllText(logPath, result.Output, new UTF8Encoding(false));

            if (result.TimedOut)
            {
                return (
                    false,
                    "Vivado smoke test timed out after 120 seconds.\n\n" +
                    "Vivado may have encountered a startup, installation, or configuration issue.\n\n" +
                    "Output:\n" + result.Output +
                    "\n\nTest files and log retained at:\n" + testDirectory
                );
            }

            if (result.ExitCode != 0)
            {
                return (
                    false,
                    "Vivado exited with an error.\n\n" +
                    "Exit code: " + result.ExitCode +
                    "\n\nOutput:\n" + result.Output +
                    "\n\nTest files and log retained at:\n" + testDirectory
                );
            }

            if (result.Output.IndexOf(
                settings.ExpectedOutput,
                StringComparison.OrdinalIgnoreCase) < 0)
            {
                return (
                    false,
                    "Vivado exited, but the expected test message was not found.\n\n" +
                    "Expected:\n" + settings.ExpectedOutput +
                    "\n\nActual output:\n" + result.Output +
                    "\n\nTest files and log retained at:\n" + testDirectory
                );
            }

            return (
                true,
                "Vivado smoke test passed!\n\n" +
                "Vivado batch startup: Passed\n" +
                "Tcl script execution: Passed\n" +
                "Exit code: " + result.ExitCode + "\n" +
                "Expected output found: " + settings.ExpectedOutput +
                "\n\nTest files and log retained at:\n" + testDirectory
            );
        }

        private (int ExitCode, string Output, bool TimedOut) RunVivadoBatchCommand(
            string runnerPath,
            string workingDirectory)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/d /c \"\"" + runnerPath + "\"\"",
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using Process? process = Process.Start(startInfo);

            if (process == null)
            {
                throw new InvalidOperationException(
                    "Windows could not start the Vivado smoke test."
                );
            }

            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(120000))
            {
                process.Kill(true);
                process.WaitForExit();

                string timedOutOutput = outputTask.GetAwaiter().GetResult();
                string timedOutError = errorTask.GetAwaiter().GetResult();

                return (
                    -1,
                    timedOutOutput + Environment.NewLine + timedOutError,
                    true
                );
            }

            string output = outputTask.GetAwaiter().GetResult();
            string error = errorTask.GetAwaiter().GetResult();

            return (
                process.ExitCode,
                output + Environment.NewLine + error,
                false
            );
        }

        public (bool Success, string Details) ExecuteGhdlPipeline(
            SmokeTestSettings settings,
            string executablePath)
        {
            string testDirectory = Path.Combine(
                AppContext.BaseDirectory,
                "SmokeTests",
                "GHDL",
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")
            );

            Directory.CreateDirectory(testDirectory);

            string testFileName = Path.GetFileName(settings.TestFile);
            string testFilePath = Path.Combine(testDirectory, testFileName);

            File.WriteAllText(testFilePath, settings.Source, new UTF8Encoding(false));

            string standard = settings.Standard;

            var analyze = RunGhdlCommand(
                executablePath,
                testDirectory,
                "-a",
                "--std=" + standard,
                testFileName
            );

            if (analyze.ExitCode != 0)
            {
                return (
                    false,
                    "GHDL analysis failed.\n\n" +
                    analyze.Output +
                    "\n\nTest files retained at:\n" +
                    testDirectory
                );
            }

            var elaborate = RunGhdlCommand(
                executablePath,
                testDirectory,
                "-e",
                "--std=" + standard,
                settings.Entity
            );

            if (elaborate.ExitCode != 0)
            {
                return (
                    false,
                    "GHDL elaboration failed.\n\n" +
                    elaborate.Output +
                    "\n\nTest files retained at:\n" +
                    testDirectory
                );
            }

            var simulation = RunGhdlCommand(
                executablePath,
                testDirectory,
                "-r",
                "--std=" + standard,
                settings.Entity
            );

            if (simulation.ExitCode != 0)
            {
                return (
                    false,
                    "GHDL simulation failed.\n\n" +
                    simulation.Output +
                    "\n\nTest files retained at:\n" +
                    testDirectory
                );
            }

            if (simulation.Output.IndexOf(
                settings.ExpectedOutput,
                StringComparison.OrdinalIgnoreCase) < 0)
            {
                return (
                    false,
                    "GHDL completed, but the expected simulation message was not found.\n\n" +
                    "Expected:\n" + settings.ExpectedOutput +
                    "\n\nActual output:\n" + simulation.Output +
                    "\n\nTest files retained at:\n" + testDirectory
                );
            }

            return (
                true,
                "GHDL smoke test passed!\n\n" +
                "Analysis: Passed\n" +
                "Elaboration: Passed\n" +
                "Simulation: Passed\n\n" +
                "Expected output found:\n" +
                settings.ExpectedOutput +
                "\n\nTest files retained at:\n" + testDirectory
            );
        }

        private (int ExitCode, string Output) RunGhdlCommand(
            string executablePath,
            string workingDirectory,
            params string[] arguments)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using Process? process = Process.Start(startInfo);

            if (process == null)
                throw new InvalidOperationException("Could not start GHDL.");

            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();

            process.WaitForExit();

            string output = outputTask.GetAwaiter().GetResult();
            string error = errorTask.GetAwaiter().GetResult();

            return (
                process.ExitCode,
                output + Environment.NewLine + error
            );
        }

        public string CreateSurferTestVcd(
            List<string> signalNames)
        {
            StringBuilder vcd = new StringBuilder();

            vcd.AppendLine("$date");
            vcd.AppendLine("    Generated by Windows EDA Environment Audit");
            vcd.AppendLine("$end");
            vcd.AppendLine("$version");
            vcd.AppendLine("    Surfer smoke test");
            vcd.AppendLine("$end");
            vcd.AppendLine("$timescale 1ns $end");
            vcd.AppendLine("$scope module smoke_test $end");

            for (int i = 0; i < signalNames.Count; i++)
            {
                string identifier = "sig" + i;
                vcd.AppendLine(
                    "$var wire 1 " + identifier + " " +
                    signalNames[i] + " $end"
                );
            }

            vcd.AppendLine("$upscope $end");
            vcd.AppendLine("$enddefinitions $end");
            vcd.AppendLine();

            vcd.AppendLine("#0");

            for (int i = 0; i < signalNames.Count; i++)
            {
                string identifier = "sig" + i;
                vcd.AppendLine("0" + identifier);
            }

            for (int step = 1; step <= 4; step++)
            {
                vcd.AppendLine("#" + (step * 5));

                for (int i = 0; i < signalNames.Count; i++)
                {
                    string identifier = "sig" + i;
                    int value = (step + i) % 2;
                    vcd.AppendLine(value + identifier);
                }
            }

            return vcd.ToString();
        }
    }
}