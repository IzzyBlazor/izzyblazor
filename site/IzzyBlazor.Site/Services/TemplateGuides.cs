using IzzyBlazor.Site.Templates.Guides;

namespace IzzyBlazor.Site.Services;

/// <summary>
/// How each page template shown by screens works: what it adds, its options and how to change it. The text is a
/// component in Templates/Guides, shown on the template's own page (<c>templates/pages/{Id}</c>, ScreenedPage). The
/// CLI's manual covers only what izzy does for any app, so a template's details belong here and not there (Israel,
/// Dec 26, 2026; until then most of these were articles at tools/cli). Search, llms.txt and the MCP server's
/// get_article read this list, as they read <see cref="Articles"/>.
/// </summary>
public static class TemplateGuides
{
    public static IReadOnlyList<TemplateGuide> All { get; } =
    [
        new("audit-log", "Audit log", "Keep a record of who changed what in the app, and when, with the values before and after.", typeof(AuditLogGuide)),
        new("contact-form", "Contact form", "Take messages from people who confirm their email first, and send each one to your team.", typeof(ContactFormGuide)),
        new("crud-datagrid", "CRUD DataGrid", "Create a grid page to view, add, edit and delete a model's records in a dialog.", typeof(CrudDataGridGuide)),
        new("crud-pages", "CRUD Pages", "Create a list, a page for each record and a form page for a model's records, with Pro.", typeof(CrudPagesGuide)),
        new("help-center", "Help center", "Answer common questions on a public help center your team writes in the app.", typeof(HelpCenterGuide)),
        new("notes", "Notes", "Let your team leave notes on any record, and @mention the people who need to know.", typeof(NotesGuide)),
        new("notifications", "Notifications", "Tell people in the app and by email when something happens, with a bell and their own choices.", typeof(NotificationsGuide)),
        new("reports", "Reports", "Add a page of figures and charts on your orders, or any records with a date.", typeof(ReportsGuide)),
        new("roles", "Roles and permissions", "Let Admins add roles in the app and choose what each one can do.", typeof(RolesGuide)),
        new("users", "Users and roles", "Let Admins see who has an account, invite people and give them roles.", typeof(UsersGuide)),
    ];

    public static TemplateGuide? ById(string id) => All.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A page template's guide: its id, title, one line for lists, and the component that holds its text.</summary>
public sealed record TemplateGuide(string Id, string Title, string Summary, Type Content)
{
    /// <summary>The template's page, which shows the guide.</summary>
    public string Href => $"templates/pages/{Id}";
}
