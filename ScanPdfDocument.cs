using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

internal static class ScanPdfDocument
{
    public static byte[] Generate(byte[] imageBytes)
    {
        using var stream = new MemoryStream(imageBytes);
        using var image = System.Drawing.Image.FromStream(stream);
        // Preserve the cropped image aspect ratio instead of placing it back on A4.
        // Normalize physical size only; no image pixels are added or removed here.
        float scale = 595.276f / Math.Max(image.Width, image.Height);
        float width = image.Width * scale, height = image.Height * scale;
        return Document.Create(container => container.Page(page =>
        {
            page.Size(new PageSize(width, height));
            page.Margin(0);
            page.Content().Image(imageBytes)
                .WithCompressionQuality(ImageCompressionQuality.VeryHigh)
                .WithRasterDpi(400).FitArea();
        })).GeneratePdf();
    }
}
