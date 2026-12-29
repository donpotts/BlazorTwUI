using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BlazorTwUI.Models;

namespace BlazorTwUI.Services;

/// <summary>
/// Pure C# MIT-licensed engine that renders structured data collections and grids into
/// high-fidelity PDF reports matching BlazorTwUI's theme branding, accent colors,
/// KPI bento cards, and typography.
/// </summary>
#if MYUI_PDF
internal static class PdfReportService
#else
public static class PdfReportService
#endif
{
    public static byte[] GenerateReportPdf(PdfBrandedReportDocument doc) => GenerateReportPdf(doc, null);

    public static byte[] GenerateReportPdf(PdfBrandedReportDocument doc, int? maxPages)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return GenerateReportPdfInvariant(doc, maxPages);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    private static byte[] GenerateReportPdfInvariant(PdfBrandedReportDocument doc, int? maxPages)
    {
        if (maxPages is <= 0) throw new ArgumentOutOfRangeException(nameof(maxPages));
        using var ms = new MemoryStream();
        using var writer = new StreamWriter(ms, Encoding.ASCII, leaveOpen: true);

        // Compute SHA-256 integrity seal
        if (doc.ShowAttestationSeal && string.IsNullOrEmpty(doc.Sha256Seal))
        {
            var seed = $"{doc.ReportId}:{doc.Title}:{doc.GeneratedAt:O}:{doc.Rows.Count}:{doc.Columns.Count}";
            using var sha = SHA256.Create();
            doc.Sha256Seal = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(seed))).ToLowerInvariant();
        }

        // Determine page dimensions
        var dims = PdfPageDimensions.FromPageSize(doc.PageSize);
        double pw = doc.Landscape ? dims.Height : dims.Width;
        double ph = doc.Landscape ? dims.Width : dims.Height;

        // Accent Color
        var accentColor = !string.IsNullOrEmpty(doc.CustomAccentHex)
            ? PdfReportColor.FromHex(doc.CustomAccentHex)
            : PdfReportColor.FromAccent(doc.Accent);

        // Partition rows into pages
        var widths = ColumnWidths(doc, pw - 80.0);
        var headerLines = new List<List<string>>();
        for (int c = 0; c < doc.Columns.Count; c++)
            headerLines.Add(Wrap(doc.Columns[c].Header, widths[c] - 16.0, 8.0));
        double headerHeight = Math.Max(22.0, MaxLines(headerLines) * 10.0 + 12.0);
        var layout = CreateHeaderLayout(doc, pw - 80.0);
        var pages = PartitionIntoPages(doc, widths, ph, headerHeight, layout, maxPages);
        int totalPages = pages.Count;

        // Write PDF Header
        writer.Write("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        writer.Flush();

        var objectOffsets = new List<long>();

        // Catalog & Page Tree
        objectOffsets.Add(ms.Position);
        writer.Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        writer.Flush();

        int fontHelveticaObj = 3 + totalPages * 2;
        int fontHelveticaBoldObj = fontHelveticaObj + 1;
        int fontCourierObj = fontHelveticaBoldObj + 1;
        int extGStateObj = fontCourierObj + 1;
        int infoObj = extGStateObj + 1;

        // Page tree object
        objectOffsets.Add(ms.Position);
        var kidsBuilder = new StringBuilder();
        for (int i = 0; i < totalPages; i++)
        {
            kidsBuilder.Append($"{3 + i * 2} 0 R ");
        }
        writer.Write($"2 0 obj\n<< /Type /Pages /Kids [ {kidsBuilder} ] /Count {totalPages} >>\nendobj\n");
        writer.Flush();

        // Pages and Content Streams
        for (int p = 0; p < totalPages; p++)
        {
            var pageData = pages[p];
            string contentStream = BuildReportPageStream(doc, pageData, p + 1, totalPages, pw, ph, accentColor, widths, headerLines, headerHeight, layout);
            byte[] streamBytes = Encoding.UTF8.GetBytes(contentStream);

            int pageObj = 3 + p * 2;
            int streamObj = pageObj + 1;

            // Page Object
            objectOffsets.Add(ms.Position);
            writer.Write($"{pageObj} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 {pw:F2} {ph:F2} ] /Contents {streamObj} 0 R /Resources << /Font << /F1 {fontHelveticaObj} 0 R /F2 {fontHelveticaBoldObj} 0 R /F5 {fontCourierObj} 0 R >> /ExtGState << /GSWatermark {extGStateObj} 0 R >> >> >>\nendobj\n");
            writer.Flush();

            // Stream Object
            objectOffsets.Add(ms.Position);
            writer.Write($"{streamObj} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            writer.Flush();
            ms.Write(streamBytes, 0, streamBytes.Length);
            writer.Write("\nendstream\nendobj\n");
            writer.Flush();
        }

        // Fonts
        objectOffsets.Add(ms.Position);
        writer.Write($"{fontHelveticaObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");
        writer.Flush();

        objectOffsets.Add(ms.Position);
        writer.Write($"{fontHelveticaBoldObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");
        writer.Flush();

        objectOffsets.Add(ms.Position);
        writer.Write($"{fontCourierObj} 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>\nendobj\n");
        writer.Flush();

        // ExtGState Object: Alpha Transparency & Multiply Blend Mode
        objectOffsets.Add(ms.Position);
        writer.Write($"{extGStateObj} 0 obj\n<< /Type /ExtGState /ca 0.12 /CA 0.12 /BM /Multiply >>\nendobj\n");
        writer.Flush();

        // Info Metadata
        objectOffsets.Add(ms.Position);
        string dateStr = $"D:{DateTime.UtcNow:yyyyMMddHHmmss}Z";
        writer.Write($"{infoObj} 0 obj\n<< /Title ({EscapePdf(doc.Title ?? "")}) /Author ({EscapePdf(doc.Author ?? "")}) /Subject ({EscapePdf(doc.Subtitle ?? "")}) /Creator (BlazorTwUI Branded Data Engine) /CreationDate ({dateStr}) >>\nendobj\n");
        writer.Flush();

        // XRef Table
        long xrefPos = ms.Position;
        int totalObjs = objectOffsets.Count;
        writer.Write($"xref\n0 {totalObjs + 1}\n0000000000 65535 f \n");
        for (int i = 0; i < totalObjs; i++)
        {
            writer.Write($"{objectOffsets[i]:D10} 00000 n \n");
        }

        writer.Write($"trailer\n<< /Size {totalObjs + 1} /Root 1 0 R /Info {infoObj} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        writer.Flush();

        return ms.ToArray();
    }

    private static List<ReportPageSlice> PartitionIntoPages(PdfBrandedReportDocument doc, List<double> widths, double pageHeight, double headerHeight, ReportHeaderLayout layout, int? maxPages)
    {
        var slices = new List<ReportPageSlice>();
        double firstTop = pageHeight - 87.0 - layout.OrganizationHeight
            - (layout.Title.Count - 1) * 19.0 - (layout.Metadata.Count - 1) * 11.0
            - (layout.Kpis.Count > 0 ? layout.KpiHeight + 18.0 : 0.0);
        double continuedTop = pageHeight - 60.0 - layout.ContinuedTitle.Count * 12.0;
        double footerReserve = 55.0 + (layout.Footer.Count - 1) * 9.0
            + (doc.ShowAttestationSeal && !string.IsNullOrEmpty(doc.Sha256Seal) ? 9.0 : 0.0);
        if (continuedTop - headerHeight - footerReserve < 22.0 || firstTop - headerHeight < footerReserve)
            throw new ArgumentException("The report header, column headings, or footer do not fit on the page.");

        ReportPageSlice NewPage()
        {
            if (maxPages.HasValue && slices.Count >= maxPages.Value)
                throw new ArgumentException("The report exceeds the page limit.", nameof(doc));
            var slice = new ReportPageSlice { IsFirstPage = slices.Count == 0 };
            slice.Available = (slice.IsFirstPage ? firstTop : continuedTop) - headerHeight - footerReserve;
            slices.Add(slice);
            return slice;
        }

        var page = NewPage();
        int itemCount = doc.Rows.Count + (doc.SummaryRow == null ? 0 : 1);
        for (int item = 0; item < itemCount; item++)
        {
            bool summary = item == doc.Rows.Count;
            var cells = summary ? doc.SummaryRow! : doc.Rows[item].Cells;
            var lines = new List<List<string>>();
            for (int c = 0; c < doc.Columns.Count; c++)
            {
                string text = c < cells.Count ? cells[c] : string.Empty;
                double size = summary ? 8.0 : doc.Columns[c].IsBadge ? 6.5 : 7.5;
                lines.Add(Wrap(text, widths[c] - 16.0, size));
            }
            int totalLines = MaxLines(lines);
            double fullHeight = Math.Max(summary ? 22.0 : 19.0, totalLines * 10.0 + (summary ? 12.0 : 9.0));
            double freshCapacity = continuedTop - headerHeight - footerReserve;
            if (page.Rows.Count > 0 && fullHeight > page.Available && fullHeight <= freshCapacity)
                page = NewPage();
            int offset = 0;
            do
            {
                int capacity = (int)Math.Floor((page.Available - (summary ? 12.0 : 9.0)) / 10.0);
                if (capacity < 1)
                {
                    page = NewPage();
                    continue;
                }
                int count = Math.Min(totalLines - offset, capacity);
                double height = Math.Max(summary ? 22.0 : 19.0, count * 10.0 + (summary ? 12.0 : 9.0));
                page.Rows.Add(new ReportRowSlice { Lines = lines, Start = offset, Count = count, Height = height, IsSummary = summary, RowIndex = item });
                page.Available -= height;
                offset += count;
                if (offset < totalLines) page = NewPage();
            } while (offset < totalLines);
        }
        return slices;
    }

    private static string BuildReportPageStream(
        PdfBrandedReportDocument doc,
        ReportPageSlice slice,
        int pageNumber,
        int totalPages,
        double pw,
        double ph,
        PdfReportColor accent,
        List<double> colWidths,
        List<List<string>> headerLines,
        double thHeight,
        ReportHeaderLayout layout)
    {
        var sb = new StringBuilder();

        double leftMargin = 40.0;
        double rightMargin = pw - 40.0;
        double tableWidth = rightMargin - leftMargin;

        double currentY = ph - 30.0;

        // 2. HEADER
        if (slice.IsFirstPage)
        {
            // Top Accent Brand Stripe
            sb.AppendLine($"{accent.R:F3} {accent.G:F3} {accent.B:F3} rg {leftMargin:F0} {currentY:F0} {tableWidth:F0} 4 re f");
            currentY -= 18.0;

            for (int i = 0; i < layout.Organization.Count; i++)
                sb.AppendLine($"BT /F2 10 Tf {accent.R:F3} {accent.G:F3} {accent.B:F3} rg {leftMargin:F1} {currentY - 11 * i:F1} Td ({EscapePdf(layout.Organization[i])}) Tj ET");
            if (layout.Environment.Count > 0)
            {
                double pillW = layout.EnvironmentWidth;
                double pillH = 14.0 + (layout.Environment.Count - 1) * 11.0;
                double pillX = rightMargin - pillW;
                sb.AppendLine($"0.92 0.95 0.98 rg {pillX:F1} {currentY - pillH + 11:F1} {pillW:F1} {pillH:F1} re f");
                sb.AppendLine($"0.7 0.8 0.9 RG 0.5 w {pillX:F1} {currentY - pillH + 11:F1} {pillW:F1} {pillH:F1} re S");
                for (int i = 0; i < layout.Environment.Count; i++)
                    sb.AppendLine($"BT /F2 7 Tf {accent.R:F3} {accent.G:F3} {accent.B:F3} rg {pillX + 8:F1} {currentY - 11 * i:F1} Td ({EscapePdf(layout.Environment[i])}) Tj ET");
            }
            currentY -= layout.OrganizationHeight;

            for (int i = 0; i < layout.Title.Count; i++)
                sb.AppendLine($"BT /F2 16 Tf 0.08 0.12 0.2 rg {leftMargin:F1} {currentY - 19 * i:F1} Td ({EscapePdf(layout.Title[i])}) Tj ET");
            currentY -= 19.0 + (layout.Title.Count - 1) * 19.0;

            for (int i = 0; i < layout.Metadata.Count; i++)
                sb.AppendLine($"BT /F1 8.5 Tf 0.4 0.45 0.5 rg {leftMargin:F1} {currentY - 11 * i:F1} Td ({EscapePdf(layout.Metadata[i])}) Tj ET");
            currentY -= 20.0 + (layout.Metadata.Count - 1) * 11.0;

            if (layout.Kpis.Count > 0)
            {
                int kpiCount = layout.Kpis.Count;
                double gap = 10.0;
                double cardW = (tableWidth - (gap * (kpiCount - 1))) / kpiCount;
                double cardH = layout.KpiHeight;

                for (int k = 0; k < kpiCount; k++)
                {
                    var kpi = doc.Kpis[k];
                    var lines = layout.Kpis[k];
                    double cx = leftMargin + k * (cardW + gap);
                    double cy = currentY - cardH;

                    sb.AppendLine($"0.98 0.98 0.99 rg {cx:F0} {cy:F0} {cardW:F0} {cardH:F0} re f");
                    sb.AppendLine($"0.88 0.90 0.93 RG 0.75 w {cx:F0} {cy:F0} {cardW:F0} {cardH:F0} re S");
                    double y = currentY - 14.0;
                    foreach (var line in lines.Label)
                    {
                        sb.AppendLine($"BT /F2 6.5 Tf 0.45 0.5 0.55 rg {cx + 8:F1} {y:F1} Td ({EscapePdf(line)}) Tj ET");
                        y -= 9.0;
                    }
                    y -= 9.0;
                    foreach (var line in lines.Value)
                    {
                        sb.AppendLine($"BT /F2 14 Tf 0.1 0.15 0.2 rg {cx + 8:F1} {y:F1} Td ({EscapePdf(line)}) Tj ET");
                        y -= 16.0;
                    }
                    y += 5.0;
                    foreach (var line in lines.Change)
                    {
                        string color = kpi.IsPositive ?? true ? "0.05 0.6 0.35" : "0.85 0.15 0.25";
                        sb.AppendLine($"BT /F2 7 Tf {color} rg {cx + 8:F1} {y:F1} Td ({EscapePdf(line)}) Tj ET");
                        y -= 9.0;
                    }
                    foreach (var line in lines.Subtext)
                    {
                        sb.AppendLine($"BT /F1 6.5 Tf 0.5 0.55 0.6 rg {cx + 8:F1} {y:F1} Td ({EscapePdf(line)}) Tj ET");
                        y -= 9.0;
                    }
                }
                currentY -= (cardH + 18.0);
            }
        }
        else
        {
            // Compact Header for Page 2+
            sb.AppendLine($"{accent.R:F3} {accent.G:F3} {accent.B:F3} rg {leftMargin:F0} {currentY:F0} {tableWidth:F0} 2 re f");
            currentY -= 14.0;
            foreach (var line in layout.ContinuedTitle)
            {
                sb.AppendLine($"BT /F2 9 Tf 0.2 0.25 0.35 rg {leftMargin:F1} {currentY:F1} Td ({EscapePdf(line)}) Tj ET");
                currentY -= 12.0;
            }
            sb.AppendLine($"BT /F2 9 Tf 0.2 0.25 0.35 rg {leftMargin:F1} {currentY:F1} Td ([Continued - Page {pageNumber} of {totalPages}]) Tj ET");
            currentY -= 16.0;
        }

        // 4. DATA TABLE
        // Table Header Band
        sb.AppendLine($"{accent.R:F3} {accent.G:F3} {accent.B:F3} rg {leftMargin:F0} {currentY - thHeight:F0} {tableWidth:F0} {thHeight:F0} re f");

        double colCursor = leftMargin;
        for (int c = 0; c < doc.Columns.Count; c++)
        {
            var col = doc.Columns[c];
            double cw = colWidths[c];
            for (int line = 0; line < headerLines[c].Count; line++)
            {
                string value = headerLines[c][line];
                double tx = TextX(col.Alignment, colCursor, cw, value, 8.0);
                sb.AppendLine($"BT /F2 8 Tf 1.0 1.0 1.0 rg {tx:F1} {currentY - 14 - 10 * line:F1} Td ({EscapePdf(value)}) Tj ET");
            }
            colCursor += cw;
        }

        currentY -= thHeight;

        // Table Rows
        foreach (var row in slice.Rows)
        {
            double rowH = row.Height;
            if (row.IsSummary)
                sb.AppendLine($"0.94 0.96 0.98 rg {leftMargin:F0} {currentY - rowH:F0} {tableWidth:F0} {rowH:F0} re f");
            else if (row.RowIndex % 2 == 1)
                sb.AppendLine($"0.97 0.98 0.99 rg {leftMargin:F0} {currentY - rowH:F0} {tableWidth:F0} {rowH:F0} re f");
            sb.AppendLine($"0.9 0.92 0.95 RG 0.5 w {leftMargin:F0} {currentY - rowH:F0} m {rightMargin:F0} {currentY - rowH:F0} l S");
            colCursor = leftMargin;
            for (int c = 0; c < doc.Columns.Count; c++)
            {
                var col = doc.Columns[c];
                double cw = colWidths[c];
                for (int line = 0; line < row.Count && row.Start + line < row.Lines[c].Count; line++)
                {
                    string value = row.Lines[c][row.Start + line];
                    double size = row.IsSummary ? 8.0 : col.IsBadge ? 6.5 : 7.5;
                    double textY = currentY - (row.IsSummary ? 15.0 : 13.0) - 10.0 * line;
                    double tx = TextX(col.Alignment, colCursor, cw, value, size);
                    if (col.IsBadge && !row.IsSummary && !string.IsNullOrWhiteSpace(value))
                    {
                        string original = string.Concat(row.Lines[c]);
                        var (fr, fg, fb, tr, tg, tb) = GetBadgeColors(col.BadgeTone?.ToLowerInvariant() ?? InferTone(original));
                        double badgeWidth = Math.Min(cw - 8.0, TextWidth(value, size) + 8.0);
                        sb.AppendLine($"{fr:F2} {fg:F2} {fb:F2} rg {tx - 4:F1} {textY - 2:F1} {badgeWidth:F1} 9 re f");
                        sb.AppendLine($"BT /F2 6.5 Tf {tr:F2} {tg:F2} {tb:F2} rg {tx:F1} {textY:F1} Td ({EscapePdf(value)}) Tj ET");
                    }
                    else
                        sb.AppendLine($"BT /{(row.IsSummary ? "F2" : "F1")} {size:F1} Tf 0.15 0.2 0.25 rg {tx:F1} {textY:F1} Td ({EscapePdf(value)}) Tj ET");
                }
                colCursor += cw;
            }
            currentY -= rowH;
        }

        // 6. FOOTER & VERIFICATION SEAL
        double footerY = 32.0;
        bool showSeal = doc.ShowAttestationSeal && !string.IsNullOrEmpty(doc.Sha256Seal);
        double footerTop = footerY + (layout.Footer.Count - 1) * 9.0;
        sb.AppendLine($"0.85 0.88 0.9 RG 0.5 w {leftMargin:F0} {footerTop + (showSeal ? 21 : 12):F0} m {rightMargin:F0} {footerTop + (showSeal ? 21 : 12):F0} l S");
        for (int i = 0; i < layout.Footer.Count; i++)
            sb.AppendLine($"BT /F1 6.5 Tf 0.45 0.5 0.55 rg {leftMargin:F1} {footerTop - 9 * i:F1} Td ({EscapePdf(layout.Footer[i])}) Tj ET");

        // Page Number
        sb.AppendLine("BT");
        sb.AppendLine("/F2 6.5 Tf");
        sb.AppendLine("0.35 0.4 0.45 rg");
        string pageStr = $"Page {pageNumber} of {totalPages}";
        sb.AppendLine($"{rightMargin - 55:F0} {footerY:F0} Td ({EscapePdf(pageStr)}) Tj");
        sb.AppendLine("ET");

        // SHA-256 Tamper-Evident Seal Badge
        if (showSeal)
        {
            string seal = doc.Sha256Seal!;
            string shortHash = seal.Length > 16 ? seal[..16] : seal;
            sb.AppendLine("BT");
            sb.AppendLine("/F5 6 Tf");
            sb.AppendLine("0.3 0.4 0.5 rg");
            sb.AppendLine($"{leftMargin:F0} {footerTop + 9:F0} Td ({EscapePdf($"SHA-256 SEAL: {shortHash}...")}) Tj");
            sb.AppendLine("ET");
        }

        // 7. DIAGONAL WATERMARK OVERLAY (with ISO 32000-1 Multiply blend mode)
        // Seamlessly floats across table rows, borders, and KPI boxes without cutouts
        if (doc.ShowWatermark && !string.IsNullOrWhiteSpace(doc.WatermarkText))
        {
            sb.AppendLine("q");
            sb.AppendLine("/GSWatermark gs");
            sb.AppendLine("0.85 0.25 0.25 rg");
            sb.AppendLine($"0.7071 0.7071 -0.7071 0.7071 {pw / 2:F1} {ph / 2:F1} cm");
            sb.AppendLine("BT");
            sb.AppendLine("/F2 44 Tf");
            double textOffset = -(doc.WatermarkText.Length * 12.0);
            sb.AppendLine($"{textOffset:F1} -10 Td");
            sb.AppendLine($"({EscapePdf(doc.WatermarkText)}) Tj");
            sb.AppendLine("ET");
            sb.AppendLine("Q");
        }

        return sb.ToString();
    }

    private static List<double> ColumnWidths(PdfBrandedReportDocument doc, double tableWidth)
    {
        var weights = new List<double>();
        double total = 0;
        foreach (var column in doc.Columns)
        {
            if (double.IsNaN(column.WidthWeight) || double.IsInfinity(column.WidthWeight))
                throw new ArgumentException("Column widths must be finite.");
            double weight = Math.Max(0.1, column.WidthWeight);
            weights.Add(weight);
            total += weight;
        }
        var widths = new List<double>();
        foreach (var weight in weights)
        {
            double width = tableWidth * weight / total;
            if (width < 25.0)
                throw new ArgumentException("A report column is too narrow to display text.");
            widths.Add(width);
        }
        return widths;
    }

    private static ReportHeaderLayout CreateHeaderLayout(PdfBrandedReportDocument doc, double width)
    {
        var result = new ReportHeaderLayout();
        bool hasOrg = !string.IsNullOrWhiteSpace(doc.OrganizationName);
        bool hasEnvironment = !string.IsNullOrWhiteSpace(doc.Environment);
        double half = (width - 10.0) / 2.0;
        if (hasOrg) result.Organization = Wrap(doc.OrganizationName, hasEnvironment ? half : width, 10.0);
        if (hasEnvironment)
        {
            double limit = hasOrg ? half : width;
            result.Environment = Wrap(doc.Environment, limit - 16.0, 7.0);
            result.EnvironmentWidth = 50.0;
            foreach (var line in result.Environment)
                result.EnvironmentWidth = Math.Max(result.EnvironmentWidth, TextWidth(line, 7.0) + 16.0);
        }
        if (hasOrg || hasEnvironment)
            result.OrganizationHeight = 20.0 + (Math.Max(result.Organization.Count, result.Environment.Count) - 1) * 11.0;
        result.Title = Wrap(doc.Title, width, 16.0);
        result.ContinuedTitle = Wrap(doc.Title, width, 9.0);
        string metadata = string.IsNullOrWhiteSpace(doc.Subtitle)
            ? $"Generated: {doc.GeneratedAt:yyyy-MM-dd HH:mm:ss} UTC   |   Doc ID: {doc.ReportId}"
            : $"{doc.Subtitle}   |   Generated: {doc.GeneratedAt:yyyy-MM-dd HH:mm:ss} UTC   |   Doc ID: {doc.ReportId}";
        result.Metadata = Wrap(metadata, width, 8.5);
        string footer = string.IsNullOrWhiteSpace(doc.Tagline)
            ? $"Report: {doc.ReportId}"
            : $"{doc.Tagline}  |  Report: {doc.ReportId}";
        result.Footer = Wrap(footer, width - 80.0, 6.5);

        int count = Math.Min(4, doc.Kpis?.Count ?? 0);
        if (count > 0)
        {
            double cardWidth = (width - 10.0 * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                var kpi = doc.Kpis![i];
                var lines = new KpiLines
                {
                    Label = Wrap(kpi.Label, cardWidth - 16.0, 6.5),
                    Value = Wrap(kpi.Value, cardWidth - 16.0, 14.0),
                    Change = string.IsNullOrEmpty(kpi.ChangeText) ? new() : Wrap(kpi.ChangeText, cardWidth - 16.0, 7.0),
                    Subtext = string.IsNullOrEmpty(kpi.Subtext) ? new() : Wrap(kpi.Subtext, cardWidth - 16.0, 6.5)
                };
                result.Kpis.Add(lines);
                double height = 14.0 + lines.Label.Count * 9.0 + 9.0
                    + (lines.Value.Count - 1) * 16.0
                    + (lines.Change.Count > 0 ? 11.0 + (lines.Change.Count - 1) * 9.0 : 0.0)
                    + (lines.Subtext.Count > 0 ? (lines.Change.Count > 0 ? 9.0 : 11.0) + (lines.Subtext.Count - 1) * 9.0 : 0.0)
                    + 7.0;
                result.KpiHeight = Math.Max(result.KpiHeight, height);
            }
        }
        return result;
    }

    // Conservative Helvetica/Helvetica-Bold glyph widths keep text within its column.
    private static double TextWidth(string text, double size)
    {
        double width = 0;
        foreach (char c in text)
        {
            double em = c switch
            {
                ' ' => 0.278,
                'W' => 0.944,
                'M' => 0.833,
                'm' => 0.889,
                'w' => 0.778,
                >= 'A' and <= 'Z' => 0.778,
                >= 'a' and <= 'z' => 0.611,
                >= '0' and <= '9' => 0.556,
                '%' => 0.889,
                '@' => 1.05,
                >= '!' and <= '~' => 0.75,
                _ => 1.1
            };
            width += em * size;
        }
        return width;
    }

    private static List<string> Wrap(string? text, double width, double size)
    {
        var lines = new List<string>();
        text ??= string.Empty;
        int start = 0;
        while (start < text.Length)
        {
            int end = start;
            int lastSpace = -1;
            while (end < text.Length && text[end] != '\r' && text[end] != '\n' &&
                   TextWidth(text.Substring(start, end - start + 1), size) <= width)
            {
                if (text[end] == ' ') lastSpace = end + 1;
                end++;
            }
            if (end < text.Length && text[end] != '\r' && text[end] != '\n' && lastSpace > start)
                end = lastSpace;
            if (end == start && text[end] != '\r' && text[end] != '\n')
                throw new ArgumentException("A report column is too narrow to display a character.");
            lines.Add(text.Substring(start, end - start));
            start = end;
            if (start < text.Length && text[start] == '\r') start++;
            if (start < text.Length && text[start] == '\n') start++;
        }
        if (lines.Count == 0) lines.Add(string.Empty);
        return lines;
    }

    private static int MaxLines(List<List<string>> cells)
    {
        int max = 1;
        foreach (var lines in cells) max = Math.Max(max, lines.Count);
        return max;
    }

    private static double TextX(PdfReportAlignment alignment, double left, double width, string text, double size)
    {
        double textWidth = TextWidth(text, size);
        return alignment switch
        {
            PdfReportAlignment.Right => left + width - 8.0 - textWidth,
            PdfReportAlignment.Center => left + (width - textWidth) / 2.0,
            _ => left + 8.0
        };
    }

    private static string InferTone(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "neutral";
        var lower = text.ToLowerInvariant();
        if (lower == "true" || lower == "yes" || lower == "success" || lower == "ok")
            return "success";
        if (lower == "warning" || lower == "warn")
            return "warning";
        if (lower == "false" || lower == "no" || lower == "error" || lower == "danger" || lower == "failed")
            return "danger";
        return "neutral";
    }

    private static (double fillR, double fillG, double fillB, double textR, double textG, double textB) GetBadgeColors(string tone) => tone switch
    {
        "success" => (0.85, 0.96, 0.89, 0.02, 0.48, 0.28), // emerald-100 / emerald-700
        "warning" => (0.99, 0.95, 0.82, 0.71, 0.42, 0.04), // amber-100 / amber-700
        "danger" => (0.99, 0.89, 0.91, 0.78, 0.11, 0.25),  // rose-100 / rose-700
        "info" => (0.88, 0.95, 0.99, 0.01, 0.45, 0.70),    // sky-100 / sky-700
        _ => (0.93, 0.95, 0.97, 0.30, 0.35, 0.45)           // slate-100 / slate-700
    };

    private static string EscapePdf(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    }

    private sealed class ReportPageSlice
    {
        public bool IsFirstPage { get; set; }
        public double Available { get; set; }
        public List<ReportRowSlice> Rows { get; } = new();
    }

    private sealed class ReportHeaderLayout
    {
        public List<string> Organization { get; set; } = new();
        public List<string> Environment { get; set; } = new();
        public double EnvironmentWidth { get; set; }
        public double OrganizationHeight { get; set; }
        public List<string> Title { get; set; } = new();
        public List<string> ContinuedTitle { get; set; } = new();
        public List<string> Metadata { get; set; } = new();
        public List<string> Footer { get; set; } = new();
        public List<KpiLines> Kpis { get; } = new();
        public double KpiHeight { get; set; } = 50.0;
    }

    private sealed class KpiLines
    {
        public List<string> Label { get; set; } = new();
        public List<string> Value { get; set; } = new();
        public List<string> Change { get; set; } = new();
        public List<string> Subtext { get; set; } = new();
    }

    private sealed class ReportRowSlice
    {
        public List<List<string>> Lines { get; set; } = new();
        public int Start { get; set; }
        public int Count { get; set; }
        public double Height { get; set; }
        public bool IsSummary { get; set; }
        public int RowIndex { get; set; }
    }
}

