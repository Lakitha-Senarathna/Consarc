# TruckMate QA Findings

Audit date: 2026-07-06  
Scope: `TruckMate.Domain`, `TruckMate.Application`, `TruckMate.Infrastructure`, and `TruckMate.Presentation.Wpf`

## Critical Bugs

No Critical issue was confirmed in the inspected active paths. Normal first-weight and second-weight persistence failures are contained and do not intentionally terminate the application.

## High Priority Bugs

### H1. Job No is lost when transactions are mapped for UI, reports, reprint, and PDF

- File: `src/TruckMate.Application/Mappings/ApplicationMapper.cs`
- Method: `ToDto(WeighTransaction entity)`
- Problem: `WeighTransaction.JobNo` is not copied to `WeighTransactionDto.JobNo`. The manually constructed pending-transaction and display DTOs also omit the field.
- User impact: A valid Job No saved during first weight appears blank during second weight, transaction searches, reports, reprint displays, and generated PDFs.
- Root cause: Job No was added to the entity/DTO/schema later, but all mapping paths were not updated.
- Fix plan: Map `JobNo` in the common mapper and copy it in manually constructed DTOs. Add regression tests for null and non-null Job No.

### H2. Automatic first/final ticket PDFs print Supplier, Material, and Transporter IDs instead of names

- File: `src/TruckMate.Infrastructure/Pdf/QuestPdfGenerator.cs`
- Method: `ComposeFirstTicketLeftBlock`, `ComposeFirstTicketRightBlock`, `ComposeFinalTicketLeftBlock`, `ComposeFinalTicketRightBlock`
- Problem: Ticket PDFs render `SupplierId`, `MaterialId`, and `TransporterId`. The background PDF worker supplies an un-enriched transaction DTO.
- User impact: Client-facing PDF tickets contain database numbers instead of business names. The PDF direction header also displays `GR`/`GD` rather than `IN`/`OUT`.
- Root cause: Lookup names are loaded for physical printing but not for the asynchronous PDF pipeline.
- Fix plan: Enrich the PDF transaction DTO with lookup names in `PdfGenerationJobWorker` and render display names plus formatted direction in QuestPDF.

### H3. Failed or overlapping Admin master-data commands can leave the scoped DbContext unusable

- File: `src/TruckMate.Presentation.Wpf/ViewModels/Admin/AdminSupplierViewModel.cs`
- Method: `CreateAsync`, `UpdateAsync`
- File: `src/TruckMate.Presentation.Wpf/ViewModels/Admin/AdminMaterialViewModel.cs`
- Method: `CreateAsync`, `UpdateAsync`
- File: `src/TruckMate.Presentation.Wpf/ViewModels/Admin/AdminTransporterViewModel.cs`
- Method: `CreateAsync`, `UpdateAsync`
- Problem: Create, update, and refresh commands have no shared `IsBusy` guard. They use the same scoped repositories/DbContext and can run concurrently. After a `DbUpdateException`, failed Added/Modified entries are not detached.
- User impact: Fast clicks can produce EF Core "second operation started" failures. After a duplicate insert/update, later valid operations can continue resubmitting the failed tracked entity until the window scope is destroyed.
- Root cause: `AsyncRelayCommand` prevents re-entry only for the same command instance; it does not serialize separate commands sharing one DbContext.
- Fix plan: Add one shared busy state across commands, use `try/finally`, clear failed tracking, and pre-check normalized duplicate names where repository support exists.

### H4. Super Admin Supplier/Material services return raw database errors and retain failed tracking

- File: `src/TruckMate.Application/Features/MasterData/Services/SupplierManagementService.cs`
- Method: `CreateAsync`, `UpdateAsync`
- File: `src/TruckMate.Application/Features/MasterData/Services/MaterialManagementService.cs`
- Method: `CreateAsync`, `UpdateAsync`
- Problem: Exceptions are converted directly to `Result.Failure(ex.Message)` without logging or `ClearChanges()`.
- User impact: SQL implementation details can be shown to users, full diagnostic context is lost, and the same scoped service can remain poisoned after duplicate or connection errors.
- Root cause: The service catch blocks treat all exceptions as user-facing validation failures.
- Fix plan: Validate normalized duplicates, return friendly errors, clear EF tracking after persistence failures, and log the original exception with lookup context.

### H5. Zero first/second weight can be persisted when configured minimum weight is zero

