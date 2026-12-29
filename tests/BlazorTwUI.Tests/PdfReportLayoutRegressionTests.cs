using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Xunit;

namespace BlazorTwUI.Tests;

public class PdfReportLayoutRegressionTests
{
    private static string Render(PdfBrandedReportDocument document) =>
        Encoding.UTF8.GetString(PdfReportService.GenerateReportPdf(document));

    private static string TextItems(string pdf) =>
        string.Concat(Regex.Matches(pdf, @"\(([^()]*)\) Tj").Select(m => m.Groups[1].Value));

    [Fact]
    public void Long_title_and_metadata_wrap_without_losing_content()
    {
        var title = new string('T', 110);
        var subtitle = new string('S', 130);
        var organization = new string('O', 100);
        var environment = new string('E', 90);
        var reportId = new string('I', 95);
        var pdf = Render(new PdfBrandedReportDocument
        {
            Title = title, Subtitle = subtitle, OrganizationName = organization,
            Environment = environment, ReportId = reportId,
            Columns = [new() { Header = "Item" }],
            Rows = [new() { Cells = ["DATAROW"] }]
        });
        foreach (var value in new[] { title, subtitle, organization, environment, reportId })
        {
            Assert.DoesNotContain($"({value}) Tj", pdf);
            Assert.Contains(value, TextItems(pdf));
        }
        Assert.Contains("DATAROW", TextItems(pdf));
    }

