using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;

namespace EDAEnvironmentManager
{
    public partial class AuditWindow : Form
    {
        private FlowLayoutPanel resultsPanel = null!;
        private Button runAuditButton = null!;
        private Label statusLabel = null!;
        private Label overallStatusLabel = null!;

        private readonly List<ResultCardState> componentCards = new();
        private readonly AuditService auditService = new();
        private EdaManifest? manifest;

        public AuditWindow()
        {
            Text = "EDA Environment Audit - Results";
            Size = new Size(1100, 780);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(900, 600);
            BackColor = Color.FromArgb(245, 247, 250);

            BuildInterface();
            LoadManifest();
        }

        // ==================================================
        // INTERFACE
        // ==================================================

        private void BuildInterface()
        {
            Label title = new Label
            {
                Text = "Environment Audit",
                Font = new Font("Segoe UI", 24, FontStyle.Bold),
                ForeColor = Color.FromArgb(35, 45, 60),
                AutoSize = true,
                Location = new Point(35, 25)
            };

            Label description = new Label
            {
                Text = "Check installed EDA tools and their approved configurations.",
                Font = new Font("Segoe UI", 10.5f),
                ForeColor = Color.Gray,
                AutoSize = true,
                Location = new Point(38, 80)
            };

            runAuditButton = new Button
            {
                Text = "Run Audit",
                Size = new Size(140, 42),
                Location = new Point(35, 120),
                BackColor = Color.FromArgb(35, 110, 190),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };

            runAuditButton.FlatAppearance.BorderSize = 0;
            runAuditButton.Click += RunAuditButton_Click;

            statusLabel = new Label
            {
                Text = "Ready to run audit.",
                Font = new Font("Segoe UI", 10.5f),
                AutoSize = true,
                Location = new Point(195, 133),
                ForeColor = Color.DimGray
            };

            overallStatusLabel = new Label
            {
                Text = "Overall Environment: Not Audited",
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(35, 178),
                ForeColor = Color.DimGray
            };

            resultsPanel = new FlowLayoutPanel
            {
                Location = new Point(35, 220),
                Size = new Size(1015, 490),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent,
                Anchor = AnchorStyles.Top |
                         AnchorStyles.Bottom |
                         AnchorStyles.Left |
                         AnchorStyles.Right
            };

            Controls.Add(title);
            Controls.Add(description);
            Controls.Add(runAuditButton);
            Controls.Add(statusLabel);
            Controls.Add(overallStatusLabel);
            Controls.Add(resultsPanel);
        }

        // ==================================================
        // MANIFEST
        // ==================================================

        private void LoadManifest()
        {
            try
            {
                string manifestPath = Path.Combine(
                    AppContext.BaseDirectory,
                    "eda-tool-manifest.json"
                );

                if (!File.Exists(manifestPath))
                {
                    statusLabel.Text = "Manifest Not Found.";
                    manifest = null;
                    return;
                }

                string json = File.ReadAllText(manifestPath);

                manifest = JsonSerializer.Deserialize<EdaManifest>(
                    json,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    }
                );

                if (manifest == null)
                {
                    statusLabel.Text = "Could not read manifest.";
                    return;
                }

                manifest.Tools ??= new List<EdaTool>();
                manifest.Extensions ??= new List<EdaExtension>();

                statusLabel.Text = "Manifest Found. Ready to audit.";
            }
            catch (Exception ex)
            {
                manifest = null;
                statusLabel.Text = "Error loading manifest: " + ex.Message;
            }
        }

        // ==================================================
        // RUN AUDIT
        // ==================================================

        private void RunAuditButton_Click(object? sender, EventArgs e)
        {
            if (manifest == null)
            {
                LoadManifest();

                if (manifest == null)
                    return;
            }

            resultsPanel.Controls.Clear();
            componentCards.Clear();

            int totalComponents = 0;

            foreach (EdaTool tool in manifest.Tools)
            {
                AddToolResult(tool);
                totalComponents++;
            }

            foreach (EdaExtension extension in manifest.Extensions)
            {
                AddExtensionResult(extension);
                totalComponents++;
            }

            UpdateOverallEnvironmentStatus();

            statusLabel.Text =
                $"Audit completed. {totalComponents} components checked.";
        }

        private void UpdateOverallEnvironmentStatus()
        {
            if (componentCards.Count == 0)
            {
                overallStatusLabel.Text = "Overall Environment: Not Audited";
                overallStatusLabel.ForeColor = Color.DimGray;
                return;
            }

            bool allApproved = componentCards.All(c => c.IsApproved);

            if (allApproved)
            {
                overallStatusLabel.Text = "Overall Environment: Approved";
                overallStatusLabel.ForeColor = Color.ForestGreen;
            }
            else
            {
                overallStatusLabel.Text = "Overall Environment: Not Approved";
                overallStatusLabel.ForeColor = Color.Firebrick;
            }
        }

        // ==================================================
        // TOOL & EXTENSION EVALUATION
        // ==================================================

        private bool AddToolResult(EdaTool tool)
        {
            ToolApprovalResult result = auditService.EvaluateToolApproval(tool);

            string displayedVersion =
                result.Version == "Unknown"
                    ? "Not Available"
                    : result.Version;

            CreateResultCard(
                tool.Name,
                result.InstallationStatus,
                result.Approved ? "Approved" : "Not Approved",
                displayedVersion,
                result.InstalledPath,
                result.Reason,
                isApproved: result.Approved
            );

            return result.Approved;
        }

