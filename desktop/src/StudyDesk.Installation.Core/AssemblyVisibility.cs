using System.Runtime.CompilerServices;

// Maintenance shares the exact installation parser and path policy rather than maintaining divergent security rules.
[assembly: InternalsVisibleTo("StudyDesk.Maintenance.Core")]
[assembly: InternalsVisibleTo("StudyDesk.Maintenance.Tests")]

// The offline publisher reuses the same bounded parser, path policy and no-follow file checks.
[assembly: InternalsVisibleTo("StudyDesk.PackageTool")]
