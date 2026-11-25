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
    const int RecycleHoldMs=450, RecyclerCloseMs=175, ShatterMs=410;
    const float DustReach=73;
    const float RecyclerHalfWidth=38, RecyclerHalfHeight=27;
    readonly Timer recycleHold=new Timer { Interval=20 };
    readonly Stopwatch heldFor=new Stopwatch();
    readonly Stopwatch recyclerOpening=new Stopwatch(), recyclerClosing=new Stopwatch();
    static readonly InfallParticle[] dust=CreateDust();
    bool recycleArmed,shelfDragging,recycleHot;
    PointF dragPointer;
    Color[] shards;
    Bitmap recyclerNebula;
    double dustSeconds,previousFrame;
    float recyclePull;

    struct InfallParticle {
        public float Phase,Lifetime,Angle,Reach,Size;
        public bool Bright;
    }

    bool RecyclerVisible { get { return recycleArmed || recyclerClosing.IsRunning; } }

    void InitializeRecycler() {
        recyclerNebula=CreateRecyclerNebula();
        recycleHold.Tick+=delegate {
            if(held==null || !Capture || (Control.MouseButtons&MouseButtons.Left)==0) {
                CancelRecyclePress();
                return;
            }
            if((GetAsyncKeyState((int)Keys.Escape)&0x8000)!=0) {
                CancelRecyclePress();
                return;
            }
            if(!recycleArmed && heldFor.ElapsedMilliseconds>=RecycleHoldMs) ArmRecycler();
        };
    }
    void StartRecycleHold() {
        heldFor.Restart();
        recycleHold.Start();
    }
    void ArmRecycler() {
        recycleArmed=true;
        recyclerOpening.Restart();
        recyclerClosing.Reset();
        shards=null;
        dustSeconds=previousFrame=0;
        recyclePull=0;
        if(satelliteButtonFrames.Enabled) satelliteButtonFrames.Interval=16;
        tip.Hide(this);
        tip.SetToolTip(this,null);
        Invalidate();
    }
    void EndRecycleGesture() {
        recycleHold.Stop();
        heldFor.Reset();
        shelfDragging=recycleHot=false;
        if(!recycleArmed) return;
        recycleArmed=false;
        if(satelliteButtonFrames.Enabled) recyclerClosing.Restart();
        else ResetRecyclerMotion();
        Invalidate();
    }
    void CancelRecyclePress() {
        held=null;
        Capture=false;
        EndRecycleGesture();
        Invalidate();
    }
    static PointF RecyclerCenter(float mid) { return new PointF(SatelliteButtonCenter,mid); }
    static RectangleF RecyclerBounds(float mid) {
        var center=RecyclerCenter(mid);
        return RectangleF.FromLTRB(center.X-DustReach-8,0,center.X+DustReach+8,center.Y+DustReach*.73f+8);
    }
    static float RecyclerDistance(PointF point,PointF center) {
        float dx=point.X-center.X,dy=point.Y-center.Y;
        return (float)Math.Sqrt(dx*dx+dy*dy);
    }
    bool TrackRecyclerTarget(Point client) {
        var point=new PointF(client.X/scale,client.Y/scale);
        var center=RecyclerCenter(HeaderCenter(composition?ShadowInset:0));
        float x=(point.X-center.X)/RecyclerHalfWidth,y=(point.Y-center.Y)/RecyclerHalfHeight;
        bool aimingUp=point.Y<Header || point.Y+12<down.Y/scale;
        recycleHot=(recycleArmed || aimingUp) && x*x+y*y<=1 && PanelFace(composition).Contains(point);
        if(recycleHot && !recycleArmed) ArmRecycler();
        return recycleHot;
    }
    void DrawDraggedIcon(Graphics g) {
        if(!shelfDragging || held==null) return;
        var center=RecyclerCenter(HeaderCenter(composition?ShadowInset:0));
        float pull=recycleHot?1-Smooth(Fraction((RecyclerDistance(dragPointer,center)-5)/14)):0;
        float size=32*(1-pull);
        if(size<1) return;
        var position=new PointF(Mix(dragPointer.X,center.X,.56f*pull),Mix(dragPointer.Y,center.Y,.56f*pull));
        g.DrawImage(ItemIcon(held.Path),Centered(new SizeF(size,size),position));
    }
    void RecycleEntry(Entry entry) {
        entry.Position=original;
        Color[] palette=SystemInformation.IsMenuAnimationEnabled?FragmentColors(ItemIcon(entry.Path)):null;
        if(RemoveEntry(entry)) shards=palette;
    }
    static Color[] FragmentColors(Bitmap icon) {
        var colors=new List<Color>();
        for(int y=0;y<5;y++) for(int x=0;x<5;x++) {
            var pixel=icon.GetPixel((2*x+1)*icon.Width/10,(2*y+1)*icon.Height/10);
            if(pixel.A>=120) colors.Add(pixel);
        }
        return colors.Count==0?new[]{Color.FromArgb(143,205,198)}:colors.ToArray();
    }
    void ResetRecyclerMotion() {
        shards=null;
        recyclerClosing.Reset();
        recyclerOpening.Reset();
        satelliteHover=false;
        satelliteButtonFrames.Interval=NormalSatelliteFrameMs;
    }
    bool UpdateRecyclerFrame() {
        if(recyclerClosing.IsRunning && recyclerClosing.ElapsedMilliseconds>=(shards==null?RecyclerCloseMs:ShatterMs)) {
            ResetRecyclerMotion();
            Invalidate();
        }
        if(!RecyclerVisible) return false;
        double now=recyclerOpening.Elapsed.TotalSeconds;
        float dt=(float)Math.Min(.075,now-previousFrame);
        previousFrame=now;
        float pull=0;
        if(recycleArmed) {
            var center=RecyclerCenter(HeaderCenter(composition?ShadowInset:0));
            pull=1-Smooth(Fraction((RecyclerDistance(Logical(PointToClient(Cursor.Position)),center)-15)/52));
            if(recycleHot) pull=Math.Max(.74f,pull);
        }
        recyclePull=Mix(recyclePull,pull,Fraction(dt*13));
        dustSeconds+=dt*(1+recyclePull*.86f);
        return true;
    }
    void PaintRecycler(Graphics g,float mid) {
        var center=RecyclerCenter(mid);
        bool animate=satelliteButtonFrames.Enabled;
        float closing=recyclerClosing.ElapsedMilliseconds;
        float fade=recycleArmed
            ? (animate?Smooth(Fraction(recyclerOpening.ElapsedMilliseconds/185f)):1f)
            : 1-Smooth(Fraction(shards==null?closing/RecyclerCloseMs:(closing-76)/240));
        float pull=animate?recyclePull:(recycleHot?1:0);
        var tint=ThemeColor(0x5cc7be,0x288c81);
        var shine=ThemeColor(0xdafbf0,0x95ead8);
        var state=g.Save();
        using(var clip=Rounded(PanelFace(composition),8)) g.SetClip(clip,CombineMode.Intersect);
        PaintNebula(g,center,fade,pull);
        if(animate) PaintDust(g,center,tint,shine,fade,pull);
        if(shards!=null) PaintShards(g,center,Fraction(closing/ShatterMs));
        g.Restore(state);
    }
    void PaintNebula(Graphics g,PointF center,float fade,float pull) {
        if(fade<=0) return;
        float radius=Mix(29,62+7*pull,fade);
        var state=g.Save();
        g.TranslateTransform(center.X,center.Y);
        g.RotateTransform(-18);
        g.ScaleTransform(1,.71f);
        g.RotateTransform(26-(float)(dustSeconds*23%360));
        using(var colors=new ImageAttributes()) {
            colors.SetColorMatrix(new ColorMatrix {
                Matrix00=Mix(1,.79f,daylight),Matrix11=Mix(1,.86f,daylight),Matrix22=Mix(1,.92f,daylight),
                Matrix33=fade*(.88f+.12f*pull)
            });
            g.DrawImage(recyclerNebula,new[]{new PointF(-radius,-radius),new PointF(radius,-radius),new PointF(-radius,radius)},
                new RectangleF(0,0,recyclerNebula.Width,recyclerNebula.Height),GraphicsUnit.Pixel,colors);
        }
        g.Restore(state);
    }
    // Render the gas once. Uneven ridges in the logarithmic spiral leave a soft, open core.
    static Bitmap CreateRecyclerNebula() {
        const int size=256;
        var map=new int[size*size];
        for(int y=0;y<size;y++) {
            for(int x=0;x<size;x++) {
                float u=(x+.5f)*2/size-1,v=(y+.5f)*2/size-1;
                float radius=(float)Math.Sqrt(u*u+v*v);
                if(radius>=1) continue;
                double angle=Math.Atan2(v,u);
                float billows=NebulaNoise(u*3.9f+12,v*3.9f+26);
                float wisps=NebulaNoise(u*8.2f-3,v*8.2f+9);
                float grain=NebulaNoise(u*23+21,v*23+.8f);
                double curl=angle-2.75*Math.Log(radius+.16)+.90*(billows-.5)+.28*(wisps-.5);
                float crest=(float)(.5+.5*Math.Cos(curl*2));
                float split=(float)(.5+.5*Math.Cos(curl*2+.88));
                float broad=crest*crest*(.59f+.41f*(float)Math.Cos(curl-.4));
                float thread=split*split*split*split*(.31f+.69f*wisps);
                float third=(float)(.5+.5*Math.Cos(curl*3-1.2));
                float knots=Smooth(Fraction(billows*.78f+wisps*.53f+grain*.21f-.15f));
                float eye=radius+.036f*(float)Math.Sin(2*angle+.7)+.062f*(billows-.5f);
                float inner=Smooth(Fraction((eye-.046f)/.20f));
                float outer=1-Smooth(Fraction((radius-.49f+.17f*(billows-.5f))/.48f));
                float density=inner*outer*(.11f*knots+(.91f*broad+.66f*thread+.18f*third*third)*(.26f+.74f*knots));
                float warm=(float)(.5+.5*Math.Cos(angle+.70+radius*3.6+2.4*billows));
                float energy=Smooth(Fraction(.83f*thread+.71f*broad+.23f*knots))*(1-.21f*radius);
                int alpha=(int)(255*Fraction(density));
                int red=(int)(alpha*Mix(25,Mix(148,183,warm),energy)/255);
                int green=(int)(alpha*Mix(53,Mix(198,248,warm),energy)/255);
                int blue=(int)(alpha*Mix(81,Mix(249,226,warm),energy)/255);
                map[y*size+x]=(alpha<<24)|(red<<16)|(green<<8)|blue;
            }
        }
        var nebula=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
        var pixels=nebula.LockBits(new Rectangle(0,0,size,size),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(map,0,pixels.Scan0,map.Length); }
        finally { nebula.UnlockBits(pixels); }
        return nebula;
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
        var field=new InfallParticle[42];
        for(int i=0;i<field.Length;i++) {
            field[i]=new InfallParticle {
                Phase=(float)random.NextDouble(),Lifetime=.75f+1.08f*(float)random.NextDouble(),
                Angle=(float)(random.NextDouble()*Math.PI*2),Reach=34+(DustReach-34)*(float)random.NextDouble(),
                Size=.56f+.89f*(float)random.NextDouble(),Bright=i%3==0
            };
        }
        return field;
    }
    static PointF DustPosition(InfallParticle particle,PointF center,float t) {
        float radius=Mix(particle.Reach,8,t*(.40f+.60f*t));
        double angle=particle.Angle-(2.6+particle.Phase*1.25)*t*(.36+.64*t);
        float x=radius*(float)Math.Cos(angle),y=radius*(float)Math.Sin(angle);
        return new PointF(center.X+x+.07f*y,center.Y+.51f*y-.10f*x+.16f*(radius-8));
    }
    void PaintDust(Graphics g,PointF center,Color tint,Color shine,float fade,float pull) {
        var shadow=ThemeColor(0x528488,0x3a6569);
        using(var trail=new Pen(tint) { StartCap=LineCap.Round,EndCap=LineCap.Round })
        using(var speck=new SolidBrush(shine)) {
            foreach(var particle in dust) {
                float t=(float)((dustSeconds/particle.Lifetime+particle.Phase)%1);
                var head=DustPosition(particle,center,t);
                float intensity=fade*Smooth(Fraction(t/.14f))*(1-Smooth(Fraction((t-.82f)/.18f)));
                intensity*=Smooth(Fraction((head.Y-7)/11));
                if(intensity<.035f) continue;
                float tailLength=particle.Bright?.19f:.095f;
                var middle=DustPosition(particle,center,Math.Max(0,t-tailLength*.42f));
                var tail=DustPosition(particle,center,Math.Max(0,t-tailLength));
                float light=intensity*(.74f+.23f*pull);
                var ink=particle.Bright?shine:shadow;
                if(particle.Bright) {
                    trail.Color=Alpha(tint,.23f*light); trail.Width=particle.Size+2.2f;
                    g.DrawLine(trail,middle,head);
                }
                trail.Width=particle.Size;
                trail.Color=Alpha(ink,light*(particle.Bright?.20f:.16f));
                g.DrawLine(trail,tail,middle);
                trail.Color=Alpha(ink,light*(particle.Bright?.66f:.51f));
                g.DrawLine(trail,middle,head);
                float r=particle.Size*(particle.Bright?.85f:.61f);
                speck.Color=Alpha(ink,light*(particle.Bright?1f:.70f));
                g.FillEllipse(speck,head.X-r,head.Y-r,2*r,2*r);
            }
        }
    }
    void PaintShards(Graphics g,PointF center,float t) {
        const int count=15;
        var chip=new PointF[4];
        using(var ink=new SolidBrush(Color.Transparent)) {
            for(int i=0;i<count;i++) {
                double angle=i*Math.PI*2/count+t*.65f;
                float dx=(float)Math.Cos(angle),dy=(float)Math.Sin(angle);
                float radius=Mix(13,29+(i%4)*2.7f,1-(1-t)*(1-t));
                float x=center.X+radius*dx,y=center.Y+.75f*radius*dy;
                float size=(1.15f+(i%4)*.53f)*(1-t*.75f);
                chip[0]=new PointF(x+1.55f*dx*size,y+1.55f*dy*size);
                chip[1]=new PointF(x-dy*size,y+dx*size);
                chip[2]=new PointF(x-.86f*dx*size,y-.86f*dy*size);
                chip[3]=new PointF(x+.54f*dy*size,y-.54f*dx*size);
                ink.Color=Alpha(shards[(i*3)%shards.Length],.98f*(1-Smooth(t)));
                g.FillPolygon(ink,chip);
            }
        }
    }
}
