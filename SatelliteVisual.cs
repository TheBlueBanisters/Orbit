using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

sealed partial class Shelf
{
    enum ReminderStatus { Pending, InProgress, DueSoon, Overdue, Completed }

    static class SatelliteLook
    {
        public const float Width=346, Height=90, Radius=28, ShadowPad=9;
        public const float Padding=16, CoreRadius=33, TextStart=109, MenuWidth=42;
        public const int RingLayers=3;
        public const float GapRatio=.22f, RotationSpeed=4.8f, LayerSpeedDelta=.18f;
        public const float OrbitTilt=-34, OrbitRatio=.35f, OrbitReach=1.26f, Glow=.22f;
        public const double OrbitSeconds=12;
        public static readonly Color Shell=Color.FromArgb(34,40,47);
        public static readonly Color Edge=Color.FromArgb(58,67,75);
        public static readonly Color Ink=Color.FromArgb(237,241,245);
        public static readonly Color SoftInk=Color.FromArgb(163,175,185);
        public const float TitleSize=22.5f;
        public static readonly Font TitleFont=new Font("Microsoft YaHei UI",TitleSize,FontStyle.Regular,GraphicsUnit.Pixel);
        static readonly Font StatusFont=new Font("Microsoft YaHei UI",16,FontStyle.Regular,GraphicsUnit.Pixel);
        static readonly Color[] Tones={
            Color.FromArgb(0x9e,0xcb,0xe5),Color.FromArgb(0x8a,0xbb,0xa6),
            Color.FromArgb(0xd5,0xb8,0x8e),Color.FromArgb(0xdc,0x89,0x89),Color.FromArgb(0xc9,0xcd,0xd2)
        };
        static readonly string[] Labels={"待处理","任务进行中","即将到期","已逾期","已完成"};

