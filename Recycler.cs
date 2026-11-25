using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int RecycleHoldMs=450, RecyclerCloseMs=175, RecyclerIntakeMs=435;
    const int RecyclerEscapeId=1, HotKeyMessage=0x0312;
    const uint HotKeyNoRepeat=0x4000;
    const float VortexRadius=24, VortexAspect=.985f, VortexSpin=49, DustReach=33;
    const float RecyclerHalfWidth=38, RecyclerHalfHeight=27;
    readonly Timer recycleHold=new Timer { Interval=20 };
    readonly Stopwatch heldFor=new Stopwatch();
    readonly Stopwatch recyclerOpening=new Stopwatch(), recyclerClosing=new Stopwatch();
    static readonly InfallParticle[] dust=CreateDust();
    bool recycleArmed,shelfDragging,recycleHot;
    bool recycleEscapeRegistered;
    PointF dragPointer;
    Color[] shards;
    Bitmap recyclerNebula,recyclerDepth,intakeIcon;
    RectangleF intakeOrigin;
    double dustSeconds,previousFrame;
    float recyclePull,closingFrom;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);

    struct InfallParticle {
        public float Phase,Lifetime,Angle,Reach,Light;
    }

    bool RecyclerVisible { get { return recycleArmed || recyclerClosing.IsRunning; } }

    void InitializeRecycler() {
        CreateRecyclerTextures(out recyclerDepth,out recyclerNebula);
        recycleHold.Tick+=delegate {
            if(held==null || !Capture || (Control.MouseButtons&MouseButtons.Left)==0) {
                CancelRecyclePress();
                return;
            }
            if(RecycleEscapeDown()) {
                CancelRecyclePress();
                return;
            }
            if(!recycleArmed && heldFor.ElapsedMilliseconds>=RecycleHoldMs) ArmRecycler();
        };
    }
    static bool RecycleEscapeDown() { return GetAsyncKeyState((int)Keys.Escape)<0; }
    void StartRecycleHold() {
        // Receive taps between timer ticks while the inactive shelf owns mouse capture.
        recycleEscapeRegistered=RegisterHotKey(Handle,RecyclerEscapeId,HotKeyNoRepeat,(uint)Keys.Escape);
        heldFor.Restart();
        recycleHold.Start();
    }
    void StopRecycleHold() {
        recycleHold.Stop();
        if(recycleEscapeRegistered && IsHandleCreated) UnregisterHotKey(Handle,RecyclerEscapeId);
        recycleEscapeRegistered=false;
    }
    void ArmRecycler() {
        recycleArmed=true;
        recyclerOpening.Restart();
        recyclerClosing.Reset();
        ClearIntake();
        dustSeconds=previousFrame=0;
        recyclePull=0;
        if(satelliteButtonFrames.Enabled) satelliteButtonFrames.Interval=16;
        tip.Hide(this);
        tip.SetToolTip(this,null);
        Invalidate();
    }
    void EndRecycleGesture() {
        StopRecycleHold();
        heldFor.Reset();
        shelfDragging=recycleHot=false;
        if(!recycleArmed) return;
        recycleArmed=false;
        if(satelliteButtonFrames.Enabled) {
            closingFrom=RecyclerOpening();
            recyclerClosing.Restart();
        }
        else ResetRecyclerMotion();
        Invalidate();
    }
    void CancelRecyclePress() {
        held=null;
        Capture=false;
        EndRecycleGesture();
        Invalidate();
    }
    static PointF VortexCenter(float mid) {
        return new PointF(SatelliteButtonCenter,mid);
    }
    static RectangleF RecyclerBounds(float mid) {
        var center=VortexCenter(mid);
        return RectangleF.FromLTRB(center.X-RecyclerHalfWidth-20,0,
            center.X+RecyclerHalfWidth+20,center.Y+RecyclerHalfHeight+20);
    }
    static float RecyclerDistance(PointF point,PointF center) {
        float dx=point.X-center.X,dy=point.Y-center.Y;
        return (float)Math.Sqrt(dx*dx+dy*dy);
    }
    bool TrackRecyclerTarget(Point client) {
        var point=new PointF(client.X/scale,client.Y/scale);
        float mid=HeaderCenter(composition?ShadowInset:0);
        float x=(point.X-SatelliteButtonCenter)/RecyclerHalfWidth,y=(point.Y-mid)/RecyclerHalfHeight;
        bool aimingUp=point.Y<Header || point.Y+12<down.Y/scale;
        bool overButton=(recycleArmed || aimingUp) && x*x+y*y<=1;
        recycleHot=overButton && PanelFace(composition).Contains(point);
        if(recycleHot && !recycleArmed) ArmRecycler();
        return recycleHot;
    }
    float RecyclerOpening() {
        return satelliteButtonFrames.Enabled?Smooth(Fraction(recyclerOpening.ElapsedMilliseconds/190f)):1f;
    }
    RectangleF DragIconBounds(PointF pointer) {
        var center=VortexCenter(HeaderCenter(composition?ShadowInset:0));
        float pull=recycleHot?1-Smooth(Fraction((RecyclerDistance(pointer,center)-4)/17)):0;
        float size=32*(1-pull);
        var position=new PointF(Mix(pointer.X,center.X,.61f*pull),Mix(pointer.Y,center.Y,.61f*pull));
        return Centered(new SizeF(size,size),position);
    }
    void DrawDraggedIcon(Graphics g) {
        if(!shelfDragging || held==null) return;
        var bounds=DragIconBounds(dragPointer);
        if(bounds.Width>=1) g.DrawImage(ItemIcon(held.Path),bounds);
    }
    void RecycleEntry(Entry entry,Point client) {
        entry.Position=original;
        if(satelliteButtonFrames.Enabled) {
            intakeIcon=(Bitmap)ItemIcon(entry.Path).Clone();
            intakeOrigin=DragIconBounds(new PointF(client.X/scale,client.Y/scale));
            shards=FragmentColors(intakeIcon);
        }
        if(!RemoveEntry(entry)) ClearIntake();
    }
    static Color[] FragmentColors(Bitmap icon) {
        var colors=new List<Color>();
        for(int y=0;y<5;y++) for(int x=0;x<5;x++) {
            var pixel=icon.GetPixel((2*x+1)*icon.Width/10,(2*y+1)*icon.Height/10);
            if(pixel.A>=120) colors.Add(pixel);
        }
        return colors.Count==0?new[]{Color.FromArgb(143,205,198)}:colors.ToArray();
    }
    void ClearIntake() {
        if(intakeIcon!=null) { intakeIcon.Dispose(); intakeIcon=null; }
        shards=null;
    }
    void ResetRecyclerMotion() {
        ClearIntake();
        recyclerClosing.Reset();
        recyclerOpening.Reset();
        satelliteHover=false;
        satelliteButtonFrames.Interval=NormalSatelliteFrameMs;
    }
    bool UpdateRecyclerFrame() {
        if(recyclerClosing.IsRunning && recyclerClosing.ElapsedMilliseconds>=(intakeIcon==null?RecyclerCloseMs:RecyclerIntakeMs)) {
            ResetRecyclerMotion();
            Invalidate();
        }
        if(!RecyclerVisible) return false;
        double now=recyclerOpening.Elapsed.TotalSeconds;
        float dt=(float)Math.Min(.075,now-previousFrame);
        previousFrame=now;
        float pull=0;
        if(recycleArmed) {
            var center=VortexCenter(HeaderCenter(composition?ShadowInset:0));
            pull=1-Smooth(Fraction((RecyclerDistance(Logical(PointToClient(Cursor.Position)),center)-11)/43));
            if(recycleHot) pull=Math.Max(.66f,pull);
        }
        recyclePull=Mix(recyclePull,pull,Fraction(dt*13));
        dustSeconds+=dt*(1+recyclePull*.79f);
        return true;
    }
    void PaintRecycler(Graphics g,float mid) {
        bool animate=satelliteButtonFrames.Enabled;
        float closing=recyclerClosing.ElapsedMilliseconds;
        bool consuming=intakeIcon!=null;
        float appear=recycleArmed?RecyclerOpening():Mix(closingFrom,1,consuming?Smooth(Fraction(closing/94f)):0);
        float exit=consuming?Fraction((closing-180)/(RecyclerIntakeMs-180)):Fraction(closing/RecyclerCloseMs);
        float fade=appear*(1-Smooth(exit));
        var center=VortexCenter(mid);
        float pull=animate?recyclePull:(recycleHot?1:0);
        var state=g.Save();
        var face=PanelFace(composition);
        g.SetClip(RectangleF.FromLTRB(face.Left,0,face.Right,face.Bottom),CombineMode.Intersect);
        PaintNebula(g,center,fade,pull,animate);
        if(animate) PaintDust(g,center,fade,pull);
        if(consuming) PaintIntake(g,center,closing);
        g.Restore(state);
    }
    void PaintNebula(Graphics g,PointF center,float fade,float pull,bool animate) {
        if(fade<.01f) return;
        float radius=Mix(9,VortexRadius+1.4f*pull,fade);
        var state=g.Save();
        g.TranslateTransform(center.X,center.Y);
        g.ScaleTransform(1,VortexAspect);
        g.RotateTransform(32-(float)(dustSeconds*VortexSpin%360));
        PaintRecyclerImage(g,recyclerDepth,new RectangleF(-radius,-radius,2*radius,2*radius),fade);
        PaintRecyclerImage(g,recyclerNebula,new RectangleF(-radius,-radius,2*radius,2*radius),fade*(.86f+.14f*pull),daylight);
        if(animate) {
            for(int layer=0;layer<2;layer++) {
                float t=(float)((dustSeconds*.52+layer*.5)%1);
                float opacity=(float)Math.Sin(t*Math.PI)*fade*(.31f+.19f*pull);
                float reach=radius*Mix(.90f,.33f,t*t);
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
    static void CreateRecyclerTextures(out Bitmap depth,out Bitmap nebula) {
        const int size=256;
        var shadow=new int[size*size];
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
                float contour=radius+.04f*(float)Math.Sin(2*angle+.7)+.064f*(billows-.5f);
                float edge=1-Smooth(Fraction((contour-.51f)/.46f));
                float basin=1-Smooth(Fraction((contour-.07f)/.61f));
                float shade=edge*Mix(.35f,.99f,basin);
                shadow[y*size+x]=Premultiplied(shade,Mix(13,3,basin),Mix(28,8,basin),Mix(43,16,basin));

                float mouth=Smooth(Fraction((contour-.16f)/.22f));
                float density=mouth*edge*(.17f*structure+(.79f*broad+.56f*thread+.14f*fringe*fringe)*(.35f+.65f*structure));
                float warm=(float)(.5+.5*Math.Cos(angle+.94+radius*4+2.6*billows));
                float energy=Smooth(Fraction(.73f*thread+.70f*broad+.23f*structure))*(1-.19f*radius);
                gas[y*size+x]=Premultiplied(density,
                    Mix(21,Mix(101,137,warm),energy),
                    Mix(46,Mix(146,207,warm),energy),
                    Mix(71,Mix(208,185,warm),energy));
            }
        }
        depth=RecyclerBitmap(size,shadow);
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
    static InfallParticle[] CreateDust() {
        var random=new Random(21);
        var field=new InfallParticle[34];
        for(int i=0;i<field.Length;i++) {
            float light=(float)random.NextDouble();
            field[i]=new InfallParticle {
                Phase=(float)random.NextDouble(),Lifetime=1.08f+1.52f*(float)random.NextDouble(),
                Angle=(float)(random.NextDouble()*Math.PI*2),Reach=21+(DustReach-21)*(float)random.NextDouble(),
                Light=light*light
            };
        }
        return field;
    }
    static PointF VortexPoint(PointF center,float reach,double angle) {
        return new PointF(center.X+reach*(float)Math.Cos(angle),center.Y+VortexAspect*reach*(float)Math.Sin(angle));
    }
    static PointF DustPosition(InfallParticle particle,PointF center,float t) {
        float radius=Mix(particle.Reach,3.5f,t*(.26f+.74f*t));
        double angle=particle.Angle-(1.62+particle.Phase*.76)*t*(.38+.62*t);
        return VortexPoint(center,radius,angle);
    }
    static Color ParticleColor(Color shadow,Color light,float t) {
        return Color.FromArgb((int)Mix(shadow.R,light.R,t),(int)Mix(shadow.G,light.G,t),(int)Mix(shadow.B,light.B,t));
    }
    void PaintDust(Graphics g,PointF center,float fade,float pull) {
        var deep=ThemeColor(0x466c83,0x405e76);
        var lit=ThemeColor(0x8ebbb9,0x74a7a8);
        using(var trail=new Pen(deep) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            foreach(var particle in dust) {
                float t=(float)((dustSeconds/particle.Lifetime+particle.Phase)%1);
                var tip=DustPosition(particle,center,t);
                float intensity=fade*Smooth(Fraction(t/.19f))*(1-Smooth(Fraction((t-.69f)/.31f)));
                intensity*=Smooth(Fraction((tip.Y-2)/9))*(.82f+.18f*pull);
                if(intensity<.03f) continue;
                var ink=ParticleColor(deep,lit,particle.Light);
                float start=Math.Max(0,t-Mix(.10f,.22f,particle.Light));
                var previous=DustPosition(particle,center,start);
                const int segments=6;
                for(int step=1;step<=segments;step++) {
                    float p=step/(float)segments;
                    var point=DustPosition(particle,center,Mix(start,t,p));
                    trail.Width=Mix(.35f,.86f,particle.Light)*Mix(.42f,1,p);
                    trail.Color=Alpha(ink,intensity*Mix(.27f,.76f,particle.Light)*p*p);
                    g.DrawLine(trail,previous,point);
                    previous=point;
                }
            }
        }
    }
    void PaintIntake(Graphics g,PointF center,float milliseconds) {
        var origin=new PointF(intakeOrigin.Left+intakeOrigin.Width/2,intakeOrigin.Top+intakeOrigin.Height/2);
        float distance=RecyclerDistance(origin,center);
        double angle=Math.Atan2(origin.Y-center.Y,origin.X-center.X);
        float t=Fraction(milliseconds/224f);
        float size=intakeOrigin.Width*(1-Smooth(t));
        if(size>=1) {
            var iconCenter=VortexPoint(center,distance*(1-t*(.25f+.75f*t)),angle-.80f*t*t);
            var iconState=g.Save();
            g.TranslateTransform(iconCenter.X,iconCenter.Y);
            g.RotateTransform(-24*t);
            PaintRecyclerImage(g,intakeIcon,new RectangleF(-size/2,-size/2,size,size),1-Smooth(Fraction((t-.18f)/.82f)));
            g.Restore(iconState);
        }
        float breaking=Fraction((milliseconds-44)/238f);
        float sheen=Smooth(Fraction(breaking/.26f))*(1-Smooth(Fraction((breaking-.37f)/.63f)));
        if(sheen<=.01f) return;
        const int count=9;
        var dustTone=ThemeColor(0x4d8794,0x486976);
        using(var filament=new Pen(dustTone) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            for(int i=0;i<count;i++) {
                float progress=Fraction(breaking*(.85f+.067f*(i%5)));
                float reach=(Math.Max(9,distance*.88f)+2.5f*(i%4))*(1-progress*progress);
                double direction=angle+(i-4)*.24f-(1.3f+.08f*i)*progress;
                var tip=VortexPoint(center,reach,direction);
                var middle=VortexPoint(center,reach+2.4f,direction+.13f);
                var tail=VortexPoint(center,reach+5f,direction+.25f);
                var ink=ParticleColor(dustTone,shards[(i*3)%shards.Length],.39f);
                filament.Width=.56f+(i%3)*.16f;
                filament.Color=Alpha(ink,sheen*.22f);
                g.DrawLine(filament,tail,middle);
                filament.Color=Alpha(ink,sheen*.65f);
                g.DrawLine(filament,middle,tip);
            }
        }
    }
}
