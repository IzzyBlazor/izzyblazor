using System.Text.Json.Nodes;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using IzzyBlazor.Generation;

namespace IzzyBlazor.Cli;

/// <summary>
/// izzy add page reports &lt;Model&gt; (Pro): a page that sums up a model's records by month, quarter or year, and the
/// class that reads them, {Model}Report, whose math is in the database. It has a date to count by, an amount to add
/// up and a field to break it down by, each picked from the model unless given. The records are listed with crud's
/// own columns, links and record pages.
/// </summary>
static partial class Crud
{
    /// <summary>The model --sample brings.</summary>
    public const string ReportSample = "Order";

    // An amount that isn't good news when it goes up: its change has no color.
    static readonly Regex Costs = new("Cost|Expense|Refund|Bill|Purchase|Fee|Tax|Discount|Loss|Debt|Payroll|Salary|Penalty|Fine|Claim", RegexOptions.IgnoreCase);

    /// <summary>The app as it will be with --sample's Order in it, for the page to be made from; as it is when an earlier run put it there.</summary>
    public static ProjectInfo WithReportSample(ProjectInfo project, ItemDefinition item)
    {
        var declared = SourceFiles(project).Select(f => (f.Path, Name: Regex.Match(f.Text, $@"^[^\S\n]*(?:\w+[^\S\n]+)*(?:class|record|struct|enum|interface)[^\S\n]+(?<name>{ReportSample}(?:Status|Samples)?)\b", RegexOptions.Multiline).Groups["name"].Value))
            .Where(f => f.Name.Length > 0).ToList();
        if (declared.Any(f => f.Name == ReportSample + "Samples") && declared.Any(f => f.Name == ReportSample)) return project;
        if (declared.Count > 0)
            throw new UsageException($"{project.Name} has {Article(declared[0].Name)} {declared[0].Name} already ({declared[0].Path}), and --sample writes its own. "
                + (declared[0].Name == ReportSample ? $"For reports on yours, leave out --sample: izzy add page reports {ReportSample}." : "Rename yours, or make the page for a model of yours: izzy add page reports <Model>."));
        // Without an account the item has no files; the generator says so when it's made.
        if (!item.Files.TryGetValue("Data/{{Model}}.cs", out var bytes)) return project;
        var path = $"{project.Host}Data/{ReportSample}.cs";
        var text = Encoding.UTF8.GetString(bytes).Replace("{{RootNamespace}}", project.RootNamespace, StringComparison.Ordinal);
        var read = project.ReadFile;
        return project with { ReadFile = p => p == path ? text : read(p), Added = new Dictionary<string, string> { [path] = text } };
    }

    // SQLite can't compare a DateTimeOffset, so a report there can't count by one.
    static bool NoReportDate(ModelField f, string program) => Regex.IsMatch(f.Type, @"\bDateTimeOffset\??$") && Regex.IsMatch(program, @"\bUseSqlite\b");

    // What --amount takes: the model's numbers, but for a link's key.
    static List<ModelField> ReportNumbers(ModelInfo info) => [.. info.Fields.Where(f => f.Numeric && !info.References.Any(r => r.Property == f.Name))];

    // What --by takes: a choice, a yes-no, a link people have a name for, or text.
    static List<ModelField> ReportGroups(ModelInfo info, IReadOnlyList<Linked> links) =>
        [.. info.Fields.Where(f => f.Kind == FieldKind.Enum && !f.Flags || f.Kind == FieldKind.Bool || links.FirstOrDefault(l => l.Fk.Name == f.Name)?.Display is not null
            || f.Kind == FieldKind.Text && !info.References.Any(r => r.Property == f.Name) && !f.ReadOnly)];