- File: `src/TruckMate.Application/Features/Transactions/Services/TransactionApplicationService.cs`
- Method: `ResolveValidatedWeightAsync`
- Problem: Manual/indicator validation rejects negative values but not zero. The later range check permits zero when `MinAllowedWeight` is configured as `0`.
- User impact: A transient zero reading or manual zero can create/complete an invalid weighbridge transaction.
- Root cause: Validation relies on configurable minimum weight for the zero case instead of enforcing the invariant that a saved weight must be positive.
- Fix plan: Reject `finalWeight <= 0` before configured range checks and add tests.

### H6. Pending-row double-click starts an unobserved asynchronous operation

- File: `src/TruckMate.Presentation.Wpf/Views/Operator/Pages/OperationPage.xaml.cs`
- Method: `PendingTransactionsDataGrid_MouseDoubleClick`
- Problem: `_ = _viewModel.OpenSecondWeightFromPendingAsync(...)` discards the task. Exceptions from database lookup, window creation, or refresh bypass the command exception boundary.
- User impact: The operator receives no immediate error; the exception may surface later through `TaskScheduler.UnobservedTaskException`.
- Root cause: A synchronous UI handler fire-and-forgets an operational task.
- Fix plan: Make the UI event handler `async void` (valid for WPF events), await the operation, and contain/log failures in the ViewModel.

### H7. Crash-interrupted background jobs can remain permanently stuck

- File: `src/TruckMate.Infrastructure/Persistence/Repositories/TicketPrintJobRepository.cs`
- Method: `GetNextPendingAsync`
- File: `src/TruckMate.Infrastructure/Persistence/Repositories/PdfGenerationJobRepository.cs`
- Method: `GetNextPendingAsync`
- File: `src/TruckMate.Infrastructure/Mobile/MobileSyncBackgroundService.cs`
- Method: `ProcessPendingAsync`
- Problem: Workers select only `Pending` output jobs and `Pending`/`Failed` mobile rows. If the process exits after marking `InProgress`/`Processing`, those rows are never selected again.
- User impact: Printing, PDF generation, or mobile synchronization can stop permanently for an individual transaction after an app crash, power loss, or final status-save failure.
- Root cause: No stale-lock recovery predicate exists.
- Fix plan: Reclaim work whose lock/last-attempt timestamp is older than a conservative timeout.

### H8. EF design-time factory targets an unrelated hard-coded database

- File: `src/TruckMate.Infrastructure/Persistence/TruckMateDbContextFactory.cs`
- Method: `CreateDbContext`
- Problem: The factory hard-codes `Server=MSI\SQLEXPRESS;Database=RIOCOCODb`, while runtime configuration uses `TruckMate_DIMO`.
- User impact: `dotnet ef database update` or migration tooling can target the wrong database.
- Root cause: A development connection string was left in the design-time factory.
- Fix plan: Resolve an explicit environment override or the Presentation `appsettings.json`; fail clearly when neither is available.

## Medium Priority Bugs

### M1. UTC contract is internally inconsistent

- File: `src/TruckMate.Infrastructure/System/DateTimeProvider.cs`
- Method: `UtcNow`
- Problem: `UtcNow` returns `DateTime.Now`. Multiple `*Utc` columns are populated with local time, while other services use real `DateTime.UtcNow`.
- User impact: Dashboard age calculations, retry timestamps, audit filters, and future timezone changes can be offset by 5:30 hours.
- Root cause: Local-time business requirements were implemented by changing the UTC provider instead of converting only at display boundaries.
- Fix plan: Do not change in this pass because existing data semantics require a migration/data-conversion decision. Define one timestamp policy and migrate deliberately.

### M2. Permissions exist in the schema but are not enforced by use cases

- File: `src/TruckMate.Infrastructure/Persistence/Configurations/RolePermissionConfiguration.cs`
- Method: `Configure`
- File: `src/TruckMate.Application/Features/Transactions/Services/TransactionApplicationService.cs`
- Method: reprint/cancel methods
- Problem: `Permission` and `RolePermission` are stored but no application authorization service checks them. Access is primarily controlled by role-window routing.
- User impact: If a restricted ViewModel/service is reached programmatically, permission rows do not prevent the operation. Operator reprint is always exposed.
- Root cause: Permission persistence was added without an enforcement layer.
- Fix plan: Requires a confirmed permission matrix before changing behavior. Keep role routing unchanged in this pass.

### M3. Physical print timeout cannot stop the STA spooler thread

