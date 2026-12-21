using Microsoft.AspNetCore.Components;

namespace IzzyBlazor.Tests;

// DynamicFields and DynamicDetails: a form drawn from stored field definitions, its checks, its answers as JSON,
// and the answers read back. The static post's binding and the show-if element are checked in a browser.
public class DynamicFieldsTests : BunitContext
{
    public DynamicFieldsTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void Each_field_is_its_types_control_named_for_the_answers_in_the_model()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var form = Render<DynamicProbe>();

        var names = form.FindAll("input[name], textarea[name], select[name]").Select(i => i.GetAttribute("name")).Distinct().ToList();
        Assert.Contains("Input.Answers[item].Text", names);
        Assert.Contains("Input.Answers[amount].Number", names);
        Assert.Contains("Input.Answers[site].Text", names);
        Assert.Contains("Input.Answers[rush].Flag", names);
        Assert.Equal("email", form.Find("input[name='Input.Answers[contact].Text']").GetAttribute("type"));
        Assert.Equal(["Headquarters", "Lab"], form.FindAll("input[name='Input.Answers[site].Text'] + span, input[name='Input.Answers[site].Text'] ~ .ib-check-label").Select(l => l.TextContent.Trim()).Distinct());
        Assert.Contains("$", form.Find(".ib-dynamic-field[data-ib-key=amount]").TextContent);

        // The Section is a fieldset over the fields after it; the reason waits on the amount, hidden and disabled.
        Assert.Equal("Delivery", form.Find("fieldset.ib-fieldset legend").TextContent.Trim());
        Assert.Equal(4, form.FindAll("fieldset.ib-fieldset .ib-dynamic-field").Count);
        var when = form.Find("fieldset.ib-dynamic-when");
        Assert.True(when.HasAttribute("hidden"));
        Assert.True(when.HasAttribute("disabled"));
        Assert.Contains("\"op\":\"MoreThan\"", when.GetAttribute("data-ib-show-if"));
    }

    [Fact]
    public void Submitting_checks_the_fields_that_show_and_a_condition_brings_its_field_in()
    {
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var form = Render<DynamicProbe>();
        Assert.Empty(form.FindAll("[data-ib-key=reason]"));

        form.Find("input[name='Input.Answers[item].Text']").Change("A laptop stand that is far too long to name here");
        form.Find("input[name='Input.Answers[contact].Text']").Change("not an address");
        form.Find("form").Submit();
        var errors = form.FindAll(".ib-field-error").Select(e => e.TextContent.Trim()).ToList();
        Assert.Contains("Item must be 40 characters or fewer.", errors);
        Assert.Contains("Enter amount.", errors);
        Assert.Contains(errors, e => e.StartsWith("Enter an email address", StringComparison.Ordinal));
        Assert.Equal(errors.Count, errors.Distinct().Count());
        Assert.Equal(0, form.Instance.Saved);

        // Over 1000, the reason shows and is required; answered, the form saves.
        form.Find("input[name='Input.Answers[item].Text']").Change("Laptop");
        form.Find("input[name='Input.Answers[contact].Text']").Change("ada@example.com");
        form.Find("input[name='Input.Answers[amount].Number']").Change("2400");
        form.Find("form").Submit();
        Assert.Contains("Enter why it's needed.", form.FindAll(".ib-field-error").Select(e => e.TextContent.Trim()));
        form.Find("textarea[name='Input.Answers[reason].Text']").Change("The team's are broken.");
        form.Find("form").Submit();
        Assert.Equal(1, form.Instance.Saved);
    }

    [Fact]
    public void Answers_keep_as_json_without_the_fields_that_dont_show_and_read_back_as_details()
    {
        using var culture = new UseCulture();
        var fields = DynamicProbe.Fields;
        var answers = new DynamicAnswers();
        answers.Of("item").Text = "Laptop";
        answers.Of("amount").Number = 900;
        answers.Of("reason").Text = "Written before the amount came down.";
        answers.Of("site").Text = "lab";
        answers.Of("rush").Flag = false;
        answers.Of("by").Date = new DateOnly(2026, 12, 19);

        var json = answers.Write(fields);
        Assert.Equal("""{"item":"Laptop","amount":900,"site":"lab","rush":false,"by":"2026-12-19"}""", json);

        var read = DynamicAnswers.Read(fields, json);
        var details = Render<DynamicDetails>(p => p.Add(d => d.Fields, fields).Add(d => d.Answers, read).Add(d => d.Currency, "USD"));
        var terms = details.FindAll("dt").Select(t => t.TextContent.Trim());
        var values = details.FindAll("dd").Select(d => d.TextContent.Trim());
        Assert.Equal(["Item", "Amount", "Site", "Rush order", "Needed by"], terms);
        Assert.Equal(["Laptop", "$900.00", "Lab", "No", "December 19, 2026"], values);
        Assert.Equal("Delivery", details.Find("h3").TextContent.Trim());
    }

    [Fact]
    public void A_new_form_starts_from_defaults_and_limits_rules_and_lengths_are_checked()
    {
        using var culture = new UseCulture();
        var today = new DateOnly(2027, 3, 10);
        IReadOnlyList<DynamicField> fields =
        [
            new() { Key = "start", Type = DynamicFieldType.Date, Label = "Start date", Required = true, Min = "today", Max = "today+90", Default = "today+7" },
            new() { Key = "laptop", Type = DynamicFieldType.Choice, Label = "Laptop", Default = "mac14",
                    Options = [new("mac14", "MacBook Pro 14", "For most roles."), new("dell", "Dell XPS 15")] },
            new() { Key = "amount", Type = DynamicFieldType.Money, Label = "Amount" },
            new() { Key = "rush", Type = DynamicFieldType.YesNo, Label = "Rush order" },
            new()
            {
                Key = "reason", Type = DynamicFieldType.LongText, Label = "Reason", Required = true, MinLength = 20,
                ShowIf = new DynamicRule([new("amount", DynamicOperator.MoreThan, "1000"), new("rush", DynamicOperator.Is, "true")], Any: true),
            },
        ];
        Assert.Empty(DynamicField.Problems(fields));

        var answers = DynamicAnswers.New(fields, today);
        Assert.Equal(new DateOnly(2027, 3, 17), answers["start"].Date);
        Assert.Equal("mac14", answers["laptop"].Text);

        // Either condition brings the reason in; it must then be long enough. A start before today is refused.
        answers["start"].Date = new DateOnly(2027, 3, 1);
        answers["rush"].Flag = true;
        answers["reason"].Text = "Broken.";
        var errors = answers.Validate(fields, today: today).Select(e => e.Message).ToList();
        Assert.Equal(["Start date must be March 10, 2027 or later.", "Reason must be 20 characters or more."], errors);
        answers["rush"].Flag = false;
        Assert.Equal(["start"], answers.Validate(fields, today: today).Select(e => e.Key));

        // A hinted choice stays radios, its hint under it.
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        var form = Render<DynamicProbe>(p => p.Add(f => f.Shown, fields));
        Assert.Contains("For most roles.", form.Find(".ib-dynamic-field[data-ib-key=laptop]").TextContent);
        Assert.Equal(["Start date: its default \"someday\" isn't an answer it can have."], DynamicField.Problems([fields[0] with { Default = "someday" }]));
    }
}
