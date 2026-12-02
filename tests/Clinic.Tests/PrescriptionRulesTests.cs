using Clinic.Application.Prescriptions;
using Clinic.Domain.Models;
using Xunit;

namespace Clinic.Tests;

public sealed class PrescriptionRulesTests
{
    [Fact]
    public void PrescriptionRequiresAtLeastOneItem()
    {
        Assert.Throws<ArgumentException>(() => PrescriptionRules.ValidateItems([]));
    }

    [Fact]
    public void MedicationNameAndClinicianEnteredDoseAreRequired()
    {
        Assert.Throws<ArgumentException>(() =>
            PrescriptionRules.ValidateItems([new PrescriptionItemDraft { MedicationName = "", Dose = "10 mg" }]));
        Assert.Throws<ArgumentException>(() =>
            PrescriptionRules.ValidateItems([new PrescriptionItemDraft { MedicationName = "Medicine", Dose = "" }]));
    }

    [Fact]
    public void ValidPrescriptionTextIsTrimmedAndRetainedWithoutClinicalInference()
    {
        var result = PrescriptionRules.ValidateItems([
            new PrescriptionItemDraft
            {
                MedicationName = "  Example medicine  ",
                Dose = "  As entered by doctor  ",
                Route = " Oral ",
                Frequency = " Once daily ",
                Duration = " Seven days ",
                Instructions = " Test-only instruction "
            }
        ]);
        Assert.Single(result);
        Assert.Equal("Example medicine", result[0].MedicationName);
        Assert.Equal("As entered by doctor", result[0].Dose);
        Assert.Equal("Oral", result[0].Route);
        Assert.Equal("Once daily", result[0].Frequency);
        Assert.Equal("Seven days", result[0].Duration);
        Assert.Equal("Test-only instruction", result[0].Instructions);
    }
}
