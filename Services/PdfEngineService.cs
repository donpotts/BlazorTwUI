#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BlazorTwUI.Models;
using BlazorTwUI.Services;

namespace BlazorTwUI.Services;

/// <summary>
/// Cross-platform, high-performance pure C# PDF engine.
/// 100% Zero-Dependency, Free Distribution under MIT License.
/// Supports generation, flattening, multi-document combination, diagonal watermarking,
/// legal Bates numbering sequences, cryptographic SHA-256 attestation, and Minimal API integration.
/// </summary>
#if MYUI_PDF
internal static partial class PdfEngineService
#else
public static partial class PdfEngineService
#endif
{
    /// <summary>
    /// Generates raw binary PDF 1.4 stream from a document model.
    /// </summary>
    public static byte[] GeneratePdfBytes(PdfContractDocument doc, bool isFlattened = false) =>
        GeneratePdfBytes(doc, isFlattened, null);

    public static byte[] GeneratePdfBytes(PdfContractDocument doc, bool isFlattened, int? maxPages)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return GeneratePdfBytesInvariant(doc, isFlattened, maxPages);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    private static byte[] GeneratePdfBytesInvariant(PdfContractDocument doc, bool isFlattened, int? maxPages)
    {
        if (maxPages is <= 0) throw new ArgumentOutOfRangeException(nameof(maxPages));
        using var ms = new MemoryStream();
        var objectOffsets = new List<long>();

        void WriteAscii(string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            ms.Write(bytes, 0, bytes.Length);
        }

        // 1. Header (PDF 1.4 with binary marker for 8-bit stream safety)
        WriteAscii("%PDF-1.4\n");
        ms.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

        var pages = LayoutPages(doc, maxPages);
        int totalPages = pages.Count;

        // Calculate dynamic object numbers:
        // Obj 1: Catalog
        // Obj 2: Pages container
        // Obj 3.. (Pages & Content streams: 2 objects per page)
        // Font objects follow pages
        int firstFontObj = 3 + totalPages * 2;
        int fontHelveticaObj = firstFontObj;
        int fontHelveticaBoldObj = firstFontObj + 1;
        int fontTimesObj = firstFontObj + 2;
        int fontTimesBoldItalicObj = firstFontObj + 3;
        int fontCourierObj = firstFontObj + 4;
        int extGStateObj = firstFontObj + 5;
        int infoObj = firstFontObj + 6;

        // Obj 1: Catalog
        objectOffsets.Add(ms.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // Obj 2: Pages container
        objectOffsets.Add(ms.Position);
        var kids = string.Join(" ", Enumerable.Range(0, totalPages).Select(i => $"{(3 + i * 2)} 0 R"));
        WriteAscii($"2 0 obj\n<< /Type /Pages /Kids [ {kids} ] /Count {totalPages} >>\nendobj\n");

        // Page Objects & Content Streams
        for (int i = 0; i < totalPages; i++)
        {
            var layout = pages[i];
            var pageModel = layout.Page;
            var pageFields = layout.Fields;
            var dims = PdfPageDimensions.FromPageSize(pageModel.PageSize != PdfPageSize.Letter ? pageModel.PageSize : doc.DefaultPageSize);

            string pageContent = BuildPageContentStream(doc, layout, i + 1, totalPages, dims, isFlattened || doc.IsFlattened);
            byte[] streamBytes = Encoding.UTF8.GetBytes(pageContent);

            int pageObjNum = 3 + i * 2;
            int contentObjNum = pageObjNum + 1;

            // Page Object
            objectOffsets.Add(ms.Position);
            string resources = $"/Font << /F1 {fontHelveticaObj} 0 R /F2 {fontHelveticaBoldObj} 0 R /F3 {fontTimesObj} 0 R /F4 {fontTimesBoldItalicObj} 0 R /F5 {fontCourierObj} 0 R >> /ExtGState << /GSWatermark {extGStateObj} 0 R >>";
            WriteAscii($"{pageObjNum} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 {dims.Width:F2} {dims.Height:F2} ] /Contents {contentObjNum} 0 R /Resources << {resources} >> >>\nendobj\n");

            // Content Stream Object
            objectOffsets.Add(ms.Position);
            WriteAscii($"{contentObjNum} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            ms.Write(streamBytes, 0, streamBytes.Length);
            WriteAscii("\nendstream\nendobj\n");
        }

        // Font F1: Helvetica (Body)
        objectOffsets.Add(ms.Position);
        WriteAscii($"{fontHelveticaObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        // Font F2: Helvetica-Bold (Headings & Badges)
        objectOffsets.Add(ms.Position);
        WriteAscii($"{fontHelveticaBoldObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        // Font F3: Times-Roman (Formal Legal Text)
        objectOffsets.Add(ms.Position);
        WriteAscii($"{fontTimesObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>\nendobj\n");

        // Font F4: Times-BoldItalic (Signatures & Script Calligraphy)
        objectOffsets.Add(ms.Position);
        WriteAscii($"{fontTimesBoldItalicObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Times-BoldItalic /Encoding /WinAnsiEncoding >>\nendobj\n");

        // Font F5: Courier (Monospace Bates & Fingerprints)
        objectOffsets.Add(ms.Position);
        WriteAscii($"{fontCourierObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>\nendobj\n");

        // ExtGState Object: Alpha Transparency & Multiply Blend Mode for seamless watermark blending
        objectOffsets.Add(ms.Position);
        double wmOpacity = (doc.Watermark != null && doc.Watermark.Opacity > 0) ? doc.Watermark.Opacity : 0.12;
        string wmBlend = (doc.Watermark != null && !string.IsNullOrWhiteSpace(doc.Watermark.BlendMode)) ? doc.Watermark.BlendMode : "Multiply";
        WriteAscii($"{extGStateObj} 0 obj\n<< /Type /ExtGState /ca {wmOpacity:F2} /CA {wmOpacity:F2} /BM /{wmBlend} >>\nendobj\n");

        // Info Object: Metadata
        objectOffsets.Add(ms.Position);
        string creationDate = $"D:{DateTime.UtcNow:yyyyMMddHHmmss}Z";
        WriteAscii($"{infoObj} 0 obj\n<< /Title ({EscapePdfText(doc.Title)}) /Author ({EscapePdfText(doc.Author)}) /Subject ({EscapePdfText(doc.Subject)}) /Keywords ({EscapePdfText(doc.Keywords)}) /Creator ({EscapePdfText(doc.Creator)}) /CreationDate ({creationDate}) /ModDate ({creationDate}) >>\nendobj\n");

        // Cross-Reference Table
        long xrefOffset = ms.Position;
        int totalObjs = objectOffsets.Count;
        WriteAscii($"xref\n0 {totalObjs + 1}\n0000000000 65535 f \n");
        for (int i = 0; i < totalObjs; i++)
        {
            WriteAscii($"{objectOffsets[i]:D10} 00000 n \n");
        }

        // Trailer
        WriteAscii($"trailer\n<< /Size {totalObjs + 1} /Root 1 0 R /Info {infoObj} 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return ms.ToArray();
    }

    /// <summary>
    /// Generates Base64 encoded PDF string for client-side transport.
    /// </summary>
    public static string GeneratePdfBase64(PdfContractDocument doc, bool isFlattened = false)
    {
        return Convert.ToBase64String(GeneratePdfBytes(doc, isFlattened));
    }

    /// <summary>
    /// Combines multiple document definitions into a single multi-page unified PDF document.
    /// </summary>
    public static PdfContractDocument CombineDocuments(IEnumerable<PdfContractDocument> docs, string title = "Merged Legal Portfolio", bool applyContinuousBates = true, string batesPrefix = "PORTFOLIO-")
    {
        var combined = new PdfContractDocument
        {
            DocumentId = $"COMB-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
            Title = title,
            ContractType = "Combined Portfolio Instrument",
            EffectiveDate = DateTime.UtcNow.Date,
            Status = "Combined Document"
        };

        int globalPage = 1;
        foreach (var srcDoc in docs)
        {
            foreach (var page in srcDoc.Pages)
            {
                var newPage = new PdfContractPage
                {
                    PageNumber = globalPage,
                    Title = string.IsNullOrWhiteSpace(page.Title) ? srcDoc.Title : page.Title,
                    Subtitle = string.IsNullOrWhiteSpace(page.Subtitle) ? $"Source: {srcDoc.DocumentId}" : page.Subtitle,
                    PageSize = page.PageSize,
                    Sections = new List<PdfContractSection>(page.Sections)
                };
                combined.Pages.Add(newPage);

                // Transfer fields re-mapped to new global page number
                var pageFields = srcDoc.Fields.Where(f => f.Page == page.PageNumber).ToList();
                foreach (var f in pageFields)
                {
                    combined.Fields.Add(new PdfContractField
                    {
                        Id = f.Id,
                        Type = f.Type,
                        Label = f.Label,
                        SignerRole = f.SignerRole,
                        Page = globalPage,
                        X = f.X,
                        Y = f.Y,
                        Width = f.Width,
                        Height = f.Height,
                        Value = f.Value,
                        IsRequired = f.IsRequired,
                        IsReadOnly = f.IsReadOnly,
                        SignedAt = f.SignedAt,
                        SignerName = f.SignerName,
                        SignatureStyle = f.SignatureStyle,
                        Placeholder = f.Placeholder
                    });
                }
                globalPage++;
            }
        }

        if (applyContinuousBates)
        {
            combined.BatesNumbering = new PdfBatesOptions
            {
                Enabled = true,
                Prefix = batesPrefix,
                StartNumber = 1,
                Digits = 6,
                Position = BatesPosition.BottomRight
            };
        }

        return combined;
    }

    /// <summary>
    /// Permanently flattens active form fields, burning them into immutable vector graphics.
    /// </summary>
    public static void FlattenDocument(PdfContractDocument doc)
    {
        doc.IsFlattened = true;
        doc.IsReadOnly = true;
        doc.FlattenedAtUtc = DateTime.UtcNow;
        doc.FlattenedContentStreamId = $"STRM-FLAT-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        var payloadToHash = $"{doc.DocumentId}:{doc.Title}:{doc.FlattenedAtUtc:O}:{doc.Fields.Count}:FLATTENED";
        using var sha = SHA256.Create();
        var hashBytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payloadToHash));
        doc.FlattenedHash = Convert.ToHexString(hashBytes).ToLowerInvariant();
        if (string.IsNullOrEmpty(doc.Sha256Fingerprint))
        {
            doc.Sha256Fingerprint = doc.FlattenedHash;
        }

        doc.Status = "Flattened & Merged";
    }

    // =========================================================================
    // CONTENT STREAM BUILDER
    // =========================================================================
    private sealed class PageLayout(PdfContractPage page, List<PdfContractField> fields)
    {
        public PdfContractPage Page { get; } = page;
        public List<PdfContractField> Fields { get; } = fields;
        public List<(string Text, double Y, bool Heading)> Lines { get; } = new();
        public double EndY { get; set; }
    }

    public static int GetRenderedPageCount(PdfContractDocument doc) => LayoutPages(doc).Count;

    private static int CardLabelLimit(double cardWidth) => Math.Min(28, (int)((cardWidth - 20) / 7.35));

    private static int CardValueLimit(PdfContractField field, double cardWidth) =>
        Math.Min(36, (int)((cardWidth - 24) /
            (field.Type == PdfFieldType.SignHere || field.Type == PdfFieldType.InitialHere ? 14.7 : 9.45)));

    private static bool FieldNeedsDetails(PdfContractField field, double pageWidth)
    {
        double cardWidth = (pageWidth - 130) / 2;
        return (field.Label?.Length ?? 0) > CardLabelLimit(cardWidth) ||
               (field.Value?.Length ?? 0) > CardValueLimit(field, cardWidth) ||
               (field.Type == PdfFieldType.Checkbox &&
                WrapText((string.IsNullOrWhiteSpace(field.Placeholder) ? field.Label : field.Placeholder) ?? "",
                    (int)((cardWidth - 36) / 7.56)).Count > 3);
    }

    private static List<PageLayout> LayoutPages(PdfContractDocument doc, int? maxPages = null)
    {
        const int fieldsPerPage = 14;
        var result = new List<PageLayout>();
        var sourcePages = doc.Pages.Count == 0
            ? new List<PdfContractPage> { new() { PageNumber = 1, Title = doc.Title } }
            : doc.Pages;

        for (int pageIndex = 0; pageIndex < sourcePages.Count; pageIndex++)
        {
            var page = sourcePages[pageIndex];
            var fields = doc.Fields.Where(f => f.Page == pageIndex + 1).ToList();
            var dims = PdfPageDimensions.FromPageSize(page.PageSize != PdfPageSize.Letter ? page.PageSize : doc.DefaultPageSize);
            PageLayout layout = null!;
            double y = 0;
            double minY = 0;

            void NewPage(List<PdfContractField> pageFields)
            {
                if (maxPages.HasValue && result.Count >= maxPages.Value)
                    throw new ArgumentException("The document exceeds the page limit.", nameof(doc));
                layout = new PageLayout(page, pageFields);
                result.Add(layout);
                y = dims.Height - 109;
                bool footer = doc.IsSealed || doc.IsFlattened || !string.IsNullOrEmpty(doc.AuditStampText);
                bool batesBottom = doc.BatesNumbering != null && doc.BatesNumbering.Enabled &&
                    (doc.BatesNumbering.Position == BatesPosition.BottomRight ||
                     doc.BatesNumbering.Position == BatesPosition.BottomCenter ||
                     doc.BatesNumbering.Position == BatesPosition.BottomLeft);
                double cardBottom = footer ? (batesBottom ? 36 : 26) + 44 + 18 : 36;
                int rows = (pageFields.Count + 1) / 2;
                minY = (pageFields.Count > 0 || (doc.ShowFieldSectionOnEmptyPages && !string.IsNullOrWhiteSpace(doc.FieldSectionTitle)))
                    ? cardBottom + 44 + Math.Max(0, rows - 1) * 56 + 14 + 16
                    : cardBottom + 16;
                layout.EndY = y;
            }

            void AddLine(string text, bool heading)
            {
                if (y < minY + (heading ? 13 : 0)) NewPage(new List<PdfContractField>());
                layout.Lines.Add((text, y, heading));
                y -= heading ? 13 : 11;
                layout.EndY = y;
            }

            NewPage(fields.Take(fieldsPerPage).ToList());
            if (page.Title.Length > (int)((dims.Width - 100) / 15.75))
            {
                foreach (var line in WrapText(page.Title.ToUpperInvariant(), (int)((dims.Width - 100) / 9.66)))
                    AddLine(line, true);
                y -= 5;
                layout.EndY = y;
            }
            if (!string.IsNullOrWhiteSpace(page.Subtitle))
            {
                foreach (var line in WrapText(page.Subtitle, (int)((dims.Width - 100) / 8.715)))
                    AddLine(line, false);
                y -= 5;
                layout.EndY = y;
            }
            foreach (var section in page.Sections)
            {
                var headingLines = WrapText(section.Heading.ToUpperInvariant(), (int)((dims.Width - 100) / 9.66));
                if (headingLines.Count == 0) AddLine("", true);
                foreach (var heading in headingLines) AddLine(heading, true);
                foreach (var paragraph in section.Paragraphs)
                {
                    foreach (var line in WrapText(paragraph, (int)((dims.Width - 100) / 8.715)))
                        AddLine(line, false);
                    y -= 3;
                    layout.EndY = y;
                }
                y -= 5;
                layout.EndY = y;
            }

            foreach (var field in fields.Where(f => FieldNeedsDetails(f, dims.Width)))
            {
                AddLine("FIELD DETAILS", true);
                foreach (var line in WrapText(field.Label, (int)((dims.Width - 100) / 8.715)))
                    AddLine(line, false);
                if (!string.IsNullOrWhiteSpace(field.Value))
                    foreach (var line in WrapText(field.Value, (int)((dims.Width - 100) / 8.715)))
                        AddLine(line, false);
                if (!string.IsNullOrWhiteSpace(field.Placeholder))
                    foreach (var line in WrapText(field.Placeholder, (int)((dims.Width - 100) / 8.715)))
                        AddLine(line, false);
                y -= 5;
                layout.EndY = y;
            }

            for (int offset = fieldsPerPage; offset < fields.Count; offset += fieldsPerPage)
                NewPage(fields.Skip(offset).Take(fieldsPerPage).ToList());
        }

        return result;
    }

    private static string BuildPageContentStream(
        PdfContractDocument doc,
        PageLayout layout,
        int pageNumber,
        int totalPages,
        PdfPageDimensions dims,
        bool isFlattened)
    {
        var page = layout.Page;
        var fields = layout.Fields;
        var sb = new StringBuilder();
        double pw = dims.Width;
        double ph = dims.Height;

        // 1. BACKGROUND WATERMARK (if underlay mode requested)
        if (doc.Watermark != null && doc.Watermark.Enabled && !string.IsNullOrWhiteSpace(doc.Watermark.Text) && !doc.Watermark.AsOverlay)
        {
            AppendWatermarkStream(sb, doc.Watermark, pw, ph);
        }

        // 2. HEADER LETTERHEAD RULE & METADATA
        double topMargin = ph - 45;
        if (!string.IsNullOrWhiteSpace(doc.HeaderBannerText))
        {
            sb.AppendLine("0.15 0.25 0.45 RG");
            sb.AppendLine("1.5 w");
            sb.AppendLine($"50 {topMargin:F0} m {pw - 50:F0} {topMargin:F0} l S");

            sb.AppendLine("BT");
            sb.AppendLine("/F1 8 Tf");
            sb.AppendLine("0.35 0.35 0.4 rg");
            sb.AppendLine($"50 {topMargin + 10:F0} Td ({EscapePdfText(doc.HeaderBannerText)}) Tj");
            sb.AppendLine("ET");
        }

        // 3. PAGE TITLE & SUBTITLE
        double titleY = topMargin - 28;
        sb.AppendLine("BT");
        sb.AppendLine("/F2 15 Tf");
        sb.AppendLine("0.08 0.12 0.25 rg");
        string title = page.Title.Length > (int)((pw - 100) / 15.75) ? "Document" : page.Title;
        sb.AppendLine($"50 {titleY:F0} Td ({EscapePdfText(title)}) Tj");
        sb.AppendLine("ET");

        double subY = titleY - 16;
        sb.AppendLine("BT");
        sb.AppendLine("/F1 8.5 Tf");
        sb.AppendLine("0.4 0.45 0.5 rg");
        string metaLine = $"Doc ID: {doc.DocumentId}   |   Page {pageNumber} of {totalPages}   |   Effective: {doc.EffectiveDate:yyyy-MM-dd}";
        sb.AppendLine($"50 {subY:F0} Td ({EscapePdfText(metaLine)}) Tj");
        sb.AppendLine("ET");

        // Determine footer geometry and guaranteed clearance boundaries
        bool hasFooter = doc.IsSealed || doc.IsFlattened || !string.IsNullOrEmpty(doc.AuditStampText);
        bool hasBatesBottom = doc.BatesNumbering != null && doc.BatesNumbering.Enabled &&
            (doc.BatesNumbering.Position == BatesPosition.BottomRight ||
             doc.BatesNumbering.Position == BatesPosition.BottomCenter ||
             doc.BatesNumbering.Position == BatesPosition.BottomLeft);

        double footerH = 44;
        double footerY = hasBatesBottom ? 36 : 26;
        double footerTop = hasFooter ? (footerY + footerH) : 0;

        // Minimum bottom boundary for any signature/attestation card:
        // Guarantee at least 18pt clearance above the audit stamp box (or 36pt above bottom page edge)
        double minCardBottom = hasFooter ? (footerTop + 18) : 36;

        int fieldCount = fields.Count;
        int fieldRows = (fieldCount + 1) / 2;
        double cardH = 44;
        double rowPitch = 56; // 44pt card + 12pt inter-row vertical spacing

        // Calculate minimum top coordinate for the first row of fields so lowest row never infringes minCardBottom
        double minFieldY = minCardBottom + cardH + (fieldRows > 0 ? (fieldRows - 1) * rowPitch : 0);
        double minDividerY = minFieldY + 14;

        // 4. CLAUSE SECTIONS & PARAGRAPHS
        double currentY = layout.EndY;
        foreach (var line in layout.Lines)
        {
            sb.AppendLine("BT");
            sb.AppendLine(line.Heading ? "/F2 9.2 Tf" : "/F3 8.3 Tf");
            sb.AppendLine(line.Heading ? "0.1 0.15 0.2 rg" : "0.2 0.22 0.25 rg");
            sb.AppendLine($"50 {line.Y:F0} Td ({EscapePdfText(line.Text)}) Tj");
            sb.AppendLine("ET");
        }

        // 5. ATTESTATION & FIELD SECTION DIVIDER (if fields present or title set)
        double dividerY = Math.Min(currentY - 14, 380);
        dividerY = Math.Max(dividerY, minDividerY);

        if (fields.Count > 0 || (doc.ShowFieldSectionOnEmptyPages && !string.IsNullOrWhiteSpace(doc.FieldSectionTitle)))
        {
            sb.AppendLine($"0.75 0.8 0.85 RG 1 w 50 {dividerY:F0} m {pw - 50:F0} {dividerY:F0} l S");
            string sectionTitle = !string.IsNullOrWhiteSpace(doc.FieldSectionTitle) ? doc.FieldSectionTitle : "ATTESTATION & FORM FIELDS";
            sb.AppendLine($"BT /F2 8 Tf 0.25 0.35 0.45 rg 50 {dividerY + 5:F0} Td ({EscapePdfText(sectionTitle)}) Tj ET");
        }

        // 6. STRUCTURED FIELD CARDS (2-Column Grid)
        double cardW = (pw - 130) / 2.0;
        double colX = 50;
        double fieldY = dividerY - 14;

        foreach (var field in fields)
        {
            string val = string.IsNullOrWhiteSpace(field.Value) ? "[Pending]" : field.Value;
            string label = !string.IsNullOrWhiteSpace(field.Label) ? field.Label.ToUpperInvariant() : "FIELD";
            bool details = FieldNeedsDetails(field, pw);
            if (label.Length > CardLabelLimit(cardW)) label = "SEE FIELD DETAILS";
            if (val.Length > CardValueLimit(field, cardW)) val = "[See field details]";

            if (field.Type == PdfFieldType.SignHere)
            {
                // Signature Card
                sb.AppendLine($"0.97 0.98 1.0 rg {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re f");
                sb.AppendLine($"0.7 0.78 0.9 RG 0.75 w {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re S");
                sb.AppendLine($"BT /F2 7 Tf 0.3 0.38 0.5 rg {colX + 10:F0} {fieldY - 12:F0} Td ({EscapePdfText(label)}) Tj ET");
                sb.AppendLine($"BT /F4 14 Tf 0.05 0.12 0.35 rg {colX + 12:F0} {fieldY - 27:F0} Td ({EscapePdfText(val)}) Tj ET");

                string signerInfo = !string.IsNullOrEmpty(field.SignerName)
                    ? (field.SignedAt.HasValue ? $"Signer: {field.SignerName} | {field.SignedAt.Value:yyyy-MM-dd HH:mm UTC}" : $"Signer: {field.SignerName}")
                    : (field.SignedAt.HasValue ? field.SignedAt.Value.ToString("yyyy-MM-dd HH:mm UTC") : string.Empty);

                if (!string.IsNullOrEmpty(signerInfo))
                {
                    sb.AppendLine($"BT /F1 6.5 Tf 0.45 0.5 0.55 rg {colX + 10:F0} {fieldY - 38:F0} Td ({EscapePdfText(signerInfo)}) Tj ET");
                }
            }
            else if (field.Type == PdfFieldType.InitialHere)
            {
                // Initials Card
                sb.AppendLine($"0.96 0.99 0.99 rg {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re f");
                sb.AppendLine($"0.6 0.75 0.75 RG 0.75 w {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re S");
                sb.AppendLine($"BT /F2 7 Tf 0.25 0.45 0.45 rg {colX + 10:F0} {fieldY - 12:F0} Td ({EscapePdfText(label)}) Tj ET");
                sb.AppendLine($"BT /F4 14 Tf 0.05 0.25 0.25 rg {colX + 14:F0} {fieldY - 28:F0} Td ({EscapePdfText(val)}) Tj ET");
            }
            else if (field.Type == PdfFieldType.Checkbox)
            {
                // Checkbox Card
                sb.AppendLine($"0.98 0.99 0.98 rg {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re f");
                sb.AppendLine($"0.75 0.85 0.78 RG 0.5 w {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re S");

                sb.AppendLine($"BT /F2 6.5 Tf 0.3 0.45 0.35 rg {colX + 10:F0} {fieldY - 12:F0} Td ({EscapePdfText(label)}) Tj ET");

                // Checkbox square
                sb.AppendLine($"0.1 0.4 0.2 RG 0.8 w {colX + 10:F0} {fieldY - 32:F0} 11 11 re S");
                if (val == "true")
                {
                    sb.AppendLine($"BT /F2 8.5 Tf 0.05 0.45 0.2 rg {colX + 12:F0} {fieldY - 30:F0} Td (X) Tj ET");
                }

                string checkDesc = !string.IsNullOrWhiteSpace(field.Placeholder) ? field.Placeholder : field.Label;
                if (details) checkDesc = "See field details";
                var descLines = WrapText(checkDesc, (int)((cardW - 36) / 7.56));
                if (descLines.Count == 1)
                {
                    sb.AppendLine($"BT /F1 7.2 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 28:F0} Td ({EscapePdfText(descLines[0])}) Tj ET");
                }
                else if (descLines.Count == 2)
                {
                    sb.AppendLine($"BT /F1 6.5 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 24:F0} Td ({EscapePdfText(descLines[0])}) Tj ET");
                    sb.AppendLine($"BT /F1 6.5 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 34:F0} Td ({EscapePdfText(descLines[1])}) Tj ET");
                }
                else if (descLines.Count >= 3)
                {
                    sb.AppendLine($"BT /F1 6.0 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 21:F0} Td ({EscapePdfText(descLines[0])}) Tj ET");
                    sb.AppendLine($"BT /F1 6.0 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 29:F0} Td ({EscapePdfText(descLines[1])}) Tj ET");
                    sb.AppendLine($"BT /F1 6.0 Tf 0.1 0.15 0.1 rg {colX + 26:F0} {fieldY - 37:F0} Td ({EscapePdfText(descLines[2])}) Tj ET");
                }
            }
            else
            {
                // Standard Text / Date Card
                sb.AppendLine($"0.98 0.98 0.99 rg {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re f");
                sb.AppendLine($"0.82 0.84 0.88 RG 0.5 w {colX:F0} {fieldY - cardH:F0} {cardW:F0} {cardH:F0} re S");
                string cleanLabel = label.Length > 34 ? label[..34] : label;
                string cleanVal = val.Length > 36 ? val[..36] : val;
                sb.AppendLine($"BT /F2 6.5 Tf 0.4 0.45 0.5 rg {colX + 10:F0} {fieldY - 12:F0} Td ({EscapePdfText(cleanLabel)}) Tj ET");
                sb.AppendLine($"BT /F1 9 Tf 0.1 0.12 0.15 rg {colX + 10:F0} {fieldY - 28:F0} Td ({EscapePdfText(cleanVal)}) Tj ET");
            }

            colX += cardW + 30;
            if (colX > pw - 80)
            {
                colX = 50;
                fieldY -= rowPitch;
            }
        }

        // 7. FOOTER AUDIT STAMP & ESIGN CERTIFICATE (only rendered when document is sealed, flattened, or requested)
        if (hasFooter)
        {
            sb.AppendLine($"0.96 0.98 0.97 rg 50 {footerY:F0} {pw - 100:F0} {footerH:F0} re f");
            sb.AppendLine($"0.25 0.6 0.4 RG 1 w 50 {footerY:F0} {pw - 100:F0} {footerH:F0} re S");

            string statusStamp = !string.IsNullOrEmpty(doc.AuditStampText)
                ? doc.AuditStampText
                : (isFlattened ? "FLATTENED DOCUMENT" : "DIGITALLY SEALED DOCUMENT");
            sb.AppendLine($"BT /F2 7.5 Tf 0.05 0.35 0.18 rg 62 {footerY + 30:F0} Td ({EscapePdfText(statusStamp)}) Tj ET");

            if (!string.IsNullOrEmpty(doc.Sha256Fingerprint))
            {
                sb.AppendLine($"BT /F5 6.5 Tf 0.25 0.35 0.25 rg 62 {footerY + 19:F0} Td (SHA-256 Digest: {EscapePdfText(doc.Sha256Fingerprint)}) Tj ET");
            }

            var footerMetaParts = new List<string>();
            if (!string.IsNullOrEmpty(doc.CertificateId)) footerMetaParts.Add($"Cert ID: {doc.CertificateId}");
            if (!string.IsNullOrEmpty(doc.SignerIp)) footerMetaParts.Add($"Signer IP: {doc.SignerIp}");
            footerMetaParts.Add($"Effective: {doc.EffectiveDate:yyyy-MM-dd}");

            sb.AppendLine($"BT /F1 6.5 Tf 0.35 0.4 0.35 rg 62 {footerY + 8:F0} Td ({EscapePdfText(string.Join("   |   ", footerMetaParts))}) Tj ET");
        }

        // 8. BATES NUMBERING (Legal sequence stamp at specified position)
        if (doc.BatesNumbering != null && doc.BatesNumbering.Enabled)
        {
            string batesStr = doc.BatesNumbering.FormatNumber(pageNumber - 1);
            sb.AppendLine("BT");
            sb.AppendLine("/F5 8 Tf");
            sb.AppendLine("0.2 0.2 0.3 rg");

            double batesWidth = (batesStr.Length + 2) * 4.8;
            double bx = Math.Max(50, pw - 50 - batesWidth);
            double by = 20;
            switch (doc.BatesNumbering.Position)
            {
                case BatesPosition.BottomLeft: bx = 50; by = 20; break;
                case BatesPosition.BottomCenter: bx = Math.Max(50, (pw - batesWidth) / 2.0); by = 20; break;
                case BatesPosition.TopRight: bx = Math.Max(50, pw - 50 - batesWidth); by = ph - 25; break;
                case BatesPosition.TopCenter: bx = Math.Max(50, (pw - batesWidth) / 2.0); by = ph - 25; break;
                case BatesPosition.TopLeft: bx = 50; by = ph - 25; break;
                default: break; // BottomRight
            }

            sb.AppendLine($"{bx:F0} {by:F0} Td ([{EscapePdfText(batesStr)}]) Tj");
            sb.AppendLine("ET");
        }

        // 9. DIAGONAL WATERMARK OVERLAY (with ISO 32000-1 Multiply blend mode)
        // Floats and seamlessly blends over paper, clauses, and signature boxes without cutouts
        if (doc.Watermark != null && doc.Watermark.Enabled && !string.IsNullOrWhiteSpace(doc.Watermark.Text) && doc.Watermark.AsOverlay)
        {
            AppendWatermarkStream(sb, doc.Watermark, pw, ph);
        }

        return sb.ToString();
    }

    private static void AppendWatermarkStream(StringBuilder sb, PdfWatermarkOptions wm, double pw, double ph)
    {
        double angleRad = wm.RotationDegrees * Math.PI / 180.0;
        double cos = Math.Cos(angleRad);
        double sin = Math.Sin(angleRad);
        double centerX = pw / 2.0;
        double centerY = ph / 2.0;

        sb.AppendLine("q"); // push graphic state
        sb.AppendLine("/GSWatermark gs"); // Activate ISO 32000-1 ExtGState Multiply blend mode & alpha
        var c = wm.ColorRgb ?? new double[] { 0.75, 0.2, 0.2 };
        sb.AppendLine($"{c[0]:F2} {c[1]:F2} {c[2]:F2} rg");
        sb.AppendLine($"{cos:F4} {sin:F4} {-sin:F4} {cos:F4} {centerX:F2} {centerY:F2} cm");
        sb.AppendLine("BT");
        sb.AppendLine($"/F2 {wm.FontSize:F1} Tf");
        double textOffset = -(wm.Text.Length * (wm.FontSize * 0.28));
        sb.AppendLine($"{textOffset:F1} -10 Td");
        sb.AppendLine($"({EscapePdfText(wm.Text)}) Tj");
        sb.AppendLine("ET");
        sb.AppendLine("Q"); // restore graphic state
    }

    // =========================================================================
    // UTILITY HELPERS
    // =========================================================================
    public static string EscapePdfText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text
            .Replace("â€”", " -- ")
            .Replace("â€\"", " -- ")
            .Replace("â€“", "-")
            .Replace("Â·", " * ")
            .Replace("â€¢", " * ")
            .Replace("â€œ", "\"")
            .Replace("â€\u009d", "\"")
            .Replace("â€˜", "'")
            .Replace("â€™", "'")
            .Replace("—", " -- ")
            .Replace("–", "-")
            .Replace("·", " * ")
            .Replace("•", " * ")
            .Replace("“", "\"")
            .Replace("”", "\"")
            .Replace("‘", "'")
            .Replace("’", "'")
            .Replace("\\", "\\\\")
            .Replace("(", "\\(")
            .Replace(")", "\\)")
            .Replace("\r", "")
            .Replace("\n", " ");
    }

    public static List<string> WrapText(string text, int maxCharsPerLine)
    {
        if (maxCharsPerLine <= 0) throw new ArgumentOutOfRangeException(nameof(maxCharsPerLine));
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var curLine = new StringBuilder();

        foreach (var word in words)
        {
            if (curLine.Length > 0 && curLine.Length + word.Length + 1 > maxCharsPerLine)
            {
                result.Add(curLine.ToString());
                curLine.Clear();
            }
            int offset = 0;
            while (word.Length - offset > maxCharsPerLine)
            {
                result.Add(word.Substring(offset, maxCharsPerLine));
                offset += maxCharsPerLine;
            }
            string remainder = word.Substring(offset);
            if (curLine.Length > 0) curLine.Append(' ');
            curLine.Append(remainder);
        }

        if (curLine.Length > 0)
        {
            result.Add(curLine.ToString());
        }

        return result;
    }
}


