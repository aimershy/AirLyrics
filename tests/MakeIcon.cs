using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class MakeIcon
{
    [STAThread] static void Main() {
        int[] sizes = {16, 24, 32, 48, 64, 128, 256};
        using(var writer=new BinaryWriter(File.Create(@"src\AirLyrics.ico"))) {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            int offset = 6 + 16*sizes.Length;
            using(var images = new MemoryStream()) {
                foreach(var size in sizes){
                    var layer=new DrawingVisual();
                    using(var d=layer.RenderOpen()) {
                        d.PushTransform(new ScaleTransform(size/64.0,size/64.0));
                        var paint=new LinearGradientBrush(Color.FromRgb(255,125,126),Color.FromRgb(232,29,94),72);
                        d.DrawRoundedRectangle(paint,null,new Rect(1,1,62,62),16,16);
                        var line=new Pen(Brushes.White,5.4){ StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round };
                        int[] heights={8,20,31,17,9};
                        for(int n=0;n<5;n++){
                            int x=14+n*9;
                            d.DrawLine(line,new Point(x,31-heights[n]/2.0),new Point(x,31+heights[n]/2.0));
                        }
                        d.Pop();
                    }
                    var img=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
                    img.Render(layer);
                    var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(img));
                    using(var png=new MemoryStream()){
                        encoder.Save(png);
                        writer.Write((byte)size); writer.Write((byte)size); writer.Write((ushort)0);
                        writer.Write((ushort)1); writer.Write((ushort)32); writer.Write((int)png.Length);
                        writer.Write(offset); offset+=(int)png.Length;
                        png.WriteTo(images);
                    }
                }
                images.WriteTo(writer.BaseStream);
            }
        }
    }
}
