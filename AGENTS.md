# Repository Guidelines

## Project Structure & Module Organization

GASS Configurator is a Windows WPF application targeting .NET 8. `Configurator.slnx` contains the single application project, `Configurator.csproj`. Find screens in `MainWindow/`, `FirstScreen/`, and `Modes/`, binding logic in `ViewModels/`, and shared WPF resources and assets in `Themes/` and `Images/`. Put domain rules and contracts in `Core/`. Follow the existing workflow and storage boundaries in `Application/`, `Services/`, and `Infrastructure/`.

## Build, Test, and Development Commands

Use Windows with the .NET 10 SDK for solution commands and the .NET 8 Windows Desktop Runtime to launch the app. Run these commands from the repository root.

- `dotnet restore .\Configurator.slnx` restores dependencies.
- `dotnet build .\Configurator.csproj -c Debug --no-restore` builds after restore. Repeat with `-c Release` to match both Windows CI builds.
- `dotnet run --project .\Configurator.csproj` builds and launches the WPF app.

## Coding Style & Naming Conventions

Use four-space C# indentation, PascalCase for types and public members, and camelCase for locals and parameters. Follow nearby C# and XAML conventions. Keep paired views and code-behind together, such as `ConnectionWindow.xaml` and `ConnectionWindow.xaml.cs`. Follow existing names for partial classes, such as `DatabaseService.Connection.cs`. Review build diagnostics in both configurations.

## Testing Guidelines

The solution currently contains only the app, and CI runs builds. Verify changed WPF workflows manually and record the steps and results. For storage changes, exercise the affected online and offline paths. Use a dedicated test database for SQL integration. Route project data through `IProjectWorkspace` and SQL connections through `SqlProviderGuard`. Keep credentials outside Git. Offline `.cfgproj` workflows must avoid SQL and preserve integrity checks, reopening, and recovery from interrupted writes.

## Commit & Pull Request Guidelines

Use short, action-oriented commit subjects. Recent history uses English and Russian, with an occasional `CI:` prefix for workflow changes. Describe the affected workflow and verification in the PR, link any related issue, and attach screenshots for visible WPF changes. Report build, manual WPF, and SQL integration results separately when applicable.
