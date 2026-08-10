namespace SparkClipboard.Core.Clipboard;

public static class Crc32ClipFingerprint
{
    private static readonly uint[] LookupTable = BuildLookupTable();

    public static uint Compute(ClipboardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var crc = uint.MaxValue;
        foreach (var format in snapshot.Formats)
        {
            foreach (var value in format.Data.Span)
            {
                crc = LookupTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
            }
        }

        return ~crc;
    }

    /// <summary>Computes the same CRC-32 over an arbitrary byte sequence (used by short-lived in-memory fingerprints).</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc = LookupTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] BuildLookupTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) == 0 ? value >> 1 : 0xEDB88320u ^ (value >> 1);
            }

            table[index] = value;
        }

        return table;
    }
}
