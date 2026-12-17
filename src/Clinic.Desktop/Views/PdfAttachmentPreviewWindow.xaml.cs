using Clinic.Desktop.Localization;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Clinic.Desktop.Views;

/// <summary>
/// Renders one PDF page at a time from an encrypted attachment into memory.
/// No plaintext PDF or rendered page is written to disk.
/// </summary>
public partial class PdfAttachmentPreviewWindow : Window
{
    private const int MaxPdfBytes = 50 * 1024 * 1024;
    private const uint MaxPages = 500;
    private const ulong MaxRenderedPageBytes = 32UL * 1024 * 1024;
    private const uint MaxRenderWidth = 1600;
    private const uint MaxRenderHeight = 2000;

    private readonly PdfDocument _document;
    private readonly InMemoryRandomAccessStream _pdfStream;
    private int _pageIndex;
    private bool _isRendering;
    private bool _isClosed;

    private PdfAttachmentPreviewWindow(string displayName, PdfDocument document, InMemoryRandomAccessStream stream)
    {
        InitializeComponent();
        _document = document;
        _pdfStream = stream;
        DocumentTitleText.Text = displayName;
        PageText.Text = LocalizationManager.Format($"صفحة {1} من {_document.PageCount}");
        UpdateNavigation();
    }

    /// <summary>
    /// Consumes the decrypted source buffer: it is zeroed as soon as the bytes are copied
    /// into the in-memory WinRT stream, and also on every validation or loading failure.
    /// </summary>
    public static async Task<PdfAttachmentPreviewWindow> CreateAsync(string displayName, byte[] pdfBytes)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        var stream = new InMemoryRandomAccessStream();
        InMemoryRandomAccessStream? ownedStream = stream;
        PdfDocument? document = null;
        try
        {
            if (pdfBytes.Length is <= 0 or > MaxPdfBytes)
                throw new InvalidDataException(LocalizationManager.Translate("حجم ملف PDF خارج الحدود المسموح بها للمعاينة."));

            if (pdfBytes.Length < 5 ||
                pdfBytes[0] != (byte)'%' ||
                pdfBytes[1] != (byte)'P' ||
                pdfBytes[2] != (byte)'D' ||
                pdfBytes[3] != (byte)'F' ||
                pdfBytes[4] != (byte)'-')
                throw new InvalidDataException(LocalizationManager.Translate("محتوى المرفق لا يحمل ترويسة PDF صحيحة."));

            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(pdfBytes);
                var storedBytes = await writer.StoreAsync();
                if (storedBytes != (uint)pdfBytes.Length)
                    throw new IOException(LocalizationManager.Translate("لم يتم نسخ ملف PDF كاملًا إلى الذاكرة."));
                writer.DetachStream();
            }
            if (stream.Size != (ulong)pdfBytes.Length)
                throw new IOException(LocalizationManager.Translate("حجم نسخة PDF في الذاكرة لا يطابق حجم الملف الأصلي."));

            // The in-memory stream now owns the bytes needed by the PDF decoder.
            // Do not keep a second plaintext copy alive during parsing or page rendering.
            CryptographicOperations.ZeroMemory(pdfBytes);

            stream.Seek(0);
            document = await PdfDocument.LoadFromStreamAsync(stream);
            if (document.IsPasswordProtected)
                throw new InvalidDataException(LocalizationManager.Translate("ملفات PDF المحمية بكلمة مرور غير مدعومة للمعاينة الداخلية."));
            if (document.PageCount is 0 or > MaxPages)
                throw new InvalidDataException(LocalizationManager.Format($"عدد صفحات PDF يجب أن يكون بين 1 و{MaxPages}."));

