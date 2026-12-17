using System.Buffers;
using System.Globalization;

namespace Strafe;

/// <summary>Small growable text buffer that avoids StringBuilder's per-Build object and char-array churn.</summary>
internal ref struct HtmlBuffer
{
    private Span<char> _chars;
    private char[]? _rented;
    private int _length;

    public HtmlBuffer(int initialCapacity)
    {
        _rented = ArrayPool<char>.Shared.Rent(Math.Max(256, initialCapacity));
        _chars = _rented;
        _length = 0;
    }

    public void Append(string value)
    {
        if (value.Length == 0) return;
        Ensure(value.Length);
        value.AsSpan().CopyTo(_chars.Slice(_length));
        _length += value.Length;
    }

    public void Append(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) return;
        Ensure(value.Length);
        value.CopyTo(_chars.Slice(_length));
        _length += value.Length;
    }

    public void Append(char value)
    {
        Ensure(1);
        _chars[_length++] = value;
    }

    public void Append(int value)
    {
        Ensure(1);
        if (!value.TryFormat(_chars.Slice(_length), out int written, provider: CultureInfo.InvariantCulture))
        {
            Span<char> scratch = stackalloc char[16];
            value.TryFormat(scratch, out written, provider: CultureInfo.InvariantCulture);
            Ensure(written);
            scratch[..written].CopyTo(_chars.Slice(_length));
        }
        _length += written;
    }

    public void AppendFormatted(float value, ReadOnlySpan<char> format)
    {
        Span<char> scratch = stackalloc char[64];
        value.TryFormat(scratch, out int written, format, CultureInfo.CurrentCulture);
        Ensure(written);
        scratch[..written].CopyTo(_chars.Slice(_length));
        _length += written;
    }

    public override string ToString() => new(_chars[.._length]);

    public void Dispose()
    {
        if (_rented is null) return;
        ArrayPool<char>.Shared.Return(_rented);
        _rented = null;
    }

    private void Ensure(int additional)
    {
        int required = _length + additional;
        if (required <= _chars.Length) return;
        Grow(required);
    }

    private void Grow(int required)
    {
        int size = Math.Max(required, Math.Max(256, _chars.Length * 2));
        var replacement = ArrayPool<char>.Shared.Rent(size);
        _chars[.._length].CopyTo(replacement);
        if (_rented is not null) ArrayPool<char>.Shared.Return(_rented);
        _rented = replacement;
        _chars = replacement;
    }
}
