using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Animation;

namespace Campfire {
  internal class Artwork {
    internal readonly Grid Root;
    internal readonly Canvas Pet;
    public T Get<T>(string name) where T : class { return (T)Root.FindName(name); }
    static object Load(string name) {
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        return XamlReader.Load(stream);
    }
    public Artwork() {
      Root=(Grid)Load("Camp");
      Pet=(Canvas)Load("Familiar");
      Get<Viewbox>("Art").Child=Pet;
    }

    public void Animate(bool enable) {
      var blink=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(6.4),RepeatBehavior=RepeatBehavior.Forever};
      foreach(double instant in new[]{ 1.76, 4.95, 5.19 }) {
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(instant))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.07,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(instant+.08))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(instant+.16))));
      }
      var eyes=((Canvas)Pet.FindName("Eyes")).RenderTransform;
      eyes.BeginAnimation(ScaleTransform.ScaleYProperty,enable?blink:null);
      var bob=new DoubleAnimation(0,-2.0,TimeSpan.FromSeconds(1.55)){
          AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
      Get<Viewbox>("Art").RenderTransform.BeginAnimation(TranslateTransform.YProperty,enable?bob:null);
      var glow=new DoubleAnimation(.42,1,TimeSpan.FromSeconds(.93)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};
      ((UIElement)Pet.FindName("Sparkles")).BeginAnimation(UIElement.OpacityProperty,enable?glow:null);
    }
    static byte[] Render(FrameworkElement element, int scale) {
      Size size=new Size(element.Width,element.Height);
      element.Measure(size); element.Arrange(new Rect(size)); element.UpdateLayout();
      var image=new RenderTargetBitmap((int)size.Width*scale,(int)size.Height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
      image.Render(element);
      var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
      using(var ms=new MemoryStream()) { png.Save(ms); return ms.ToArray(); }
    }
    public static void Preview(string dir) {
      Directory.CreateDirectory(dir);
      var art=new Artwork();
      art.Animate(true); art.Animate(false);
      var crop=new Grid{Width=476,Height=178,ClipToBounds=true};
      art.Root.VerticalAlignment=VerticalAlignment.Bottom;
      art.Root.Margin=new Thickness(0,-128,0,0);
      crop.Children.Add(art.Root);
      File.WriteAllBytes(Path.Combine(dir,"bubble.png"),Render(crop,2));
      crop.Children.Clear();
      art=new Artwork();
      art.Root.Margin=new Thickness();
      art.Get<StackPanel>("Editor").Visibility=Visibility.Visible;
      art.Get<TextBox>("Input").Text="等等，谁负责把风？";
      art.Get<TextBlock>("Hint").Visibility=Visibility.Collapsed;
      File.WriteAllBytes(Path.Combine(dir,"chat.png"),Render(art.Root,2));
      art.Get<Viewbox>("Art").Child=null;
      var avatar=new Viewbox{Width=256,Height=256,Child=art.Pet,Stretch=Stretch.Uniform};
      byte[] png=Render(avatar,1);
      File.WriteAllBytes(Path.Combine(dir,"cat.png"),png);
      using(var w=new BinaryWriter(File.Create(Path.Combine(dir,"Campfire.ico")))){
        w.Write((short)0);w.Write((short)1);w.Write((short)1);
        w.Write(0);w.Write((short)1);w.Write((short)32);w.Write(png.Length);w.Write(22);w.Write(png);
      }
    }
  }
}
