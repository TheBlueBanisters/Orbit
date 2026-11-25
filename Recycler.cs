using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int RecycleHoldMs=450, RecyclerCloseMs=175, RecyclerIntakeMs=550;
    const int RecyclerEscapeId=1, HotKeyMessage=0x0312;
    const uint HotKeyNoRepeat=0x4000;
    const float RecyclerHalfWidth=38, RecyclerHalfHeight=27;
    readonly Timer recycleHold=new Timer { Interval=20 };
    readonly Stopwatch heldFor=new Stopwatch();
    readonly Stopwatch recyclerOpening=new Stopwatch(), recyclerClosing=new Stopwatch();
    bool recycleArmed,shelfDragging,recycleHot;
    bool recycleEscapeRegistered;
    PointF dragPointer;
    Bitmap recyclerNebula,recyclerDepth,recyclerDayDepth,intakeIcon;
    RectangleF intakeOrigin;
    double dustSeconds,previousFrame;
    float recyclePull,closingFrom;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);

    bool RecyclerVisible { get { return recycleArmed || recyclerClosing.IsRunning; } }

    void InitializeRecycler() {
        CreateRecyclerTextures(out recyclerDepth,out recyclerDayDepth,out recyclerNebula);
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
        return RectangleF.FromLTRB(center.X-RecyclerHalfWidth-32,0,
            center.X+RecyclerHalfWidth+32,center.Y+RecyclerHalfHeight+32);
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
        float size=Mix(32,13,pull);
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
        }
        if(!RemoveEntry(entry)) ClearIntake();
    }
    void ClearIntake() {
        if(intakeIcon!=null) { intakeIcon.Dispose(); intakeIcon=null; }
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
        else if(intakeIcon!=null)
            pull=1-Smooth(Fraction((recyclerClosing.ElapsedMilliseconds-170)/330f));
        recyclePull=Mix(recyclePull,pull,Fraction(dt*13));
        dustSeconds+=dt*(1+recyclePull*.79f);
        return true;
    }
    void PaintRecycler(Graphics g,float mid) {
        bool animate=satelliteButtonFrames.Enabled;
        float closing=recyclerClosing.ElapsedMilliseconds;
        bool consuming=intakeIcon!=null;
        float appear=recycleArmed?RecyclerOpening():Mix(closingFrom,1,consuming?Smooth(Fraction(closing/94f)):0);
        float exit=consuming?Fraction((closing-255)/(RecyclerIntakeMs-255)):Fraction(closing/RecyclerCloseMs);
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
}
