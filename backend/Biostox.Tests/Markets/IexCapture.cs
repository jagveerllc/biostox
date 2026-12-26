using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace Biostox.Tests.Markets;

/// <summary>Writes a small file like IEX's: a gzipped pcapng capture of IEX-TP segments with TOPS messages.</summary>
internal sealed class IexCapture
{
    private readonly MemoryStream _blocks = new();

    public IexCapture()
    {
        Block(0x0A0D0D0A, [.. UInt32(0x1A2B3C4D), 1, 0, 0, 0, .. new byte[8].Select(_ => (byte)0xFF)]);
        Block(1, [1, 0, 0, 0, 0, 0, 4, 0]);
    }

    public IexCapture Trade(string symbol, decimal price, byte flags = 0) => Packet(TradeMessage(symbol, price, flags));

    /// <summary>The system event at 16:00 in New York, or 13:00 on a half day.</summary>
    public IexCapture Close() => Packet([(byte)'S', (byte)'M', .. new byte[8]]);

    /// <summary>One segment with several messages, in a tagged frame when <paramref name="vlan"/>.</summary>
    public IexCapture Packet(params byte[][] messages) => Packet(false, messages);

    public IexCapture Packet(bool vlan, params byte[][] messages)
    {
        byte[] payload = [.. messages.SelectMany(m => (byte[])[.. UInt16(m.Length), .. m])];
        byte[] segment = [1, 0, 3, 0x80, .. new byte[8], .. UInt16(payload.Length), .. UInt16(messages.Length), .. new byte[24], .. payload];
        byte[] ip = [0x45, .. new byte[8], 17, .. new byte[10]];
        byte[] frame = [.. new byte[12], .. vlan ? (byte[])[0x81, 0, 0, 5] : [], 8, 0, .. ip, .. new byte[8], .. segment];
        Block(6, [.. new byte[12], .. UInt32(frame.Length), .. UInt32(frame.Length), .. frame, .. new byte[(4 - frame.Length % 4) % 4]]);
        return this;
    }

    public static byte[] TradeMessage(string symbol, decimal price, byte flags = 0)
    {
        var message = new byte[38];
        message[0] = (byte)'T';
        message[1] = flags;
        Encoding.ASCII.GetBytes(symbol.PadRight(8)).CopyTo(message, 10);
        BinaryPrimitives.WriteInt64LittleEndian(message.AsSpan(22), (long)(price * 10_000));
        return message;
    }

    public byte[] Bytes => _blocks.ToArray();

    public HttpResponseMessage Response()
    {
        var file = new MemoryStream();
        using (var gzip = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(Bytes);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.ToArray()) };
    }

    private void Block(uint type, byte[] body)
    {
        var length = UInt32(body.Length + 12);
        _blocks.Write([.. UInt32(type), .. length, .. body, .. length]);
    }

    private static byte[] UInt32(long value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
        return bytes;
    }

    private static byte[] UInt16(int value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)value);
        return bytes;
    }
}