        private bool AddExtensionResult(EdaExtension extension)
        {
            if (!extension.CheckEnabled)
            {
                CreateResultCard(
                    extension.Name,
                    "Not Checked",
                    "Not Checked",
                    "Not Available",
                    null,
                    "Extension check is disabled in the manifest.",
                    isApproved: true
                );

                return true;
            }

            var eval = auditService.EvaluateExtensionApproval(extension);

            CreateResultCard(
                eval.DisplayName,
                eval.Approved ? "Detected" : "Not Detected",
                eval.Approved ? "Approved" : "Not Approved",
                eval.Version,
                eval.InstalledPath,
                eval.Approved
                    ? "Active extension entry found in extensions.json and folder exists."
                    : "No active approved extension entry with an existing folder was found.",
                isApproved: eval.Approved
            );

            return eval.Approved;
        }

        // ==================================================
        // RESULT CARDS
        // ==================================================

        private void CreateResultCard(
            string name,
            string installationStatus,
            string approvalStatus,
            string version,
            string? path,
            string reason = "",
            bool isApproved = false)
        {
            Panel card = new Panel
            {
                Size = new Size(970, 195),
                BackColor = Color.White,
                Margin = new Padding(0, 0, 0, 16),
                BorderStyle = BorderStyle.FixedSingle
            };

            Label nameLabel = new Label
            {
                Text = name,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                Location = new Point(20, 14),
                AutoSize = true
            };

            Label installationLabel = new Label
            {
                Text = "Installation Status: " + installationStatus,
                Font = new Font("Segoe UI", 9.5f),
                Location = new Point(20, 44),
                AutoSize = true,
                ForeColor = GetStatusColor(installationStatus)
            };

            Label approvalLabel = new Label
            {
                Text = "Approval Status: " + approvalStatus,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(20, 68),
                AutoSize = true,
                ForeColor = GetStatusColor(approvalStatus)
            };

            Label versionLabel = new Label
            {
                Text = "Version: " + version,
                Font = new Font("Segoe UI", 9.5f),
                Location = new Point(20, 92),
                AutoSize = true,
                ForeColor = isApproved
                    ? Color.ForestGreen
                    : approvalStatus == "Not Approved"
                        ? Color.Firebrick
                        : Color.DimGray
            };

            bool showReason =
                !isApproved &&
                !string.IsNullOrWhiteSpace(reason);

            Label reasonLabel = new Label
            {
                Text = showReason ? "Reason: " + reason : "",
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(20, 118),
                AutoSize = true,
                MaximumSize = new Size(720, 0),
                ForeColor = Color.Firebrick,
                Visible = showReason
            };

            Label pathLabel = new Label
            {
                Text = "Location: " + (path ?? "Not Available"),
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(20, showReason ? 158 : 118),
                AutoSize = true,
                MaximumSize = new Size(720, 0),
                ForeColor = Color.Gray
            };

            // Placeholder UI buttons only — no smoke test or remediation behavior attached
            Button actionButton = new Button
            {
                Text = isApproved ? "Smoke Test" : "Remediate",
                Location = new Point(770, 52),
                Size = new Size(165, 42),
                BackColor = isApproved
                    ? Color.FromArgb(35, 140, 90)
                    : Color.FromArgb(35, 110, 190),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };

            actionButton.FlatAppearance.BorderSize = 0;

            componentCards.Add(new ResultCardState
            {
                IsApproved = isApproved
            });

            card.Controls.Add(nameLabel);
            card.Controls.Add(installationLabel);
            card.Controls.Add(approvalLabel);
            card.Controls.Add(versionLabel);
            card.Controls.Add(reasonLabel);
            card.Controls.Add(pathLabel);
            card.Controls.Add(actionButton);

            resultsPanel.Controls.Add(card);
        }

        private Color GetStatusColor(string status)
        {
            if (status == "Approved" || status == "Detected")
                return Color.ForestGreen;

            if (status == "Not Approved" || status == "Not Detected")
                return Color.Firebrick;

            return Color.DimGray;
        }
    }

    // ==================================================
    // RESULT CARD STATE
    // ==================================================

    internal sealed class ResultCardState
    {
        public bool IsApproved { get; set; }
    }

    // ==================================================
    // TOOL APPROVAL RESULT
    // ==================================================

    public class ToolApprovalResult
    {
        public string? InstalledPath { get; set; }
        public string Version { get; set; } = "Not Available";
        public bool Approved { get; set; }
        public string InstallationStatus { get; set; } = "Not Installed";
        public string Reason { get; set; } = "";
    }

    // ==================================================
    // MANIFEST CLASSES
    // ==================================================

    public class EdaManifest
    {
        public string ManifestVersion { get; set; } = "";
        public List<EdaTool> Tools { get; set; } = new();
        public List<EdaExtension> Extensions { get; set; } = new();
    }

    public class EdaTool
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public string Executable { get; set; } = "";
        public string WhereCommand { get; set; } = "";
        public string MinimumApprovedVersion { get; set; } = "";
        public string MaximumApprovedVersion { get; set; } = "";
        public string VersionArguments { get; set; } = "";
        public string FolderPattern { get; set; } = "";
        public string RelativeExecutablePath { get; set; } = "";

        public List<string> SearchRoots { get; set; } = new();
        public List<string> CommonPaths { get; set; } = new();
        public List<string> ExpectedPaths { get; set; } = new();
    }

    public class EdaExtension
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
        public string Editor { get; set; } = "";
        public List<string> ApprovedExtensions { get; set; } = new();
        public string ExtensionId { get; set; } = "";
        public bool CheckEnabled { get; set; }
    }
}