- File: `src/TruckMate.Presentation.Wpf/Services/Printing/WpfPrintService.cs`
- Method: `RunStaAsync`
- Problem: On timeout, the caller fails while the background STA thread may continue in synchronous `writer.Write`.
- User impact: Automatic retry can produce a duplicate physical ticket if the original spool operation eventually succeeds.
- Root cause: WPF `XpsDocumentWriter.Write` has no cancellation token.
- Fix plan: Define printer-specific timeout/retry policy; likely mark uncertain timeout outcomes for manual review instead of automatic retry.

### M4. PDF log is saved before the final file move

- File: `src/TruckMate.Infrastructure/Jobs/PdfGenerationJobWorker.cs`
- Method: `ProcessAsync`
- Problem: `PdfLog` is committed before the temporary file is moved to the final path.
- User impact: A failed move can leave a database PDF record pointing at a missing file until a retry succeeds.
- Root cause: Database and filesystem operations cannot share one atomic transaction and are ordered database-first.
- Fix plan: Move first, then save the log/job state, with compensating deletion if database save fails.

### M5. Output-job enqueue is check-then-insert without an active-job unique constraint

- File: `src/TruckMate.Application/Features/Transactions/Services/TransactionOutputJobService.cs`
- Method: `EnqueueTicketPrintAsync`, `EnqueuePdfGenerationAsync`
- Problem: Two clients can both see no active job and insert duplicates.
- User impact: Duplicate print/PDF jobs are possible across multiple workstations.
- Root cause: Idempotency is application-only; current indexes are not unique.
- Fix plan: Requires a carefully filtered unique-index migration or a database locking strategy. Not changed in this pass.

### M6. Several load/search paths rely on global command logging and do not show a local error

- File: `src/TruckMate.Presentation.Wpf/Common/ViewLifecycle.cs`
- Method: `RunOnLoaded`
- File: `src/TruckMate.Presentation.Wpf/ViewModels/Operator/OperationPageViewModel.cs`
- Method: `LoadCoreAsync`, `LoadPendingAsync`
- Problem: Initialization exceptions are traced when no `onException` callback is supplied; some commands rely on `AsyncRelayCommand` logging only.
- User impact: A page can appear empty after a database error without explaining the failure.
- Root cause: Exception containment is global, but user notification is not consistently local.
- Fix plan: Add focused messages to operational pages as they are touched; avoid a broad UI rewrite.

### M7. Installer shortcut icon is absent from the publish output

- File: `src/TruckMate.Presentation.Wpf/TruckMate.Presentation.Wpf.csproj`
- Method: publish item configuration
- File: `src/Installer/TruckMateSetup.iss`
- Method: `[Icons]`
- Problem: The application icon is embedded as a WPF resource and explicitly not copied to output, but the installer references `{app}\Assets\Truck_Mate_Logo.ico` for shortcut and uninstall icons.
- User impact: The installed application can run, but Start Menu, desktop, and uninstall entries may have a missing or generic icon.
- Root cause: The runtime resource strategy and installer file-path assumption do not match.
- Fix plan: In a packaging-only change, either copy the icon into the published `Assets` directory or have Inno Setup source the icon directly. No database or application-flow change is needed.

## Low Priority / Code Quality Issues

### L1. Dead duplicate Super Admin login branch

- File: `src/TruckMate.Presentation.Wpf/ViewModels/LoginViewModel.cs`
- Method: `LoginAsync`
- Problem: Two consecutive `if (IsDevMode)` blocks exist; the second is unreachable.
- User impact: None currently, but credential behavior is harder to audit.
- Root cause: Legacy authentication implementation was commented/replaced incompletely.
- Fix plan: Remove only after confirming the intended Super Admin authentication source.

### L2. Report filter normalization result is unused

- File: `src/TruckMate.Application/Features/Reports/Services/ReportsService.cs`
- Method: `GetTransactionReportAsync`
- Problem: `normalizedFilter` is created but `filter` is passed to the repository.
- User impact: No current functional failure because the repository independently normalizes Job No.
- Root cause: Partial refactor.
- Fix plan: Pass the normalized filter or remove the duplicate normalization.

### L3. Logout does not clear `CurrentSessionService`

- File: `src/TruckMate.Presentation.Wpf/ViewModels/Operator/OperatorViewModel.cs`
- Method: `Logout`
- File: Admin/Super Admin window ViewModels
- Problem: `IUserContext` is cleared but the presentation session singleton retains the prior user until the next successful login.
- User impact: Stale display/session metadata can remain in memory on the login screen.
- Root cause: Two session stores are maintained independently.
- Fix plan: Clear both stores during logout.

