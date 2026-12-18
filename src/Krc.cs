using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AirLyrics
{
    // Parser for the base64 content field of a KRC download. No disk or network access.
    internal static class Krc
    {
        const int MaxBase64 = 512 * 1024, MaxInflated = 1024 * 1024;
        const int MaxLines = 4096, MaxWords = 20000, MaxRow = 16384;
        const int DayMs = 24 * 60 * 60 * 1000;
        static readonly byte[] Mask = {
            0x40, 0x47, 0x61, 0x77, 0x5e, 0x32, 0x74, 0x47,
            0x51, 0x36, 0x31, 0x2d, 0xce, 0xd2, 0x6e, 0x69
        };
        static readonly Regex Row = new Regex(@"^\[([0-9]{1,8}),([0-9]{1,8})\]");
        static readonly Regex Token = new Regex(@"\G<([0-9]{1,8}),([0-9]{1,8}),0>");

        static string Decode(string base64)
        {
            if (string.IsNullOrEmpty(base64) || base64.Length > MaxBase64) return null;
            byte[] data = Convert.FromBase64String(base64);
            if (data.Length < 12 || data[0] != 'k' || data[1] != 'r' ||
                data[2] != 'c' || data[3] != '1') return null;
            for (int i = 4; i < data.Length; i++) data[i] ^= Mask[(i - 4) % Mask.Length];

            // .NET Framework DeflateStream expects raw DEFLATE. Validate the zlib
            // envelope ourselves, including its big-endian Adler-32 trailer.
            int cmf = data[4], flg = data[5];
            if ((cmf & 15) != 8 || (cmf >> 4) > 7 || (flg & 32) != 0 ||
                (cmf * 256 + flg) % 31 != 0) return null;
            int end = data.Length - 4;
            using var stream = new MemoryStream(data, 6, end - 6, false);
            using var inflate = new DeflateStream(stream, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] block = new byte[8192];
            int a = 1, b = 0, n;
            while ((n = inflate.Read(block, 0, block.Length)) > 0)
            {
                if (output.Length + n > MaxInflated) return null;
                for (int i = 0; i < n; i++)
                {
                    a = (a + block[i]) % 65521;
                    b = (b + a) % 65521;
                }
                output.Write(block, 0, n);
            }
            if (b != data[end] * 256 + data[end + 1] || a != data[end + 2] * 256 + data[end + 3])
                return null;
            return new UTF8Encoding(false, true).GetString(output.GetBuffer(), 0, (int)output.Length);
        }

        static int Number(Match match, int index) =>
            int.Parse(match.Groups[index].Value, NumberStyles.None, CultureInfo.InvariantCulture);

        static Line ReadLine(string row, Match header)
        {
            int start = Number(header, 1), span = Number(header, 2);
            if (start >= DayMs || span <= 0 || span > DayMs) return null;
            var line = new Line { Start = start / 1000.0 };
            var text = new StringBuilder();
            Word prior = null;
            for (int pos = header.Length; pos < row.Length;)
            {
                var token = Token.Match(row, pos);
                if (!token.Success) return null;
                int offset = Number(token, 1), duration = Number(token, 2);
                pos += token.Length;
                int next = row.IndexOf('<', pos);
                if (next < 0) next = row.Length;
                string part = row.Substring(pos, next - pos);
                pos = next;
                if (text.Length == 0) part = part.TrimStart();
                int index = text.Length;
                text.Append(part);
                if (string.IsNullOrWhiteSpace(part)) continue;

                // A final line may be advertised as lasting the whole recording.
                // Use only its relative syllable timestamps, preserving genuine rests.
                if (duration <= 0 || duration > 60000 || offset + duration > span ||
                    start + offset + duration > DayMs) return null;
                double onset = (start + offset) / 1000.0;
                if (prior != null)
                {
                    if (onset <= prior.Start) return null;
                    prior.End = Math.Min(prior.End, onset);
                }
                prior = new Word {
                    Start = onset, End = (start + offset + duration) / 1000.0,
                    Index = index + part.Length - part.TrimStart().Length, Length = part.Trim().Length
                };
                line.Words.Add(prior);
            }
            if (prior == null) return null;
            line.Text = text.ToString().TrimEnd();
            line.End = prior.End;
            return line;
        }

        internal static Lyrics Parse(string base64)
        {
            string content;
            try { content = Decode(base64); }
            catch (Exception e) when (e is FormatException || e is ArgumentException ||
                                      e is IOException || e is InvalidDataException) { return null; }
            if (string.IsNullOrEmpty(content) || content.IndexOf('\0') >= 0) return null;
            var song = new Lyrics();
            int rows = 0, words = 0;
            using var reader = new StringReader(content.TrimStart('\uFEFF'));
            string row;
            while ((row = reader.ReadLine()) != null)
            {
                var header = Row.Match(row);
                if (!header.Success) continue; // Includes language/translation metadata.
                if (++rows > MaxLines || row.Length > MaxRow) return null;
                var line = ReadLine(row, header);
                if (line == null) continue; // One corrupt row must not erase usable timings.
                words += line.Words.Count;
                if (words > MaxWords) return null;
                song.Lines.Add(line);
                song.Duration = Math.Max(song.Duration, line.End);
            }
            if (song.Lines.Count == 0) return null;
            song.Lines = song.Lines.OrderBy(l => l.Start).ToList();
            return song;
        }
    }
}
