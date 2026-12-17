using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Clinic.Desktop.Localization;
using Xunit;

namespace Clinic.Tests;

public sealed class LocalizationCatalogTests
{
    [Fact]
    public void EveryCatalogKeyIsUniqueAndMatchesItsArabicSource()
    {
        var field = typeof(LocalizationManager).GetField(
            "Phrases",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(field);

        var catalog = Assert.IsAssignableFrom<
            IReadOnlyDictionary<string, (string Arabic, string English)>>(
                field!.GetValue(null));

        Assert.NotEmpty(catalog);

        foreach (var (key, phrase) in catalog)
        {
            Assert.False(string.IsNullOrWhiteSpace(phrase.Arabic));
            Assert.False(string.IsNullOrWhiteSpace(phrase.English));
            Assert.Equal(LocalizationManager.Hash(phrase.Arabic), key);
        }
    }

    [Fact]
    public void ArabicAndEnglishCatalogEntriesHaveMatchingFormatArgumentIndexes()
    {
        var field = typeof(LocalizationManager).GetField(
            "Phrases",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(field);

        var catalog = Assert.IsAssignableFrom<
            IReadOnlyDictionary<string, (string Arabic, string English)>>(
                field!.GetValue(null));

        foreach (var phrase in catalog.Values)
        {
            var arabicIndexes = GetFormatIndexes(phrase.Arabic);
            var englishIndexes = GetFormatIndexes(phrase.English);

            Assert.Equal(arabicIndexes, englishIndexes);
        }
    }

    private static string[] GetFormatIndexes(string value) =>
        Regex.Matches(value, @"\{(\d+)(?:[^}]*)\}")
            .Select(match => match.Groups[1].Value)
            .OrderBy(index => int.Parse(index, CultureInfo.InvariantCulture))
            .ToArray();
}
