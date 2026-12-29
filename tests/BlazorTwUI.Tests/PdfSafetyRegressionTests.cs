using System.Text;
using System.Text.RegularExpressions;
using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Xunit;

namespace BlazorTwUI.Tests;

public class PdfSafetyRegressionTests
{
    [Fact]
    public void Flatten_PreservesUnsignedAndUncheckedFields()
    {
        var signature = new PdfContractField { Type = PdfFieldType.SignHere, Label = "Signature", Value = "" };
        var initials = new PdfContractField { Type = PdfFieldType.InitialHere, Label = "Initials", Value = "" };
        var date = new PdfContractField { Type = PdfFieldType.DateTimeStamp, Label = "Date", Value = "" };
        var uncheckedBox = new PdfContractField { Type = PdfFieldType.Checkbox, Label = "Unchecked", Value = "false" };
        var emptyBox = new PdfContractField { Type = PdfFieldType.Checkbox, Label = "Empty", Value = "" };
        var checkedBox = new PdfContractField { Type = PdfFieldType.Checkbox, Label = "Checked", Value = "true" };
        var doc = new PdfContractDocument { Fields = [signature, initials, date, uncheckedBox, emptyBox, checkedBox] };

        PdfEngineService.FlattenDocument(doc);
        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc, true));

        Assert.Equal("", signature.Value);
        Assert.Null(signature.SignedAt);
        Assert.Equal("", signature.SignerName);
        Assert.Equal("", initials.Value);
        Assert.Equal("", date.Value);
        Assert.Equal("false", uncheckedBox.Value);
        Assert.Equal("", emptyBox.Value);
        Assert.DoesNotContain("[Executed]", pdf);
        Assert.DoesNotContain("CERTIFIED", pdf);
        Assert.Single(Regex.Matches(pdf, @"\(X\) Tj"));
    }

    [Fact]
    public void Generate_LongDocumentPreservesEveryWordAndLaterPages()
    {
        var words = Enumerable.Range(0, 1000).Select(i => $"word{i:D4}").ToArray();
        var doc = new PdfContractDocument
        {
            Pages =
            [
                new PdfContractPage
                {
                    Title = "First",
                    Sections = [new PdfContractSection { Heading = "Long section", Paragraphs = [string.Join(" ", words)] }]
                },
                new PdfContractPage
                {
                    Title = "Second",
                    Sections = [new PdfContractSection { Heading = "Later section", Paragraphs = ["later-page-marker"] }]
                }
            ],
            Fields = [new PdfContractField { Page = 2, Label = "Later page field", Value = "field-marker" }]
        };

        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc));

        foreach (var word in words) Assert.Contains(word, pdf);
        Assert.Contains("later-page-marker", pdf);
        Assert.Contains("field-marker", pdf);
        var count = Regex.Match(pdf, @"/Type /Pages /Kids \[.*?\] /Count (\d+)");
        Assert.True(count.Success);
        Assert.True(int.Parse(count.Groups[1].Value) > 2);
        var response = PdfEngineApiHandler.HandleGenerate(new PdfGenerateRequest { Document = doc });
        Assert.Equal(int.Parse(count.Groups[1].Value), response.PageCount);
    }

    [Fact]
    public void Generate_LongSectionsAndManyFieldsDoNotDisappear()
    {
        var sections = Enumerable.Range(0, 80)
            .Select(i => new PdfContractSection { Heading = $"Heading{i:D3}", Paragraphs = [$"paragraph{i:D3}"] })
            .ToList();
        var fields = Enumerable.Range(0, 24)
            .Select(i => new PdfContractField { Label = $"Field{i:D3}", Value = $"value{i:D3}" })
            .ToList();
        var doc = new PdfContractDocument
        {
            Pages = [new PdfContractPage { Title = "Sections", Sections = sections }],
            Fields = fields
        };

        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc));

        for (int i = 0; i < 80; i++)
        {
            Assert.Contains($"HEADING{i:D3}", pdf);
            Assert.Contains($"paragraph{i:D3}", pdf);
        }
        for (int i = 0; i < 24; i++) Assert.Contains($"value{i:D3}", pdf);
    }

    [Fact]
    public void Generate_UnbrokenWordIsWrappedWithoutDroppingCharacters()
    {
        var word = new string('A', 500);
        var doc = new PdfContractDocument
        {
            Pages = [new PdfContractPage { Sections = [new PdfContractSection { Paragraphs = [word] }] }]
        };
        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc));
        var drawn = Regex.Matches(pdf, @"\((A+)\) Tj").Select(m => m.Groups[1].Value).ToArray();

        Assert.Equal(word, string.Concat(drawn));
        Assert.All(drawn, part => Assert.True(part.Length < 100));
    }

    [Fact]
    public void Generate_LongFieldTextIsNotTruncatedOrReplacedByAnAttestation()
    {
        var value = string.Join(" ", Enumerable.Range(0, 100).Select(i => $"entry{i:D3}"));
        var label = "A label longer than twenty eight characters is not an attestation";
        var doc = new PdfContractDocument
        {
            Fields =
            [
                new PdfContractField { Type = PdfFieldType.Text, Label = label, Value = value },
                new PdfContractField { Type = PdfFieldType.Checkbox, Label = label, Value = "false" }
            ]
        };
        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc));

        foreach (var word in value.Split(' ')) Assert.Contains(word, pdf);
        Assert.DoesNotContain("SWORN ATTESTATION & ACKNOWLEDGMENT", pdf);
    }

    [Fact]
    public void Generate_LongTitleAndSubtitleRemainVisible()
    {
        var title = string.Join(" ", Enumerable.Range(0, 80).Select(i => $"title{i:D3}"));
        var subtitle = string.Join(" ", Enumerable.Range(0, 80).Select(i => $"subtitle{i:D3}"));
        var doc = new PdfContractDocument
        {
            Pages = [new PdfContractPage { Title = title, Subtitle = subtitle }]
        };
        var pdf = Encoding.UTF8.GetString(PdfEngineService.GeneratePdfBytes(doc));

        foreach (var word in title.Split(' ')) Assert.Contains(word.ToUpperInvariant(), pdf);
        foreach (var word in subtitle.Split(' ')) Assert.Contains(word, pdf);
    }
}
