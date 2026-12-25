# Building ORE in Visual Studio 2026 (Windows)

Change history:
- 2026-12-17 02:59 UTC  Created.
- 2026-12-17 03:10 UTC  Editing the launcher in the forms designer.
- 2026-12-17 03:24 UTC  Panel description after the launcher layout change.

## 1. Install first

| What | Why | Where |
|---|---|---|
| **Visual Studio 2026** (Community is fine) with the **.NET desktop development** workload | C# compiler, Windows Forms designer, debugger | Visual Studio Installer > Modify > Workloads |
| **.NET 6 Desktop Runtime (x64)** | ORE runs on .NET 6, same as Open Rails unstable. Already installed if Open Rails U2026.12.02 runs | dotnet.microsoft.com > .NET 6 > "Desktop Runtime x64" |
| **Open Rails unstable U2026.12.02** in `E:\ORTS` | ORE compiles against its DLLs and copies them, plus Content and Native, into its output folder | your existing install |

You don't need a separate .NET 6 SDK. The .NET SDK that comes with Visual Studio 2026 can still build
.NET 6 programs and downloads the .NET 6 reference files from NuGet on the first build, so the first
build needs internet access. Microsoft no longer supports .NET 6, so ORE turns off that warning
(`CheckEolTargetFramework`).

## 2. Unpack the source

Unzip `ORE-source.zip` to a folder of your own, for example `E:\Dev\ORE`. Use a folder outside
`E:\ORE` (the running copy) and outside `E:\ORTS`.

## 3. Point it at Open Rails (only if it is not in E:\ORTS)

Copy `ORE.local.props.example` to `ORE.local.props` in the same folder and change `ORTSLibDir`.
Skip this step if Open Rails is in `E:\ORTS`. The Open Rails build must match the `Orts\` source
(U2026.12.02). Other builds may fail to compile or crash.

## 4. Open and build

1. Visual Studio > **Open a project or solution** > `ORE.sln`.
2. Choose **Release | x64**, or **Debug | x64** for debugging, on the toolbar.
3. **Build > Build Solution** (Ctrl+Shift+B). The first build restores packages, which takes a minute.
   The Output window should end with "ORE bundled with the Open Rails libraries from E:\ORTS".
4. The result is `bin\Release\` (or `bin\Debug\`), a complete ORE folder. To install it, copy
   everything in it to `E:\ORE`, but keep your own `UserData` folder there if you want your settings.

Around 100 compiler warnings come from the copied Open Rails viewer source. They are expected.
Errors are not.

## 5. Run and debug

- **F5** starts ORE under the debugger from `bin\Debug\` (`Properties\launchSettings.json` sets
  the working folder). ORE uses the same Open Rails settings (registry) and content folders as your
  install. Its own `ORE.ini` is created in `bin\Debug\UserData`.
- Breakpoints are safe. ORE's copy of the Open Rails watchdog doesn't check for hung threads while a
  debugger is attached, so stopping at a breakpoint won't close ORE.
- **File > Open** and **File > Reopen** start a new ORE process, so the debugger stays with the old one,
  which exits. To keep debugging, use **Debug > Attach to Process** > ORE.exe, or open the route again
  with F5.
- Logs: `UserData\Logs\OreLog-YYYYMMDD-HHMM.txt`.

## 6. Changing the launcher layout

The launcher (`LaunchForm`) is a designer form. In Solution Explorer, double-click `LaunchForm.cs`
(or right-click > View Designer) to open it in the Windows Forms designer.

- The layout is built from panels: `RootPanel` (a 2 x 3 grid holding the selections, Details, the
  status line and the Settings/Exit buttons), `SelectionsPanel` (the label/drop-down rows and the
  Open Route button), and `EnvironmentPanel` / `ButtonsPanel` (flow rows). To move a control, drag it to another
  cell. To add, remove or resize rows and columns, use the panel's smart tag (the small arrow) >
  Edit Rows and Columns.
- Keep the control names (FolderCombo, RouteCombo, StartAtCombo, LocationCombo, MarkerCombo, TimeCombo,
  SeasonCombo, WeatherCombo, DetailsBox, CheckList, StatusLabel, OpenButton...), because LaunchForm.cs
  fills and reads them by name. Renaming one in the designer breaks the build until LaunchForm.cs uses
  the new name.
- The designer saves to `LaunchForm.Designer.cs`. Add a line to its Change history header after a change.
- The other ORE windows (Settings, and the editor's tool windows) are still built in code. Ask if you want
  any of them converted too.

## 7. Good to know

- Source files to edit: the root (launcher, settings), `Viewport\` (editor), `TrackDb\` (TDB/RDB
  files), `Orts\` (Open Rails viewer copy; every ORE change is listed in that file's header).
- Keep the "Change history" header up to date in every file you change.
- `ORE.local.props`, `bin\`, `obj\` and `.vs\` are per machine. Leave them out of zips you share.
- Command line build, same result: `dotnet build ORE.csproj -c Release`
