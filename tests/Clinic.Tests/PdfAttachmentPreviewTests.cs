using System.Security.Cryptography;
using System.Text;
using Clinic.Desktop.Views;
using Xunit;

namespace Clinic.Tests;

public sealed class PdfAttachmentPreviewTests
{
    [Fact]
    public async Task RejectsNonPdfPayloadAndClearsDecryptedBuffer()
    {
        var payload = Encoding.UTF8.GetBytes("not a PDF document");

        await Assert.ThrowsAsync<InvalidDataException>(
            () => PdfAttachmentPreviewWindow.CreateAsync("invalid.pdf", payload));

        Assert.All(payload, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task RejectsEmptyPayloadAndClearsBuffer()
    {
        var payload = Array.Empty<byte>();

        await Assert.ThrowsAsync<InvalidDataException>(
            () => PdfAttachmentPreviewWindow.CreateAsync("empty.pdf", payload));

        Assert.Empty(payload);
    }
}