        public static Color Tone(ReminderStatus status) { return Tones[(int)status]; }
        public static string Label(ReminderStatus status) { return Labels[(int)status]; }
        public static float Corner(RectangleF face) { return Math.Min(Radius,Math.Min(face.Width,face.Height)/2); }
        public static float CoreOffset { get { return Padding+CoreRadius+4; } }
        public static PointF CoreCenter(RectangleF face) { return new PointF(face.Left+CoreOffset,Center(face).Y); }
        public static RectangleF MenuBox(RectangleF face) {
            return new RectangleF(face.Right-MenuWidth,face.Top,MenuWidth,face.Height);
        }
        public static float TextWidth(float width) { return width-TextStart-MenuWidth; }
        public static float FitZoom(Rectangle work,float zoom) {
            return Math.Min(zoom,Math.Min((work.Width-32f)/Width,(work.Height-32f)/330f));
        }
        public static void Setup(Graphics g,float zoom) {
            g.ResetTransform();
            g.ScaleTransform(zoom,zoom);
            g.SmoothingMode=SmoothingMode.AntiAlias;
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
        public static void PaintCore(Graphics g,PointF center,float scale,Color tone,double seconds) {
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            float a=CoreRadius*OrbitReach,b=a*OrbitRatio;
            double phase=seconds/OrbitSeconds*Math.PI*2-1.93;
            bool near=Math.Sin(phase)>=0;
            // Draw the far orbit before the opaque target, and the near orbit after it.
            PaintOrbitHalf(g,tone,a,b,phase,false,!near);
            using(var disc=new SolidBrush(Shell))
                g.FillEllipse(disc,-CoreRadius,-CoreRadius,CoreRadius*2,CoreRadius*2);
            float gap=360*GapRatio;
            for(int i=0;i<RingLayers;i++) {
                float ratio=(i+1f)/RingLayers;
                float r=CoreRadius*(.24f+.76f*ratio);
                float initial=33+i*118;
                float drift=(float)(seconds*RotationSpeed*(1+i*LayerSpeedDelta))*(i%2==0?1:-1);
                float thickness=i%2==1?2.7f:1.55f;
                using(var ring=new Pen(Alpha(tone,i==RingLayers-1?.71f:.91f),thickness) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round
                }) g.DrawArc(ring,-r,-r,r*2,r*2,initial+drift+gap/2,360-gap);
            }
            using(var centerDot=new SolidBrush(tone)) g.FillEllipse(centerDot,-6,-6,12,12);
            PaintOrbitHalf(g,tone,a,b,phase,true,near);
            g.Restore(state);
        }
        static void PaintOrbitHalf(Graphics g,Color tone,float a,float b,double phase,bool near,bool particle) {
            var state=g.Save();
            g.RotateTransform(OrbitTilt);
            using(var ring=new Pen(Alpha(tone,near?.82f:.45f),near?1.65f:1.35f))
                g.DrawArc(ring,-a,-b,a*2,b*2,near?0:180,180);
            if(particle) {
                float x=a*(float)Math.Cos(phase),y=b*(float)Math.Sin(phase);
                using(var shape=new GraphicsPath()) {
                    shape.AddEllipse(x-4.6f,y-4.6f,9.2f,9.2f);
                    using(var glow=new PathGradientBrush(shape) {
                        CenterColor=Alpha(tone,Glow),SurroundColors=new[]{Alpha(tone,0)}
                    }) g.FillPath(glow,shape);
                }
                using(var dot=new SolidBrush(Alpha(tone,near?1:.64f)))
                    g.FillEllipse(dot,x-2.25f,y-2.25f,4.5f,4.5f);
            }
            g.Restore(state);
        }
        public static void PaintDots(Graphics g,PointF center,float opacity) {
            using(var dots=new SolidBrush(Alpha(SoftInk,.74f*opacity)))
                for(int i=-1;i<=1;i++)
                    g.FillEllipse(dots,center.X-1.7f,center.Y+i*5.8f-1.7f,3.4f,3.4f);
        }
        public static void PaintInfo(Graphics g,RectangleF face,string title,ReminderStatus status,
            Color tone,float textHeight,float opacity,bool menuHover) {
            if(opacity<=0 || TextWidth(face.Width)<=8) return;
            float top=Center(face).Y-(textHeight+20)/2-1;
            float x=face.Left+TextStart;
            using(var brush=new SolidBrush(Alpha(Ink,opacity)))
            using(var format=new StringFormat { Trimming=StringTrimming.EllipsisCharacter })
                g.DrawString(title,TitleFont,brush,new RectangleF(x,top,TextWidth(face.Width),textHeight+1),format);
            PaintStatus(g,Label(status),new PointF(x+1,top+textHeight),tone,opacity);
            var center=Center(MenuBox(face));
            if(menuHover) {
                using(var shape=Rounded(Centered(new SizeF(28,32),center),9))
                using(var fill=new SolidBrush(Alpha(SoftInk,.10f))) g.FillPath(fill,shape);
            }
            PaintDots(g,center,opacity);
        }
        public static void PaintStatus(Graphics g,string label,PointF position,Color tone,float opacity) {
            using(var brush=new SolidBrush(Alpha(tone,opacity))) g.DrawString(label,StatusFont,brush,position);
        }
    }

    static PointF Center(RectangleF box) { return new PointF(box.Left+box.Width/2,box.Top+box.Height/2); }
    static float Mix(float a,float b,float t) { return a+(b-a)*t; }
    static float Smooth(float t) { return t*t*(3-2*t); }
    static float Fraction(float value) { return Math.Max(0,Math.Min(1,value)); }
    static Color Tint(Color from,Color to,float t) {
        return Color.FromArgb((int)Math.Round(Mix(from.R,to.R,t)),(int)Math.Round(Mix(from.G,to.G,t)),(int)Math.Round(Mix(from.B,to.B,t)));
    }
    static Color Alpha(Color color,float opacity) { return Color.FromArgb((int)Math.Round(Fraction(opacity)*255),color); }
}
