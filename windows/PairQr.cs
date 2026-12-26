using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;

static class PairQr {
 static readonly Lazy<Assembly> library=new Lazy<Assembly>(()=>{
   using(var input=typeof(PairQr).Assembly.GetManifestResourceStream("PactQr"))
   using(var buffer=new MemoryStream()){
     input.CopyTo(buffer);
     return Assembly.Load(buffer.ToArray());
   }
 });
 static Type QrType(string name){return library.Value.GetType("ZXing."+name,true);}
 internal static BitmapImage Encode(string value){
   dynamic writer=Activator.CreateInstance(QrType("BarcodeWriter"));
   writer.Format=(dynamic)Enum.Parse(QrType("BarcodeFormat"),"QR_CODE");
   writer.Options.Width=writer.Options.Height=264;
   writer.Options.Margin=4;
   using(var bitmap=(Bitmap)writer.Write("PACTLOCK:2:"+NativeMail.ParseCode(value)))
   using(var stream=new MemoryStream()){
     bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
     stream.Position=0;
     var result=new BitmapImage();
     result.BeginInit();result.CacheOption=BitmapCacheOption.OnLoad;result.StreamSource=stream;
     result.EndInit();result.Freeze();return result;
   }
 }
 internal static string Decode(string path){
   using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
     if(input.Length>12*1024*1024)throw new InvalidDataException("请选择小于 12 MB 的配对码图片。");
     using(var image=new Bitmap(input)){
       if((long)image.Width*image.Height>24000000)throw new InvalidDataException("请先裁剪出二维码。");
       dynamic reader=Activator.CreateInstance(QrType("BarcodeReader"));
       var result=reader.Decode(image);
       string value=result==null?null:(string)result.Text;
       if(value==null||!value.StartsWith("PACTLOCK:2:",StringComparison.Ordinal))throw new InvalidDataException("没有找到 PactLock 二维码。");
       return NativeMail.ParseCode(value);
     }
   }
 }
}
