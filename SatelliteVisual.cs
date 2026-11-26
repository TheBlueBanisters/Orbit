using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

sealed partial class Shelf
{
    static class SatelliteLook
    {
        public const float Width=310, Height=76, Radius=24, ShadowPad=7;
        public const float Padding=10, CoreRadius=31, TargetRadius=26, TextStart=89, ConfirmWidth=36, ConfirmInset=7;
        public const float TitleLineHeight=23, StatusLineHeight=18, LineGap=-2;
        public const string StatusText="任务进行中", DraftStatusText="任务创建中";
        public const int RingLayers=2;
        public const float GapRatio=.22f, RotationSpeed=16, LayerSpeedDelta=.18f;
        public const float OrbitTilt=-34, OrbitRatio=.40f, OrbitReach=1.26f, OrbitWidth=3.55f;
        public const double OrbitSeconds=6.4;
        public const float TitleSize=18.5f;
        public const float MinimumTitleSize=12.5f;
        static readonly string TitleFamily=ChooseFamily("Noto Serif SC Medium","Noto Serif SC","Microsoft YaHei UI");
        static readonly string StatusFamily=ChooseFamily("Noto Sans SC","Microsoft YaHei UI");
        static readonly string ClockFamily=ChooseFamily("Cascadia Mono","Consolas");
        static readonly Font StatusFont=MakeStatusFont(14);
        static readonly Font TaskTypeFont=MakeStatusFont(14,FontStyle.Bold);
        static readonly StringFormat SingleLineStatus=new StringFormat {
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter
        };
        public static readonly Color WarningTone=Color.FromArgb(242,73,96);
        public static readonly Color[] Palette={
            Color.FromArgb(0x8a,0xbb,0xa6),Color.FromArgb(0x9e,0xcb,0xe5),
            Color.FromArgb(0xd5,0xb8,0x8e),Color.FromArgb(0xb8,0xa8,0xd8),Color.FromArgb(0xc9,0xcd,0xd2)
        };
        static readonly Color[] OrbitPalette={
            Color.FromArgb(138,246,181),Color.FromArgb(155,220,255),Color.FromArgb(255,221,145),
            Color.FromArgb(209,180,255),Color.FromArgb(226,233,241)
        };
        static readonly Color[] DayCorePalette={
            Color.FromArgb(88,191,158),Color.FromArgb(112,191,233),Color.FromArgb(221,176,103),
            Color.FromArgb(169,141,218),Color.FromArgb(170,186,204)
        };
        static readonly Color[] NightOrbitPalette={
            Color.FromArgb(109,242,209),Color.FromArgb(112,224,253),Color.FromArgb(255,225,151),
            Color.FromArgb(202,169,250),Color.FromArgb(198,220,243)
        };
        static readonly Color[] DayOrbitPalette={
            Color.FromArgb(97,214,191),Color.FromArgb(131,218,246),Color.FromArgb(241,204,128),
            Color.FromArgb(199,168,239),Color.FromArgb(191,211,230)
        };
        static readonly Color[] DayStatusPalette={
            Color.FromArgb(46,90,78),Color.FromArgb(47,92,119),Color.FromArgb(110,80,35),
            Color.FromArgb(92,67,138),Color.FromArgb(71,86,105)
        };
        static readonly Bitmap[,] CoreBeds=new Bitmap[2,Palette.Length];
        const int NucleusSamples=48;
        const float DotRadius=5f, CrossRadius=8.8f, SixPointRadius=8.4f;
        static readonly PointF[] DotOutline=NucleusOutline(DotRadius,0,0);
        static readonly PointF[] CrossOutline=NucleusOutline(CrossRadius,3.5f,4);
        static readonly PointF[] SixPointOutline=NucleusOutline(SixPointRadius,SixPointRadius*.57735f,6);
        static readonly float[] ShadowWidths={11,8,5,2.4f};
        static readonly float[] ShadowOpacities={.024f,.034f,.057f,.075f};
        static readonly float[] RimGlowWidths={12,10,8,6,4,2.6f};
        static readonly float[] RimGlowOpacities={.018f,.022f,.032f,.045f,.074f,.15f};
        static readonly Blend RimReflection=new Blend {
            Positions=new[]{0f,.125f,.25f,.375f,.50f,.625f,.75f,.875f,1f},
            Factors=new[]{.32f,.28f,.19f,.15f,.24f,.42f,.65f,.87f,1f}
        };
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
        public static Color TitleInk(float daylight) {
            return Tint(Color.FromArgb(237,241,245),Color.FromArgb(36,49,60),daylight);
        }
        public static Color StatusInk(Color tone,float daylight) {
            return Tint(tone,DayStatusPalette[PaletteIndex(tone)],daylight);
        }
        public static Color EditorBackground(float daylight) {
            return Tint(Color.FromArgb(34,42,53),Color.FromArgb(236,244,249),daylight);
        }
        public static Color CueInk(float daylight) { return Tint(TitleInk(daylight),EditorBackground(daylight),.30f); }
        public static Color ConfirmColor(Color tone,float daylight,bool enabled) {
            return enabled?Tint(tone,DayStatusPalette[PaletteIndex(tone)],daylight):
                Tint(Color.FromArgb(60,73,84),Color.FromArgb(204,218,227),daylight);
        }
        public static Font MakeTitleFont(float size,FontStyle style=FontStyle.Regular) {
            return new Font(TitleFamily,size,style,GraphicsUnit.Pixel);
        }
        public static Font MakeStatusFont(float size,FontStyle style=FontStyle.Regular) {
            return new Font(StatusFamily,size,style,GraphicsUnit.Pixel);
        }
        public static Font MakeClockFont(float size) {
            return new Font(ClockFamily,size,FontStyle.Regular,GraphicsUnit.Pixel);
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
        public static void PaintShell(Graphics g,RectangleF face,float opacity,float daylight,Color tone,bool solid=false) {
            if(opacity<=0) return;
            var top=Tint(Color.FromArgb(42,51,63),Color.FromArgb(250,253,255),daylight);
            var bottom=Tint(Color.FromArgb(26,33,42),Color.FromArgb(225,237,245),daylight);
            float topAlpha=solid?1:Mix(.925f,.91f,daylight);
            float bottomAlpha=solid?1:Mix(.89f,.855f,daylight);
            var dayTone=StatusInk(tone,1);
            var light=Tint(OrbitColor(tone),dayTone,daylight*.34f);
            var edgeTop=Tint(light,Color.White,Mix(.25f,.08f,daylight));
            var edgeBottom=Tint(tone,dayTone,daylight*.5f);
            if(!solid) {
                var lifted=face;
                lifted.Y+=1.25f;
                using(var shadow=Rounded(lifted,Corner(face)))
                    for(int i=0;i<ShadowWidths.Length;i++)
                        using(var pen=new Pen(Alpha(Color.FromArgb(6,11,17),ShadowOpacities[i]*opacity),ShadowWidths[i]))
                            g.DrawPath(pen,shadow);
            }
            using(var path=Rounded(face,Corner(face)))
            using(var fill=new LinearGradientBrush(face,Alpha(top,opacity*topAlpha),
                Alpha(bottom,opacity*bottomAlpha),LinearGradientMode.Vertical)) {
                for(int i=0;i<RimGlowWidths.Length;i++)
                    using(var glow=new Pen(Alpha(light,RimGlowOpacities[i]*opacity),RimGlowWidths[i]))
                        g.DrawPath(glow,path);
                g.FillPath(fill,path);
                using(var rim=new LinearGradientBrush(face,Alpha(edgeTop,opacity*.84f),
                    Alpha(edgeBottom,opacity*.62f),LinearGradientMode.ForwardDiagonal))
                using(var edge=new Pen(rim,1)) g.DrawPath(edge,path);
            }
        }
        static Color WarningInk(float daylight) {
            return Tint(Color.FromArgb(255,103,122),Color.FromArgb(190,25,54),daylight);
        }
        public static void PaintWarningShell(Graphics g,RectangleF face,float daylight,float opacity,float flash) {
            if(opacity<=0) return;
            var glow=Tint(Color.FromArgb(255,51,83),Color.FromArgb(235,61,88),daylight);
            var top=Tint(Color.FromArgb(99,30,49),Color.FromArgb(255,233,237),daylight);
            var bottom=Tint(Color.FromArgb(61,23,39),Color.FromArgb(252,201,211),daylight);
            top=Tint(top,glow,.11f*flash);
            using(var path=Rounded(face,Corner(face)))
            using(var halo=new Pen(Alpha(glow,opacity*Mix(.22f,.43f,flash)),5.8f))
            using(var fill=new LinearGradientBrush(face,Alpha(top,.98f*opacity),Alpha(bottom,.96f*opacity),
                LinearGradientMode.Vertical))
            using(var edge=new Pen(Alpha(glow,opacity*Mix(.84f,1,flash)),1.7f)) {
                g.DrawPath(halo,path);
                g.FillPath(fill,path);
                g.DrawPath(edge,path);
            }
        }
        public static void PaintWarningMark(Graphics g,PointF center,float scale,float daylight,float opacity,float flash) {
            if(opacity<=0 || scale<=0) return;
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            var ink=WarningInk(daylight);
            var light=Tint(ink,Color.FromArgb(255,206,215),Mix(.32f,.12f,daylight)+.19f*flash);
            var fill=Tint(Color.FromArgb(83,23,43),Color.FromArgb(255,213,222),daylight);
            using(var cloud=new GraphicsPath()) {
                cloud.AddEllipse(-25,-24,50,48);
                using(var falloff=new PathGradientBrush(cloud) {
                    CenterColor=Alpha(ink,opacity*Mix(.35f,.60f,flash)),SurroundColors=new[]{Alpha(ink,0)}
                }) g.FillPath(falloff,cloud);
            }
            using(var triangle=new GraphicsPath())
            using(var baseInk=new SolidBrush(Alpha(fill,opacity)))
            using(var line=new Pen(Alpha(light,opacity),2.5f) { LineJoin=LineJoin.Round })
            using(var mark=new Pen(Alpha(light,opacity),3.15f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
            using(var dot=new SolidBrush(Alpha(light,opacity))) {
                triangle.AddPolygon(new[]{new PointF(0,-18),new PointF(19,15),new PointF(-19,15)});
                g.FillPath(baseInk,triangle);
                g.DrawPath(line,triangle);
                g.DrawLine(mark,0,-5,0,3.5f);
                g.FillEllipse(dot,-1.65f,7,3.3f,3.3f);
            }
            g.Restore(state);
        }
        public static void PaintResultStar(Graphics g,PointF center,float scale,Color tone,float daylight,float opacity,float glow,
            double particleSeconds=0) {
            if(opacity<.005f || scale<=0) return;
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            bool warning=tone==WarningTone;
            var tint=OrbitColor(tone);
            var edge=Tint(tint,StatusInk(tone,daylight),warning?0:.32f*daylight);
            var core=Tint(tint,Color.White,warning?.49f:Mix(.56f,.34f,daylight));
            float reach=Mix(21,28,glow);
            using(var mist=new GraphicsPath()) {
                mist.AddEllipse(-reach,-reach,2*reach,2*reach);
                using(var wash=new PathGradientBrush(mist) {
                    CenterColor=Alpha(tint,opacity*Mix(.21f,.43f,glow)),
                    SurroundColors=new[]{Alpha(tint,0)}
                }) g.FillPath(wash,mist);
            }
            PaintNucleusParticles(g,particleSeconds,opacity,13,28);
            using(var star=new GraphicsPath()) {
                star.AddBezier(0,-17,2.1f,-6,4.6f,-2.5f,14.5f,0);
                star.AddBezier(14.5f,0,4.6f,2.5f,2.1f,6,0,17);
                star.AddBezier(0,17,-2.1f,6,-4.6f,2.5f,-14.5f,0);
                star.AddBezier(-14.5f,0,-4.6f,-2.5f,-2.1f,-6,0,-17);
                star.CloseFigure();
                using(var shine=new PathGradientBrush(star) {
                    CenterPoint=PointF.Empty,CenterColor=Alpha(core,opacity),
                    SurroundColors=new[]{Alpha(edge,.92f*opacity)}
                }) g.FillPath(shine,star);
            }
            g.Restore(state);
        }
        public static void PaintRimReflection(Graphics g,RectangleF face,Color tone,float daylight,SatelliteFrame motion) {
            if(motion.Waiting<.008f) return;
            const double period=5.4;
            double angle=motion.Seconds%period/period*(2*Math.PI)-.88;
            float x=(float)Math.Cos(angle)/face.Width,y=(float)Math.Sin(angle)/face.Height;
            float length=(float)Math.Sqrt(x*x+y*y);
            x/=length; y/=length;
            float r=Corner(face);
            // Project the whole rounded contour onto the light direction, including the soft outer stroke.
            float reach=(face.Width/2-r)*Math.Abs(x)+(face.Height/2-r)*Math.Abs(y)+r+4;
            var center=Center(face);
            var start=new PointF(center.X-x*reach,center.Y-y*reach);
            var end=new PointF(center.X+x*reach,center.Y+y*reach);
            var color=Tint(OrbitColor(tone),DayOrbitPalette[PaletteIndex(tone)],daylight);
            var highlight=Tint(color,Color.White,Mix(.48f,.78f,daylight));
            using(var path=Rounded(face,r))
            using(var ambient=ReflectionPen(start,end,color,color,.24f*motion.Waiting,6.8f))
            using(var line=ReflectionPen(start,end,color,highlight,.84f*motion.Waiting,2.2f)) {
                g.DrawPath(ambient,path);
                g.DrawPath(line,path);
            }
        }
        static Pen ReflectionPen(PointF from,PointF to,Color color,Color light,float opacity,float width) {
            using(var brush=new LinearGradientBrush(from,to,Alpha(color,.05f*opacity),Alpha(light,opacity)) {
                Blend=RimReflection
            }) return new Pen(brush,width);
        }
        public static Bitmap CreateBackdrop(Size size,RectangleF face,float zoom,float daylight,Color tone) {
            var result=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(result)) {
                // Use the same pixel grid and antialiasing as the changing silhouette in flight.
                Setup(g,zoom);
                PaintShell(g,face,1,daylight,tone);
            }
            return result;
        }
        static int PaletteIndex(Color tone) { return Math.Max(0,Array.IndexOf(Palette,tone)); }
        public static Color OrbitColor(Color tone) {
            return tone==WarningTone?Color.FromArgb(255,101,118):OrbitPalette[PaletteIndex(tone)];
        }
        public static Color CoreDotColor(Color tone) {
            Color light=OrbitColor(tone);
            return Color.FromArgb((tone.R+light.R+510)/4,(tone.G+light.G+510)/4,(tone.B+light.B+510)/4);
        }
        public static Color Tint(Color from,Color to,float amount) {
            return Color.FromArgb((int)Math.Round(Mix(from.R,to.R,amount)),
                (int)Math.Round(Mix(from.G,to.G,amount)),(int)Math.Round(Mix(from.B,to.B,amount)));
        }
        public static void PaintCore(Graphics g,PointF center,float scale,Color tone,SatelliteFrame motion,
            float daylight,float orbitOpen=1) {
            var state=g.Save();
            g.TranslateTransform(center.X,center.Y);
            g.ScaleTransform(scale,scale);
            if(orbitOpen>.01f) PaintOrbit(g,tone,motion,orbitOpen,daylight);
            else PaintTarget(g,tone,motion,daylight);
            g.Restore(state);
        }
        static void PaintTarget(Graphics g,Color tone,SatelliteFrame motion,float daylight) {
            Color daylightCore=DayCorePalette[PaletteIndex(tone)];
            Color rings=Tint(tone,daylightCore,daylight);
            const float size=CoreRadius+2;
            var box=new RectangleF(-size,-size,size*2,size*2);
            if(daylight<1) g.DrawImage(CoreBed(tone,false),box);
            if(daylight==1) g.DrawImage(CoreBed(tone,true),box);
            else if(daylight>0) PaintRecyclerImage(g,CoreBed(tone,true),box,daylight);
            float gap=360*GapRatio;
            for(int i=0;i<RingLayers;i++) {
                float r=Mix(14.9f,21.7f,i/(RingLayers-1f));
                float initial=33+i*118;
                float drift=(float)(motion.CoreAngle*(1+i*LayerSpeedDelta)%360)*(i%2==0?1:-1);
                float thickness=(i==0?3.1f:2.7f)+.45f*daylight;
                float start=initial+drift+gap/2;
                float ringOpacity=i==RingLayers-1?Mix(.71f,.88f,daylight):Mix(.91f,.98f,daylight);
                using(var ring=new Pen(Alpha(rings,ringOpacity),thickness) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round
                }) g.DrawArc(ring,-r,-r,r*2,r*2,start,360-gap);
            }
            float starAmount=motion.Nucleus.Cross+motion.Nucleus.SixPoint;
            float pulse=motion.Heartbeat*(1-starAmount);
            if(pulse>.005f) {
                float radius=10+5.6f*pulse;
                var glow=Tint(OrbitColor(tone),daylightCore,daylight*.38f);
                using(var path=new GraphicsPath()) {
                    path.AddEllipse(-radius,-radius,radius*2,radius*2);
                    using(var falloff=new PathGradientBrush(path) {
                        CenterColor=Alpha(glow,Mix(.64f,.48f,daylight)*pulse),
                        SurroundColors=new[]{Alpha(glow,0)}
                    }) g.FillPath(falloff,path);
                }
            }
            PaintNucleusParticles(g,motion.Seconds,starAmount,7.8f,21);
            PaintNucleus(g,tone,daylight,motion.Nucleus,pulse);
        }
        static void PaintNucleusParticles(Graphics g,double seconds,float strength,float startRadius,float endRadius) {
            if(strength<.01f || seconds<=0 || !SystemInformation.IsMenuAnimationEnabled) return;
            const double GoldenAngle=2.3999632297;
            using(var spark=new SolidBrush(Color.White))
            using(var trail=new Pen(Color.White,.58f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
                for(int i=0;i<6;i++) {
                    double time=seconds*(.67+.085*(i%5))+.43*i;
                    double lifetime=Math.Floor(time);
                    float t=(float)(time-lifetime);
                    float fade=Smooth(Fraction(t/.22f))*(1-Smooth(Fraction((t-.48f)/.52f)));
                    if(fade<.02f) continue;
                    double angle=i*GoldenAngle+lifetime*.86+.15*t;
                    float dx=(float)Math.Cos(angle),dy=(float)Math.Sin(angle);
                    float distance=Mix(startRadius,endRadius,t*(1.35f-.35f*t))-(i%3)*1.35f*t;
                    float x=dx*distance,y=dy*distance;
                    float radius=Mix(i%3==0?1.11f:.89f,.47f,t);
                    float alpha=fade*strength*(i%3==0?1:.88f);
                    float length=(i%3==0?3.4f:1.95f)*Smooth(Fraction(t/.34f))*(1-.45f*t);
                    trail.Color=Alpha(Color.White,.42f*alpha);
                    g.DrawLine(trail,x-dx*length,y-dy*length,x,y);
                    float glowRadius=radius+1.1f;
                    spark.Color=Alpha(Color.White,.24f*alpha);
                    g.FillEllipse(spark,x-glowRadius,y-glowRadius,2*glowRadius,2*glowRadius);
                    spark.Color=Alpha(Color.White,alpha);
                    g.FillEllipse(spark,x-radius,y-radius,2*radius,2*radius);
                }
            }
        }
        static void PaintNucleus(Graphics g,Color tone,float daylight,SatelliteNucleusShape shape,float pulse) {
            var mark=DayCorePalette[PaletteIndex(tone)];
            var light=OrbitColor(tone);
            var nightTop=CoreDotColor(tone);
            var top=Tint(nightTop,Tint(mark,Color.White,.26f),daylight);
            var bottom=Tint(Tint(tone,light,.53f),Tint(mark,light,.12f),daylight);
            top=Tint(top,Color.White,Mix(.49f,.39f,daylight)*pulse);
            bottom=Tint(bottom,Color.White,.17f*pulse);
            float radius=DotRadius+(CrossRadius-DotRadius)*shape.Cross+(SixPointRadius-DotRadius)*shape.SixPoint;
            var bounds=new RectangleF(-radius,-radius,radius*2,radius*2);
            var state=pulse>0?g.Save():null;
            if(state!=null) g.ScaleTransform(1+.29f*pulse,1+.29f*pulse);
            using(var nucleus=new LinearGradientBrush(bounds,top,bottom,LinearGradientMode.ForwardDiagonal)) {
                if(shape.IsDot) g.FillEllipse(nucleus,bounds);
                else if(shape.Cross==1) g.FillPolygon(nucleus,CrossOutline);
                else if(shape.SixPoint==1) g.FillPolygon(nucleus,SixPointOutline);
                else {
                    var contour=new PointF[NucleusSamples];
                    float dot=1-shape.Cross-shape.SixPoint;
                    for(int i=0;i<contour.Length;i++) {
                        var a=DotOutline[i]; var b=CrossOutline[i]; var c=SixPointOutline[i];
                        contour[i]=new PointF(a.X*dot+b.X*shape.Cross+c.X*shape.SixPoint,
                            a.Y*dot+b.Y*shape.Cross+c.Y*shape.SixPoint);
                    }
                    g.FillPolygon(nucleus,contour);
                }
            }
            if(state!=null) g.Restore(state);
        }
        static PointF[] NucleusOutline(float tip,float valley,int arms) {
            var points=new PointF[NucleusSamples];
            for(int i=0;i<points.Length;i++) {
                double angle=i*2*Math.PI/points.Length;
                double radius=tip;
                if(arms>0) {
                    int segment=i*2*arms;
                    double step=Math.PI/arms;
                    double offset=(segment%points.Length)*step/points.Length;
                    bool fromTip=(segment/points.Length)%2==0;
                    float a=fromTip?tip:valley,b=fromTip?valley:tip;
                    // Sample the edge at the same angles for the dot and both stars.
                    radius=a*b*Math.Sin(step)/(b*Math.Sin(step-offset)+a*Math.Sin(offset));
                }
                points[i]=new PointF((float)(radius*Math.Sin(angle)),(float)(-radius*Math.Cos(angle)));
            }
            return points;
        }
        static Bitmap CoreBed(Color tone,bool day) {
            int theme=day?1:0;
            int index=PaletteIndex(tone);
            return CoreBeds[theme,index]??(CoreBeds[theme,index]=CreateCoreBed(tone,day));
        }
        static Bitmap CreateCoreBed(Color tone,bool day) {
            const int resolution=3;
            const float extent=CoreRadius+2;
            int pixels=(int)(extent*2*resolution);
            var result=new Bitmap(pixels,pixels,PixelFormat.Format32bppPArgb);
            var light=OrbitColor(tone);
            var daylightCore=DayCorePalette[PaletteIndex(tone)];
            var discTop=day?Tint(Color.FromArgb(245,250,253),daylightCore,.10f):Tint(Color.FromArgb(34,40,47),tone,.22f);
            var discBottom=day?Tint(Color.FromArgb(232,241,247),daylightCore,.08f):Color.FromArgb(24,31,39);
            using(var g=Graphics.FromImage(result)) {
                Setup(g,resolution);
                g.TranslateTransform(extent,extent);
                var disc=new RectangleF(-TargetRadius,-TargetRadius,TargetRadius*2,TargetRadius*2);
                using(var background=new LinearGradientBrush(disc,discTop,discBottom,LinearGradientMode.ForwardDiagonal))
                    g.FillEllipse(background,disc);
                if(!day)
                    using(var path=new GraphicsPath()) {
                        path.AddEllipse(-10,-10,20,20);
                        using(var lightFalloff=new PathGradientBrush(path) {
                            CenterColor=Alpha(light,.46f),SurroundColors=new[]{Alpha(light,0)}
                        }) g.FillPath(lightFalloff,path);
                    }
            }
            return result;
        }
        static void PaintOrbit(Graphics g,Color tone,SatelliteFrame motion,float openness,float daylight) {
            float radius=CoreRadius*OrbitReach;
            float a=radius*Mix(.38f,1,openness),b=radius*OrbitRatio*Mix(.23f,1,openness);
            var ring=new RectangleF(-a,-b,a*2,b*2);
            float opacity=Smooth(openness),widthScale=Mix(.52f,1,openness);
            float haloWidth=9.6f*widthScale;
            int index=PaletteIndex(tone);
            var ink=Tint(NightOrbitPalette[index],DayOrbitPalette[index],daylight);
            var shine=Tint(ink,Color.White,Mix(.38f,.25f,daylight));
            float glowOpacity=opacity*(1-daylight);

            // The projection onto the light direction in ellipse space is cos(angle - phase).
            // One gradient covers the whole orbit, including both tips and all of the stroke widths.
            double phase=OrbitAngle(motion.Seconds);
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

            using(var haze=glowOpacity>0?OrbitPen(gradientBounds,gradientAngle,blend,
                Alpha(ink,.008f*glowOpacity),Alpha(ink,.029f*glowOpacity),haloWidth):null)
            using(var outer=glowOpacity>0?OrbitPen(gradientBounds,gradientAngle,blend,
                Alpha(ink,.014f*glowOpacity),Alpha(ink,.061f*glowOpacity),7.8f*widthScale):null)
            using(var inner=glowOpacity>0?OrbitPen(gradientBounds,gradientAngle,blend,
                Alpha(ink,.028f*glowOpacity),Alpha(ink,.115f*glowOpacity),6*widthScale):null)
            using(var glow=glowOpacity>0?OrbitPen(gradientBounds,gradientAngle,blend,
                Alpha(ink,.046f*glowOpacity),Alpha(ink,.174f*glowOpacity),4.3f*widthScale):null)
            using(var band=OrbitPen(gradientBounds,gradientAngle,blend,Alpha(ink,Mix(.71f,.96f,daylight)*opacity),
                Alpha(shine,.98f*opacity),(OrbitWidth+.68f*daylight)*widthScale)) {
                var strokes=new[] { haze,outer,inner,glow,band };
                PaintOrbitHalf(g,ring,180,strokes);
                PaintTarget(g,tone,motion,daylight);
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
        public static void PaintTitle(Graphics g,RectangleF face,string title,Font titleFont,
            float textHeight,float opacity,float daylight) {
            if(opacity<=0 || TextWidth(face.Width)<=8) return;
            float top=TopOfText(face,textHeight);
            float x=face.Left+TextStart;
            using(var brush=new SolidBrush(Alpha(TitleInk(daylight),opacity)))
            using(var format=new StringFormat { Trimming=StringTrimming.EllipsisCharacter })
                g.DrawString(title,titleFont,brush,new RectangleF(x,top,TextWidth(face.Width),textHeight+1),format);
        }
        public static PointF StatusPosition(RectangleF face,float textHeight) {
            return new PointF(face.Left+TextStart+1,TopOfText(face,textHeight)+textHeight+LineGap);
        }
        public static float MeasureStatus(Graphics g,string text,bool bold=false) {
            return g.MeasureString(text,bold?TaskTypeFont:StatusFont).Width;
        }
        public static void PaintStatus(Graphics g,PointF position,string status,Color tone,float opacity,float daylight,
            bool warning=false,bool bold=false,float width=float.PositiveInfinity) {
            if(opacity<=0 || width<=0 || string.IsNullOrEmpty(status)) return;
            var font=bold?TaskTypeFont:StatusFont;
            using(var brush=new SolidBrush(Alpha(warning?WarningInk(daylight):StatusInk(tone,daylight),opacity))) {
                if(float.IsPositiveInfinity(width)) g.DrawString(status,font,brush,position);
                else g.DrawString(status,font,brush,
                    new RectangleF(position.X,position.Y,width,StatusLineHeight+4),SingleLineStatus);
            }
        }
        public static void PaintStatusSweep(Graphics g,PointF position,float available,string previous,string next,
            Color tone,float opacity,float daylight,bool warning,float progress) {
            if(opacity<=0 || available<=0) return;
            float width=MeasureStatus(g,next,true);
            if(!string.IsNullOrEmpty(previous)) width=Math.Max(width,MeasureStatus(g,previous,true));
            width=Math.Min(width,available);
            const float feather=8, margin=2*feather+1;
            float span=width+2*margin;
            float head=margin+Mix(-feather,width+feather,Smooth(progress));
            var ink=warning?WarningInk(daylight):StatusInk(tone,daylight);
            var clear=Alpha(ink,0);
            var solid=Alpha(ink,opacity);
            var glint=Alpha(Tint(ink,Color.White,Mix(.88f,.27f,daylight)),opacity);
            var stops=new ColorBlend(5) { Positions=new[]{0,(head-feather)/span,head/span,(head+feather)/span,1} };

            var state=g.Save();
            g.SetClip(new RectangleF(position.X,position.Y,available,StatusLineHeight+4),CombineMode.Intersect);
            using(var brush=new LinearGradientBrush(new PointF(position.X-margin,position.Y),
                new PointF(position.X+width+margin,position.Y),solid,solid)) {
                if(!string.IsNullOrEmpty(previous)) {
                    stops.Colors=new[]{clear,clear,Alpha(ink,.18f*opacity),solid,solid};
                    brush.InterpolationColors=stops;
                    g.DrawString(previous,TaskTypeFont,brush,position);
                }
                stops.Colors=new[]{solid,solid,glint,clear,clear};
                brush.InterpolationColors=stops;
                g.DrawString(next,TaskTypeFont,brush,position);
            }
            g.Restore(state);
        }
    }

    sealed class SatelliteOutcomeHint : IDisposable
    {
        public const int SweepMs=285;
        const int HoldUntil=980, TotalMs=1150;
        readonly Stopwatch clock=new Stopwatch();
        string previous,caption;
        bool animate,fineTimer;
        public bool Active { get { return clock.IsRunning; } }
        public bool Moving {
            get { return Active && animate && (clock.ElapsedMilliseconds<SweepMs || clock.ElapsedMilliseconds>=HoldUntil); }
        }
        public void Show(string next,string resting) {
            long elapsed=clock.ElapsedMilliseconds;
            if(!Active || elapsed>(HoldUntil+TotalMs)/2) previous=resting;
            else if(elapsed>=SweepMs/2) previous=caption;
            caption=next;
            animate=SystemInformation.IsMenuAnimationEnabled;
            clock.Restart();
            UpdateTimer();
        }
        public void Advance() {
            if(Active && clock.ElapsedMilliseconds>=TotalMs) clock.Reset();
            UpdateTimer();
        }
        public bool Paint(Graphics g,PointF position,float available,string resting,Color tone,
            float opacity,float daylight,bool warning=false) {
            if(!Active) return false;
            long elapsed=clock.ElapsedMilliseconds;
            if(animate && elapsed<SweepMs) {
                SatelliteLook.PaintStatusSweep(g,position,available,previous,caption,tone,opacity,
                    daylight,warning,Fraction(elapsed/(float)SweepMs));
            } else {
                float fade=animate?Smooth(Fraction((elapsed-HoldUntil)/(float)(TotalMs-HoldUntil))):0;
                SatelliteLook.PaintStatus(g,position,caption,tone,opacity*(1-fade),daylight,warning,true,available);
                SatelliteLook.PaintStatus(g,position,resting,tone,opacity*fade,daylight,warning,true,available);
            }
            return true;
        }
        void UpdateTimer() {
            bool moving=Moving;
            if(moving && !fineTimer) fineTimer=timeBeginPeriod(1)==0;
            else if(!moving && fineTimer) { timeEndPeriod(1); fineTimer=false; }
        }
        public void Reset() {
            clock.Reset();
            UpdateTimer();
        }
        public void Dispose() { Reset(); }
    }

    struct SatelliteNucleusShape
    {
        public readonly float Cross,SixPoint;
        SatelliteNucleusShape(float cross,float sixPoint) { Cross=cross; SixPoint=sixPoint; }
        public bool IsDot { get { return Cross==0 && SixPoint==0; } }
        public static SatelliteNucleusShape FromSchedule(SatelliteSchedule schedule) {
            if(schedule.Mode==SatelliteTaskMode.Reminder) return default(SatelliteNucleusShape);
            return schedule.Outcome==SatelliteOutcome.Completion
                ? new SatelliteNucleusShape(1,0):new SatelliteNucleusShape(0,1);
        }
        public SatelliteNucleusShape BlendTo(SatelliteNucleusShape next,float t) {
            return new SatelliteNucleusShape(Mix(Cross,next.Cross,t),Mix(SixPoint,next.SixPoint,t));
        }
    }

    sealed class SatelliteNucleusMorph : IDisposable
    {
        public const int DurationMs=240;
        readonly Stopwatch clock=new Stopwatch();
        SatelliteNucleusShape from,target;
        bool fineTimer;
        public bool Active { get { return clock.IsRunning; } }
        public SatelliteNucleusShape Current {
            get {
                if(!Active) return target;
                float t=Smooth(Fraction(clock.ElapsedMilliseconds/(float)DurationMs));
                return from.BlendTo(target,t);
            }
        }
        public void ChangeTo(SatelliteNucleusShape next) {
            if(target.Cross==next.Cross && target.SixPoint==next.SixPoint) return;
            from=Current;
            target=next;
            if(!SystemInformation.IsMenuAnimationEnabled) { Settle(); return; }
            if(!fineTimer) fineTimer=timeBeginPeriod(1)==0;
            clock.Restart();
        }
        public void Advance() {
            if(Active && clock.ElapsedMilliseconds>=DurationMs) Settle();
        }
        void Settle() {
            clock.Reset();
            if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
        }
        public void Dispose() { Settle(); }
    }

    struct SatelliteFrame
    {
        public readonly double Seconds,CoreAngle;
        public readonly float Waiting,Heartbeat;
        public readonly SatelliteNucleusShape Nucleus;

        public SatelliteFrame(double seconds,double coreAngle,float waiting,float heartbeat,
            SatelliteNucleusShape nucleus=default(SatelliteNucleusShape)) {
            Seconds=seconds; CoreAngle=coreAngle; Waiting=waiting; Heartbeat=heartbeat; Nucleus=nucleus;
        }
        public SatelliteFrame WithNucleus(SatelliteNucleusShape shape,bool pulse) {
            return new SatelliteFrame(Seconds,CoreAngle,Waiting,pulse?Heartbeat:0,shape);
        }
        public SatelliteFrame Fade(float opacity) {
            return new SatelliteFrame(Seconds,CoreAngle,Waiting*opacity,Heartbeat*opacity,Nucleus);
        }
    }

    sealed class SatellitePressFeedback
    {
        const int DurationMs=230;
        long startedAt;
        bool animate;

        float Progress {
            get { return startedAt==0?1:Fraction((Stopwatch.GetTimestamp()-startedAt)*(1000f/Stopwatch.Frequency)/DurationMs); }
        }
        public bool Active { get { return Progress<1; } }
        public void Trigger(bool animate) {
            this.animate=animate;
            startedAt=Stopwatch.GetTimestamp();
        }
        public SatelliteFrame Apply(SatelliteFrame motion) {
            float t=Progress;
            if(t>=1) return motion;
            float light=animate?.96f*(1-Smooth(t)):.75f;
            return new SatelliteFrame(motion.Seconds,motion.CoreAngle,motion.Waiting,Math.Max(light,motion.Heartbeat),motion.Nucleus);
        }
    }

    sealed class SatelliteDraftMotion
    {
        const float WaitingSpeed=44;
        const double Response=.13;
        double changedAt,angleAtChange;
        float waitingAtChange=1;
        bool waiting=true;

        public void SetWaiting(bool empty,double seconds) {
            if(waiting==empty) return;
            Sample(seconds,out angleAtChange,out waitingAtChange);
            changedAt=seconds;
            waiting=empty;
        }
        void Sample(double seconds,out double angle,out float amount) {
            double t=seconds-changedAt;
            float target=waiting?1:0;
            double delta=waitingAtChange-target;
            double decay=Math.Exp(-t/Response);
            amount=(float)(target+delta*decay);
            // Integrate the changing speed so reversals and the first key never reset the ring angle.
            double waitingTime=target*t+delta*Response*(1-decay);
            angle=angleAtChange+SatelliteLook.RotationSpeed*t+(WaitingSpeed-SatelliteLook.RotationSpeed)*waitingTime;
        }
        public SatelliteFrame Read(double seconds,bool animate) {
            double angle;
            float amount;
            Sample(seconds,out angle,out amount);
            if(!animate) return new SatelliteFrame(seconds,angle,0,0);
            float appear=Smooth(Fraction(((float)seconds-.10f)/.30f));
            float intensity=amount*appear;
            float beat=(float)(seconds%1.46);
            float pulse=Beat(beat-.17f,.108f,.245f)+.61f*Beat(beat-.415f,.079f,.23f);
            return new SatelliteFrame(seconds,angle,intensity,intensity*Fraction(pulse));
        }
        static float Beat(float t,float rise,float fall) {
            return Smooth(Fraction(t/rise))*(1-Smooth(Fraction((t-rise)/fall)));
        }
    }

    sealed class SatelliteBackdrop : IDisposable
    {
        readonly Size size;
        readonly RectangleF face;
        readonly float zoom;
        readonly Color tone;
        Bitmap cached;
        float cachedDaylight;

        public SatelliteBackdrop(Size size,RectangleF face,float zoom,Color tone) {
            this.size=size; this.face=face; this.zoom=zoom; this.tone=tone;
        }
        public void Paint(Graphics g,float daylight) {
            g.ResetTransform();
            g.Clear(Color.Transparent);
            if(daylight>0 && daylight<1) {
                SatelliteLook.Setup(g,zoom);
                SatelliteLook.PaintShell(g,face,1,daylight,tone);
                return;
            }
            if(cached==null || cachedDaylight!=daylight) {
                if(cached!=null) cached.Dispose();
                cached=SatelliteLook.CreateBackdrop(size,face,zoom,daylight,tone);
                cachedDaylight=daylight;
            }
            g.DrawImageUnscaled(cached,Point.Empty);
            SatelliteLook.Setup(g,zoom);
        }
        public void Dispose() { if(cached!=null) cached.Dispose(); }
    }

    static PointF Center(RectangleF box) { return new PointF(box.Left+box.Width/2,box.Top+box.Height/2); }
    static float Mix(float a,float b,float t) { return a+(b-a)*t; }
    static float Smooth(float t) { return t*t*(3-2*t); }
    static float Fraction(float value) { return Math.Max(0,Math.Min(1,value)); }
    static Color Alpha(Color color,float opacity) { return Color.FromArgb((int)Math.Round(Fraction(opacity)*255),color); }
}
