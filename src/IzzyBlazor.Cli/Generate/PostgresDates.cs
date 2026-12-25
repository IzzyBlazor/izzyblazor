using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// A DateTime from a form, a filter or an address has no zone, and PostgreSQL's timestamptz column (what EF Core gives a
/// DateTime) refuses it, as it does a DateTimeOffset with an offset. izzy add crud and izzy add page reports give the app one interceptor that says it's UTC, as the
/// pages mean it: Data/PostgresDates.cs, and its line in Program.cs for the context the records are in. izzy database set
/// adds it to an app that moves to PostgreSQL.
/// </summary>
static class PostgresDates
{
    /// <summary>The database the context is on ("postgres", "sqlserver", "sqlite"), as its registration says; null when that can't be told.</summary>
    public static string? ProviderOf(ProjectInfo project, string context) =>
        Database.ProviderOf(project, context)
        // Aspire's own registration, which names no options.
        ?? (Regex.IsMatch(project.ReadFile(project.Host + "Program.cs") ?? "", $@"\bAddNpgsqlDbContext<\s*(?:[\w.]+\.)?{Regex.Escape(context)}\s*>") ? "postgres" : null);

    /// <summary>The changes with the interceptor added, when the model has a date and time, its context is on PostgreSQL and hasn't one yet.</summary>
    public static Changeset Add(Changeset changes, ProjectInfo project, List<string> notes)
    {
        if (project.Facts.GetValueOrDefault("HasDateTime") is not true || project.Tokens.GetValueOrDefault("Context") is not { Length: > 0 } context) return changes;
        if (ProviderOf(project, context) != "postgres") return changes;
        var programCs = project.Host + "Program.cs";
        if (project.ReadFile(programCs) is not { } program || Has(program, context)) return changes;

        List<FileCreate> creates = [.. changes.Creates];
        List<TextInsert> inserts = [.. changes.Inserts];
        if (NewFile(project) is { } file) creates.Add(file);
        if (Lines(program, project, context) is var (at, text)) inserts.Add(new TextInsert(programCs, at, text, Inserts.Hash(program)));
        else notes.Add(ByHand(project, context));
        return new Changeset
        {
            Creates = creates, Inserts = inserts,
            Packages = changes.Packages, Conflicts = changes.Conflicts, Warnings = changes.Warnings, Deletes = changes.Deletes,
            Settings = changes.Settings, Generated = changes.Generated, Restore = changes.Restore,
        };
    }

    /// <summary>izzy database set moving a context to PostgreSQL: Program.cs with the line, and the file when it isn't there. Its pages may be made already.</summary>
    public static string AddTo(string program, ProjectInfo project, string context, List<FileCreate> creates, List<string> warnings)
    {
        if (Has(program, context)) return program;
        if (NewFile(project) is { } file) creates.Add(file);
        if (Lines(program, project, context) is var (at, text)) return program.Insert(at, text);
        warnings.Add(ByHand(project, context));
        return program;
    }

    static bool Has(string program, string context) => Regex.IsMatch(program, $@"ConfigureDbContext<\s*(?:[\w.]+\.)?{Regex.Escape(context)}\s*>[^\n]*\bPostgresDates\b");

    static string Line(ProjectInfo project, string context) => $"builder.Services.ConfigureDbContext<{context}>(options => options.AddInterceptors(new {project.RootNamespace}.Data.PostgresDates()));";

    static string ByHand(ProjectInfo project, string context) =>
        $"{project.Host}Program.cs has no var app = builder.Build(); for izzy to add a line before: add {Line(project, context)} or PostgreSQL refuses the dates and times the forms save.";

    static FileCreate? NewFile(ProjectInfo project) => project.Host + "Data/PostgresDates.cs" is var path && project.ReadFile(path) is null
        ? new FileCreate(path, Code.Replace("{{RootNamespace}}", project.RootNamespace, StringComparison.Ordinal), null) : null;

    static (int At, string Text)? Lines(string program, ProjectInfo project, string context)
    {
        if (Regex.Match(program, @"^[ \t]*var\s+app\s*=\s*builder\.Build\(\)\s*;", RegexOptions.Multiline) is not { Success: true } build) return null;
        var newline = program.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return (build.Index, "// PostgreSQL refuses a time with no zone, which is what a form posts: this says it's UTC (Data/PostgresDates.cs)." + newline + Line(project, context) + newline + newline);
    }

    const string Code = """
        using System.Data;
        using System.Data.Common;
        using Microsoft.EntityFrameworkCore.Diagnostics;

        namespace {{RootNamespace}}.Data;

        /// <summary>
        /// Makes each DateTime sent to PostgreSQL the kind its column takes. A form or a filter gives a time with no zone, and
        /// a timestamptz column, which EF Core uses for a DateTime, takes only UTC: a time with no zone is taken as UTC, as the
        /// pages show it. A timestamp column (without time zone) takes the opposite. A local time is still refused in a
        /// timestamptz column, since saving one is a mistake. A DateTimeOffset is sent as the same moment in UTC, which is all
        /// PostgreSQL keeps of it. It does nothing on another database.
        /// </summary>
        public sealed class PostgresDates : DbCommandInterceptor
        {
            public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            {
                Fix(command);
                return result;
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                Fix(command);
                return new(result);
            }

            public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
            {
                Fix(command);
                return result;
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                Fix(command);
                return new(result);
            }

            private static void Fix(DbCommand command)
            {
                if (command.GetType().Name != "NpgsqlCommand") return;
                foreach (DbParameter parameter in command.Parameters)
                {
                    if (parameter.Value is DateTimeOffset moment) parameter.Value = moment.ToUniversalTime();
                    if (parameter.Value is not DateTime time) continue;
                    // Npgsql's names for the two: DateTime is timestamptz, DateTime2 is timestamp.
                    if (parameter.DbType == DbType.DateTime && time.Kind == DateTimeKind.Unspecified) parameter.Value = DateTime.SpecifyKind(time, DateTimeKind.Utc);
                    else if (parameter.DbType == DbType.DateTime2 && time.Kind == DateTimeKind.Utc) parameter.Value = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
                }
            }
        }

        """;
}
