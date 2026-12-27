using Biostox.Infrastructure.Iex;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>What is read out of one of IEX's files.</summary>
public sealed class TopsFileTests
{
    [Fact]
    public async Task TheLastTradeInRegularHours_IsKept_ForEachSymbol()
    {
        var file = new IexCapture()
            .Trade("ABBV", 100m, flags: 0x40)
            .Packet(IexCapture.TradeMessage("ABBV", 101.5m), [(byte)'Q', .. new byte[41]], IexCapture.TradeMessage("MRNA", 24.1234m, flags: 0x20))
            .Packet(vlan: true, IexCapture.TradeMessage("ABBV", 102.25m))
            .Close()
            .Trade("ABBV", 110m, flags: 0x40)
            .Trade("LLY", 900m, flags: 0x60);

        (await ReadAsync(file.Bytes)).Should().BeEquivalentTo(new Dictionary<string, decimal> { ["ABBV"] = 102.25m, ["MRNA"] = 24.1234m },
            "trades before the opening and after the close don't count, and odd lots do");
    }

    [Fact]
    public async Task AFileLargerThanTheBuffer_IsReadToItsEnd()
    {
        var file = new IexCapture();
        for (var i = 1; i <= 20_000; i++)
            file.Trade("ABBV", i);

        file.Bytes.Length.Should().BeGreaterThan(2 << 20);
        (await ReadAsync(file.Close().Bytes))["ABBV"].Should().Be(20_000m);
    }

    [Fact]
    public async Task AFileThatEndsEarly_OrIsAnother_IsRefused()
    {
        var trade = new IexCapture().Trade("ABBV", 100m);
        await Refused(trade.Bytes, "*before the market closed*");
        await Refused(trade.Close().Bytes[..^3], "*before the market closed*");
        await Refused(new byte[64], "*pcapng*");
        await Refused(new IexCapture().Packet([(byte)'T', 0]).Close().Bytes, "*shorter than it says*");
    }

    [Fact]
    public async Task OnlyTheSymbolsAskedFor_AreKept_WhateverElseAMessageSays()
    {
        var file = new IexCapture().Trade("ABBV", 100m).Trade("AAPL", 300m).Trade("ABBV\0", 1m).Trade("ABB", 2m).Trade("\u007fABBV", 3m)
            .Trade("LLY", 0m).Trade("MRNA", -1m).Close();

        (await TopsFile.LastTradesAsync(new MemoryStream(file.Bytes), new HashSet<string> { "ABBV", "LLY", "MRNA", "LONGSYMBOL", "ÄBBV" }, default))
            .Should().BeEquivalentTo(new Dictionary<string, decimal> { ["ABBV"] = 100m });
    }

    [Fact]
    public async Task AFileThatGoesOnAndOn_IsRefused()
    {
        var file = new IexCapture().Trade("ABBV", 100m).Close().Bytes;
        var read = () => TopsFile.LastTradesAsync(new MemoryStream(file), Symbols, default, maxBytes: file.Length - 1);
        await read.Should().ThrowAsync<InvalidDataException>().WithMessage("*too long*");
        (await TopsFile.LastTradesAsync(new MemoryStream(file), Symbols, default, maxBytes: file.Length)).Should().HaveCount(1);
    }

    private static readonly HashSet<string> Symbols = ["ABBV", "LLY", "MRNA"];

    private static async Task Refused(byte[] file, string message)
    {
        var read = () => ReadAsync(file);
        await read.Should().ThrowAsync<InvalidDataException>().WithMessage(message);
    }

    private static Task<IReadOnlyDictionary<string, decimal>> ReadAsync(byte[] file) =>
        TopsFile.LastTradesAsync(new MemoryStream(file), Symbols, default);
}
