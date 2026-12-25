using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

public class EnumNamesTests : BunitContext
{
    public enum Stage { New, InProgress, [Display(Name = "Waiting on customer")] Blocked }

    [Flags]
    public enum Contact { None = 0, Email = 1, InPerson = 2 }

    public sealed record Job(int Id, Stage Stage);

    private static readonly Job[] Jobs = [new(1, Stage.InProgress), new(2, Stage.Blocked)];

    [Theory]
    [InlineData("InProgress", "In progress")]
    [InlineData("On_Hold", "On hold")]
    [InlineData("Net30", "Net 30")]
    [InlineData("GradeA", "Grade A")]
    [InlineData("Q1", "Q1")]
    [InlineData("USA", "USA")]
    [InlineData("PDFExport", "PDF export")]
    [InlineData("Vip", "VIP")]
    [InlineData("ÀFaire", "À faire")]
    public void A_name_reads_as_words(string name, string words) => Assert.Equal(words, EnumNames.Words(name));

    [Fact]
    public void Display_wins_flags_read_as_each_one_and_an_unnamed_number_stays()
    {
        Assert.Equal("Waiting on customer", EnumText.Of(Stage.Blocked));
        Assert.Equal("Email, In person", EnumNames.Text(Contact.Email | Contact.InPerson));
        Assert.Equal("7", EnumText.Of((Stage)7));
        Assert.Null(EnumText.Of(null));
    }

    [Fact]
    public void A_grids_cells_and_its_filter_say_the_same_and_the_filter_posts_the_name()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        RenderFragment columns = b =>
        {
            b.OpenComponent<PropertyColumn<Job, Stage>>(0);
            b.AddComponentParameter(1, "Property", (System.Linq.Expressions.Expression<Func<Job, Stage>>)(j => j.Stage));
            b.AddComponentParameter(2, "Filterable", true);
            b.CloseComponent();
        };

        var cut = Render<DataGrid<Job>>(p => p.Add(g => g.Items, Jobs).Add(g => g.Columns, columns));

        Assert.Equal(["In progress", "Waiting on customer"], cut.FindAll("tbody td").Select(c => c.TextContent.Trim()));
        var choice = cut.Find(".ib-table-filter-panel input[name='f-stage'][value='InProgress']");
        Assert.Equal("In progress", choice.Closest("label")!.TextContent.Trim());
    }

    [Fact]
    public async Task An_export_says_what_the_grid_does()
    {
        using var csv = new MemoryStream();
        await DataExport.WriteCsvAsync(csv, Jobs.AsQueryable(), null, DataFields.Of<Job>());
        Assert.Contains("In progress", System.Text.Encoding.UTF8.GetString(csv.ToArray()));
    }
}
