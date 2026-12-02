using System.Globalization;
using System.Text.Json;
using Clinic.Domain.Models;

namespace Clinic.Application.Assessments;

/// <summary>
/// Validates user-authored assessment templates and manual answers.
/// This module never diagnoses, recommends treatment, or calculates clinical scores.
/// </summary>
public static class AssessmentTemplateRules
{
    private static readonly HashSet<string> AllowedAnswerTypes = new(StringComparer.Ordinal)
    {
        "Text", "Number", "Boolean", "SingleChoice"
    };

    public static IReadOnlyList<AssessmentQuestionDraft> ValidateTemplate(
        string name,
        string? description,
        string? scoringMethod,
        IEnumerable<AssessmentQuestionDraft> questions)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
            throw new ArgumentException("اسم قالب التقييم مطلوب وبحد أقصى 120 حرفًا.", nameof(name));
        if ((description?.Length ?? 0) > 2000)
            throw new ArgumentException("وصف القالب يتجاوز 2000 حرف.", nameof(description));
        if ((scoringMethod?.Length ?? 0) > 500)
            throw new ArgumentException("ملاحظات طريقة التصحيح تتجاوز 500 حرف.", nameof(scoringMethod));
        ArgumentNullException.ThrowIfNull(questions);

        var source = questions.ToArray();
        if (source.Length is < 1 or > 100)
            throw new ArgumentException("يجب أن يحتوي القالب على سؤال واحد على الأقل وبحد أقصى 100 سؤال.", nameof(questions));

        var validated = new List<AssessmentQuestionDraft>(source.Length);
        foreach (var question in source)
        {
            if (question is null || string.IsNullOrWhiteSpace(question.Prompt) || question.Prompt.Trim().Length > 500)
                throw new ArgumentException("كل سؤال مطلوب وبحد أقصى 500 حرف.", nameof(questions));

            var answerType = question.AnswerType?.Trim() ?? string.Empty;
            if (!AllowedAnswerTypes.Contains(answerType))
                throw new ArgumentException("نوع الإجابة غير مدعوم. الأنواع: Text, Number, Boolean, SingleChoice.", nameof(questions));

            var options = ParseOptions(question.OptionsText);
            if (answerType == "SingleChoice")
            {
                if (options.Length is < 2 or > 20)
                    throw new ArgumentException("سؤال الاختيار الواحد يحتاج من خيارين إلى 20 خيارًا.", nameof(questions));
                if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Length)
                    throw new ArgumentException("لا يمكن تكرار خيارات الإجابة في السؤال نفسه.", nameof(questions));
            }
            else if (options.Length != 0)
            {
                throw new ArgumentException("أدخل الخيارات فقط عند اختيار نوع الإجابة SingleChoice.", nameof(questions));
            }

            validated.Add(new AssessmentQuestionDraft
            {
                Prompt = question.Prompt.Trim(),
                AnswerType = answerType,
                OptionsText = string.Join(Environment.NewLine, options)
            });
        }

        return validated;
    }

    public static string NormalizeAnswer(AssessmentQuestion question, string? rawAnswer)
    {
        ArgumentNullException.ThrowIfNull(question);
        var value = rawAnswer?.Trim() ?? string.Empty;
        if (value.Length == 0)
            throw new ArgumentException("يجب إدخال إجابة لكل سؤال.", nameof(rawAnswer));

        return question.AnswerType switch
        {
            "Text" when value.Length <= 10000 => JsonSerializer.Serialize(value),
            "Text" => throw new ArgumentException("الإجابة النصية تتجاوز 10000 حرف.", nameof(rawAnswer)),
            "Number" when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                         && Math.Abs(number) <= 1_000_000_000m => JsonSerializer.Serialize(number),
            "Number" => throw new ArgumentException("أدخل رقمًا صحيحًا أو عشريًا صالحًا.", nameof(rawAnswer)),
            "Boolean" when bool.TryParse(value, out var boolean) => JsonSerializer.Serialize(boolean),
            "Boolean" => throw new ArgumentException("إجابة نعم/لا غير صالحة.", nameof(rawAnswer)),
            "SingleChoice" when question.Options.Contains(value, StringComparer.Ordinal) => JsonSerializer.Serialize(value),
            "SingleChoice" => throw new ArgumentException("الإجابة المختارة ليست ضمن خيارات إصدار القالب الحالي.", nameof(rawAnswer)),
            _ => throw new InvalidOperationException("نوع الإجابة في القالب غير معروف.")
        };
    }

    private static string[] ParseOptions(string? optionsText) =>
        (optionsText ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(option => option.Trim())
            .Where(option => option.Length > 0)
            .ToArray();
}
