# TruckMate Windows Deployment

## Publish

From the `src` folder:

```powershell
dotnet publish .\TruckMate.Presentation.Wpf\TruckMate.Presentation.Wpf.csproj -c Release -r win-x64 --self-contained true -o .\publish\win-x64
```

The publish output is the installer input used by `Installer\TruckMateSetup.iss`.

## Build Installer

1. Install Inno Setup on the build machine.
2. Publish the app with the command above.
3. Open `Installer\TruckMateSetup.iss` in Inno Setup Compiler.
4. Build the script, or run:

```powershell
iscc .\Installer\TruckMateSetup.iss
```

The installer writes the app to `Program Files\TruckMate`, creates Start Menu and desktop shortcuts, and creates writable runtime folders under `C:\ProgramData\TruckMate`.

The installed app uses SQL Server LocalDB by default and stores the attached MDF at:

```text
C:\ProgramData\TruckMate\Database\TruckMate_DIMO.mdf
```

SQL Server Express LocalDB must be installed on the client machine before TruckMate is launched. The installer shows a warning if `sqllocaldb.exe` is not detected, but it does not bundle or install SQL Server.

During updates, installer scripts exclude `appsettings.json` from the bulk copy and copy it only when it does not already exist. This prevents overwriting a client-specific database configuration during an update.

## Existing SQLEXPRESS Data Migration

Do not delete or replace an existing `localhost\SQLEXPRESS` database until the client data has been verified in LocalDB.

Option A: back up the existing database first:

```sql
BACKUP DATABASE [TruckMate_DIMO]
TO DISK = 'C:\Backup\TruckMate_DIMO_before_localdb.bak';
```

Restore the backup into LocalDB or generate schema/data scripts from the backup as required for the client environment.

Option B: use SSMS `Tasks -> Export Data` to copy data from `localhost\SQLEXPRESS` / `TruckMate_DIMO` into the LocalDB `TruckMate_DIMO` database.

Option C: for a fresh client setup, launch TruckMate and let EF Core migrations create the new MDF automatically.

## Clean PC Test Checklist

- Install on a clean Windows machine with SQL Server Express LocalDB available.
- Confirm `C:\Program Files\TruckMate` contains the published app and is not used for logs, PDFs, exports, or runtime config writes.
- Confirm `C:\ProgramData\TruckMate\Database`, `Config`, `Exports`, `Logs`, and `PDF` exist and standard users can write to them.
- Launch from the desktop shortcut and Start Menu shortcut.
- Confirm the app icon appears on the installer, shortcuts, and installed app.
- Confirm `appsettings.json` exists beside the installed executable and uses the LocalDB MDF connection string on new installs.
- Confirm database migrations run on first launch.
- Confirm a missing `C:\ProgramData\TruckMate\Database\TruckMate_DIMO.mdf` is recreated by EF Core migrations on first launch.
- Confirm startup errors show a friendly message and create fallback logs in `C:\ProgramData\TruckMate\Logs` when database logging is unavailable.
- Create a sample PDF/export workflow and verify files are written under `C:\ProgramData\TruckMate`.