    /// <summary>
    /// The models add page reports would take in this app (izzy show page reports --json): each class with a key, where
    /// it is, what --date, --amount and --by can be with izzy's own pick, its page's address and, when it can't have a
    /// report, why (note). The picks are the command's own, so the list and the command agree.
    /// </summary>
    public static JsonArray ReportModels(ProjectInfo project)
    {
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        var nullable = NullableOn(project, false);
        var trees = ModelReader.Parse(SourceFiles(project));
        var candidates = ModelReader.Candidates(trees);
        var list = new JsonArray();
        foreach (var c in candidates)
        {
            var entry = new JsonObject
            {
                ["name"] = candidates.Count(o => o.Name == c.Name) > 1 ? c.FullName : c.Name, ["path"] = c.Path, ["line"] = c.Line,
                ["note"] = null, ["contexts"] = new JsonArray(), ["route"] = null, ["routeTaken"] = null, ["date"] = null, ["amount"] = null, ["by"] = null,
            };
            list.Add(entry);
            try
            {
                var info = ModelReader.Read(trees, c.FullName, nullable);
                var name = Plural(info.Name);
                var route = "reports/" + Kebab(name);
                var settings = new Dictionary<string, string>(StringComparer.Ordinal);
                // Several contexts have it: the person chooses one, and the fields are the same in each.
                if (info.Contexts.Count > 1) settings["Context"] = info.Contexts[0].Name;
                var taken = Pages.RouteOf(project, route, [$"{project.Host}Components/Pages/{name}/Reports.razor"]);
                if (taken is not null) settings["Route"] = $"{route}-{Guid.NewGuid():N}";
                PrepareReport(project, c.FullName, settings, [], []);
                var context = info.Contexts.First(x => x.Name == settings["Context"]);
                var links = Links(project, info, trees, nullable, context, dapper: false, pro: true, http: false, pages: false, [], [], []).References;
                JsonObject Choice(IEnumerable<ModelField> fields, string pick) => new()
                {
                    ["choices"] = new JsonArray([.. fields.Select(f => (JsonNode)new JsonObject { ["name"] = FieldName(info, f), ["label"] = f.Label })]),
                    ["default"] = pick,
                };
                entry["contexts"] = new JsonArray([.. info.Contexts.Select(x => (JsonNode)x.Name)]);
                entry["route"] = "/" + route;
                entry["routeTaken"] = taken;
                entry["date"] = Choice(info.Fields.Where(f => f.Kind is FieldKind.Date or FieldKind.DateTime && !NoReportDate(f, program)), settings["Date"]);
                entry["amount"] = Choice(ReportNumbers(info), settings["Amount"]);
                entry["by"] = Choice(ReportGroups(info, links), settings["By"]);
            }
            catch (UsageException e)
            {
                entry["note"] = e.Message;
            }
        }
        return list;
    }

