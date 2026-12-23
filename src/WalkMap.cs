using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Campfire {
  // A small, original trail map. The trees and landmarks are illustrative.
  // Only the illuminated track is drawn from the isolated loop's samples.
  internal sealed class WalkMap {
    readonly WalkTrial scene;
    readonly DrawingGroup land=new DrawingGroup();
    readonly Point start,goal;
    readonly Random random=new Random(719);
    const double Scale=168;
    static Color Tone(uint c){return Color.FromArgb((byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c);}
    static Brush Ink(uint c){var b=new SolidColorBrush(Tone(c));b.Freeze();return b;}
    static Pen Line(uint c,double width){
      var p=new Pen(Ink(c),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
      p.Freeze();return p;
    }
    static void Fill(DrawingContext d,string markup,uint c){d.DrawGeometry(Ink(c),null,Geometry.Parse(markup));}
    static void Glow(DrawingContext d,Point p,double r,uint c){
      var b=new RadialGradientBrush(Tone(c),Tone(c&0xFFFFFF));b.Freeze();
      d.DrawEllipse(b,null,p,r,r);
    }
    static void Label(DrawingContext d,string text,Point p,uint color,double size=12){
      var font=new Typeface(new FontFamily("Microsoft YaHei UI, Microsoft YaHei"),FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
      var caption=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,size,Ink(color),1.0);
      d.DrawText(caption,new Point(p.X-caption.Width/2,p.Y-caption.Height/2));
    }
    static StreamGeometry Path(params Point[] points){
      var g=new StreamGeometry();
      using(var ctx=g.Open()){
        ctx.BeginFigure(points[0],false,false);
        for(int i=1;i<points.Length;i++)ctx.LineTo(points[i],true,true);
      }
      g.Freeze();return g;
    }
    static void Place(DrawingContext d,double x,double y,double scale){
      d.PushTransform(new MatrixTransform(scale,0,0,scale,x,y));
    }
    static void Fir(DrawingContext d,double x,double y,double scale){
      Place(d,x,y,scale);
      d.DrawEllipse(Ink(0x4D081F21),null,new Point(2,1),12,4);
      d.DrawLine(Line(0xFF634F37,2.5),new Point(0,-16),new Point(0,0));
      Fill(d,"M0 -52 L9 -33 5 -34 14 -20 8 -22 19 -6 6 -9 0 -6 -17 -6 -10 -19 -14 -18 -5 -34 -8 -32 Z",0xFF092A2B);
      Fill(d,"M0 -52 L0 -42 -1 -35 2 -28 -2 -30 0 -22 -5 -24 -2 -17 -7 -18 -3 -11 -14 -8 -9 -21 -12 -19 -5 -34 -7 -33Z",0xFF22544B);
      Fill(d,"M0 -52 L-2 -39 -6 -35 -3 -40 Z M-5 -30 L-3 -27 -11 -21 Z M-8 -19 L-6 -16 -13 -11 Z",0xFF56826B);
      d.DrawGeometry(null,Line(0x8A36665B,1.2),Geometry.Parse("M1 -41 L6 -34 M3 -31 L10 -23 M4 -20 L13 -11"));
      d.Pop();
    }
    static void Stone(DrawingContext d,double x,double y,double scale){
      Place(d,x,y,scale);
      d.DrawEllipse(Ink(0x550E2727),null,new Point(5,4),19,6);
      Fill(d,"M-17 1 L-13 -11 -1 -18 10 -14 16 -3 8 4 -7 5 Z",0xFF203937);
      Fill(d,"M-17 1 L-13 -11 -1 -18 6 -12 -6 -7 -9 3 Z",0xFF527264);
      Fill(d,"M-13 -11 L-1 -18 10 -14 1 -12 -6 -7 Z",0xFF839482);
      Fill(d,"M1 -12 L10 -14 16 -3 12 1 Z",0xFF39544F);
      d.Pop();
    }
    static void Cat(DrawingContext d,Point p){
      d.DrawEllipse(Ink(0x82051F1D),null,new Point(p.X+1,p.Y+3),21,5);
      Glow(d,p,36,0x89FFBD56);
      Place(d,p.X,p.Y,1);
      d.DrawGeometry(null,Line(0xFFF3CB83,5.8),Geometry.Parse("M-10 -12 C-30 -12 -20 -35 -31 -27"));
      d.DrawGeometry(null,Line(0xFF121D20,4),Geometry.Parse("M-10 -12 C-30 -12 -20 -35 -31 -27"));
      var silhouette=Geometry.Parse("M-15 -9 Q-17 -17 -6 -17 L6 -16 L10 -20 9 -29 15 -24 21 -27 21 -21 25 -16 20 -13 15 -12 13 -8 14 -2 17 0 10 0 8 -8 3 -6 -6 -7 -10 -3 -8 0 -15 0 -13 -5 Z");
      d.DrawGeometry(Ink(0xFF101C1D),Line(0xFFF2D9A1,1.15),silhouette);
      d.DrawLine(Line(0xFFD28B34,2),new Point(8,-17),new Point(14,-13));
      d.DrawEllipse(Ink(0xFFFFD67F),null,new Point(18.7,-18.7),1.1,1.4);
      d.Pop();
    }
    Point Project(double x,double z){return new Point(start.X+Scale*x,start.Y+Scale*z);}
    Point Project(WalkSample p){return Project(p.Forward,p.Across);}
    void Terrain(DrawingContext d){
      d.DrawRectangle(new LinearGradientBrush(Tone(0xFF183D3B),Tone(0xFF0B262C),63),null,new Rect(0,0,547,348));
      Glow(d,new Point(224,158),294,0x6B44775B);
      Glow(d,new Point(435,98),180,0x3725928D);
      var contour=Line(0x3D6B9D85,0.8);
      for(int n=0;n<14;n++){
        var p=new Point[66];
        for(int i=0;i<p.Length;i++){
          double a=Math.PI*2*i/(p.Length-1);
          double r=18+n*12+5*Math.Sin(a*4+n*0.14)+6*Math.Cos(a*7)+2*Math.Sin(a*13);
          p[i]=new Point(15+1.32*r*Math.Cos(a),321+r*0.72*Math.Sin(a));
        }
        d.DrawGeometry(null,contour,Path(p));
      }
      for(int n=0;n<13;n++){
        var p=new Point[67];
        for(int i=0;i<p.Length;i++){
          double a=Math.PI*2*i/(p.Length-1);
          double r=20+n*16+Math.Sin(5*a+0.15*n)*14+Math.Cos(3*a-1)*15;
          p[i]=new Point(286+1.45*r*Math.Cos(a),-31+r*0.71*Math.Sin(a));
        }
        d.DrawGeometry(null,contour,Path(p));
      }
      var stream=Geometry.Parse("M502 -20 C442 47 570 101 501 154 C460 186 546 228 443 275 Q411 290 387 369");
      d.DrawGeometry(null,Line(0xAA0B2528,37),stream);
      d.DrawGeometry(null,Line(0x8E508D81,30),stream);
      d.DrawGeometry(null,Line(0xFF154C54,26),stream);
      d.DrawGeometry(null,Line(0xDD20626A,19),stream);
      d.DrawGeometry(null,Line(0x956CA99C,1.5),Geometry.Parse("M489 -2 Q470 25 495 67 M509 94 Q525 124 501 144 M490 162 Q476 176 491 200 M487 222 Q488 240 462 257 M440 280 Q414 304 411 326"));
      d.DrawGeometry(null,Line(0x677DC1B2,1),Geometry.Parse("M502 71 Q516 100 509 120 M485 184 L490 197 M471 256 L454 269 M416 307 L407 327"));
      var grid=Line(0x175DA38B,0.8);
      for(double x=start.X;x<548;x+=Scale/2)d.DrawLine(grid,new Point(x,0),new Point(x,348));
      for(double y=start.Y-2*Scale;y<348;y+=Scale/2)d.DrawLine(grid,new Point(0,y),new Point(547,y));
      Point[] plan=scene.Code=="bend"?new[]{start,Project(1,0.36),goal}:new[]{start,goal};
      var trail=Path(plan);
      d.DrawGeometry(null,Line(0x25213629,78),trail);
      d.DrawGeometry(null,Line(0x23658B61,62),trail);
      d.DrawGeometry(null,Line(0x2A9E9355,41),trail);
      d.DrawGeometry(null,Line(0x22D8AE62,30),trail);
      for(int k=0;k<1120;k++){
        double x=random.NextDouble()*547,y=random.NextDouble()*348;
        double a=random.NextDouble();
        d.DrawEllipse(Ink(a>0.75?0x45669980u:0x32132726u),null,new Point(x,y),a*1.6+0.3,0.4+a);
      }
      for(int i=0;i<78;i++){
        double x=random.NextDouble()*543,y=20+random.NextDouble()*270;
        if((x>48&&x<471&&y>46&&y<261)||x>474)continue;
        for(int j=0;j<3;j++)d.DrawLine(Line(0x70548664,1),new Point(x,y),new Point(x+(j-1)*3,y-3-random.NextDouble()*4));
      }
      for(int i=0;i<16;i++){
        double x=-2+i*31;
        if(x>275&&scene.Code=="side")continue;
        Fir(d,x+random.NextDouble()*20,54+random.NextDouble()*30,0.65+random.NextDouble()*0.7);
      }
      for(int i=0;i<12;i++){
        double x=8+i*32;
        Fir(d,x+random.NextDouble()*18,309+random.NextDouble()*38,0.5+random.NextDouble()*0.85);
      }
      Fir(d,40,104,1.05);Fir(d,56,128,0.69);Fir(d,17,170,1.3);Fir(d,18,210,0.86);
      Fir(d,28,289,1.12);Fir(d,48,303,0.77);Fir(d,528,203,1.3);Fir(d,513,251,0.73);
      Fir(d,535,279,1);Fir(d,451,318,0.94);Fir(d,468,302,0.73);
      Stone(d,441,253,0.81);Stone(d,454,257,0.50);Stone(d,522,99,0.64);
      Stone(d,151,110,0.80);Stone(d,169,115,0.48);Stone(d,36,235,0.82);
      if(scene.Code=="bend"){
        Stone(d,253,179,1.65);Stone(d,278,177,1.08);Stone(d,230,168,0.72);
      }else if(scene.Code=="side"){
        Stone(d,303,234,1.67);Stone(d,336,228,1.23);Stone(d,282,220,0.94);
        Fir(d,357,237,1.25);Fir(d,384,245,0.89);
      }else{
        Stone(d,250,124,0.72);Fir(d,289,266,1.08);Fir(d,308,275,0.78);Fir(d,258,271,0.7);
      }
      var dash=new Pen(Ink(0xFFE6D6A1),1.9){DashStyle=new DashStyle(new[]{2.3,3.5},0),DashCap=PenLineCap.Round};
      dash.Freeze();
      d.DrawGeometry(null,dash,trail);
      if(plan.Length>2)d.DrawEllipse(Ink(0xFF1B4A40),Line(0xFFEBDDAE,1.5),plan[1],4.5,4.5);
      d.DrawEllipse(Ink(0xFF1B4A40),Line(0xFFF9DA99,2),start,5,5);
      Label(d,"起点",new Point(start.X,start.Y+23),0xFFDED9BC);
      Glow(d,goal,42,0x779EF4CA);
      d.DrawEllipse(null,Line(0xCA99E4C2,1.2),goal,16,16);
      d.DrawEllipse(null,Line(0x9B90CDAF,1.1),goal,12,12);
      Place(d,goal.X,goal.Y,1);
      Fill(d,"M0 -10 L2 -2 8 0 2 2 0 10 -2 2 -8 0 -2 -2Z",0xFFBBFFD3);
      d.Pop();
      Label(d,"目标",new Point(goal.X,goal.Y+31),0xFFCDF3D8);
      d.DrawRectangle(new LinearGradientBrush(Tone(0x00112C2C),Tone(0xD4082023),90),null,new Rect(0,282,547,66));
      var ruler=Line(0xEBF4EACC,1);
      d.DrawLine(ruler,new Point(23,326),new Point(23+Scale/2,326));
      for(int i=0;i<3;i++)d.DrawLine(ruler,new Point(23+i*Scale/4,323),new Point(23+i*Scale/4,329));
      Label(d,"0.5 米",new Point(136,325),0xFFDAE3CA);
    }
    internal WalkMap(WalkTrial trial){
      scene=trial;
      start=new Point(100,scene.Code=="side"?233:168);
      goal=Project(scene.GoalX,scene.GoalZ);
      using(var d=land.Open())Terrain(d);
      land.Freeze();
    }
    internal ImageSource Draw(int index,double portion){
      var all=new DrawingGroup();
      using(var d=all.Open()){
        d.PushClip(new RectangleGeometry(new Rect(0,0,547,348)));
        d.DrawDrawing(land);
        var sample=scene.Points[index];
        Point here=Project(sample);
        if(index+1<scene.Points.Count)here+=portion*(Project(scene.Points[index+1])-here);
        var travelled=new Point[index+2];
        for(int i=0;i<=index;i++)travelled[i]=Project(scene.Points[i]);
        travelled[index+1]=here;
        var way=Path(travelled);
        d.DrawGeometry(null,Line(0x33783F19,11),way);
        d.DrawGeometry(null,Line(0xDDDC7830,5),way);
        d.DrawGeometry(null,Line(0xFFFFCB68,2),way);
        for(int i=0;i<index;i+=4)d.DrawEllipse(Ink(0xFFFFE3A1),null,travelled[i],2,2);
        if(scene.Code=="obstacle"&&sample.Forward>=0.26){
          Point block=Project(0.97,0);
          Glow(d,block,46,0xB8DF7130);
          Place(d,block.X,block.Y,1);
          for(int j=-2;j<=2;j++)
            d.DrawRoundedRectangle(Ink(0xFF946746),Line(0xFF362E23,1),new Rect(-7,j*10,14,10),2,2);
          d.DrawLine(Line(0xFFFFC27B,3),new Point(0,-23),new Point(0,29));
          d.Pop();
        }
        if(sample.Step!=5){
          if(!scene.Arrived){
            d.DrawEllipse(null,Line(0xFFF29164,1.8),here,31,31);
            d.DrawLine(Line(0xFFFFBE82,3),here+new Vector(33,-9),here+new Vector(33,9));
          }else Glow(d,here,45,0x779CEDAD);
        }
        Cat(d,here);
        d.Pop();
      }
      var image=new DrawingImage(all);image.Freeze();return image;
    }
  }
}
