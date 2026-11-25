using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

sealed partial class Shelf
{
    static class SatelliteLook
    {
        public const float Width=310, Height=76, Radius=24, ShadowPad=7;
        public const float Padding=10, CoreRadius=31, TargetRadius=26, TextStart=89, ConfirmWidth=36, ConfirmInset=7;
        public const float TitleLineHeight=23, StatusLineHeight=18, LineGap=1;
        public const string StatusText="任务进行中";
        public const int RingLayers=3;
        public const float GapRatio=.22f, RotationSpeed=4.8f, LayerSpeedDelta=.18f;
        public const float OrbitTilt=-34, OrbitRatio=.40f, OrbitReach=1.26f, OrbitWidth=2.7f;
        public const double OrbitSeconds=7;
        public static readonly Color Shell=Color.FromArgb(34,40,47);
        public static readonly Color Edge=Color.FromArgb(58,67,75);
        public static readonly Color Ink=Color.FromArgb(237,241,245);
        public static readonly Color SoftInk=Color.FromArgb(163,175,185);
        public const float TitleSize=18.5f;
        public const float MinimumTitleSize=12.5f;
        static readonly string TitleFamily=ChooseFamily("Noto Serif SC Medium","Noto Serif SC","Microsoft YaHei UI");
        static readonly Font StatusFont=new Font(ChooseFamily("Noto Sans SC","Microsoft YaHei UI"),14,FontStyle.Regular,GraphicsUnit.Pixel);
        public static readonly Color[] Palette={
            Color.FromArgb(0x8a,0xbb,0xa6),Color.FromArgb(0x9e,0xcb,0xe5),
            Color.FromArgb(0xd5,0xb8,0x8e),Color.FromArgb(0xdc,0x89,0x89),Color.FromArgb(0xc9,0xcd,0xd2)
        };
        static readonly Color[] OrbitPalette={
            Color.FromArgb(138,246,181),Color.FromArgb(155,220,255),Color.FromArgb(255,221,145),
            Color.FromArgb(255,153,164),Color.FromArgb(226,233,241)
        };
        static readonly float[] SweepStops={0f,.125f,.25f,.375f,.5f,.625f,.75f,.875f,1f};
        const float SweepHalfAngle=58;