    [Fact]
    public void Long_kpi_fields_wrap_in_their_cards_without_losing_content()
    {
        var fields = new[] { new string('L', 80), new string('V', 70), new string('C', 60), new string('U', 60) };
        var doc = new PdfBrandedReportDocument
        {
            Columns = [new() { Header = "Item" }],
            Kpis = Enumerable.Range(0, 4).Select(_ => new PdfReportKpi
            {
                Label = fields[0], Value = fields[1], ChangeText = fields[2], Subtext = fields[3]
            }).ToList(),
            Rows = [new() { Cells = ["DATAROW"] }]
        };
        var pdf = Render(doc);
        foreach (var field in fields)
        {
            Assert.DoesNotContain($"({field}) Tj", pdf);
            Assert.True(TextItems(pdf).Count(c => c == field[0]) >= field.Length * 4);
        }
        Assert.Contains("DATAROW", TextItems(pdf));
        var matches = Regex.Matches(pdf, @"BT /F\d (?<size>[\d.]+) Tf [\d. ]+ rg (?<x>[\d.]+) (?<y>[\d.]+) Td \((?<text>[LVCU]+)\) Tj ET");
        Assert.NotEmpty(matches);
        for (int card = 0; card < 4; card++)
        {
            double left = 40 + card * 135.5;
            double right = left + 125.5;
            var texts = matches.Cast<Match>().Where(m => double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture) >= left
                && double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture) < right).ToList();
            foreach (var match in texts)
            {
                char ch = match.Groups["text"].Value[0];
                double em = ch switch { 'L' => .556, 'V' => .667, 'C' => .722, _ => .722 };
                double x = double.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture);
                double size = double.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture);
                Assert.True(x + match.Groups["text"].Length * size * em <= right);
            }
            double Top(char ch) => texts.Where(m => m.Groups["text"].Value[0] == ch)
                .Max(m => double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture));
            double Bottom(char ch) => texts.Where(m => m.Groups["text"].Value[0] == ch)
                .Min(m => double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture));
            Assert.True(Bottom('L') - Top('V') >= 12 &&
                        Bottom('V') - Top('C') >= 11 &&
                        Bottom('C') - Top('U') >= 9);
        }
    }

    [Fact]
    public void Oversized_header_is_refused_instead_of_clipping_content()
    {
        var doc = new PdfBrandedReportDocument
        {
            Title = new string('W', 10000),
            Columns = [new() { Header = "Item" }]
        };
        var error = Assert.Throws<ArgumentException>(() => Render(doc));
        Assert.Contains("do not fit", error.Message);
    }

    [Fact]
    public void Long_continued_title_wraps_and_rows_still_paginate()
    {
        var title = new string('Q', 180);
        var pdf = Render(new PdfBrandedReportDocument
        {
            Title = title,
            Columns = [new() { Header = "Item" }],
            Rows = Enumerable.Range(1, 90).Select(i => new PdfReportRow { Cells = [$"ROW{i:D3}"] }).ToList()
        });
        var streams = Regex.Matches(pdf, @"stream\n(.*?)\nendstream", RegexOptions.Singleline);
        Assert.True(streams.Count > 1);
        foreach (Match stream in streams)
        {
            Assert.DoesNotContain($"({title}", stream.Value);
            Assert.Contains(title, TextItems(stream.Value));
        }
        for (var i = 1; i <= 90; i++) Assert.Contains($"ROW{i:D3}", TextItems(pdf));
    }

    [Fact]
    public void Long_cells_and_badges_wrap_without_losing_text()
    {
        const string customer = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        const string status = "StatusABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        var doc = new PdfBrandedReportDocument
        {
            Columns = [new() { Header = "Customer" }, new() { Header = "Status", IsBadge = true }],
            Rows = [new() { Cells = [customer, status] }]
        };
        var pdf = Render(doc);
        Assert.DoesNotContain($"({customer}) Tj", pdf);
        Assert.DoesNotContain($"({status}) Tj", pdf);
        Assert.Contains(customer, TextItems(pdf));
        Assert.Contains(status, TextItems(pdf));
    }

    [Fact]
    public void Long_rows_and_summary_survive_pagination()
    {
        var doc = new PdfBrandedReportDocument
        {
            Columns = [new() { Header = "Reference" }, new() { Header = "Description" }],
            Rows = Enumerable.Range(1, 60).Select(i => new PdfReportRow
            {
                Cells = [$"ROWMARKER{i:D3}", new string('Z', 60)]
            }).ToList(),
            SummaryRow = ["SUMMARYMARKER", "COMPLETED"]
        };
        var pdf = Render(doc);
        var count = Regex.Match(pdf, @"/Type /Pages /Kids \[.*?\] /Count (\d+)");
        Assert.True(count.Success && int.Parse(count.Groups[1].Value) > 2);
        for (var i = 1; i <= 60; i++) Assert.Contains($"ROWMARKER{i:D3}", TextItems(pdf));
        Assert.Contains("SUMMARYMARKER", TextItems(pdf));
        Assert.Equal(60 * 60, TextItems(pdf).Count(c => c == 'Z'));
    }

    [Fact]
    public void Long_headers_and_summary_cells_wrap_without_losing_text()
    {
        var heading = new string('H', 100);
        var summary = new string('S', 100);
        var pdf = Render(new PdfBrandedReportDocument
        {
            Columns = [new() { Header = heading }, new() { Header = "Other" }],
            SummaryRow = [summary, "Done"]
        });
        Assert.DoesNotContain($"({heading}) Tj", pdf);
        Assert.DoesNotContain($"({summary}) Tj", pdf);
        Assert.Contains(heading, TextItems(pdf));
        Assert.Contains(summary, TextItems(pdf));
    }

    [Fact]
    public void Single_cell_taller_than_a_page_continues_without_loss()
    {
        var doc = new PdfBrandedReportDocument
        {
            Columns = [new() { Header = "Text" }, new() { Header = "Other" }],
            Rows = [new() { Cells = [new string('X', 5000), "OTHER"] }]
        };
        var pdf = Render(doc);
        var count = Regex.Match(pdf, @"/Type /Pages /Kids \[.*?\] /Count (\d+)");
        Assert.True(count.Success && int.Parse(count.Groups[1].Value) > 1);
        Assert.Equal(5000, TextItems(pdf).Count(c => c == 'X'));
        Assert.Contains("OTHER", TextItems(pdf));
    }

    [Fact]
    public void Row_that_fits_on_a_fresh_page_is_not_split()
    {
        var rows = Enumerable.Range(1, 32).Select(i => new PdfReportRow { Cells = [$"Row {i}"] }).ToList();
        rows.Add(new PdfReportRow { Cells = ["ROWSTART" + new string('W', 180) + "ROWEND"] });
        var pdf = Render(new PdfBrandedReportDocument { Columns = [new() { Header = "Text" }], Rows = rows });
        var streams = Regex.Matches(pdf, @"stream\n(.*?)\nendstream", RegexOptions.Singleline);
        Assert.Contains(streams, m => m.Groups[1].Value.Contains("ROWSTART") && m.Groups[1].Value.Contains("ROWEND"));
    }
}
