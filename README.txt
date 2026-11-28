EDA Environment Manager - Updated Integration (No Dummy Audit)

RUN
1. Extract the complete EDAEnvironmentManager_Refactor folder.
2. Open Command Prompt in that folder.
3. Run: dotnet run

APPLICATION WORKFLOW
- The original StartupWindow(3).cs is retained byte-for-byte. The user selects Run Audit.
- AuditWindow is the shared interface for the audit and remediation workflow.
- P3A functionality is implemented by AuditService.cs. It audits tools and
  extensions and supplies the results displayed by AuditWindow.cs.
- P3B functionality is implemented by RemediationService.cs and
  SmokeTestService.cs. The user starts these actions from the relevant
  result cards in AuditWindow.cs.
- After remediation, AuditWindow invokes the audit service again to verify
  the actual environment and refresh the displayed result.
- The normal application does not ask the user to choose P3A, P3B, or
  Integrated modes. P3A and P3B are separate source components in one
  continuous Windows Forms application.

PROJECT FILES
- AuditService.cs: P3A tool and extension detection and approval evaluation.
- SmokeTestService.cs: P3B smoke-test execution operations.
- RemediationService.cs: P3B installation and manual-remediation operations.
- AuditWindow.cs: shared interface and workflow coordination.
- StartupWindow.cs: original application startup interface.
- Program.cs: application entry point.
- eda-tool-manifest.json: unchanged manifest.

Program(3).cs and eda-tool-manifest(3).json are also retained byte-for-byte.
The manifest is copied to the build output directory by the project file.