            var window = new PdfAttachmentPreviewWindow(displayName, document, stream);
            document = null;
            ownedStream = null;
            await window.RenderCurrentPageAsync();
            return window;
        }
        catch
        {
            document?.Dispose();
            ownedStream?.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pdfBytes);
        }
    }

    private async Task RenderCurrentPageAsync()
    {
        if (_isRendering || _isClosed)
            return;

        _isRendering = true;
        UpdateNavigation();
        StatusText.Text = LocalizationManager.Translate("جارٍ فك تشفير الصفحة وعرضها في الذاكرة...");
        try
        {
            using var page = _document.GetPage(checked((uint)_pageIndex));
            var pageSize = page.Size;
            if (!double.IsFinite(pageSize.Width) || !double.IsFinite(pageSize.Height) ||
                pageSize.Width <= 0 || pageSize.Height <= 0)
                throw new InvalidDataException(LocalizationManager.Translate("أبعاد صفحة PDF غير صالحة."));

            var scale = Math.Min(MaxRenderWidth / pageSize.Width, MaxRenderHeight / pageSize.Height);
            if (!double.IsFinite(scale) || scale <= 0)
                throw new InvalidDataException(LocalizationManager.Translate("مقياس عرض صفحة PDF خارج الحدود الصالحة."));

            var scaledWidth = pageSize.Width * scale;
            var scaledHeight = pageSize.Height * scale;
            if (!double.IsFinite(scaledWidth) || !double.IsFinite(scaledHeight) ||
                scaledWidth <= 0 || scaledHeight <= 0)
                throw new InvalidDataException(LocalizationManager.Translate("أبعاد صفحة PDF بعد التحجيم غير صالحة."));

            var destinationWidth = checked((uint)Math.Clamp(
                (int)Math.Round(scaledWidth), 1, (int)MaxRenderWidth));
            var destinationHeight = checked((uint)Math.Clamp(
                (int)Math.Round(scaledHeight), 1, (int)MaxRenderHeight));

            var options = new PdfPageRenderOptions
            {
                DestinationWidth = destinationWidth,
                DestinationHeight = destinationHeight,
                BitmapEncoderId = BitmapEncoder.PngEncoderId
            };

            using var renderedStream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(renderedStream, options);
            if (renderedStream.Size is 0 or > MaxRenderedPageBytes)
                throw new InvalidDataException(LocalizationManager.Translate("حجم الصفحة الناتجة أكبر من حد المعاينة الآمن."));

            renderedStream.Seek(0);
            using var reader = new DataReader(renderedStream.GetInputStreamAt(0));
            var byteCount = checked((uint)renderedStream.Size);
            var loadedBytes = await reader.LoadAsync(byteCount);
            if (loadedBytes != byteCount)
                throw new EndOfStreamException(LocalizationManager.Translate("انتهى تدفق بيانات صفحة PDF قبل اكتمال القراءة."));

            var imageBytes = new byte[checked((int)byteCount)];
            try
            {
                reader.ReadBytes(imageBytes);
                using var imageStream = new MemoryStream(imageBytes, writable: false);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = imageStream;
                bitmap.EndInit();
                bitmap.Freeze();
                PdfPageImage.Source = bitmap;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(imageBytes);
            }

            PageText.Text = LocalizationManager.Format($"صفحة {_pageIndex + 1} من {_document.PageCount}");
            StatusText.Text = LocalizationManager.Translate("تم عرض الصفحة من الذاكرة. لم يُنشأ ملف PDF أو صورة مؤقتة على القرص.");
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationManager.Translate("تعذرت معاينة صفحة PDF.");
            MessageBox.Show(
                LocalizationManager.Format($"تعذر عرض الصفحة الحالية.\n{ex.GetType().Name}"),
                LocalizationManager.Translate("خطأ في معاينة PDF"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _isRendering = false;
            UpdateNavigation();
        }
    }

    private void UpdateNavigation()
    {
        PreviousPageButton.IsEnabled = !_isRendering && !_isClosed && _pageIndex > 0;
        NextPageButton.IsEnabled = !_isRendering && !_isClosed &&
                                   _pageIndex + 1 < _document.PageCount;
        PageText.Text = LocalizationManager.Format($"صفحة {_pageIndex + 1} من {_document.PageCount}");
    }

    private async void PreviousPage_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex <= 0 || _isRendering)
            return;
        _pageIndex--;
        await RenderCurrentPageAsync();
    }

    private async void NextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex + 1 >= _document.PageCount || _isRendering)
            return;
        _pageIndex++;
        await RenderCurrentPageAsync();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e) => UpdateNavigation();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isRendering)
        {
            e.Cancel = true;
            StatusText.Text = LocalizationManager.Translate("انتظر انتهاء عرض الصفحة الحالية قبل إغلاق المستند.");
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        PdfPageImage.Source = null;
        _document.Dispose();
        _pdfStream.Dispose();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
