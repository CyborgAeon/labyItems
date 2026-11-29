using System.Text;
using ClosedXML.Excel;
using labyItems.Services;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace labyItems.Tests;

public sealed class BattleboardDocumentServiceTests : ServiceTestBase
{
    [Fact]
    public async Task PreservesInnateRankMarksAndQualifiedRulesInRenderedPages()
    {
        var fontRoot = Path.Combine(ServiceTestEnvironment.RepoRoot, "labyItems", "Resources", "Fonts");
        foreach (var face in new[] { "LibreCaslonText-Regular.ttf", "LibreCaslonText-Bold.ttf" })
            FileSystem.SetPackageOverride(face, () => File.OpenRead(Path.Combine(fontRoot, face)));

        var path = Path.Combine(ServiceTestEnvironment.CacheDirectory, "pdf-overflow-fixture.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Battleboard");
            sheet.Cell("A1").Value = "PAC";
            sheet.Cell("F4").Value = 3;
            sheet.Cell("F4").Style.Fill.BackgroundColor = XLColor.Black;
            sheet.Cell("N4").Value = "Spiritual Nature – half effect from magic-based mantics";
            sheet.Cell("AE4").Value = 8;
            workbook.SaveAs(path);
        }

        var result = await new BattleboardDocumentService().ConvertExcelToPdfAsync(path);

        using var pdf = PdfReader.Open(result, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
        var gridCommands = pdf.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue;
        Assert.Contains("\nB\n", Encoding.ASCII.GetString(gridCommands));
    }
}
