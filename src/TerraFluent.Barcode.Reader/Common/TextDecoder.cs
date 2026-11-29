using System.Text;

namespace TerraFluent.Barcode.Reader.Common;

/// <summary>
/// Collects payload bytes and turns them into text, switching character sets at ECI
/// (Extended Channel Interpretation) designators.
/// </summary>
internal sealed class TextDecoder : IDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly StringBuilder _text = new();
    private readonly MemoryStream _pending = new();
    private readonly MemoryStream _all = new();
    private System.Text.Encoding? _encoding; // null: no ECI seen, guess UTF-8 or ISO-8859-1

    public bool SawEci { get; private set; }

    public void AppendByte(byte b)
    {
        _pending.WriteByte(b);
        _all.WriteByte(b);
    }

    public void AppendAscii(char c) => AppendByte((byte)c);

    /// <summary>Adds bytes in a fixed character set (such as Shift JIS from QR Kanji mode).</summary>
    public void AppendWithEncoding(byte[] bytes, System.Text.Encoding? encoding)
    {
        Flush();
        _all.Write(bytes, 0, bytes.Length);
        _text.Append(encoding is null ? new string('�', bytes.Length / 2) : encoding.GetString(bytes));
    }

    public void SetEci(int designator)
    {
        Flush();
        SawEci = true;
        _encoding = EncodingForEci(designator);
    }

    public void Dispose()
    {
        _pending.Dispose();
        _all.Dispose();
    }

    public string Text()
    {
        Flush();
        return _text.ToString();
    }

    public byte[] Bytes() => _all.ToArray();

    private void Flush()
    {
        if (_pending.Length == 0) return;
        var bytes = _pending.ToArray();
        _pending.SetLength(0);
        _text.Append(Decode(bytes, _encoding));
    }

    internal static string Decode(byte[] bytes, System.Text.Encoding? encoding)
    {
        if (encoding is not null) return encoding.GetString(bytes);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Latin1(bytes);
        }
    }

    internal static string Latin1(byte[] bytes)
    {
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++) chars[i] = (char)bytes[i];
        return new string(chars);
    }

    /// <summary>Shift JIS, if the runtime has it (.NET Framework, or .NET with CodePagesEncodingProvider registered).</summary>
    internal static System.Text.Encoding? ShiftJis => TryGet(932);

    /// <summary>The character set an ECI designator names, or <c>null</c> to guess.</summary>
    private static System.Text.Encoding? EncodingForEci(int designator) => designator switch
    {
        0 or 2 => TryGet(437),
        1 or 3 => Latin1Encoding.Instance,
        >= 4 and <= 13 => TryGet(28592 + designator - 4), // ISO-8859-2 to ISO-8859-11
        >= 15 and <= 18 => TryGet(28603 + designator - 15), // ISO-8859-13 to ISO-8859-16
        20 => ShiftJis,
        21 => TryGet(1250),
        22 => TryGet(1251),
        23 => TryGet(1252),
        24 => TryGet(1256),
        25 => System.Text.Encoding.BigEndianUnicode,
        26 => System.Text.Encoding.UTF8,
        27 or 170 => System.Text.Encoding.ASCII,
        28 => TryGet(950),
        29 => TryGet(54936),
        30 => TryGet(949),
        _ => null,
    };

    private static System.Text.Encoding? TryGet(int codePage)
    {
        try
        {
            return System.Text.Encoding.GetEncoding(codePage);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>ISO-8859-1, which netstandard2.0 does not always provide.</summary>
    private sealed class Latin1Encoding : System.Text.Encoding
    {
        public static readonly Latin1Encoding Instance = new();

        public override int GetByteCount(char[] chars, int index, int count) => count;

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            for (var i = 0; i < charCount; i++) bytes[byteIndex + i] = chars[charIndex + i] < 256 ? (byte)chars[charIndex + i] : (byte)'?';
            return charCount;
        }

        public override int GetCharCount(byte[] bytes, int index, int count) => count;

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            for (var i = 0; i < byteCount; i++) chars[charIndex + i] = (char)bytes[byteIndex + i];
            return byteCount;
        }

        public override int GetMaxByteCount(int charCount) => charCount;

        public override int GetMaxCharCount(int byteCount) => byteCount;
    }
}
