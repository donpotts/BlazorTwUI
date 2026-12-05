using System.IO.Compression;
using System.Text;
using BlazorTwUI.Services;
using Xunit;

namespace BlazorTwUI.Tests;

public class GridXlsxTests
{
    [Fact]
    public void Workbook_has_every_part_and_the_rows()
    {
        var bytes = GridXlsx.Build("Bikes", new[] { "Name", "Price" }, new[] { (IReadOnlyList<string?>)new[] { "Trail <X> & Co", "12.50" } });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        foreach (var part in new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/worksheets/sheet1.xml" })
            Assert.NotNull(zip.GetEntry(part));
        var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.Contains("Trail &lt;X&gt; &amp; Co", sheet);
        Assert.Contains(">Price<", sheet);
        System.Xml.Linq.XDocument.Parse(sheet); // well-formed
    }

    [Fact]
    public void Control_characters_and_bad_sheet_names_do_not_break_the_file()
    {
        var bytes = GridXlsx.Build("A/B:C[1]*?", new[] { "H" }, new[] { (IReadOnlyList<string?>)new[] { "x\u0001y\u0000z" } });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var wb = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open()).ReadToEnd();
        Assert.DoesNotContain("/", wb.Split("name=\"")[1].Split('"')[0]);
        var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.Contains(">xyz<", sheet);
        System.Xml.Linq.XDocument.Parse(sheet);
    }
}
