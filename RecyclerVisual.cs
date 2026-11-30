using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

sealed partial class Shelf
{
    const float VortexRadius=24.5f, VortexSpin=76;
    static readonly InfallParticle[] dust=CreateInfallParticles(54,false);
    static readonly InfallParticle[] intakeSurge=CreateInfallParticles(28,true);
    static readonly IntakeFragment[] intakeMesh=CreateIntakeMesh();

    struct InfallParticle {
        public float Phase,Lifetime,Angle,Reach,Light,Turn;
        public bool Stream;
    }
    struct IntakeFragment {
        public PointF[] Face;
        public PointF Center;
        public float Twist,Delay;
    }
    struct IntakePiece {
        public Bitmap Image;
        public RectangleF Bounds;
    }

    void EnsureRecyclerTextures() {
        if(recyclerDepth==null || recyclerDayDepth==null || recyclerNebula==null)
            CreateRecyclerTextures(out recyclerDepth,out recyclerDayDepth,out recyclerNebula);
    }
    void PaintNebula(Graphics g,PointF center,float fade,float pull,bool animate,double seconds) {
        if(fade<.01f) return;
        EnsureRecyclerTextures();
        float radius=Mix(9,VortexRadius+.8f*pull,fade);
        var disc=new RectangleF(-radius,-radius,2*radius,2*radius);
        var state=g.Save();
        g.InterpolationMode=InterpolationMode.Bilinear;
        g.TranslateTransform(center.X,center.Y);
        PaintRecyclerImage(g,recyclerDepth,disc,fade*(1-daylight));
        g.RotateTransform(32-(float)(seconds*VortexSpin%360));
        PaintRecyclerImage(g,recyclerDayDepth,disc,fade*daylight);
        PaintRecyclerImage(g,recyclerNebula,disc,fade*(.86f+.14f*pull),daylight);
        if(animate) {
            for(int layer=0;layer<2;layer++) {
                float t=(float)((seconds*.62+layer*.5)%1);
                float opacity=(float)Math.Sin(t*Math.PI)*fade*(.36f+.23f*pull);
                float reach=radius*Mix(.92f,.28f,t*t);
                var wisp=g.Save();
                g.RotateTransform(27-53*t);
                PaintRecyclerImage(g,recyclerNebula,new RectangleF(-reach,-reach,reach*2,reach*2),opacity,daylight);
                g.Restore(wisp);
            }
        }
        g.Restore(state);
    }
    static void PaintRecyclerImage(Graphics g,Bitmap source,RectangleF bounds,float opacity,float theme=0) {
        if(opacity<=.008f) return;
        using(var colors=new ImageAttributes()) {
            colors.SetColorMatrix(new ColorMatrix {
                Matrix00=Mix(1,.82f,theme),Matrix11=Mix(1,.89f,theme),Matrix22=Mix(1,.96f,theme),Matrix33=opacity
            });
            g.DrawImage(source,new[]{bounds.Location,new PointF(bounds.Right,bounds.Top),new PointF(bounds.Left,bounds.Bottom)},
                new RectangleF(0,0,source.Width,source.Height),GraphicsUnit.Pixel,colors);
        }
    }
    // Bake the shadow well and gas separately so the wisps can sink without moving the dark center.
    static void CreateRecyclerTextures(out Bitmap depth,out Bitmap dayDepth,out Bitmap nebula) {
        const int size=160;
        var shadow=new int[size*size];
        var dayShadow=new int[size*size];
        var gas=new int[size*size];
        for(int y=0;y<size;y++) {
            for(int x=0;x<size;x++) {
                float u=(x+.5f)*2/size-1,v=(y+.5f)*2/size-1;
                float radius=(float)Math.Sqrt(u*u+v*v);
                if(radius>=1) continue;
                double angle=Math.Atan2(v,u);
                float billows=NebulaNoise(u*4.1f+12,v*4.1f+26);
                float wisps=NebulaNoise(u*9.5f-3,v*9.5f+9);
                float grain=NebulaNoise(u*23+21,v*23+.8f);
                double curl=angle-2.65*Math.Log(radius+.13)+.89*(billows-.5)+.30*(wisps-.5);
                float crest=(float)(.5+.5*Math.Cos(curl*2));
                float split=(float)(.5+.5*Math.Cos(curl*2+.63+.7*wisps));
                float broad=crest*crest*(.66f+.34f*(float)Math.Cos(curl-.5));
                float thread=split*split*split*split*(.23f+.77f*wisps);
                float fringe=(float)(.5+.5*Math.Cos(curl*3-1.4));
                float structure=Smooth(Fraction(billows*.88f+wisps*.49f+grain*.22f-.17f));
                float edge=1-Smooth(Fraction((radius-.75f)/.245f));
                float basin=1-Smooth(Fraction((radius-.12f)/.61f));
                float shade=edge*Mix(.50f,.995f,basin);
                shadow[y*size+x]=Premultiplied(shade,Mix(17,3,basin),Mix(29,7,basin),Mix(47,16,basin));

                // A small well anchors the eye. Trace the outer shadow along the spiral's own wisps.
                float dayBasin=1-Smooth(Fraction((radius+.042f*(billows-.5f)-.085f)/.43f));
                float dayContour=radius+.13f*(billows-.5f)+.038f*(float)Math.Sin(angle*3+.60);
                float hazeEdge=1-Smooth(Fraction((dayContour-.43f)/.53f));
                float shadedArm=(.59f*broad+.41f*thread)*(.38f+.62f*structure);
                float dayShade=Mix(hazeEdge*(.025f+.49f*shadedArm),.99f,dayBasin);
                float coal=dayBasin*dayBasin;
                dayShadow[y*size+x]=Premultiplied(dayShade,
                    Mix(Mix(64,96,structure),4,coal),
                    Mix(Mix(91,118,structure),9,coal),
                    Mix(Mix(119,144,structure),19,coal));

                float gasEdge=1-Smooth(Fraction((radius-.68f)/.28f));
                float mouth=Smooth(Fraction((radius-.145f+.028f*(billows-.5f))/.24f));
                float density=mouth*gasEdge*(.16f*structure+(.80f*broad+.67f*thread+.14f*fringe*fringe)*(.36f+.64f*structure));
                float warm=(float)(.5+.5*Math.Cos(angle+.94+radius*4+2.6*billows));
                float energy=Smooth(Fraction(.73f*thread+.70f*broad+.23f*structure))*(1-.19f*radius);
                gas[y*size+x]=Premultiplied(density,
                    Mix(18,Mix(99,135,warm),energy),
                    Mix(42,Mix(158,215,warm),energy),
                    Mix(76,Mix(222,193,warm),energy));
            }
        }
        depth=RecyclerBitmap(size,shadow);
        dayDepth=RecyclerBitmap(size,dayShadow);
        nebula=RecyclerBitmap(size,gas);
    }
    static int Premultiplied(float opacity,float red,float green,float blue) {
        float a=Fraction(opacity);
        return ((int)(255*a)<<24)|((int)(red*a)<<16)|((int)(green*a)<<8)|(int)(blue*a);
    }
    static Bitmap RecyclerBitmap(int size,int[] map) {
        var bitmap=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
        var pixels=bitmap.LockBits(new Rectangle(0,0,size,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(map,0,pixels.Scan0,map.Length); }
        finally { bitmap.UnlockBits(pixels); }
        return bitmap;
    }
    static float NebulaNoise(float x,float y) {
        int left=(int)Math.Floor(x),top=(int)Math.Floor(y);
        float sx=Smooth(x-left),sy=Smooth(y-top);
        return Mix(Mix(NebulaHash(left,top),NebulaHash(left+1,top),sx),
            Mix(NebulaHash(left,top+1),NebulaHash(left+1,top+1),sx),sy);
    }
    static float NebulaHash(int x,int y) {
        unchecked {
            uint hash=(uint)x*374761393u+(uint)y*668265263u;
            hash=(hash^(hash>>13))*1274126177u;
            return ((hash^(hash>>16))&0xffff)/65535f;
        }
    }
    static InfallParticle[] CreateInfallParticles(int count,bool onDrop) {
        var random=new Random(onDrop?79:21);
        var field=new InfallParticle[count];
        for(int i=0;i<field.Length;i++) {
            bool stream=onDrop || i%5<2;
            float brightness=(float)random.NextDouble();
            float angle=(float)(random.NextDouble()*Math.PI*2);
            if(stream) angle=(i%3)*2.0944f+(.7f*angle-2.2f)*.62f;
            field[i]=new InfallParticle {
                Phase=(float)random.NextDouble(),
                Lifetime=onDrop?Mix(.245f,.415f,(float)random.NextDouble()):Mix(1.05f,2.70f,(float)random.NextDouble()),
                Angle=angle,Reach=Mix(stream?27:19,onDrop?43:36,(float)random.NextDouble()),
                Light=stream?Mix(.44f,1,brightness):Mix(.05f,.53f,brightness*brightness),
                Turn=Mix(stream?1.8f:1.25f,onDrop?3.8f:3.12f,(float)random.NextDouble()),
                Stream=stream
            };
        }
        return field;
    }
    static PointF VortexPoint(PointF center,float reach,double angle) {
        return new PointF(center.X+reach*(float)Math.Cos(angle),center.Y+reach*(float)Math.Sin(angle));
    }
    static PointF DustPosition(InfallParticle particle,PointF center,float t) {
        float radius=Mix(particle.Reach,2.6f,t*(.24f+.76f*t));
        double angle=particle.Angle-particle.Turn*t*(.34+.66*t);
        return VortexPoint(center,radius,angle);
    }
    static Color ParticleColor(Color shadow,Color light,float t) {
        return Color.FromArgb((int)Mix(shadow.R,light.R,t),(int)Mix(shadow.G,light.G,t),(int)Mix(shadow.B,light.B,t));
    }
    void PaintDust(Graphics g,PointF center,float fade,float pull,double seconds) {
        var deep=ThemeColor(0x42608a,0x436480);
        var teal=ThemeColor(0x8adbcf,0x337f88);
        var blue=ThemeColor(0x85a8df,0x476da9);
        using(var line=RoundedTrailPen())
        using(var glow=RoundedTrailPen()) {
            foreach(var particle in dust) {
                float t=(float)((seconds/particle.Lifetime+particle.Phase)%1);
                Color tint=ParticleColor(deep,particle.Phase<.37f?blue:teal,particle.Light);
                PaintInfallTrail(g,line,glow,center,particle,t,tint,fade*(.77f+.23f*pull));
            }
        }
    }
    static Pen RoundedTrailPen() {
        return new Pen(Color.Transparent) { StartCap=LineCap.Round,EndCap=LineCap.Round };
    }
    static void PaintInfallTrail(Graphics g,Pen line,Pen glow,PointF center,InfallParticle particle,float t,Color ink,float strength) {
        var head=DustPosition(particle,center,t);
        float visibility=Smooth(Fraction(t/.18f))*(1-Smooth(Fraction((t-.68f)/.32f)));
        visibility*=strength*Smooth(Fraction((head.Y-1)/9));
        if(visibility<.018f) return;
        float start=Math.Max(0,t-(particle.Stream?Mix(.19f,.32f,particle.Light):Mix(.08f,.18f,particle.Light)));
        var previous=DustPosition(particle,center,start);
        float width=Mix(.32f,1.06f,particle.Light);
        float opacity=visibility*Mix(.29f,.91f,particle.Light);
        const int segments=6;
        for(int step=1;step<=segments;step++) {
            float along=step/(float)segments;
            var next=DustPosition(particle,center,Mix(start,t,along));
            float taper=along*along*Smooth(Fraction((Math.Min(previous.Y,next.Y)-.5f)/7));
            if(particle.Stream && step>3) {
                glow.Width=width*2.65f*Mix(.45f,1,along);
                glow.Color=Alpha(ink,opacity*.22f*taper);
                g.DrawLine(glow,previous,next);
            }
            line.Width=width*Mix(.34f,1,along);
            line.Color=Alpha(ink,opacity*taper);
            g.DrawLine(line,previous,next);
            previous=next;
        }
    }
    void PaintIntakeSurge(Graphics g,PointF center,double bearing,float milliseconds,Color? accent=null,float strength=1) {
        var seaGlass=accent.HasValue?ParticleColor(accent.Value,Color.FromArgb(255,218,224),.28f):
            ThemeColor(0x9ce9da,0x398a8c);
        var twilight=accent.HasValue?ParticleColor(accent.Value,Color.FromArgb(54,24,48),.56f):
            ThemeColor(0x7192cd,0x37578e);
        using(var line=RoundedTrailPen())
        using(var glow=RoundedTrailPen()) {
            foreach(var particle in intakeSurge) {
                float t=(milliseconds-particle.Phase*84)/(particle.Lifetime*1000);
                if(t<=0 || t>=1) continue;
                var flow=particle;
                flow.Angle+=(float)bearing;
                var tint=ParticleColor(twilight,seaGlass,Fraction(particle.Light*particle.Phase+.25f));
                PaintInfallTrail(g,line,glow,center,flow,t,tint,1.17f*strength);
            }
        }
    }
    static IntakeFragment[] CreateIntakeMesh() {
        var seeds=new[] {
            new PointF(-.39f,-.40f),new PointF(-.15f,-.32f),new PointF(.16f,-.41f),new PointF(.38f,-.30f),
            new PointF(-.40f,-.13f),new PointF(-.18f,-.09f),new PointF(.00f,-.16f),new PointF(.23f,-.12f),
            new PointF(.44f,-.02f),new PointF(-.06f,-.01f),new PointF(-.43f,.24f),new PointF(-.21f,.14f),
            new PointF(.15f,.20f),new PointF(.35f,.16f),new PointF(-.28f,.38f),new PointF(-.04f,.37f),
            new PointF(.24f,.40f),new PointF(.42f,.36f)
        };
        var breakPoint=new PointF(-.064f,-.115f);
        var facets=new IntakeFragment[seeds.Length];
        for(int i=0;i<facets.Length;i++) {
            var face=new List<PointF> {
                new PointF(-.5f,-.5f),new PointF(.5f,-.5f),new PointF(.5f,.5f),new PointF(-.5f,.5f)
            };
            for(int j=0;j<seeds.Length;j++)
                if(j!=i) face=ClipFragment(face,seeds[i],seeds[j]);
            float x=0,y=0;
            foreach(var p in face) { x+=p.X; y+=p.Y; }
            var center=new PointF(x/face.Count,y/face.Count);
            facets[i]=new IntakeFragment {
                Face=face.ToArray(),Center=center,
                Twist=(i%2==0?1:-1)*(26+(i*17)%46),
                Delay=RecyclerDistance(center,breakPoint)*54+(i*7)%12
            };
        }
        return facets;
    }
    static List<PointF> ClipFragment(List<PointF> face,PointF seed,PointF other) {
        // Keep the half-plane closer to this seed than to its neighbour.
        float dx=other.X-seed.X,dy=other.Y-seed.Y;
        float limit=(other.X*other.X+other.Y*other.Y-seed.X*seed.X-seed.Y*seed.Y)*.5f;
        var clipped=new List<PointF>(face.Count+1);
        var previous=face[face.Count-1];
        float last=previous.X*dx+previous.Y*dy-limit;
        foreach(var p in face) {
            float next=p.X*dx+p.Y*dy-limit;
            if((last<=0)!=(next<=0)) {
                float u=last/(last-next);
                clipped.Add(new PointF(Mix(previous.X,p.X,u),Mix(previous.Y,p.Y,u)));
            }
            if(next<=0) clipped.Add(p);
            previous=p; last=next;
        }
        return clipped;
    }
    static IntakePiece[] PrepareIntakePieces(Bitmap icon) {
        var pieces=new IntakePiece[intakeMesh.Length];
        for(int i=0;i<pieces.Length;i++) {
            var polygon=intakeMesh[i].Face;
            var coordinates=new PointF[polygon.Length];
            for(int v=0;v<polygon.Length;v++)
                coordinates[v]=new PointF((polygon[v].X+.5f)*icon.Width,(polygon[v].Y+.5f)*icon.Height);
            using(var shape=new GraphicsPath()) {
                shape.AddPolygon(coordinates);
                var bounds=shape.GetBounds();
                int x=(int)Math.Floor(bounds.Left),y=(int)Math.Floor(bounds.Top);
                int width=(int)Math.Ceiling(bounds.Right)-x,height=(int)Math.Ceiling(bounds.Bottom)-y;
                var chip=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(chip))
                using(var texture=new TextureBrush(icon,WrapMode.Clamp)) {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TranslateTransform(-x,-y);
                    g.FillPath(texture,shape);
                }
                pieces[i]=new IntakePiece {
                    Image=chip,Bounds=new RectangleF(x/(float)icon.Width-.5f,y/(float)icon.Height-.5f,
                        width/(float)icon.Width,height/(float)icon.Height)
                };
            }
        }
        return pieces;
    }
    void PaintIntake(Graphics g,PointF center,float milliseconds) {
        var origin=new PointF(intakeOrigin.Left+intakeOrigin.Width/2,intakeOrigin.Top+intakeOrigin.Height/2);
        float distance=RecyclerDistance(origin,center);
        double bearing=Math.Atan2(origin.Y-center.Y,origin.X-center.X);
        PaintIntakeSurge(g,center,bearing,milliseconds-15);

        float travel=Fraction(milliseconds/385f);
        var carrier=VortexPoint(center,distance*(1-travel*(.16f+.84f*travel)),bearing-1.12f*travel*travel);
        float turn=-36*travel;
        float whole=1-Smooth(Fraction((milliseconds-44)/58));
        if(whole>.01f) {
            var iconState=g.Save();
            g.TranslateTransform(carrier.X,carrier.Y);
            g.RotateTransform(turn);
            float size=intakeOrigin.Width*(1-.12f*travel);
            PaintRecyclerImage(g,intakeIcon,Centered(new SizeF(size,size),PointF.Empty),whole);
            g.Restore(iconState);
        }

        if(intakePieces==null) return;
        float spread=1+.73f*Smooth(Fraction((milliseconds-43)/100));
        for(int i=0;i<intakeMesh.Length;i++) {
            var fragment=intakeMesh[i];
            var piece=intakePieces[i];
            float age=Fraction((milliseconds-31-fragment.Delay)/307);
            float opacity=Smooth(Fraction(age/.12f))*(1-Smooth(Fraction((age-.47f)/.53f)));
            if(opacity<.015f) continue;
            float size=intakeOrigin.Width*(1-Smooth(Fraction((age-.055f)/.945f)));
            float sift=intakeOrigin.Width*spread*(1-Smooth(age));
            double direction=(turn-35*age*age)*Math.PI/180;
            float c=(float)Math.Cos(direction),s=(float)Math.Sin(direction);
            float x=carrier.X+sift*(fragment.Center.X*c-fragment.Center.Y*s);
            float y=carrier.Y+sift*(fragment.Center.X*s+fragment.Center.Y*c);
            var state=g.Save();
            g.TranslateTransform(x,y);
            g.RotateTransform(turn+fragment.Twist*age);
            var b=piece.Bounds;
            PaintRecyclerImage(g,piece.Image,new RectangleF((b.X-fragment.Center.X)*size,
                (b.Y-fragment.Center.Y)*size,b.Width*size,b.Height*size),opacity);
            g.Restore(state);
        }
    }
}
