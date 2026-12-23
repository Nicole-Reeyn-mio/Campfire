using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Campfire {
  // Original vector pieces, drawn in one coordinate system. Nothing on the
  // board corresponds to a position in the game.
  internal sealed class PracticeBoard:FrameworkElement {
    const int Tile=56;
    static readonly Dictionary<string,Brush> paints=new Dictionary<string,Brush>();
    static readonly Dictionary<string,Geometry> shapes=new Dictionary<string,Geometry>();
    internal BoardRound Round;
    int FocusCell {get{return Round.Pick>=0?Round.Pick:Round.Cat;}}
    internal Action<int> Choose;
    internal int Hover=-1;
    internal double Motion=1,Swing=1;
    static DrawingGroup ground;
    internal PracticeBoard(){
      Width=Tile*Practice.Width;Height=Tile*Practice.Height;
      Focusable=true;Cursor=Cursors.Hand;
      Clip=new RectangleGeometry(new Rect(0,0,Width,Height),15,15);
      MouseMove+=delegate(object sender,MouseEventArgs e){
        int n=TileAt(e.GetPosition(this));
        if(n!=Hover){Hover=n;InvalidateVisual();}
      };
      MouseLeave+=delegate{Hover=-1;InvalidateVisual();};
      MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
        Focus();int n=TileAt(e.GetPosition(this));
        if(n>=0&&Choose!=null)Choose(n);e.Handled=true;
      };
      GotKeyboardFocus+=delegate{if(Hover<0&&Round!=null)Hover=FocusCell;InvalidateVisual();};
      LostKeyboardFocus+=delegate{Hover=-1;InvalidateVisual();};
      KeyDown+=delegate(object sender,KeyEventArgs e){
        if(Round==null)return;
        int n=Hover>=0?Hover:FocusCell;
        switch(e.Key){
          case Key.Left:if(Practice.X(n)>0)n--;break;
          case Key.Right:if(Practice.X(n)<Practice.Width-1)n++;break;
          case Key.Up:if(Practice.Y(n)>0)n-=Practice.Width;break;
          case Key.Down:if(Practice.Y(n)<Practice.Height-1)n+=Practice.Width;break;
          case Key.Space:case Key.Enter:if(Choose!=null)Choose(n);break;
          default:return;
        }
        e.Handled=true;Hover=n;InvalidateVisual();
      };
    }
    internal static int TileAt(Point p){
      if(!(p.X>=0&&p.Y>=0&&p.X<Practice.Width*Tile&&p.Y<Practice.Height*Tile))return -1;
      return Practice.Cell((int)(p.X/Tile),(int)(p.Y/Tile));
    }
    static Point At(int cell){return new Point((Practice.X(cell)+0.5)*Tile,(Practice.Y(cell)+0.5)*Tile);}
    static Brush B(string ink){
      if(ink==null)return null;
      Brush brush;
      if(paints.TryGetValue(ink,out brush))return brush;
      brush=(Brush)new BrushConverter().ConvertFromString(ink);brush.Freeze();paints[ink]=brush;
      return brush;
    }
    static Pen P(string ink,double stroke=1){
      if(ink==null)return null;
      var pen=new Pen(B(ink),stroke){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
      pen.Freeze();return pen;
    }
    static void Path(DrawingContext dc,string shape,string color,string line=null,double stroke=1){
      Geometry art;
      if(!shapes.TryGetValue(shape,out art)){
        art=Geometry.Parse(shape);art.Freeze();shapes[shape]=art;
      }
      dc.DrawGeometry(B(color),P(line,stroke),art);
    }
    static void Dot(DrawingContext dc,double x,double y,double w,double h,string color,string line=null,double stroke=1){
      dc.DrawEllipse(B(color),P(line,stroke),new Point(x,y),w,h);
    }
    static void Local(DrawingContext dc,Point p){dc.PushTransform(new TranslateTransform(p.X,p.Y));}
    static void Ground(DrawingContext dc){
      var green=new LinearGradientBrush(Color.FromRgb(208,226,193),Color.FromRgb(244,229,185),57);
      dc.DrawRectangle(green,null,new Rect(0,0,504,336));
      Path(dc,"M-6 50 Q83 131 177 73 T339 102 T520 13 L520 -8 H-6Z","#93B4D2AD");
      Path(dc,"M-4 225 C128 240 95 160 220 192 S375 190 515 129 L515 178 C397 262 299 249 220 237 S111 298 -4 274Z","#9EFEEDC8");
      Path(dc,"M274 345 Q308 278 412 274 Q483 277 507 214 L510 345Z","#C2D7AC");
      Path(dc,"M-4 268 Q65 280 90 341 L-4 341Z","#B7D7BF");
      Path(dc,"M-4 282 Q50 283 74 341 L-4 341Z","#78BBB4");
      Path(dc,"M-4 296 Q31 295 45 331 M5 310 Q14 309 23 317",null,"#B7E1C8",2);
      Path(dc,"M455 -4 Q465 26 508 46 L508 -4Z","#7CB5AB");
      Path(dc,"M472 -4 Q480 15 499 24",null,"#BAE6D1",2);
      var rnd=new Random(360);
      for(int i=0;i<118;i++){
        double x=rnd.Next(504),y=rnd.Next(336);
        if(i%6==0){
          Local(dc,new Point(x,y));
          Path(dc,"M-6 -1 Q-4 -8 0 0 Q1 -9 4 -8 L2 0 Q6 -4 8 -3 L4 1Z","#706A9966");
          if(i%4==0){Dot(dc,-5,-4,2,2,"#FFFADE");Dot(dc,0,-9,1.7,1.7,"#FFF6D7");}
          dc.Pop();
        }else Dot(dc,x,y,rnd.Next(1,4),1.4,i%3==1?"#52FFFBE1":"#2B719067");
      }
      var line=P("#42FBFFF1");
      for(int i=1;i<Practice.Width;i++)dc.DrawLine(line,new Point(i*Tile,0),new Point(i*Tile,336));
      for(int j=1;j<Practice.Height;j++)dc.DrawLine(line,new Point(0,j*Tile),new Point(504,j*Tile));
      for(int i=1;i<Practice.Width;i++)for(int j=1;j<Practice.Height;j++)Dot(dc,i*Tile,j*Tile,1.5,1.5,"#68FFFFFF");
    }
    static void Obstacle(DrawingContext dc,bool rock,bool shrub){
      Dot(dc,1,12,21,8,"#42536846");
      if(rock){
        Path(dc,"M-23 4 L-9 -14 L7 -17 L21 -4 L23 10 L4 17 L-18 12Z","#758078","#546253",1.6);
        Path(dc,"M-23 4 L-9 -14 L7 -17 L15 -6 L1 4Z","#CBD0B5");
        Path(dc,"M-23 4 L1 4 L4 17 L-18 12Z","#98A699");
        Path(dc,"M-9 -14 L-4 -8 L-10 -2 M14 -6 L7 2 L9 9",null,"#667267",1.2);
        return;
      }
      if(shrub){
        Dot(dc,0,0,20,19,"#407866");Dot(dc,-14,7,9,9,"#4D8767");Dot(dc,14,4,10,10,"#417964");
        Dot(dc,0,-7,16,15,"#669E70");Dot(dc,-11,-2,10,10,"#6DA772");Dot(dc,12,-6,9,11,"#5C946A");
        Path(dc,"M-12 -7 Q-10 -16 -3 -17 M0 -16 Q6 -15 8 -12 M-18 0 Q-15 -5 -11 -5",null,"#9EC78B",3);
        Dot(dc,6,-4,2.2,2.2,"#FFE1A1");Dot(dc,10,-1,2,2,"#FFD891");
      }else{
        Path(dc,"M-18 -6 L-17 6 L-22 14 L-9 13 L0 18 L11 14 L21 15 L17 5 L17 -7Z","#956443","#6F503B",1.6);
        Path(dc,"M-14 -2 L-11 10 M-5 -1 L-4 13 M7 -3 L7 10 M14 -6 L12 4",null,"#C5864B",2.6);
        Dot(dc,0,-6,18,11,"#E9B775","#7E5738",1.8);Dot(dc,0,-6,12,7,"#EEC585","#B67940",1.1);
        Path(dc,"M0 -5 C-6 -4 -5 -10 1 -9 Q6 -9 6 -6 M10 -12 L6 -9",null,"#B77945",1.4);
        Path(dc,"M-15 9 Q-25 11 -24 0 Q-18 0 -15 9 Q-16 -2 -11 -3 Q-8 5 -15 9","#568F58");
      }
    }
    static void Hero(DrawingContext dc){
      Dot(dc,0,5,22,21,"#41564637");
      Dot(dc,0,0,21,21,"#B96935","#FFFBDF",3);
      Dot(dc,0,0,17,17,null,"#EDB867",1.3);
      Path(dc,"M0 -14 L4 -4 L12 0 L4 4 L0 14 L-4 4 L-12 0 L-4 -4Z","#FFF5CC");
      Dot(dc,0,0,3.5,3.5,"#D78C38");
    }
    static void Cat(DrawingContext dc){
      Dot(dc,0,6,22,21,"#38534339");
      Dot(dc,0,0,22,22,"#187665","#FFFFEA",2.8);
      Path(dc,"M-16 0 L-17 -19 L-6 -13 Q0 -15 6 -13 L17 -19 L16 -1 Q21 16 0 16 Q-21 16 -16 0Z","#32283C");
      Path(dc,"M-14 -14 L-9 -11 L-14 -8Z M14 -14 L9 -11 L14 -8Z","#CB8C84");
      Dot(dc,-7,0,3.3,4,"#FFDE84");Dot(dc,7,0,3.3,4,"#FFDE84");
      Dot(dc,-6.3,0,1,2.8,"#352D40");Dot(dc,7.7,0,1,2.8,"#352D40");
      Path(dc,"M-1.7 4 L1.7 4 L0 6Z","#F3AE8B");
      Path(dc,"M-12 5 L-19 4 M-12 8 L-18 9 M12 5 L19 4 M12 8 L18 9",null,"#F9EFC1",1);
      Path(dc,"M-13 11 Q0 17 13 11 L12 16 Q0 21 -12 16Z","#BFEDD3");
      Dot(dc,0,17,3,3,"#FED574");
    }
    static void Target(DrawingContext dc,bool landed,bool miss){
      Dot(dc,0,18,21,6,"#40534335");
      Path(dc,"M-12 20 L0 -10 L12 20 M-5 11 L5 11",null,"#81492E",4.5);
      Dot(dc,0,-4,18,18,"#BB5432","#844329",1.3);
      Dot(dc,0,-4,15,15,"#FFF2CF");Dot(dc,0,-4,11,11,"#CF5834");Dot(dc,0,-4,7,7,"#FFF5DD");Dot(dc,0,-4,4,4,"#BD452C");
      if(landed){
        Path(dc,"M0 -27 L5 -11 L22 -14 L10 -3 L21 10 L5 6 L0 21 L-6 7 L-24 9 L-11 -4 L-22 -13 L-6 -10Z","#FFF49C","#D88828",1.4);
        Dot(dc,0,-3,6,6,"#FFFDF2");
      }else if(miss)Path(dc,"M13 -18 Q32 -17 24 -2 M16 -13 Q24 -12 21 -7",null,"#FFFCF0",2.5);
    }
    static void Flag(DrawingContext dc,int tile,bool selected){
      Local(dc,At(tile));
      bool pine=tile==ScoutTrip.Pine;
      if(selected)Dot(dc,0,0,25,25,"#A9FFFFDC","#166955",1.8);
      Dot(dc,0,3,19,19,"#4C47644A");
      Dot(dc,0,0,19,19,pine?"#2D7B5D":"#317F96","#FFFDE9",2.5);
      if(pine){
        Path(dc,"M0 -14 L-7 -4 H-4 L-10 3 H-5 L-12 10 H12 L5 3 H10 L4 -4 H7Z","#EAF5CA");
        Path(dc,"M0 9 V13",null,"#FFD58A",2);
      }else{
        Path(dc,"M0 -14 C-3 -9 -10 -2 -10 3 A10 10 0 1 0 10 3 C10 -2 3 -9 0 -14Z","#CCF2E5");
        Path(dc,"M-6 3 Q-6 8 0 9",null,"#5AA6B9",2);
      }
      dc.Pop();
    }
    static void TravelMap(DrawingContext dc){
      Path(dc,"M366 12 Q423 67 451 160 T525 211 L520 272 C474 257 458 233 436 173 Q398 49 345 26Z","#9672BEB6");
      Path(dc,"M473 192 Q488 213 505 223 M454 54 Q457 61 461 68",null,"#AAE0F4CF",2);
      Path(dc,"M340 324 Q362 311 425 297 Q459 262 505 267 L505 345 L336 345Z","#574F9880");
      Path(dc,"M143 336 Q106 267 167 210 T187 117 T236 -5 L512 -5 V337Z","#1D337465");
    }
    protected override void OnRender(DrawingContext dc){
      if(ground==null){
        var terrain=new DrawingGroup();
        using(var drawing=terrain.Open())Ground(drawing);
        terrain.Freeze();ground=terrain;
      }
      dc.DrawDrawing(ground);
      var l=Round;if(l==null)return;
      var drill=l as Practice;var trip=l as ScoutTrip;
      if(trip!=null)TravelMap(dc);
      for(int i=0;i<Practice.Size;i++){
        var pt=At(i);
        if(l.Wall(i)){
          Local(dc,pt);
          Obstacle(dc,trip!=null?trip.Rock==i:drill.Scene==Drill.Barricade&&Practice.Y(i)==3,i%3!=0);
          dc.Pop();
        }else if(drill!=null&&i!=l.Player&&i!=drill.Dummy&&!l.Running&&drill.Turn&&Practice.Distance(i,l.Cat)<=drill.Left)
          Dot(dc,pt.X,pt.Y,3.4,3.4,"#5C2D8260");
        if(!l.Running&&!l.Finished&&Hover==i)
          dc.DrawRoundedRectangle(B("#56FFFEFA"),P("#156653",1.8),new Rect(pt.X-25,pt.Y-25,50,50),9,9);
      }
      Local(dc,At(l.Player));Hero(dc);dc.Pop();
      if(drill!=null&&drill.Present){
        Local(dc,At(drill.Dummy));Target(dc,drill.Struck&&!drill.Missed,drill.Missed);
        if(!drill.Visible){
          Dot(dc,0,0,27,21,"#F2E4EFDF");Dot(dc,-14,2,18,13,"#FFE8F4E6");Dot(dc,12,-3,18,16,"#FFE8F4E6");
          Path(dc,"M-20 -6 Q-14 -12 -5 -6 T12 -6 M-13 4 Q-8 -1 -1 4 T19 3",null,"#76A29A",2);
        }
        dc.Pop();
      }
      foreach(int n in l.Trail){
        Local(dc,At(n));
        Dot(dc,-2,3,4.3,3.5,"#9A236D5B");Dot(dc,-5,-3,1.9,2,"#9A236D5B");
        Dot(dc,0,-4,1.9,2,"#9A236D5B");Dot(dc,4,-1,1.9,2,"#9A236D5B");
        dc.Pop();
      }
      var cat=At(l.Cat);
      if(Motion<1&&l.Trail.Count>0){
        var from=At(l.Trail[l.Trail.Count-1]);
        double t=Motion*Motion*(3-2*Motion);
        cat=new Point(from.X+(cat.X-from.X)*t,from.Y+(cat.Y-from.Y)*t-Math.Sin(t*Math.PI)*6);
      }
      var start=cat;
      var link=new Pen(B("#167561"),3.4){DashStyle=new DashStyle(new[]{1.0,2.0},0),DashCap=PenLineCap.Round};
      foreach(int n in l.Route){
        var end=At(n);
        dc.DrawLine(link,start,end);
        Dot(dc,end.X,end.Y,5,5,"#14725C","#F8FFDF",1.5);
        start=end;
      }
      if(trip!=null){
        Flag(dc,ScoutTrip.Pine,trip.Pick==ScoutTrip.Pine);
        Flag(dc,ScoutTrip.Brook,trip.Pick==ScoutTrip.Brook);
        if(trip.Returning&&!trip.Finished){
          Local(dc,At(trip.Player));Dot(dc,0,0,26,26,null,"#9A4929",1.6);dc.Pop();
        }
      }else if(l.Pick>=0){
        Local(dc,At(l.Pick));
        if(drill.Kind==MoveKind.Walk){
          Dot(dc,0,0,15,15,"#8AFFFCDC","#137460",2);
          Path(dc,"M-5 -7 V8 M-5 -7 L8 -2 L-5 1","#1D785F","#1D785F",2);
        }else {
          Path(dc,"M-24 -11 V-24 H-11 M11 -24 H24 V-11 M24 11 V24 H11 M-11 24 H-24 V11",null,"#AD3B26",2.4);
        }
        dc.Pop();
      }
      if(drill!=null&&drill.Struck&&Swing<1){
        var aim=At(drill.Dummy);
        double t=Swing,kick=Math.Sin(Math.PI*t);
        cat=new Point(cat.X+(aim.X-cat.X)*kick*.31,cat.Y+(aim.Y-cat.Y)*kick*.31-kick*7);
        Local(dc,aim);
        dc.PushOpacity(kick);
        dc.PushTransform(new RotateTransform(-65+125*t));
        Path(dc,"M-32 6 Q-22 -33 20 -25 Q-11 -21 -32 6Z","#FFFBE0","#E2AE46",1.2);
        Path(dc,"M-25 -17 Q-10 -32 7 -31",null,"#FCF4BC",2);
        dc.Pop();dc.Pop();dc.Pop();
      }
      Local(dc,cat);Cat(dc);dc.Pop();
      if(trip!=null&&trip.Alarm){
        Local(dc,cat);
        Dot(dc,18,-20,11,11,"#B73E2C","#FFF8D7",2);
        Path(dc,"M18 -26 V-20 M18 -15 V-15.1",null,"#FFF9DD",3);
        dc.Pop();
      }
      dc.DrawRoundedRectangle(null,P("#3B2F6B4C",1.5),new Rect(1,1,Width-2,Height-2),14,14);
    }
  }
}
