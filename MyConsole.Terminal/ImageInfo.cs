namespace MyConsole.Terminal;

/// <summary>Reads the pixel size of PNG, GIF and JPEG data without decoding it (the emulator needs it to reserve rows).</summary>
public static class ImageInfo
{
    public static bool TryGetSize(ReadOnlySpan<byte> d, out int width, out int height)
    {
        width = height = 0;
        if (d.Length >= 24 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47)
        {
            width = (d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19];
            height = (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23];
        }
        else if (d.Length >= 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F')
        {
            width = d[6] | (d[7] << 8);
            height = d[8] | (d[9] << 8);
        }
        else if (d.Length >= 4 && d[0] == 0xFF && d[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < d.Length)
            {
                if (d[i] != 0xFF) { i++; continue; }
                var marker = d[i + 1];
                if (marker == 0xFF) { i++; continue; }
                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }
                var length = (d[i + 2] << 8) | d[i + 3];
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    height = (d[i + 5] << 8) | d[i + 6];
                    width = (d[i + 7] << 8) | d[i + 8];
                    break;
                }
                i += 2 + length;
            }
        }
        return width > 0 && height > 0 && width < 100_000 && height < 100_000;
    }
}