        public static float Corner(RectangleF face) { return Math.Min(Radius,Math.Min(face.Width,face.Height)/2); }
        public static float CoreOffset { get { return Padding+CoreRadius+4; } }
        public static PointF CoreCenter(RectangleF face) { return new PointF(face.Left+CoreOffset,Center(face).Y); }
        public static RectangleF ConfirmBox(RectangleF face) {
            return new RectangleF(face.Right-ConfirmWidth-ConfirmInset,face.Top,ConfirmWidth,face.Height);
        }
        public static float TextWidth(float width) { return width-TextStart-Padding; }
        public static float TopOfText(RectangleF face,float titleHeight) {
            return Center(face).Y-(titleHeight+LineGap+StatusLineHeight)/2;
        }
        public static Font MakeTitleFont(float size) {
            return new Font(TitleFamily,size,FontStyle.Regular,GraphicsUnit.Pixel);
        }
        static string ChooseFamily(params string[] names) {
            foreach(string name in names)
                using(var font=new Font(name,14,FontStyle.Regular,GraphicsUnit.Pixel))
                    if(string.Equals(font.FontFamily.Name,name,StringComparison.OrdinalIgnoreCase) &&
                        font.Height>0) return name;
            return FontFamily.GenericSansSerif.Name;
        }
        public static float FitTitleSize(Graphics g,string text,float width,float scale) {
            for(float size=TitleSize;size>MinimumTitleSize;size-=.5f) {
                using(var font=MakeTitleFont(size*scale))
                using(var layout=new StringFormat(StringFormatFlags.NoWrap))
                    if(g.MeasureString(text,font,new SizeF(8192,512),layout).Width<=width) return size;
            }
            return MinimumTitleSize;
        }
        public static bool IsOnCore(RectangleF face,PointF point,float radius) {
            var center=CoreCenter(face);
            float x=point.X-center.X,y=point.Y-center.Y;
            return Contains(face,point) && x*x+y*y<=radius*radius;
        }
        public static float FitZoom(Rectangle work,float zoom) {
            return Math.Min(zoom,Math.Min((work.Width-32f)/Width,(work.Height-32f)/330f));
        }
        public static void Setup(Graphics g,float zoom) {
            g.ResetTransform();
            g.ScaleTransform(zoom,zoom);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        }
        public static bool Contains(RectangleF area,PointF point) {
            float r=Corner(area);
            float x=Math.Max(area.Left+r,Math.Min(area.Right-r,point.X));
            float y=Math.Max(area.Top+r,Math.Min(area.Bottom-r,point.Y));
            float dx=point.X-x,dy=point.Y-y;
            return dx*dx+dy*dy<=r*r;
        }
        public static void PaintShell(Graphics g,RectangleF face,float opacity) {
            if(opacity<=0) return;
            using(var path=Rounded(face,Corner(face)))
            using(var fill=new SolidBrush(Alpha(Shell,opacity)))
            using(var edge=new Pen(Alpha(Edge,opacity),1)) {
                g.FillPath(fill,path);
                g.DrawPath(edge,path);
            }
        }
        public static Bitmap CreateBackdrop(Size size,RectangleF face,float zoom) {
            var result=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            using(var high=new Bitmap(size.Width*2,size.Height*2,PixelFormat.Format32bppPArgb)) {
                using(var g=Graphics.FromImage(high))
                using(var shadow=SoftShadow((int)Math.Ceiling(size.Width/zoom),(int)Math.Ceiling(size.Height/zoom),
                    face,Radius,2,4.8f,40)) {
                    Setup(g,zoom*2);
                    g.DrawImage(shadow,new RectangleF(0,0,shadow.Width/2f,shadow.Height/2f));
                    PaintShell(g,face,1);
                }
                using(var g=Graphics.FromImage(result)) {
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(high,new Rectangle(Point.Empty,size));
                }
            }
            return result;
        }
        public static Color OrbitColor(Color tone) {
            int index=Array.IndexOf(Palette,tone);
            return OrbitPalette[index>=0?index:0];
        }
        public static void PaintCore(Graphics g,PointF center,float scale,Color tone,double seconds,float orbitOpen=1) {
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            float radius=CoreRadius*OrbitReach;
            float a=radius*Mix(.38f,1,orbitOpen),b=radius*OrbitRatio*Mix(.23f,1,orbitOpen);
            float phase=(float)((seconds/OrbitSeconds*360+30)%360);
            var orbitColor=OrbitColor(tone);
            // Draw the far orbit before the opaque target, and the near orbit after it.
            if(orbitOpen>.01f) PaintOrbitHalf(g,a,b,phase,orbitColor,false,orbitOpen);
            using(var disc=new SolidBrush(Shell))
                g.FillEllipse(disc,-TargetRadius,-TargetRadius,TargetRadius*2,TargetRadius*2);
            float gap=360*GapRatio;
            for(int i=0;i<RingLayers;i++) {
                float ratio=(i+1f)/RingLayers;
                float r=TargetRadius*(.24f+.76f*ratio);
                float initial=33+i*118;
                float drift=(float)(seconds*RotationSpeed*(1+i*LayerSpeedDelta))*(i%2==0?1:-1);
                float thickness=i%2==1?2.3f:1.4f;
                using(var ring=new Pen(Alpha(tone,i==RingLayers-1?.71f:.91f),thickness) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round
                }) g.DrawArc(ring,-r,-r,r*2,r*2,initial+drift+gap/2,360-gap);
            }
            using(var centerDot=new SolidBrush(tone)) g.FillEllipse(centerDot,-5,-5,10,10);
            if(orbitOpen>.01f) PaintOrbitHalf(g,a,b,phase,orbitColor,true,orbitOpen);
            g.Restore(state);
        }
        static void PaintOrbitHalf(Graphics g,float a,float b,float phase,Color ink,bool near,float openness) {
            var state=g.Save();
            g.RotateTransform(OrbitTilt);
            var ring=new RectangleF(-a,-b,a*2,b*2);
            float start=near?0:180;
            float opacity=Smooth(openness),widthScale=Mix(.52f,1,openness);
            using(var halo=new Pen(Alpha(ink,.085f*opacity),9*widthScale))
            using(var glow=new Pen(Alpha(ink,.15f*opacity),5.3f*widthScale))
            using(var band=new Pen(Alpha(ink,.70f*opacity),OrbitWidth*widthScale)) {
                g.DrawArc(halo,ring,start,180);
                g.DrawArc(glow,ring,start,180);
                g.DrawArc(band,ring,start,180);
            }
            // The light is a continuous graded sweep. Split only at the depth boundary and angle wrap.
            for(int turn=-1;turn<=1;turn++) {
                float tail=phase+turn*360-SweepHalfAngle, tip=tail+2*SweepHalfAngle;
                float from=Math.Max(tail,start),to=Math.Min(tip,start+180);
                if(to<=from) continue;
                var p=EllipsePoint(a,b,tail); var q=EllipsePoint(a,b,tip);
                var bright=Color.FromArgb((ink.R*3+255)/4,(ink.G*3+255)/4,(ink.B*3+255)/4);
                using(var tint=SoftSweep(p,q,ink,.24f*opacity))
                using(var shine=SoftSweep(p,q,bright,.57f*opacity)) {
                    using(var aura=new Pen(tint,8*widthScale))
                    using(var flare=new Pen(shine,OrbitWidth*widthScale)) {
                        g.DrawArc(aura,ring,from,to-from);
                        g.DrawArc(flare,ring,from,to-from);
                    }
                }
            }
            g.Restore(state);
        }
        static LinearGradientBrush SoftSweep(PointF p,PointF q,Color color,float peak) {
            var shades=new Color[SweepStops.Length];
            for(int i=0;i<shades.Length;i++) {
                double light=Math.Sin(Math.PI*SweepStops[i]);
                shades[i]=Alpha(color,peak*(float)(light*light));
            }
            return new LinearGradientBrush(p,q,color,color) {
                InterpolationColors=new ColorBlend { Positions=SweepStops,Colors=shades }
            };
        }
        static PointF EllipsePoint(float a,float b,float degrees) {
            double angle=degrees*Math.PI/180,c=Math.Cos(angle),s=Math.Sin(angle);
            double radius=1/Math.Sqrt(c*c/(a*a)+s*s/(b*b));
            return new PointF((float)(radius*c),(float)(radius*s));
        }
        public static void PaintInfo(Graphics g,RectangleF face,string title,Font titleFont,
            Color tone,float textHeight,float opacity) {
            if(opacity<=0 || TextWidth(face.Width)<=8) return;
            float top=TopOfText(face,textHeight);
            float x=face.Left+TextStart;
            using(var brush=new SolidBrush(Alpha(Ink,opacity)))
            using(var format=new StringFormat { Trimming=StringTrimming.EllipsisCharacter })
                g.DrawString(title,titleFont,brush,new RectangleF(x,top,TextWidth(face.Width),textHeight+1),format);
            PaintStatus(g,new PointF(x+1,top+textHeight+LineGap),tone,opacity);
        }
        public static void PaintStatus(Graphics g,PointF position,Color tone,float opacity) {
            using(var brush=new SolidBrush(Alpha(tone,opacity))) g.DrawString(StatusText,StatusFont,brush,position);
        }
    }

    static PointF Center(RectangleF box) { return new PointF(box.Left+box.Width/2,box.Top+box.Height/2); }
    static float Mix(float a,float b,float t) { return a+(b-a)*t; }
    static float Smooth(float t) { return t*t*(3-2*t); }
    static float Fraction(float value) { return Math.Max(0,Math.Min(1,value)); }
    static Color Alpha(Color color,float opacity) { return Color.FromArgb((int)Math.Round(Fraction(opacity)*255),color); }
}
