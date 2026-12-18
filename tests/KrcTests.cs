using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace AirLyrics
{
    internal static class KrcTests
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("KRC: " + name);
        }

        // Independently zlib-compressed synthetic fixture for
        // [1000,1200]<0,400,0>A<600,250,0>B
        const string Fixture = "a3JjMTjb6kFqAkSXYAIDHUZnX7lxdlGnb4IH82AFAf3/4GvY3UcXMFjT";

        static string Pack(string text) => Pack(Encoding.UTF8.GetBytes(text));
        static string Pack(byte[] body)
        {
            using var output = new MemoryStream();
            var header = Encoding.ASCII.GetBytes("krc1");
            output.Write(header, 0, header.Length);
            output.WriteByte(0x78);
            output.WriteByte(0x9c);
            using (var deflate = new DeflateStream(output, CompressionMode.Compress, true))
                deflate.Write(body, 0, body.Length);
            int sum = 1, cumulative = 0;
            foreach (byte value in body)
            {
                sum = (sum + value) % 65521;
                cumulative = (cumulative + sum) % 65521;
            }
            foreach (int n in new[] { cumulative, sum })
            {
                output.WriteByte((byte)(n >> 8));
                output.WriteByte((byte)(n & 255));
            }
            var key = new byte[] { 64, 71, 97, 119, 94, 50, 116, 71, 81, 54, 49, 45, 206, 210, 110, 105 };
            byte[] data = output.ToArray();
            for (int i = 4; i < data.Length; i++) data[i] ^= key[(i - 4) % key.Length];
            return Convert.ToBase64String(data);
        }

        public static void Run()
        {
            var fixture = Krc.Parse(Fixture);
            Check(fixture?.Lines.Count == 1 && fixture.Lines[0].Text == "AB" &&
                fixture.Lines[0].Words.Count == 2 && fixture.Duration == 1.85, "zlib fixture");

            string body = "\uFEFF[id:$test]\r\n[language:ignored]\r\n" +
                "[13000,240000]<150,320,0>甲<820,400,0>乙\n" +
                "[0,2000]<0,1200,0>作词：测试\r" +
                "[3750,4000]<100,300,0>  Ab <520,320,0>🌠<840,150,0> <1200,500,0> 字  \r\n";
            var song = Krc.Parse(Pack(body));
            Check(song?.Lines.Count == 3 && song.Lines[0].Text == "作词：测试", "sort lines and keep credits");
            var line = song.Lines[1];
            Check(line.Start == 3.75 && line.End == 5.45 && line.Text == "Ab 🌠  字", "line and whitespace");
            Check(line.Words.Count == 3 && line.Words[0].Index == 0 && line.Words[0].Length == 2 &&
                line.Words[1].Index == 3 && line.Words[1].Length == 2 &&
                line.Words[2].Index == 7 && line.Words[2].Length == 1, "UTF-16 word ranges");
            Check(line.Words[0].Start == 3.85 && line.Words[0].End == 4.15 &&
                line.Words[1].Start == 4.27 && line.Words[1].End == 4.59 &&
                line.Words[2].Start == 4.95 && line.Words[2].End == 5.45, "offsets and word gaps");
            Check(song.Lines[2].End == 14.22 && song.Duration == 14.22, "ignore oversized outro span");

            var overlap = Krc.Parse(Pack("[1000,1800]<0,1000,0>A<700,400,0>B"));
            Check(overlap.Lines[0].Words[0].End == 1.7 && overlap.Lines[0].End == 2.1,
                "clip overlap at next onset");
            string invalid = "[2000,1000]<400,100,0>X<30,200,0>Y\n" +
                "[0,1000]<500,2200,0>A\n[0,1000]<0,0,0>B\n[50,900]<-10,50,0>C\n" +
                "[0,100000]<1,90000,0>D\n[86399999,200]<0,200,0>E\n" +
                "[10,100]<999999999999,55,0>F\n[0,50]<0,20,0>G<oops>\n";
            Check(Krc.Parse(Pack(invalid)) == null, "reject invalid word bounds and malformed tags");
            Check(Krc.Parse(Pack(invalid + "[100,300]<0,150,0>OK"))?.Lines.Single().Text == "OK",
                "one damaged row does not discard valid rows");
            Check(Krc.Parse(null) == null && Krc.Parse("") == null && Krc.Parse("?!") == null &&
                Krc.Parse("a3JjMQ==") == null, "bad base64 or truncated header");
            foreach (int index in new[] { 0, 4, 5, 6, Convert.FromBase64String(Fixture).Length - 1 })
            {
                byte[] data = Convert.FromBase64String(Fixture);
                data[index] ^= 0xff;
                Check(Krc.Parse(Convert.ToBase64String(data)) == null, "corrupted envelope at " + index);
            }
            Check(Krc.Parse(Pack(Encoding.ASCII.GetBytes("[10,100]<0,50,0>X").Concat(new byte[] { 0xff }).ToArray())) == null,
                "reject invalid UTF-8");
            Check(Krc.Parse(Pack("[0,500]<0,300,0>OK\n[language:" + new string('a', 1024 * 1024) + "]")) == null,
                "bound expansion including metadata");
            Check(Krc.Parse(Pack("[0,500]<0,300,0>" + new string('a', 16385))) == null, "row size budget");
            Check(Krc.Parse(Pack(string.Concat(Enumerable.Repeat("[0,500]<0,300,0>OK\n", 4097)))) == null,
                "line count budget");
            Check(Krc.Parse(Pack(string.Concat(Enumerable.Repeat("[0,500]<0,50,0>A<50,50,0>B<100,50,0>C" +
                "<150,50,0>D<200,50,0>E<250,50,0>F\n", 3400)))) == null, "word count budget");
            Console.WriteLine("PASS offline KRC decoding, bounded input, word timings and UTF-16 ranges");
        }
    }
}
