using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Biostox.Infrastructure.MarketData;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>How much of one of the SEC's archives is unpacked. What is read out of it: <see cref="FilePricesTests"/>.</summary>
public sealed class FailedDeliveriesTests
{
    private const string Rows = """
        20261102|00287Y109|ABBV|12|ABBVIE INC COM|219.00
        20261103|00287Y109|ABBV|10|ABBVIE INC COM|220.10

        """;

    [Fact]
    public void AnArchiveThatUnpacksToFarMoreThanItsSize_IsRefused_BeforeItIsUnpacked()
    {
        var zip = Zip(new byte[FailedDeliveries.MaxBytes + 1]);

        zip.Length.Should().BeLessThan(1024 * 1024);
        var parse = () => FailedDeliveries.Parse(zip, new HashSet<string>());
        parse.Should().Throw<InvalidDataException>().WithMessage("*too long*");
    }

    [Fact]
    public void AnArchiveThatStatesLessThanItHas_IsReadNoFurtherThanThat()
    {
        var zip = Zip(Encoding.Latin1.GetBytes(Rows + "20261104|00287Y109|ABBV|10|ABBVIE INC COM|220.90\n"));
        // The length in the directory at the end of the archive.
        var entry = zip.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(entry + 24), Rows.Length);

        FailedDeliveries.Parse(zip, new HashSet<string> { "ABBV" }).Should().Equal(new FiledClose("ABBV", new(2026, 11, 2), 220.10m));
    }

    private static byte[] Zip(byte[] content)
    {
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = zip.CreateEntry("cnsfails").Open())
            entry.Write(content);
        return file.ToArray();
    }
}
