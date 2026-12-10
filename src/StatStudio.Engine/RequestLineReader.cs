using System.Text;

namespace StatStudio.Engine;

internal sealed class RequestLineReader(Stream input, int maxBytes = 32 * 1024 * 1024)
{
    private readonly byte[] buffer = new byte[16 * 1024];
    private readonly UTF8Encoding utf8 = new(false, true);
    private int offset, end;
    private bool first = true;

    public string? ReadLine()
    {
        using var frame = new MemoryStream();
        bool oversized = false;
        while (true)
        {
            if (offset == end)
            {
                offset = 0;
                end = input.Read(buffer);
                if (end == 0)
                {
                    if (!oversized && frame.Length == 0) return null;
                    break;
                }
            }
            var bytes = buffer.AsSpan(offset, end - offset);
            int newline = bytes.IndexOfAny((byte)'\n', (byte)'\r');
            int count = newline < 0 ? bytes.Length : newline;
            oversized |= frame.Length + count > maxBytes;
            if (!oversized) frame.Write(bytes[..count]);
            offset += count;
            if (newline >= 0) { offset++; break; }
        }
        bool stripBom = first;
        first = false;
        if (oversized) throw new InvalidDataException("Request exceeds the frame limit.");
        var data = frame.GetBuffer().AsSpan(0, (int)frame.Length);
        if (stripBom && data.StartsWith(Encoding.UTF8.Preamble)) data = data[3..];
        return utf8.GetString(data);
    }
}
