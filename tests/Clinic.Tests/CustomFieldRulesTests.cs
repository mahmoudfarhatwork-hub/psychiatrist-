using System.Text.Json;
using Clinic.Application.CustomFields;
using Xunit;

namespace Clinic.Tests;

public sealed class CustomFieldRulesTests
{
    [Fact]
    public void RequiredBlankValueIsRejected()
    {
        Assert.Throws<ArgumentException>(() => CustomFieldRules.NormalizeValue("Text", " ", required: true));
    }

    [Fact]
    public void OptionalBlankValueIsStoredAsExplicitNull()
    {
        Assert.Equal("null", CustomFieldRules.NormalizeValue("Text", "", required: false));
    }

    [Fact]
    public void TextIsTrimmedAndStoredAsJsonString()
    {
        var json = CustomFieldRules.NormalizeValue("Text", "  value  ", required: true);
        Assert.Equal("value", JsonSerializer.Deserialize<string>(json));
        Assert.Equal("value", CustomFieldRules.ToEditorValue("Text", json));
    }

    [Fact]
    public void NumberIsStoredAsJsonNumber()
    {
        var json = CustomFieldRules.NormalizeValue("Number", "123.45", required: true);
        Assert.Equal(123.45m, JsonSerializer.Deserialize<decimal>(json));
        Assert.Equal("123.45", CustomFieldRules.ToEditorValue("Number", json));
    }

    [Fact]
    public void DateMustUseIsoLocalDateFormat()
    {
        var json = CustomFieldRules.NormalizeValue("Date", "2026-12-02", required: true);
        Assert.Equal("2026-12-02", JsonSerializer.Deserialize<string>(json));
        Assert.Throws<ArgumentException>(() => CustomFieldRules.NormalizeValue("Date", "02/12/2026", required: true));
    }

    [Fact]
    public void BooleanAcceptsOnlyTrueOrFalse()
    {
        var json = CustomFieldRules.NormalizeValue("Boolean", "false", required: true);
        Assert.Equal(false, JsonSerializer.Deserialize<bool>(json));
        Assert.Throws<ArgumentException>(() => CustomFieldRules.NormalizeValue("Boolean", "ربما", required: true));
    }
}
