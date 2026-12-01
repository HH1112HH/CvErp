using System.Text;
using CvErp.Web.Helpers;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class CsvTests
{
    [Fact]
    public void Export_UsesVietnameseFormat_AndEscapesSeparators()
    {
        var result = Csv.Export(
            "test.csv",
            new[] { "Tên", "Giá trị" },
            new List<IReadOnlyList<object?>>
            {
                new object?[] { "Có; dấu phẩy", 1234.5m },
                new object?[] { "Bình thường", true },
                new object?[] { null, 7 }
            });

        var text = Encoding.UTF8.GetString(result.FileContents, 3, result.FileContents.Length - 3);
        var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Tên;Giá trị", lines[0]);
        Assert.Equal("\"Có; dấu phẩy\";1234,5", lines[1]);
        Assert.Equal("Bình thường;Có", lines[2]);
        Assert.Equal(";7", lines[3]);
    }
}