### L4. Large commented legacy implementations remain in active source files

- File: Several ViewModels, print builders, workers, and services
- Method: N/A
- Problem: Thousands of lines of obsolete commented code make active-path review and maintenance harder.
- User impact: Indirect maintainability risk only.
- Root cause: Old implementations were retained inline.
- Fix plan: Remove in a dedicated cleanup change, not this bug-fix pass.

### L5. Domain test coverage is absent and Infrastructure coverage was initially absent

- File: `tests/TruckMate.Domain.Tests`, `tests/TruckMate.Infrastructure.Tests`
- Method: N/A
- Problem: The Domain project has no discoverable tests, and Infrastructure had no tests before this QA pass.
- User impact: Persistence, file, job-recovery, and domain invariants have limited automated regression protection.
- Root cause: Test projects were scaffolded without active tests.
- Fix plan: Add focused tests for changed high-risk behavior where practical.

## Confirmed No-Issue Areas

- First-weight supplier/material creation and transaction insertion are now inside one EF transaction, with case-insensitive lookup, duplicate-race retry, rollback, tracking cleanup, command locking, contextual logging, and friendly failure handling.
- Second weight resolves the selected transaction, verifies vehicle identity and pending status, uses row-version concurrency handling, and computes `Abs(SecondWeight - FirstWeight)` in the Domain.
- First and second remarks are stored as separate records; the append flow does not overwrite the initial remark.
- Print/PDF work is queued only after the core first/second-weight database save succeeds, so output failures do not roll back a completed weigh transaction.
- Transaction-number allocation uses a serializable transaction, SQL `UPDLOCK/HOLDLOCK`, a yearly unique counter, and a unique transaction-number index.
- `JobNo` is nullable in the EF model/database configuration, and repository filtering checks for null safely.
- Supplier and Material names are required and unique-indexed; Transporter uses a normalized unique name.
- Master-data records are deactivated rather than deleted in the inspected UI paths, preserving transaction foreign-key history.
- File storage creates missing directories and propagates I/O errors to logged/caught workflow boundaries.
- Runtime directories use writable `C:\ProgramData\TruckMate` locations, installer scripts create those directories, WPF runtime assets are embedded resources, `appsettings.json` is copied, and QuestPDF license initialization is present. The separate installer-icon packaging mismatch is recorded as M7.
- Login routes supported database roles to separate windows and clears the authoritative `IUserContext` during logout.
- Explicit `Application.Shutdown()` calls are limited to duplicate-instance and startup-failure paths; normal save flows do not close the application.

## Remediation Status

The findings above were recorded before implementation. This pass then fixed only the confirmed High Priority items:

| Finding | Status | Verification |
| --- | --- | --- |
| H1 | Fixed | Mapper and transaction-service tests cover populated and null Job No. |
| H2 | Fixed | Real QuestPDF generation, text extraction, and rendered-page inspection show lookup names and `IN`/`OUT`. |
| H3 | Fixed | Admin master-data commands share one busy guard, clear failed tracking, and log failures. |
| H4 | Fixed | Supplier/Material services normalize duplicates, return friendly failures, clear tracking, and log full exceptions. |
| H5 | Fixed | Automated tests reject zero manual and zero indicator weights before persistence. |
| H6 | Fixed | The WPF double-click event awaits a contained/logged operation guarded against overlap. |
| H7 | Fixed | Print, PDF, and mobile workers reclaim stale interrupted work after a conservative timeout. |
| H8 | Fixed | The design-time factory uses an environment override or configured appsettings connection and fails clearly otherwise. |

No schema or migration change was made. Medium and Low findings remain deliberately deferred.

## Verification Results

- `dotnet build TruckMate.sln --no-restore`: passed with 0 warnings and 0 errors.
- `dotnet test TruckMate.sln --no-build --no-restore`: 15 Application tests and 2 Infrastructure tests passed; the Domain test assembly currently contains no discoverable tests.
- Real first-weight QuestPDF generation: passed. Extracted text and rendered-page inspection confirmed Supplier, Material, and Transporter names, `IN` direction, and no lookup IDs in the visible ticket fields.
- Release `win-x64` framework-dependent publish: passed. The executable and `appsettings.json` were present.
- Installer compilation: not run because Inno Setup (`iscc`) is not installed in this environment.
- Live MSSQL, serial indicator, physical printer, and interactive WPF role/permission scenarios remain a manual on-site verification requirement.
