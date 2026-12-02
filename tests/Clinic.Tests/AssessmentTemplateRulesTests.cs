using System.Text.Json;
using Clinic.Application.Assessments;
using Clinic.Domain.Models;
using Xunit;

namespace Clinic.Tests;

public sealed class AssessmentTemplateRulesTests
{
    [Fact]
    public void TemplateRequiresAtLeastOneQuestion()
    {
        Assert.Throws<ArgumentException>(() =>
            AssessmentTemplateRules.ValidateTemplate("تقييم أولي", null, null, []));
    }

    [Fact]
    public void ChoiceQuestionRequiresDistinctOptions()
    {
        var draft = new AssessmentQuestionDraft
        {
            Prompt = "اختر إجابة",
            AnswerType = "SingleChoice",
            OptionsText = "نعم\nنعم"
        };
        Assert.Throws<ArgumentException>(() =>
            AssessmentTemplateRules.ValidateTemplate("قالب", null, null, [draft]));
    }

    [Fact]
    public void NumberAnswerIsSavedAsJsonNumber()
    {
        var question = new AssessmentQuestion(Guid.NewGuid(), Guid.NewGuid(), "عدد", "Number", [], 0);
        var json = AssessmentTemplateRules.NormalizeAnswer(question, "12.5");
        Assert.Equal(12.5m, JsonSerializer.Deserialize<decimal>(json));
    }

    [Fact]
    public void ChoiceAnswerMustBelongToTheTemplateVersion()
    {
        var question = new AssessmentQuestion(Guid.NewGuid(), Guid.NewGuid(), "اختيار", "SingleChoice", ["أ", "ب"], 0);
        var normalized = AssessmentTemplateRules.NormalizeAnswer(question, "أ");
        Assert.Equal("أ", JsonSerializer.Deserialize<string>(normalized));
        Assert.Throws<ArgumentException>(() => AssessmentTemplateRules.NormalizeAnswer(question, "ج"));
    }

    [Fact]
    public void BooleanAnswerIsNormalizedAndInvalidValuesAreRejected()
    {
        var question = new AssessmentQuestion(Guid.NewGuid(), Guid.NewGuid(), "إجابة", "Boolean", [], 0);
        Assert.Equal("true", AssessmentTemplateRules.NormalizeAnswer(question, "true"));
        Assert.Throws<ArgumentException>(() => AssessmentTemplateRules.NormalizeAnswer(question, "ربما"));
    }
}
