using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int RecycleHoldMs=450, RecyclerCloseMs=175, RecyclerIntakeMs=550;
    const int RecyclerFrameMs=10;
    const int RecyclerEscapeId=1, HotKeyMessage=0x0312;
    const uint HotKeyNoRepeat=0x4000;
    const float RecyclerHalfWidth=38, RecyclerHalfHeight=27;
    readonly Timer recycleHold=new Timer { Interval=20 };
    readonly Stopwatch heldFor=new Stopwatch();
    readonly Stopwatch recyclerOpening=new Stopwatch(), recyclerClosing=new Stopwatch();
    System.Threading.Timer recyclerFrames;
    Action recyclerFrameAction;
    int recyclerFramePending;
    bool recyclerClockRunning;
    bool recycleArmed,shelfDragging,recycleHot;
    bool recycleEscapeRegistered;
    PointF dragPointer;
    Bitmap recyclerNebula,recyclerDepth,recyclerDayDepth,intakeIcon;
    IntakePiece[] intakePieces;
    RectangleF intakeOrigin;
    double dustSeconds,previousFrame;
    float recyclePull,closingFrom;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);

    bool RecyclerVisible { get { return recyclerOpening.IsRunning; } }

    void InitializeRecycler() {
        CreateRecyclerTextures(out recyclerDepth,out recyclerDayDepth,out recyclerNebula);
        recyclerFrameAction=RenderRecyclerPulse;
        recyclerFrames=new System.Threading.Timer(PostRecyclerPulse,null,
            System.Threading.Timeout.Infinite,System.Threading.Timeout.Infinite);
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
    void UpdateRecyclerClock() {
        bool running=RecyclerVisible && satelliteButtonFrames.Enabled;
        if(recyclerFrames==null || running==recyclerClockRunning) return;
        recyclerClockRunning=running;
        int interval=running?RecyclerFrameMs:System.Threading.Timeout.Infinite;
        recyclerFrames.Change(interval,interval);
    }
    void PostRecyclerPulse(object state) {
        // One pending UI callback keeps the frame clock independent of continuous mouse messages.
        if(System.Threading.Interlocked.Exchange(ref recyclerFramePending,1)!=0) return;
        try { BeginInvoke(recyclerFrameAction); }
        catch(InvalidOperationException) { System.Threading.Interlocked.Exchange(ref recyclerFramePending,0); }
    }
    void RenderRecyclerPulse() {
        try {
            if(!ready || !recyclerClockRunning) return;
            if(composition) {
                if(!queued) PaintLayeredPanel();
            }
            else { UpdateRecyclerFrame(); Invalidate(); }
        } finally { System.Threading.Interlocked.Exchange(ref recyclerFramePending,0); }
    }
    void QueueMovingItem() {
        if(recyclerClockRunning) return;
        if(composition) QueueFrame(true);
        else Invalidate();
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
        ShowRecycler();
    }
    void ShowRecycler() {
        if(RecyclerVisible && !recyclerClosing.IsRunning) return;
        recyclerOpening.Restart();
        recyclerClosing.Reset();
        ClearIntake();
        dustSeconds=previousFrame=0;
        recyclePull=0;
        tip.Hide(this);
        tip.SetToolTip(this,null);
        UpdateRecyclerClock();
        if(composition) QueueFrame(true);
        else Invalidate();
    }
    void EndRecycleGesture() {
        StopRecycleHold();
        heldFor.Reset();
        shelfDragging=recycleHot=false;
        recycleArmed=false;
        if(!RecyclerVisible || recyclerClosing.IsRunning) return;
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
    PointF VortexCenter(float mid) {
        return new PointF(SatelliteButtonCenter,mid);
    }
    RectangleF RecyclerBounds(float mid) {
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
        if(!satelliteButtonFrames.Enabled) return 1;
        float rest=1-Fraction(recyclerOpening.ElapsedMilliseconds/145f);
        return Mix(.62f,1,1-rest*rest);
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
        else if(intakeIcon!=null) intakePieces=PrepareIntakePieces(intakeIcon);
    }
    void ClearIntake() {
        if(intakePieces!=null) {
            foreach(var piece in intakePieces) piece.Image.Dispose();
            intakePieces=null;
        }
        if(intakeIcon!=null) { intakeIcon.Dispose(); intakeIcon=null; }
    }
    void ResetRecyclerMotion() {
        ClearIntake();
        recyclerClosing.Reset();
        recyclerOpening.Reset();
        satelliteHover=false;
        UpdateRecyclerClock();
    }
    void UpdateRecyclerFrame() {
        if(recyclerClosing.IsRunning && recyclerClosing.ElapsedMilliseconds>=(intakeIcon==null?RecyclerCloseMs:RecyclerIntakeMs)) {
            ResetRecyclerMotion();
            panelDirty=true;
        }
        if(!RecyclerVisible) return;
        double now=recyclerOpening.Elapsed.TotalSeconds;
        float dt=(float)Math.Min(.075,now-previousFrame);
        previousFrame=now;
        float pull=0;
        if(!recyclerClosing.IsRunning) {
            var center=VortexCenter(HeaderCenter(composition?ShadowInset:0));
            var pointer=shelfDragging?dragPointer:Logical(PointToClient(Cursor.Position));
            pull=1-Smooth(Fraction((RecyclerDistance(pointer,center)-11)/43));
            if(recycleHot) pull=Math.Max(.66f,pull);
        }
        else if(intakeIcon!=null)
            pull=1-Smooth(Fraction((recyclerClosing.ElapsedMilliseconds-170)/330f));
        recyclePull=Mix(recyclePull,pull,Fraction(dt*13));
        dustSeconds+=dt*(1+recyclePull*.79f);
    }
    void PaintRecycler(Graphics g,float mid) {
        bool animate=satelliteButtonFrames.Enabled;
        float closing=recyclerClosing.ElapsedMilliseconds;
        bool consuming=intakeIcon!=null;
        float appear=recyclerClosing.IsRunning
            ?Mix(closingFrom,1,consuming?Smooth(Fraction(closing/94f)):0)
            :RecyclerOpening();
        float exit=consuming?Fraction((closing-255)/(RecyclerIntakeMs-255)):Fraction(closing/RecyclerCloseMs);
        float fade=appear*(1-Smooth(exit));
        var center=VortexCenter(mid);
        float pull=animate?recyclePull:(recycleHot?1:0);
        var state=g.Save();
        var face=PanelFace(composition);
        g.SetClip(RectangleF.FromLTRB(face.Left,0,face.Right,face.Bottom),CombineMode.Intersect);
        PaintNebula(g,center,fade,pull,animate,dustSeconds);
        if(animate) PaintDust(g,center,fade,pull,dustSeconds);
        if(consuming) PaintIntake(g,center,closing);
        g.Restore(state);
    }
}
