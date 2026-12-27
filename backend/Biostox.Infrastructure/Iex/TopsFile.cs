using System.Buffers.Binary;
using System.Text;

namespace Biostox.Infrastructure.Iex;

/// <summary>
/// Reads the last trades out of a TOPS 1.6 capture: a pcapng file of UDP packets, each an IEX-TP segment with messages. All
/// numbers are little-endian but those of Ethernet and IP. Anything that isn't a trade or the market's close is passed over.
/// However long a file is, no more of it is kept than one block and a price for each symbol asked for.
/// </summary>
internal static class TopsFile
{
    /// <summary>The longest file to read, unpacked. IEX's have 20 to 50 GB.</summary>
    internal const long MaxBytes = 200L << 30;

    private const int BufferSize = 1 << 20;
    private const int SymbolLength = 8;

    private const uint SectionHeader = 0x0A0D0D0A;
    private const uint ByteOrder = 0x1A2B3C4D;
    private const uint EnhancedPacket = 6;

    private const int SegmentHeader = 40;
    private const byte TradeReport = (byte)'T';
    private const byte SystemEvent = (byte)'S';
    private const byte EndOfRegularHours = (byte)'M';
    private const byte ExtendedHours = 0x40;

    /// <summary>The last trade of each of <paramref name="symbols"/> that has one.</summary>
    public static async Task<IReadOnlyDictionary<string, decimal>> LastTradesAsync(Stream file, IReadOnlySet<string> symbols, CancellationToken cancellationToken,
        long maxBytes = MaxBytes)
    {
        var buffer = new byte[BufferSize];
        var keys = symbols.Where(s => s.Length <= SymbolLength && Ascii.IsValid(s)).ToDictionary(Key);
        var trades = new Trades(keys.Keys);
        int start = 0, end = 0;
        var length = 0L;
        while (true)
        {
            start += ReadBlocks(buffer.AsSpan(start, end - start), trades);
            buffer.AsSpan(start, end - start).CopyTo(buffer);
            (start, end) = (0, end - start);
            var read = await file.ReadAsync(buffer.AsMemory(end), cancellationToken);
            if (read == 0)
                break;
            end += read;
            if ((length += read) > maxBytes)
                throw new InvalidDataException("The file is too long.");
        }
        if (end > 0 || !trades.Closed)
            throw new InvalidDataException("The file ends before the market closed.");
        return trades.Last.Where(t => t.Value > 0).ToDictionary(t => keys[t.Key], t => t.Value / 10_000m, StringComparer.Ordinal);
    }

    /// <summary>Reads the whole blocks in <paramref name="data"/> and says how many bytes they had.</summary>
    private static int ReadBlocks(ReadOnlySpan<byte> data, Trades trades)
    {
        var done = 0;
        while (data.Length - done >= 12)
        {
            var type = BinaryPrimitives.ReadUInt32LittleEndian(data[done..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(data[(done + 4)..]);
            if (length is < 12 or > BufferSize || type == SectionHeader && BinaryPrimitives.ReadUInt32LittleEndian(data[(done + 8)..]) != ByteOrder)
                throw new InvalidDataException("The file isn't a pcapng capture.");
            if (length > data.Length - done)
                break;
            if (type == EnhancedPacket)
                ReadPacket(data.Slice(done, (int)length), trades);
            done += (int)length;
        }
        return done;
    }

    private static void ReadPacket(ReadOnlySpan<byte> block, Trades trades)
    {
        try
        {
            var frame = block.Slice(28, BinaryPrimitives.ReadInt32LittleEndian(block[20..]));
            var ip = frame[12] == 0x81 && frame[13] == 0 ? frame[18..] : frame[14..]; // 0x8100: a VLAN tag comes first.
            if (ip[0] >> 4 != 4 || ip[9] != 17) // IPv4 and UDP
                return;
            var segment = ip[((ip[0] & 15) * 4 + 8)..];
            var messages = segment.Slice(SegmentHeader, BinaryPrimitives.ReadUInt16LittleEndian(segment[12..]));
            while (messages.Length > 0)
            {
                var message = messages.Slice(2, BinaryPrimitives.ReadUInt16LittleEndian(messages));
                trades.Read(message);
                messages = messages[(2 + message.Length)..];
            }
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("A packet of the file is shorter than it says.", e);
        }
    }

    /// <summary>A symbol as a message has it: eight characters, padded with spaces.</summary>
    private static ulong Key(string symbol) => BinaryPrimitives.ReadUInt64LittleEndian(Encoding.ASCII.GetBytes(symbol.PadRight(SymbolLength)));

    private sealed class Trades(IEnumerable<ulong> symbols)
    {
        /// <summary>The price of each symbol's latest trade, in hundredths of a cent. 0 before there is one.</summary>
        public Dictionary<ulong, long> Last { get; } = symbols.ToDictionary(s => s, _ => 0L);

        public bool Closed { get; private set; }

        public void Read(ReadOnlySpan<byte> message)
        {
            if (message[0] == TradeReport && (message[1] & ExtendedHours) == 0)
            {
                var symbol = BinaryPrimitives.ReadUInt64LittleEndian(message[10..]);
                var price = BinaryPrimitives.ReadInt64LittleEndian(message[22..]);
                if (Last.ContainsKey(symbol))
                    Last[symbol] = price;
            }
            else if (message[0] == SystemEvent && message[1] == EndOfRegularHours)
                Closed = true;
        }
    }
}
