using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int RecycleHoldMs=450, RecyclerCloseMs=175, ShatterMs=410;
    const float DustReach=73;
    readonly Timer recycleHold=new Timer();
    readonly Stopwatch recyclerOpening=new Stopwatch(), recyclerClosing=new Stopwatch();
    static readonly InfallParticle[] dust=CreateDust();
    bool recycleArmed,recycleDragging,recycleHot;
    Point recyclePointer;
    Color[] shards;
    double dustSeconds,previousFrame;
    float recyclePull;

    struct InfallParticle {
        public float Phase,Lifetime,Angle,Reach,Size;
        public bool Bright;
    }

    bool RecyclerVisible { get { return recycleArmed || recyclerClosing.IsRunning; } }

    void InitializeRecycler() {
        recycleHold.Tick+=delegate {
            if(held==null || !Capture || (Control.MouseButtons&MouseButtons.Left)==0) {
                CancelRecyclePress();
                return;
            }
            if((GetAsyncKeyState((int)Keys.Escape)&0x8000)!=0) {
                CancelRecyclePress();
                return;
            }
            if(recycleArmed) return;
            recycleArmed=true;
            recyclerOpening.Restart();
            recyclerClosing.Reset();
            dustSeconds=previousFrame=0;
            recyclePull=0;
            if(satelliteButtonFrames.Enabled) satelliteButtonFrames.Interval=16;
            recycleHold.Interval=35;
            tip.Hide(this);
            tip.SetToolTip(this,null);
            Invalidate();
        };
    }
    void StartRecycleHold() {
        recycleHold.Interval=RecycleHoldMs;
        recycleHold.Start();
    }
    void EndRecycleGesture() {
        recycleHold.Stop();
        if(!recycleArmed) return;
        recycleArmed=recycleDragging=recycleHot=false;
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
    bool OverRecycler(Point client) {
        if(!recycleArmed) return false;
        var center=RecyclerCenter(HeaderCenter(composition?ShadowInset:0));
        return client.Y<(int)(Header*scale) && RecyclerDistance(new PointF(client.X/scale,client.Y/scale),center)<=20;
    }
    bool MoveRecyclePreview(Point client) {
        if(!recycleArmed || !ClientRectangle.Contains(client) || WindowFromPoint(PointToScreen(client))!=Handle) return false;
        recycleDragging=true;
        recyclePointer=Logical(client);
        recycleHot=OverRecycler(client);
        Invalidate();
        return true;
    }
    void DrawRecyclePreview(Graphics g) {
        if(!recycleDragging || held==null) return;
        var center=RecyclerCenter(HeaderCenter(composition?ShadowInset:0));
        float pull=1-Smooth(Fraction((RecyclerDistance(recyclePointer,center)-9)/44));
        float size=29*(1-pull);
        if(size<1) return;
        var position=new PointF(Mix(recyclePointer.X,center.X,.56f*pull),Mix(recyclePointer.Y,center.Y,.56f*pull));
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
        PaintGravityGlow(g,center,tint,fade,pull);
        if(animate) PaintDust(g,center,tint,shine,fade,pull);
        PaintEventHorizon(g,center,tint,shine,fade,pull);
        if(shards!=null) PaintShards(g,center,Fraction(closing/ShatterMs));
        g.Restore(state);
    }
    static void PaintGravityGlow(Graphics g,PointF center,Color tint,float fade,float pull) {
        using(var halo=new GraphicsPath()) {
            halo.AddEllipse(center.X-62,center.Y-34,124,77);
            using(var light=new PathGradientBrush(halo) {
                CenterPoint=center,CenterColor=Alpha(tint,fade*(.28f+.25f*pull)),SurroundColors=new[]{Alpha(tint,0)}
            }) g.FillPath(light,halo);
        }
    }
    static void PaintEventHorizon(Graphics g,PointF center,Color tint,Color shine,float fade,float pull) {
        float radius=Mix(5,13.3f+2.2f*pull,fade);
        float major=radius+9+5*pull,minor=radius*.46f;
        var state=g.Save();
        g.TranslateTransform(center.X,center.Y);
        g.RotateTransform(-20);
        var disk=new RectangleF(-major,-minor,2*major,2*minor);
        PaintDiskBand(g,disk,tint,shine,180,.67f*fade,1.35f);
        var horizon=new RectangleF(-radius,-radius,2*radius,2*radius);
        using(var shadow=new SolidBrush(Alpha(Color.FromArgb(3,8,11),fade)))
        using(var rim=new Pen(Alpha(tint,.37f*fade),1.2f))
        using(var lens=new Pen(Alpha(shine,.76f*fade),1.35f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            g.FillEllipse(shadow,horizon);
            g.DrawEllipse(rim,horizon);
            horizon.Inflate(.85f,.85f);
            g.DrawArc(lens,horizon,214,83);
        }
        PaintDiskBand(g,disk,tint,shine,0,fade,1.8f+.55f*pull);
        g.Restore(state);
    }
    static void PaintDiskBand(Graphics g,RectangleF disk,Color tint,Color shine,float start,float fade,float width) {
        using(var light=new LinearGradientBrush(disk,Color.Transparent,Color.Transparent,LinearGradientMode.Horizontal))
        using(var aura=new Pen(Alpha(tint,.20f*fade),width+5.5f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
        using(var band=new Pen(Alpha(tint,.40f*fade),width+2.1f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            light.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.17f,.47f,.73f,1f},
                Colors=new[]{Alpha(tint,.61f*fade),Alpha(shine,.96f*fade),Alpha(tint,.59f*fade),
                    Alpha(shine,.94f*fade),Alpha(tint,.52f*fade)}
            };
            using(var line=new Pen(light,width) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
                g.DrawArc(aura,disk,start,180);
                g.DrawArc(band,disk,start,180);
                g.DrawArc(line,disk,start,180);
            }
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
