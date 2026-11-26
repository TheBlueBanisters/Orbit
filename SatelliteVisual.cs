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
        public const float TitleLineHeight=23, StatusLineHeight=18, LineGap=-2;
        public const string StatusText="任务进行中";
        public const int RingLayers=3;
        public const float GapRatio=.22f, RotationSpeed=4.8f, LayerSpeedDelta=.18f;
        public const float OrbitTilt=-34, OrbitRatio=.40f, OrbitReach=1.26f, OrbitWidth=2.7f;
        public const double OrbitSeconds=6.4;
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
        static readonly Bitmap[] CoreBeds=new Bitmap[Palette.Length];
        static readonly float[] RimGlowWidths={12,10,8,6,4,2.6f};
        static readonly float[] RimGlowOpacities={.018f,.022f,.032f,.045f,.074f,.15f};
        const int OrbitDistanceSamples=360, OrbitLightStops=33;
        static readonly double[] OrbitDistances=MeasureOrbit();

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
        public static void PaintShell(Graphics g,RectangleF face,float opacity,Color? haloTone=null) {
            if(opacity<=0) return;
            using(var path=Rounded(face,Corner(face)))
            using(var fill=new SolidBrush(Alpha(Shell,opacity)))
            using(var edge=new Pen(Alpha(Edge,opacity),1)) {
                if(haloTone.HasValue) {
                    var light=OrbitColor(haloTone.Value);
                    for(int i=0;i<RimGlowWidths.Length;i++)
                        using(var glow=new Pen(Alpha(light,RimGlowOpacities[i]*opacity),RimGlowWidths[i]))
                            g.DrawPath(glow,path);
                    var litRim=Tint(light,Color.White,.25f);
                    using(var rim=new LinearGradientBrush(face,Alpha(litRim,.8f*opacity),
                        Alpha(haloTone.Value,.58f*opacity),LinearGradientMode.ForwardDiagonal)) {
                        edge.Brush=rim;
                        g.FillPath(fill,path);
                        g.DrawPath(edge,path);
                    }
                    return;
                }
                g.FillPath(fill,path);
                g.DrawPath(edge,path);
            }
        }
        public static Bitmap CreateBackdrop(Size size,RectangleF face,float zoom,Color? haloTone) {
            var result=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            using(var high=new Bitmap(size.Width*2,size.Height*2,PixelFormat.Format32bppPArgb)) {
                using(var g=Graphics.FromImage(high))
                using(var shadow=SoftShadow((int)Math.Ceiling(size.Width/zoom),(int)Math.Ceiling(size.Height/zoom),
                    face,Radius,2,4.8f,40)) {
                    Setup(g,zoom*2);
                    g.DrawImage(shadow,new RectangleF(0,0,shadow.Width/2f,shadow.Height/2f));
                    PaintShell(g,face,1,haloTone);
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
        public static Color CoreDotColor(Color tone) {
            Color light=OrbitColor(tone);
            return Color.FromArgb((tone.R+light.R+510)/4,(tone.G+light.G+510)/4,(tone.B+light.B+510)/4);
        }
        static Color Tint(Color from,Color to,float amount) {
            return Color.FromArgb((int)Math.Round(Mix(from.R,to.R,amount)),
                (int)Math.Round(Mix(from.G,to.G,amount)),(int)Math.Round(Mix(from.B,to.B,amount)));
        }
        public static void PaintCore(Graphics g,PointF center,float scale,Color tone,double seconds,bool halo,float orbitOpen=1) {
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            if(orbitOpen>.01f) PaintOrbit(g,tone,seconds,orbitOpen,halo);
            else PaintTarget(g,tone,seconds,halo);
            g.Restore(state);
        }
        static void PaintTarget(Graphics g,Color tone,double seconds,bool halo) {
            if(halo) {
                int index=Math.Max(0,Array.IndexOf(Palette,tone));
                var bed=CoreBeds[index]??(CoreBeds[index]=CreateCoreBed(tone));
                const float size=CoreRadius+2;
                g.DrawImage(bed,new RectangleF(-size,-size,size*2,size*2));
            } else using(var disc=new SolidBrush(Shell))
                g.FillEllipse(disc,-TargetRadius,-TargetRadius,TargetRadius*2,TargetRadius*2);
            float gap=360*GapRatio;
            using(var glint=halo?new Pen(Alpha(Tint(OrbitColor(tone),Color.White,.36f),.91f),.7f) {
                StartCap=LineCap.Round,EndCap=LineCap.Round
            }:null) {
                for(int i=0;i<RingLayers;i++) {
                    float ratio=(i+1f)/RingLayers;
                    float r=halo?Mix(12.5f,23.1f,i/(RingLayers-1f)):TargetRadius*(.24f+.76f*ratio);
                    float initial=33+i*118;
                    float drift=(float)(seconds*RotationSpeed*(1+i*LayerSpeedDelta))*(i%2==0?1:-1);
                    float thickness=halo?(i%2==1?1.8f:1.2f):(i%2==1?2.3f:1.4f);
                    float start=initial+drift+gap/2;
                    using(var ring=new Pen(Alpha(tone,i==RingLayers-1?.71f:.91f),thickness) {
                        StartCap=LineCap.Round,EndCap=LineCap.Round
                    }) g.DrawArc(ring,-r,-r,r*2,r*2,start,360-gap);
                    if(glint!=null) g.DrawArc(glint,-r,-r,r*2,r*2,start+16+i*22,i==1?51:31);
                }
            }
            if(!halo)
                using(var centerDot=new SolidBrush(CoreDotColor(tone))) g.FillEllipse(centerDot,-5,-5,10,10);
        }
        static Bitmap CreateCoreBed(Color tone) {
            const int resolution=3;
            const float extent=CoreRadius+2;
            int pixels=(int)(extent*2*resolution);
            var result=new Bitmap(pixels,pixels,PixelFormat.Format32bppPArgb);
            var light=OrbitColor(tone);
            using(var g=Graphics.FromImage(result)) {
                Setup(g,resolution);
                g.TranslateTransform(extent,extent);
                var disc=new RectangleF(-TargetRadius,-TargetRadius,TargetRadius*2,TargetRadius*2);
                using(var background=new LinearGradientBrush(disc,Tint(Shell,tone,.22f),
                    Tint(Shell,Color.FromArgb(15,23,31),.52f),LinearGradientMode.ForwardDiagonal))
                    g.FillEllipse(background,disc);
                using(var boundary=new Pen(Alpha(tone,.42f),.7f))
                    g.DrawEllipse(boundary,disc.X+.5f,disc.Y+.5f,disc.Width-1,disc.Height-1);
                using(var tick=new Pen(Alpha(tone,.42f),.65f)) {
                    for(int i=0;i<24;i++) {
                        double a=i*Math.PI/12;
                        float x=(float)Math.Cos(a),y=(float)Math.Sin(a),inside=i%6==0?24.0f:24.6f;
                        g.DrawLine(tick,inside*x,inside*y,25.2f*x,25.2f*y);
                    }
                }
                using(var path=new GraphicsPath()) {
                    path.AddEllipse(-10,-10,20,20);
                    using(var lightFalloff=new PathGradientBrush(path) {
                        CenterColor=Alpha(light,.46f),SurroundColors=new[]{Alpha(light,0)}
                    }) g.FillPath(lightFalloff,path);
                }
                using(var nucleus=new LinearGradientBrush(new RectangleF(-5,-5,10,10),CoreDotColor(tone),
                    Tint(tone,light,.53f),LinearGradientMode.ForwardDiagonal)) g.FillEllipse(nucleus,-5,-5,10,10);
                using(var gleam=new SolidBrush(Alpha(Color.White,.8f))) g.FillEllipse(gleam,-2.85f,-2.9f,2.2f,2.2f);
                using(var sparkle=new SolidBrush(Alpha(light,.81f))) {
                    PaintStarGleam(g,sparkle,23,-22,1.65f,2.9f);
                    PaintStarGleam(g,sparkle,-25,16,1.2f,2.15f);
                    g.FillEllipse(sparkle,7,27,1.55f,1.55f);
                }
                using(var dust=new SolidBrush(Alpha(tone,.53f))) {
                    g.FillEllipse(dust,17,-27,1.2f,1.2f);
                    g.FillEllipse(dust,-28,9,1.4f,1.4f);
                }
            }
            return result;
        }
        static void PaintStarGleam(Graphics g,Brush ink,float x,float y,float width,float height) {
            const float waist=.46f;
            g.FillPolygon(ink,new[]{
                new PointF(x,y-height),new PointF(x+waist,y-waist),new PointF(x+width,y),
                new PointF(x+waist,y+waist),new PointF(x,y+height),new PointF(x-waist,y+waist),
                new PointF(x-width,y),new PointF(x-waist,y-waist)
            });
        }
        static void PaintOrbit(Graphics g,Color tone,double seconds,float openness,bool halo) {
            float radius=CoreRadius*OrbitReach;
            float a=radius*Mix(.38f,1,openness),b=radius*OrbitRatio*Mix(.23f,1,openness);
            var ring=new RectangleF(-a,-b,a*2,b*2);
            float opacity=Smooth(openness),widthScale=Mix(.52f,1,openness);
            float haloWidth=9.6f*widthScale;
            var ink=OrbitColor(tone);
            var shine=Color.FromArgb((ink.R*4+255)/5,(ink.G*4+255)/5,(ink.B*4+255)/5);

            // The projection onto the light direction in ellipse space is cos(angle - phase).
            // One gradient covers the whole orbit, including both tips and all of the stroke widths.
            double phase=OrbitAngle(seconds);
            float x=(float)Math.Cos(phase)/a,y=(float)Math.Sin(phase)/b;
            float length=(float)Math.Sqrt(x*x+y*y);
            float extent=1+(haloWidth/2+1)*length;
            float span=extent/length;
            var gradientBounds=new RectangleF(-span,-1,2*span,2);
            float gradientAngle=(float)(Math.Atan2(y,x)*180/Math.PI);
            var blend=new Blend(OrbitLightStops);
            for(int i=0;i<OrbitLightStops;i++) {
                float offset=i/(OrbitLightStops-1f);
                float light=Smooth(Fraction(.5f+(offset-.5f)*extent));
                blend.Positions[i]=offset;
                blend.Factors[i]=light*light*Mix(.55f,1,light);
            }

            using(var haze=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.008f*opacity),Alpha(ink,.029f*opacity),haloWidth))
            using(var outer=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.014f*opacity),Alpha(ink,.061f*opacity),7.8f*widthScale))
            using(var inner=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.028f*opacity),Alpha(ink,.115f*opacity),6*widthScale))
            using(var glow=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.046f*opacity),Alpha(ink,.174f*opacity),4.3f*widthScale))
            using(var band=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.39f*opacity),Alpha(shine,.97f*opacity),OrbitWidth*widthScale))
            using(var highlight=halo?OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,.025f*opacity),
                Alpha(Tint(shine,Color.White,.62f),.93f*opacity),.8f*widthScale):null) {
                var strokes=new[] { haze,outer,inner,glow,band,highlight };
                PaintOrbitHalf(g,ring,180,strokes);
                PaintTarget(g,tone,seconds,halo);
                PaintOrbitHalf(g,ring,0,strokes);
            }
        }
        static Pen OrbitPen(RectangleF bounds,float angle,Blend blend,Color unlit,Color lit,float width) {
            // Rotating a horizontal brush also handles exactly vertical light directions.
            using(var brush=new LinearGradientBrush(bounds,unlit,lit,LinearGradientMode.Horizontal) { Blend=blend }) {
                brush.RotateTransform(angle);
                return new Pen(brush,width);
            }
        }
        static void PaintOrbitHalf(Graphics g,RectangleF ring,float start,Pen[] strokes) {
            var state=g.Save();
            g.RotateTransform(OrbitTilt);
            foreach(var stroke in strokes) if(stroke!=null) g.DrawArc(stroke,ring,start,180);
            g.Restore(state);
        }
        static double[] MeasureOrbit() {
            var distances=new double[OrbitDistanceSamples+1];
            double previousX=1,previousY=0;
            for(int i=1;i<=OrbitDistanceSamples;i++) {
                double angle=i*2*Math.PI/OrbitDistanceSamples;
                double x=Math.Cos(angle),y=OrbitRatio*Math.Sin(angle);
                double dx=x-previousX,dy=y-previousY;
                distances[i]=distances[i-1]+Math.Sqrt(dx*dx+dy*dy);
                previousX=x;
                previousY=y;
            }
            return distances;
        }
        static double OrbitAngle(double seconds) {
            // Advance by distance so the light doesn't lurch around the narrow tips of the ellipse.
            double progress=(seconds/OrbitSeconds+1d/12)%1;
            double distance=progress*OrbitDistances[OrbitDistanceSamples];
            int sample=Array.BinarySearch(OrbitDistances,distance);
            if(sample>=0) return sample*2*Math.PI/OrbitDistanceSamples;
            int next=~sample,previous=next-1;
            double fraction=(distance-OrbitDistances[previous])/(OrbitDistances[next]-OrbitDistances[previous]);
            return (previous+fraction)*2*Math.PI/OrbitDistanceSamples;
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