    /// <summary>What the reports page is made from: the settings left out get their defaults here, from the model and the app.</summary>
    public static ProjectInfo PrepareReport(ProjectInfo project, string model, Dictionary<string, string> settings, List<string> notes, List<string> written)
    {
        string? Given(string name) => settings.FirstOrDefault(s => s.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value ? value : null;
        if (project.LayoutInBrowser)
            throw new UsageException($"{project.Name}'s pages run in the browser (its Routes are in {project.Client}), and the reports page reads the database on the server. Add it to a Blazor Web App whose pages are in the server project.");
        var program = project.ReadFile(project.Host + "Program.cs") ?? "";
        var nullable = NullableOn(project, false);
        var trees = ModelReader.Parse(SourceFiles(project));
        var info = ModelReader.Read(trees, model, nullable);
        var name = Plural(info.Name);
        var plural = Words(name);
        var singular = Words(info.Name);
        // The words the model's own pages use, when it has them (--singular, --plural).
        var sets = Sets(project, info.Name).Where(s => s["Planned"] is null).ToList();
        if (sets.FirstOrDefault(s => (string?)s["Name"] == name) is { } own)
        {
            if (own["Singular"]?.ToString() is { Length: > 0 } s) singular = s;
            if (own["Plural"]?.ToString() is { Length: > 0 } p) plural = p;
        }

        // Where the records are: a DbContext, or --sample's in memory.
        var sample = "true".Equals(Given("Sample"), StringComparison.OrdinalIgnoreCase);
        ContextInfo? context = null;
        if (!sample)
        {
            var contexts = Given("Context") is { } wanted ? [.. info.Contexts.Where(c => c.Name == wanted)] : info.Contexts;
            if (contexts.Count == 0)
                throw new UsageException(Given("Context") is { } none ? $"{none} has no DbSet<{info.Name}>. Add one, or leave out --context."
                    : $"The reports page reads the {Lower(plural)} from the database, and no DbContext in {project.Name} has a DbSet<{info.Name}>. "
                        + (AppContexts(project) is [] ? "izzy database add adds a database. Then give its AppDbContext" : "Give yours")
                        + $" public DbSet<{info.Name}> {name} => Set<{info.Name}>(); and a migration. To see the page first, izzy add page reports --sample brings its own orders.");
            if (contexts.Count > 1)
                throw new UsageException($"{string.Join(" and ", contexts.Select(c => c.Name))} each have a DbSet<{info.Name}>: choose one with --context.");
            context = contexts[0];
            settings["Context"] = context.Name;
        }

        var linkNotes = new List<string>();
        var links = Links(project, info, trees, nullable, context, dapper: false, pro: true, http: false, pages: false, [], linkNotes, []).References;
        Linked? LinkOf(ModelField f) => links.FirstOrDefault(l => l.Fk.Name == f.Name);
        bool IsLink(ModelField f) => info.References.Any(r => r.Property == f.Name);

        // --date: the first date a record must have that isn't one it keeps about itself, else any other, else when it was created.
        var dates = info.Fields.Where(f => f.Kind is FieldKind.Date or FieldKind.DateTime).ToList();
        string Names(IEnumerable<ModelField> fields) => Them([.. fields.Select(f => FieldName(info, f))]) is { Length: > 0 } all ? all : "none";
        ModelField Pick(string option, string given, List<ModelField> from, string what) => FieldNamed(info, given) is { } f && from.Contains(f) ? f
            : throw new UsageException($"--{option} is {what}, and {info.Name} has no {given} that is one. It has: {Names(from)}.");
        // SQLite can't compare a DateTimeOffset: one is picked there only when the model has no other date.
        bool Unusable(ModelField f) => NoReportDate(f, program);
        if (Given("Date") is null && !dates.All(Unusable)) dates.RemoveAll(Unusable);
        var date = Given("Date") is { } dateGiven ? Pick("date", dateGiven, dates, "the date the report counts by")
            : dates.FirstOrDefault(f => f.Required && !Audit(f.Name)) ?? dates.FirstOrDefault(f => !Audit(f.Name)) ?? dates.FirstOrDefault()
            ?? throw new UsageException($"{info.Name} has no date, and a report needs one to count by, such as when {Article(Lower(singular))} {Lower(singular)} was created. Add a DateOnly or DateTime property and a migration.");
        var dateType = date.Type.TrimEnd('?');
        dateType = dateType[(dateType.LastIndexOf('.') + 1)..];
        if (Unusable(date))
            throw new UsageException($"{info.Name}.{date.Name} is a DateTimeOffset, which SQLite can't compare or group by day. Make it a DateTime in UTC, or choose another date with --date.");

        // --amount: money first, by its type or name. Any other number only when it's asked for.
        var numbers = ReportNumbers(info);
        var amount = Given("Amount") is { } amountGiven ? IsNone(amountGiven) ? null : Pick("amount", amountGiven, numbers, "a number to add up, or none")
            : numbers.FirstOrDefault(f => f.Kind == FieldKind.Money);

        // --by: the status, else the first choice, else the first link. Text only when it's asked for: it's rarely a short list.
        var groups = ReportGroups(info, links);
        var by = Given("By") is { } byGiven ? IsNone(byGiven) ? null : Pick("by", byGiven, groups, "the field the report is broken down by, or none")
            : groups.FirstOrDefault(f => f.Kind == FieldKind.Enum && f.Name == "Status") ?? groups.FirstOrDefault(f => f.Kind == FieldKind.Enum) ?? groups.FirstOrDefault(f => LinkOf(f) is not null);
        var byLink = by is null ? null : LinkOf(by);

        settings["Model"] = info.Name;
        settings["Date"] = date.Name;
        settings["Amount"] = amount?.Name ?? "none";
        settings["By"] = by is null ? "none" : FieldName(info, by);
        written.Add($"The report counts {Lower(plural)} by {date.Name}{(amount is null ? "" : $", adds up {amount.Name}")}{(by is null ? "" : $"{(amount is null ? " and" : ", and")} breaks them down by {FieldName(info, by)}")}. "
            + "--date, --amount and --by choose other fields.");

        // The address: reports/orders, so the menu's link to the model's own pages (orders) isn't current here too.
        var folder = $"{project.Host}Components/Pages/{name}/";
        var file = folder + "Reports.razor";
        var route = (Given("Route") ?? "reports/" + Kebab(name)).Trim().Trim('/');
        if (!Regex.IsMatch(route, @"^[A-Za-z0-9._~-]+(?:/[A-Za-z0-9._~-]+)*$"))
            throw new UsageException($"--route is the page's address, such as reports/orders, not \"{Given("Route")}\".");
        if (Pages.RouteOf(project, route, [file]) is { } taken) throw new UsageException($"/{route} is already the route of {taken}. Choose another --route.");
        settings["Route"] = route;

        // Who may open it: --access, else whoever may open the model's own pages, so the totals of records some people
        // can't see don't show to them.
        var policies = AppPolicies.Read(project);
        var signsIn = SignsIn(program);
        var accessLines = new List<string>();
        var policy = "";
        if (Given("Access") is { } accessGiven)
        {
            var access = AppPolicies.Parse(accessGiven, policies, signsIn);
            settings["Access"] = access.Shown;
            if (access.Policy is { } named) policy = named.Value;
            else accessLines = AppPolicies.PageLines(access, policies, file, AppPolicies.HasFallback(project));
        }
        else if (signsIn)
        {
            policy = sets.Select(s => s["ViewPolicy"]?.ToString()).FirstOrDefault(p => p is { Length: > 0 })
                ?? (policies.Permissions ? policies.Find($"{name}.View")?.Value : null) ?? "";
            if (policy.Length > 0) written.Add($"The page asks for {policy}, as the {Lower(plural)} pages do. --access changes who may open it.");
            else
            {
                accessLines = AppPolicies.PageLines(AppPolicies.Parse("Authenticated", policies, true), policies, file, AppPolicies.HasFallback(project));
                written.Add("Everyone who logs in can open the page. --access Admin, or another of the app's policies, limits it.");
            }
        }
        if (policy.Length > 0)
        {
            AppPolicies.RefuseOpenFolder(project, file, "the policy " + policy, "the page");
            accessLines = [$"@attribute [Microsoft.AspNetCore.Authorization.Authorize(Policy = \"{policy}\")]"];
        }

        // The menu's link.
        var menu = Pages.Nav(project);
        var addNav = !"false".Equals(Given("Nav"), StringComparison.OrdinalIgnoreCase);
        if (addNav && menu.Text is null) notes.Add(Pages.NoMenuNote(project, menu.File, route, policy.Length > 0 ? policy : null));
        addNav = addNav && menu.Text is { } nav && !Regex.IsMatch(nav, $@"<NavItem\b[^>]*\bHref=""/?{Regex.Escape(route)}""", RegexOptions.IgnoreCase);
        var navPolicy = policy;
        if (addNav && policy.Length > 0 && AppPolicies.WithoutNavPolicy(project) is { } old)
        {
            navPolicy = "";
            notes.Add(AppPolicies.NavPolicyLeftOff(old, policy, route));
        }

        // The grid's columns: the record's name, who it's for when its name is only a number, and what the report is about.
        // A link's key is no name: who a ticket is assigned to isn't what it's called.
        var plain = info.Fields.Where(f => !IsLink(f)).ToList();
        var (title, last) = Title(plain);
        if (by == title && title is not null) (title, last) = (null, null);
        var about = title is null ? links.FirstOrDefault(l => l.Display is not null && l.Fk != by)?.Fk : null;
        var columns = new[] { about, date, by, amount }.OfType<ModelField>().ToList();
        var search = plain.Where(f => (f == title || f == last || f.Kind == FieldKind.Email) && Searchable(f)).ToList();

        // Types by alias, as crud's files name them.
        var modelType = Alias(project, info.Name, "Item");
        var aliases = new Dictionary<string, string> { [modelType] = Global(info.Namespace, info.Name) };
        var enumType = "";
        if (by is { Kind: FieldKind.Enum })
        {
            enumType = Alias(project, by.EnumFullName[(by.EnumFullName.LastIndexOf('.') + 1)..], "Value");
            aliases[enumType] = "global::" + by.EnumFullName;
        }
        if (context is not null && context.Namespace != project.RootNamespace + ".Data") aliases[context.Name] = Global(context.Namespace, context.Name);
        foreach (var same in aliases.Where(a => a.Value == "global::" + a.Key).Select(a => a.Key).ToList()) aliases.Remove(same);

        var used = links.Where(l => columns.Contains(l.Fk)).ToList();
        var references = used.ToDictionary(l => l.Fk.Name, l => ReferenceRecord(l, l.Target.Name));
        var records = Records(columns, by is { Kind: FieldKind.Enum } ? by : null, columns, [], f => f == by ? enumType : f.Type.TrimEnd('?'), references);
        foreach (var record in records.OfType<Dictionary<string, object>>())
        {
            record["IsBy"] = (string)record["Name"] == by?.Name;
            // The report is by day, so a time isn't shown.
            if ((string)record["Name"] == date.Name) (record["FormatAttr"], record["WidthAttr"]) = (" Format=\"MMM d, yyyy\"", $" Width=\"Length.Rem({Math.Max(8.5, Math.Ceiling((((string)record["Column"]).Length * 0.55 + 2.75) * 2) / 2).ToString(CultureInfo.InvariantCulture)})\"");
            // A name filters by the whole of it, as its bar does: Ann isn't Anna.
            record["ExactAttr"] = (bool)record["IsBy"] && by is { Kind: not (FieldKind.Enum or FieldKind.Bool) } ? " FilterOperators=\"[FilterOperator.Equals]\"" : "";
        }
        var byRecord = byLink is null ? null : references[by!.Name];
        // What a group is, over a record x: a choice as it is, a link as the name people know it by.
        var byValue = by is null ? "" : byRecord is not null ? ((string)byRecord["FilterBy"])["x => ".Length..] : $"x.{by.Name}";

        var amountKind = amount?.Type.TrimEnd('?') is { } t ? t is "decimal" or "Decimal" ? "decimal" : t is "double" or "Double" or "float" or "Single" ? "double" : "long" : "decimal";
        var amountLabel = amount?.Label ?? "";
        var money = amount?.Kind == FieldKind.Money;
        var details = sets.FirstOrDefault(s => "Pages".Equals(s["Mode"]?.ToString(), StringComparison.OrdinalIgnoreCase) && ActionsOf(s).Contains("View"));

        var facts = new Dictionary<string, object>(project.Facts)
        {
            // A date and time, which PostgreSQL takes only in UTC (PostgresDates).
            ["HasDateTime"] = info.Fields.Any(f => Regex.IsMatch(f.Type, @"(^|\.)DateTime(Offset)?\??$")),
            ["Aliases"] = aliases.Select(a => (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["Name"] = a.Key, ["Type"] = a.Value }).ToList(),
            ["InMemory"] = sample,
            ["WritesSample"] = sample && project.Added.Count > 0,
            ["HasFactory"] = context is not null && Regex.IsMatch(program, $@"AddDbContextFactory\s*<\s*{Regex.Escape(context.Name)}\b"),
            ["HasRegistration"] = Regex.IsMatch(program, $@"\bAdd\w+<\s*(?:[\w.]+\.)?{Regex.Escape(info.Name)}Report\s*>"),
            ["HasAccess"] = accessLines.Count > 0,
            ["AddNav"] = addNav,
            ["NavIcons"] = menu.Icons,
            ["HasAmount"] = amount is not null,
            ["IsMoney"] = money,
            ["HasBy"] = by is not null,
            ["ByIsChoice"] = by?.Kind == FieldKind.Enum,
            ["ByIsBool"] = by?.Kind == FieldKind.Bool,
            ["ByIsName"] = by is not null && by.Kind is not (FieldKind.Enum or FieldKind.Bool),
            ["DateIsDay"] = dateType == "DateOnly",
            ["HasTitle"] = title is not null,
            ["HasSearch"] = search.Count > 0,
            ["HasRecordPage"] = details is not null,
            ["Columns"] = records,
            ["Links"] = used.Select(l => (IReadOnlyDictionary<string, object>)references[l.Fk.Name]).ToList(),
            ["SearchFields"] = Records(search, null, columns, [], f => f.Type, new Dictionary<string, Dictionary<string, object>>()),
            ["StatusValues"] = by is { Kind: FieldKind.Enum } ? Values(by) : [],
        };
        // The day in UTC. PostgreSQL reads a DateTimeOffset as UTC; SQL Server's Date is the day where it was recorded, and
        // it can't group by UtcDateTime, so its days are counted from 1970.
        string DayOf(string x) => dateType == "DateTimeOffset" && (context is null ? null : PostgresDates.ProviderOf(project, context.Name)) != "postgres"
            ? $"DateTime.UnixEpoch.AddDays({x}.ToUnixTimeSeconds() / 86400)" : x + ".Date";
        var value = date.Nullable ? $"x.{date.Name}!.Value" : $"x.{date.Name}";
        var tokens = new Dictionary<string, string>(project.Tokens)
        {
            ["Name"] = name,
            ["ModelType"] = modelType,
            ["AccessLines"] = string.Join("\n", accessLines),
            ["LayoutFile"] = "~/" + menu.File,
            ["NavAnchor"] = menu.Anchor,
            ["NavPolicy"] = navPolicy.Length > 0 ? $" Policy=\"{navPolicy}\"" : "",
            ["Context"] = context?.Name ?? "",
            ["Set"] = context?.SetName ?? "",
            ["Singular"] = singular,
            ["SingularLower"] = Lower(singular),
            ["Plural"] = plural,
            ["PluralLower"] = Lower(plural),
            ["Key"] = info.Key.Name,
            ["KeyType"] = info.Key.Type.TrimEnd('?'),
            ["RowName"] = RowName(info with { Fields = title is null ? [] : plain }, singular),
            ["TitleLabel"] = last is not null ? "Name" : title?.ShortLabel ?? singular,
            ["TitleSortField"] = (last ?? title ?? info.Key).Name,
            ["TitleSortKey"] = (last ?? title ?? info.Key).Name.ToLowerInvariant(),
            ["RecordRoute"] = details?["Route"]?.ToString().Trim('/') ?? "",
            ["UrlKey"] = info.Key.Kind == FieldKind.Text ? $"Uri.EscapeDataString(x.{info.Key.Name})" : $"x.{info.Key.Name}",
            ["DateField"] = date.Name,
            ["DateLabelLower"] = Lower(date.Label),
            ["DateKey"] = date.Name.ToLowerInvariant(),
            ["DateDay"] = dateType == "DateOnly" ? value : DayOf(value),
            // A DateTime is kept in UTC, as crud's pages show and save it.
            ["Today"] = dateType == "DateOnly" ? "DateTime.Today" : "DateTime.UtcNow",
            ["DateStart"] = dateType switch
            {
                "DateOnly" => "from",
                "DateTimeOffset" => "new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)",
                _ => "from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)",
            },
            ["DateEnd"] = dateType switch
            {
                "DateOnly" => "to.AddDays(1)",
                "DateTimeOffset" => "new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)",
                _ => "to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)",
            },
            ["AmountField"] = amount?.Name ?? "",
            ["AmountLabel"] = amountLabel,
            ["AmountTotal"] = amount is null ? "" : amountLabel.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ? amountLabel : "Total " + Lower(amountLabel),
            ["AmountSum"] = amount is null ? "0m" : $"g.Sum(x => ({amountKind}?)x.{amount.Name}) ?? 0",
            // More of a cost isn't good news: its change has no color.
            ["AmountGoodText"] = "moreIsGood: " + (amount is not null && !Costs.IsMatch(info.Name + " " + amount.Name) ? "true" : "false"),
            ["Measure"] = amount is null ? plural : amountLabel,
            ["ByLabel"] = byRecord is not null ? (string)byRecord["Label"] : by?.Label ?? "",
            ["ByLabelLower"] = Lower(byRecord is not null ? (string)byRecord["Label"] : by?.Label ?? ""),
            ["ByPluralLower"] = Lower(Plural(byRecord is not null ? (string)byRecord["Label"] : by?.Label ?? "")),
            ["ByName"] = by is null ? "" : byRecord is not null ? (string)byRecord["Name"] : by.Name,
            ["ByKey"] = by is null ? "" : byRecord is not null ? (string)byRecord["SortKey"] : by.Name.ToLowerInvariant(),
            ["ByValue"] = byValue,
            ["ByType"] = by is null ? "" : by.Kind == FieldKind.Enum ? enumType + "?" : by.Kind == FieldKind.Bool ? "bool?" : "string?",
            ["EnumType"] = enumType,
            ["StoreFields"] = StoreFields(modelType, Lower(Words(info.Name)), [.. used.Select(l => references[l.Fk.Name])]),
        };
        return project with { Facts = facts, Tokens = tokens };
    }
}
