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
    const int SatelliteLimit=5;
    const int SatellitePassThrough=0x00000020;
    int SatelliteButtonCenter { get { return PanelWidth-66; } }
    const int NormalSatelliteFrameMs=40, LowMemorySatelliteFrameMs=120;
    readonly List<Satellite> satellites=new List<Satellite>();
    readonly List<SatelliteComposer> drafts=new List<SatelliteComposer>();
    readonly List<SatelliteFlight> satelliteFlights=new List<SatelliteFlight>();
    readonly Queue<SatelliteSchedule> recallQueue=new Queue<SatelliteSchedule>();
    readonly HashSet<SatelliteSchedule> returningSatellites=new HashSet<SatelliteSchedule>();
    bool recallingAll,recallAdvanceQueued;
    readonly Timer satelliteButtonFrames=new Timer { Interval=NormalSatelliteFrameMs };
    readonly Timer satelliteScheduleTicks=new Timer { Interval=250 };
    readonly Stopwatch headerGlyphClock=Stopwatch.StartNew();
    static readonly uint headerAnimationOwner=GetCurrentProcessId();
    double HeaderAnimationSeconds { get { return SystemInformation.IsMenuAnimationEnabled?headerGlyphClock.Elapsed.TotalSeconds:0; } }
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    SatelliteReceiver receiver;
    bool satelliteHover;
    int paletteCursor=1;
    int SatelliteCount { get { return satellites.Count+drafts.Count; } }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    sealed class RecallTaps
    {
        readonly Queue<long> taps=new Queue<long>();
        readonly int required,windowMs;
        public RecallTaps(int required=3,int windowMs=750) { this.required=required; this.windowMs=windowMs; }
        public void Clear() { taps.Clear(); }
        public bool Register() {
            long now=Stopwatch.GetTimestamp();
            while(taps.Count>0 && now-taps.Peek()>Stopwatch.Frequency*windowMs/1000) taps.Dequeue();
            taps.Enqueue(now);
            if(taps.Count<required) return false;
            taps.Clear(); return true;
        }
    }

    Color NextSatelliteTone() {
        var tones=SatelliteLook.Palette;
        if(SatelliteCount==0) return tones[0];
        for(int i=0;i<tones.Length;i++) {
            var tone=tones[(paletteCursor+i)%tones.Length];
            if(!satellites.Exists(item=>item.Tone==tone) && !drafts.Exists(item=>item.Tone==tone)) return tone;
        }
        return tones[0];
    }

    bool SatelliteHit(Point p) {
        return p.Y>=0 && p.Y<Header && p.X>=PanelWidth-82 && p.X<PanelWidth-45;
    }
    void InitializeSatelliteButton() {
        satelliteScheduleTicks.Tick+=delegate {
            var now=DateTimeOffset.Now;
            foreach(var item in satellites) item.CheckSchedule(now);
            UpdateSatelliteScheduleTimer();
        };
        satelliteButtonFrames.Tick+=delegate {
            if(shuttingDown || recyclerClockRunning) return;
            var atSatellite=WindowFromPoint(SatelliteOrigin());
            var flip=Center(FlipButtonBounds(HeaderCenter(composition?ShadowInset:0)));
            var atFlip=WindowFromPoint(PointToScreen(new Point((int)Math.Round(flip.X*scale),(int)Math.Round(flip.Y*scale))));
            var footer=Center(NoteAddBounds);
            bool notesVisible=notebookOpen && IsOrbitAnimationSurface(WindowFromPoint(PointToScreen(
                new Point((int)Math.Round(footer.X*scale),(int)Math.Round(footer.Y*scale)))));
            if(!IsOrbitAnimationSurface(atSatellite) && !IsOrbitAnimationSurface(atFlip) && !notesVisible) return;
            AdvanceNotebookAmbient();
            if(composition) QueueFrame(true);
            else {
                Invalidate(HeaderGlyphBounds());
                if(flipButton!=null && flipButton.Visible) flipButton.Invalidate();
                if(notebookOpen) {
                    CollectNotebookEffectAreas(notebookEffectAreas);
                    for(int i=0;i<notebookEffectAreas.Count;i++) Invalidate(notebookEffectAreas[i]);
                    if(addNoteButton.Visible) addNoteButton.Invalidate();
                }
            }
        };
    }
    static bool IsOrbitAnimationSurface(IntPtr window) {
        uint process;
        return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out process)!=0 && process==headerAnimationOwner;
    }
    void UpdateSatelliteFrameInterval() {
        if(satelliteButtonFrames==null) return;
        int idle=lowMemory?LowMemorySatelliteFrameMs:NormalSatelliteFrameMs;
        int active=lowMemory?32:16;
        int target=notebookHoverAnimating?active:idle;
        if(satelliteButtonFrames.Interval!=target) satelliteButtonFrames.Interval=target;
    }
    void UpdateSatelliteButtonTimer() {
        if(!ready) return;
        UpdateSatelliteFrameInterval();
        satelliteButtonFrames.Enabled=Visible && maskVisible==true && SystemInformation.IsMenuAnimationEnabled;
        UpdateRecyclerClock();
    }
    Rectangle SatelliteGlyphBounds() {
        float mid=HeaderCenter(composition?ShadowInset:0);
        var logical=RecyclerVisible?RecyclerBounds(mid):new RectangleF(SatelliteButtonCenter-12,mid-12,24,24);
        return PanelPixels(logical);
    }
    Rectangle HeaderGlyphBounds() {
        return JoinPaintAreas(SatelliteGlyphBounds(),PanelPixels(FlipButtonBounds(HeaderCenter(composition?ShadowInset:0))));
    }
    void DrawAnimatedHeaderGlyphs(Graphics g,float mid) {
        DrawFlipButtonGlyph(g,mid);
        DrawSatelliteButtonGlyph(g,mid);
    }
    static void PaintSatelliteGlyph(Graphics g,PointF center,double seconds,Color stroke,Color core,float expansion=0,float width=1.35f) {
        float outer=8+1.7f*expansion,inner=4.3f+.7f*expansion;
        using(var mark=new Pen(stroke,width) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
            g.DrawArc(mark,center.X-outer,center.Y-outer,2*outer,2*outer,35+(float)(seconds*38%360),270);
            g.DrawArc(mark,center.X-inner,center.Y-inner,2*inner,2*inner,200-(float)(seconds*25%360),270);
        }
        using(var dot=new SolidBrush(core)) g.FillEllipse(dot,center.X-1.15f,center.Y-1.15f,2.3f,2.3f);
    }
    void DrawSatelliteButtonGlyph(Graphics g,float mid) {
        if(RecyclerVisible) { PaintRecycler(g,mid); return; }
        var center=new PointF(SatelliteButtonCenter,mid);
        float opacity=SatelliteCount>=SatelliteLimit?.45f:1;
        PaintSatelliteGlyph(g,center,HeaderAnimationSeconds,Alpha(HeaderGlow,Mix(.17f,.13f,daylight)*opacity),Color.Transparent,0,3.8f);
        PaintSatelliteGlyph(g,center,HeaderAnimationSeconds,Alpha(HeaderAccent,opacity),Alpha(HeaderAccent,opacity));
    }
    void DrawSatelliteButton(Graphics g,float mid,bool drawGlyph) {
        var c=new PointF(SatelliteButtonCenter,mid);
        DrawHeaderActionPlate(g,Centered(new SizeF(31,30),c),satelliteHover);
        if(drawGlyph) DrawSatelliteButtonGlyph(g,mid);
    }
    Point SatelliteOrigin() {
        return PointToScreen(new Point((int)Math.Round(SatelliteButtonCenter*scale),
            (int)Math.Round(HeaderCenter(composition?ShadowInset:0)*scale)));
    }
    void CreateSatellite() {
        if(SatelliteCount>=SatelliteLimit) {
            Notify("最多同时打开 "+SatelliteLimit+" 条卫星提醒（含待确认）。");
            return;
        }
        tip.Hide(this);
        var source=SatelliteOrigin();
        var work=Screen.FromPoint(source).WorkingArea;
        var draft=new SatelliteComposer(this,work,scale,NextSatelliteTone());
        if(SatelliteCount>0)
            paletteCursor=(Array.IndexOf(SatelliteLook.Palette,draft.Tone)+1)%SatelliteLook.Palette.Length;
        drafts.Add(draft);
        draft.FormClosed+=delegate { if(drafts.Remove(draft)) SatelliteClosed(draft.Schedule); };
        var face=draft.FaceOnScreen;
        FlySatellite(SatelliteMotion.Launch,draft.Zoom,face,face,source,draft.Tone,null,
            delegate { draft.Open(drafts.Count>0 && drafts[drafts.Count-1]==draft); },draft.PrepareLaunch(),draft);
        draft.FocusDuringLaunch();
        Invalidate();
    }
    void PublishSatellite(SatelliteComposer draft,string message,SatelliteSchedule schedule,DateTimeOffset now) {
        if(!drafts.Contains(draft)) return;
        var from=draft.FaceOnScreen;
        var work=Screen.FromRectangle(Rectangle.Round(from)).WorkingArea;
        schedule.Confirm(now);
        var satellite=new Satellite(this,message,draft.Motion,draft.Tone,schedule,now);
        satellite.Place(work,draft.Zoom,Point.Round(Center(from)),draft);
        drafts.Remove(draft);
        satellites.Add(satellite);
        UpdateSatelliteScheduleTimer();
        satellite.FormClosed+=delegate {
            satellites.Remove(satellite);
            UpdateSatelliteScheduleTimer();
            SatelliteClosed(satellite.Schedule);
        };
        FlySatellite(SatelliteMotion.Deploy,draft.Zoom,from,satellite.FaceOnScreen,Point.Empty,draft.Tone,
            satellite,satellite.Land,satellite.PrepareLanding());
        draft.Close();
        Invalidate();
    }
    void RecallAllSatellites() {
        if(shuttingDown) return;
        emptyNotesAfterSatellites=true;
        if(SatelliteCount==0 && satelliteFlights.Count==0) { BeginEmptyNoteRecalls(); return; }
        recallingAll=true;
        foreach(var satellite in satellites) EnqueueSatelliteRecall(satellite.Schedule);
        foreach(var draft in drafts) EnqueueSatelliteRecall(draft.Schedule);
        QueueNextSatelliteRecall();
    }
    bool EnqueueSatelliteRecall(SatelliteSchedule schedule) {
        if(returningSatellites.Contains(schedule) || recallQueue.Contains(schedule)) return false;
        recallQueue.Enqueue(schedule);
        return true;
    }
    void RequestSatelliteRecall(SatelliteSchedule schedule,Action begin) {
        if(shuttingDown) return;
        if(recallingAll) {
            if(EnqueueSatelliteRecall(schedule)) QueueNextSatelliteRecall();
        } else if(returningSatellites.Add(schedule)) begin();
    }
    bool CanStartNextRecall() {
        int launched=0;
        foreach(var flight in satelliteFlights) {
            var schedule=flight.RecallSchedule;
            if(schedule==null) continue;
            if(!flight.HasLaunched || !returningSatellites.Contains(schedule)) return false;
            launched++;
        }
        // A satellite retracting its time panel has yet to start its flight.
        return launched==returningSatellites.Count;
    }
    void AdvanceSatelliteRecalls() {
        recallAdvanceQueued=false;
        if(shuttingDown || !recallingAll || !CanStartNextRecall()) return;
        while(recallQueue.Count>0) {
            var next=recallQueue.Peek();
            var satellite=satellites.Find(item=>item.Schedule==next);
            var draft=drafts.Find(item=>item.Schedule==next);
            if(satellite==null && draft==null) { recallQueue.Dequeue(); continue; }
            if(satellite!=null ? !satellite.CanRecall : !draft.CanRecall) return;
            recallQueue.Dequeue();
            returningSatellites.Add(next);
            if(satellite!=null) satellite.BeginRecall();
            else draft.BeginRecall();
            return;
        }
        if(returningSatellites.Count==0) { recallingAll=false; BeginEmptyNoteRecalls(); }
    }
    void QueueNextSatelliteRecall() {
        if(shuttingDown) return;
        if(!recallingAll) { BeginEmptyNoteRecalls(); return; }
        if(recallAdvanceQueued || !IsHandleCreated) return;
        recallAdvanceQueued=true;
        BeginInvoke(new Action(AdvanceSatelliteRecalls));
    }
    void SatelliteClosed(SatelliteSchedule schedule) {
        returningSatellites.Remove(schedule);
        QueueNextSatelliteRecall();
        Invalidate();
    }
    void FlySatellite(SatelliteMotion mode,float zoom,RectangleF from,RectangleF to,Point origin,Color tone,Satellite item,Action finish,
        Form surface=null,SatelliteComposer draft=null) {
        if(!SystemInformation.IsMenuAnimationEnabled || (surface==null && mode!=SatelliteMotion.Recall)) {
            finish();
            QueueNextSatelliteRecall();
            return;
        }
        var flight=new SatelliteFlight(this,mode,zoom,from,to,origin,tone,item,surface,draft);
        SatelliteReceiver destination=null;
        Action prepareArrival=null;
        bool vortexPrepared=false;
        if(mode==SatelliteMotion.Recall) {
            destination=SatelliteReception(origin);
            destination.WaitForSatellite();
            bool overdue=item!=null && item.Expired;
            if(recallingAll) {
                prepareArrival=delegate {
                    if(destination.IsDisposed) return;
                    destination.PrepareArrival(overdue);
                    vortexPrepared=overdue;
                };
            } else if(overdue && !destination.IsDisposed) {
                destination.OpenVortex();
                vortexPrepared=true;
            }
        }
        satelliteFlights.Add(flight);
        flight.Start(delegate(bool reached) {
            satelliteFlights.Remove(flight);
            if(destination!=null && !destination.IsDisposed) destination.Receive(tone,reached,vortexPrepared);
            finish();
            QueueNextSatelliteRecall();
        },prepareArrival);
    }
    SatelliteReceiver SatelliteReception(Point origin) {
        if(receiver==null || receiver.IsDisposed || receiver.Origin!=origin || receiver.Zoom!=scale) {
            if(receiver!=null) receiver.Dispose();
            receiver=new SatelliteReceiver(this,origin,scale,PanelColor,HeaderAccent,LineColor);
        }
        return receiver;
    }
    void RefreshSatellites() {
        foreach(var draft in drafts) draft.RefreshAppearance();
        foreach(var satellite in satellites) satellite.RefreshAppearance();
    }
    void UpdateSatelliteScheduleTimer() {
        satelliteScheduleTicks.Enabled=satellites.Exists(item=>item.HasSchedule);
    }
    void CloseSatellites() {
        recallingAll=false;
        recallQueue.Clear();
        returningSatellites.Clear();
        satelliteScheduleTicks.Dispose();
        foreach(var flight in satelliteFlights.ToArray()) flight.Dispose();
        satelliteFlights.Clear();
        if(receiver!=null) { receiver.Dispose(); receiver=null; }
        foreach(var draft in drafts.ToArray()) draft.Dispose();
        drafts.Clear();
        foreach(var satellite in satellites.ToArray()) satellite.Dispose();
        satellites.Clear();
    }
    static RectangleF Centered(SizeF size,PointF center) {
        return new RectangleF(center.X-size.Width/2,center.Y-size.Height/2,size.Width,size.Height);
    }
    static Point PositionInside(Point p,Rectangle work,Size size) {
        return new Point(Math.Max(work.Left,Math.Min(work.Right-size.Width,p.X)),
            Math.Max(work.Top,Math.Min(work.Bottom-size.Height,p.Y)));
    }
    Point FindSatelliteAnchor(Rectangle work,Size size,Point preferred,float zoom,SatelliteComposer source=null) {
        int gap=(int)Math.Ceiling(6*zoom);
        var occupied=new List<Rectangle>(SatelliteCount);
        foreach(var satellite in satellites) occupied.Add(satellite.ParkedBounds);
        foreach(var draft in drafts)
            if(draft!=source) occupied.Add(draft.PlacementBounds);
        var rows=new List<int> { preferred.Y,work.Top,work.Bottom-size.Height };
        var columns=new List<int> { preferred.X,work.Left,work.Right-size.Width };
        foreach(var bounds in occupied) {
            if(!work.IntersectsWith(bounds)) continue;
            rows.Add(bounds.Top-size.Height-gap);
            rows.Add(bounds.Bottom+gap);
            columns.Add(bounds.Left-size.Width-gap);
            columns.Add(bounds.Right+gap);
        }
        rows.Sort((a,b)=>Math.Abs(a-preferred.Y).CompareTo(Math.Abs(b-preferred.Y)));
        columns.Sort((a,b)=>Math.Abs(a-preferred.X).CompareTo(Math.Abs(b-preferred.X)));
        var fallback=PositionInside(preferred,work,size);
        long smallestOverlap=long.MaxValue;
        foreach(int left in columns) {
            foreach(int top in rows) {
                var pick=PositionInside(new Point(left,top),work,size);
                var area=new Rectangle(pick,size);
                long overlap=0;
                foreach(var bounds in occupied) {
                    var common=Rectangle.Intersect(area,bounds);
                    overlap+=(long)common.Width*common.Height;
                }
                if(overlap==0) return pick;
                if(overlap<smallestOverlap) { smallestOverlap=overlap; fallback=pick; }
            }
        }
        return fallback;
    }

    sealed class Satellite : Form
    {
        readonly Shelf shelf;
        readonly string message;
        const int ParkedFrameMs=33, WarningFrameMs=15, ExpiryMotionMs=620, CompletionHoldMs=8000;
        const double WarningShakeHz=7.2;
        readonly Timer frames=new Timer { Interval=ParkedFrameMs };
        readonly Stopwatch orbit=new Stopwatch();
        readonly SatellitePressFeedback pressFeedback=new SatellitePressFeedback();
        readonly RecallTaps taps=new RecallTaps();
        readonly ToolTip anchorHelp=new ToolTip();
        readonly Stopwatch taskChange=new Stopwatch();
        readonly Stopwatch expiryMotion=new Stopwatch(),completionHold=new Stopwatch();
        Rectangle expiryWork;
        Point displayedPosition;
        Bitmap warningArt;
        bool cachedWarning, fineWarningTimer;
        float warningDaylight, displayedShift;
        readonly SatelliteSchedule schedule;
        SatelliteScheduleEditor scheduleEditor;
        SatelliteCursor starCursor,warningCursor;
        ScheduleRim scheduleRim;
        string status=SatelliteLook.StatusText,previousStatus;
        float rimFrom,rimTo,rimAmount;
        bool statusHover;
        public SatelliteSchedule Schedule { get { return schedule; } }
        public bool CanRecall { get { return Visible && !landing && !recalling && !IsDisposed && !Disposing; } }
        public bool HasSchedule { get { return !recalling && schedule.Running; } }
        public bool Expired { get { return schedule.Finished && schedule.Outcome==SatelliteOutcome.TimeLimit; } }
        public bool Completed { get { return schedule.Finished && schedule.Outcome==SatelliteOutcome.Completion; } }
        Point down,windowStart;
        bool pressed,targetPressed,moved,anchorHover,recalling;
        bool landing;
        float zoom=1,textHeight;
        RectangleF face;
        Rectangle parkedBounds;
        CapsuleLayer layer;
        SatelliteBackdrop backdrop;
        Font titleFont;
        readonly SatelliteFrame startingMotion;
        readonly SatelliteNucleusShape nucleus;
        public Color Tone { get; private set; }
        public Rectangle ParkedBounds { get { return parkedBounds; } }

        public Satellite(Shelf shelf,string message,SatelliteFrame startingMotion,Color tone,SatelliteSchedule schedule,DateTimeOffset now) {
            this.shelf=shelf; this.message=message; this.startingMotion=startingMotion; this.schedule=schedule;
            nucleus=SatelliteNucleusShape.FromSchedule(schedule);
            Tone=tone;
            status=schedule.Status(now);
            if(schedule.Running) {
                rimFrom=rimTo=1;
                rimAmount=schedule.Remaining(now);
            }
            Text="Orbit 游离卫星"; AccessibleName=message; SetStatusAccessibility();
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
            TopMost=true; StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            frames.Tick+=delegate { AdvanceFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                cp.ExStyle|=0x08000080;
                if(layer!=null && layer.Available) cp.ExStyle|=Layered;
                if(landing) cp.ExStyle|=SatellitePassThrough;
                return cp;
            }
        }
        public RectangleF FaceOnScreen {
            get {
                return new RectangleF(parkedBounds.Left+face.Left*zoom,parkedBounds.Top+face.Top*zoom,
                    face.Width*zoom,face.Height*zoom);
            }
        }
        RectangleF DisplayedFace {
            get {
                var box=FaceOnScreen;
                box.Offset(displayedPosition.X-parkedBounds.X+displayedShift,displayedPosition.Y-parkedBounds.Y);
                return box;
            }
        }
        public SatelliteFrame Motion {
            get {
                double elapsed=orbit.Elapsed.TotalSeconds;
                float fade=1-Smooth(Fraction((float)elapsed/.22f));
                float heartbeat=startingMotion.Heartbeat*fade;
                var shape=nucleus;
                if(orbit.IsRunning && elapsed<.30 && !nucleus.IsDot) {
                    float ms=(float)(elapsed*1000);
                    shape=startingMotion.Nucleus.BlendTo(nucleus,Smooth(Fraction(ms/SatelliteNucleusMorph.DurationMs)));
                }
                return pressFeedback.Apply(new SatelliteFrame(startingMotion.Seconds+elapsed,
                    startingMotion.CoreAngle+elapsed*SatelliteLook.RotationSpeed,
                    startingMotion.Waiting*fade,heartbeat,shape));
            }
        }
        public void Place(Rectangle work,float scale,Point center,SatelliteComposer source) {
            zoom=SatelliteLook.FitZoom(work,scale);
            float width;
            using(var measure=Graphics.FromHwnd(IntPtr.Zero))
            using(var format=new StringFormat { Trimming=StringTrimming.EllipsisCharacter })
            using(var normal=SatelliteLook.MakeTitleFont(SatelliteLook.TitleSize)) {
                float textWidth=Math.Max(measure.MeasureString(message,normal).Width,
                    SatelliteLook.MeasureStatus(measure,status));
                float natural=textWidth+SatelliteLook.TextStart+SatelliteLook.Padding;
                width=Math.Min(SatelliteLook.Width,Math.Max(194,(float)Math.Ceiling(natural)));
                float available=SatelliteLook.TextWidth(width);
                titleFont=SatelliteLook.MakeTitleFont(SatelliteLook.FitTitleSize(measure,message,available,1));
                textHeight=(float)Math.Ceiling(measure.MeasureString(message,titleFont,new SizeF(available,1000),format).Height);
            }
            float height=Math.Max(SatelliteLook.Height,textHeight+SatelliteLook.LineGap+SatelliteLook.StatusLineHeight+14);
            float pad=SatelliteLook.ShadowPad;
            face=new RectangleF(pad,pad,width,height);
            var track=face; track.Inflate(-2.55f,-2.55f);
            scheduleRim=new ScheduleRim(track,SatelliteLook.Corner(face)-2.55f);
            ClientSize=new Size((int)Math.Ceiling((width+2*pad)*zoom),(int)Math.Ceiling((height+2*pad)*zoom));
            var preferred=new Point(center.X-Width/2,center.Y-Height/2-(int)(52*zoom));
            Location=shelf.FindSatelliteAnchor(work,ClientSize,preferred,zoom,source);
            parkedBounds=new Rectangle(Location,ClientSize);
            displayedPosition=Location;
            layer=new CapsuleLayer(ClientSize);
            if(layer.Available) {
                SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
                backdrop=new SatelliteBackdrop(ClientSize,face,zoom,Tone);
            } else UseRegion();
        }
        void UseRegion() {
            using(var path=Rounded(new RectangleF(face.X*zoom,face.Y*zoom,face.Width*zoom,face.Height*zoom),
                SatelliteLook.Corner(face)*zoom)) Region=new Region(path);
        }
        void MoveAnchor(Point p) {
            var size=parkedBounds.Size;
            var work=Screen.FromPoint(new Point(p.X+size.Width/2,p.Y+size.Height/2)).WorkingArea;
            var location=PositionInside(p,work,size);
            if(parkedBounds.Location==location) return;
            parkedBounds.Location=location;
            expiryWork=work;
            if(!layer.Available) Location=location;
            else if(!layer.Present(Handle,location)) FallbackSurface();
            displayedPosition=location;
            if(scheduleEditor!=null) scheduleEditor.Follow(FaceOnScreen);
        }
        public Form PrepareLanding() {
            if(!layer.Available) return null;
            landing=true;
            if(SystemInformation.IsMenuAnimationEnabled) orbit.Start();
            Text="Orbit 卫星动效";
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|SatellitePassThrough);
            return this;
        }
        public void Land() {
            if(IsDisposed) return;
            // The last animation frame and the parked frame use the same layered HWND.
            if(layer.Available && !Present(parkedBounds.Location)) FallbackSurface();
            landing=false;
            Text="Orbit 游离卫星";
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~SatellitePassThrough);
            if(!Visible) Show();
            if(layer.Available && SystemInformation.IsMenuAnimationEnabled) { orbit.Start(); frames.Start(); }
        }
        public bool PresentLanding(float orbitOpen) { return Present(parkedBounds.Location,orbitOpen); }
        PointF Logical(Point p) { return new PointF((p.X-displayedShift)/zoom,p.Y/zoom); }
        bool OverFace(Point p) { return SatelliteLook.Contains(face,Logical(p)); }
        bool OverCore(Point p,float radius) { return SatelliteLook.IsOnCore(face,Logical(p),radius); }
        bool OverAnchor(Point p) { return OverCore(p,SatelliteLook.CoreRadius*SatelliteLook.OrbitReach+3); }
        bool OverTarget(Point p) { return OverCore(p,SatelliteLook.TargetRadius+2); }
        bool OverStatus(Point p) {
            if(schedule.Mode==SatelliteTaskMode.Reminder) return false;
            var start=SatelliteLook.StatusPosition(face,textHeight);
            return new RectangleF(start.X,start.Y,face.Right-start.X,SatelliteLook.StatusLineHeight).Contains(Logical(p));
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x007b) return;
            if(layer!=null && layer.Available) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x0084 && !pressed) {
                    long packed=m.LParam.ToInt64();
                    var p=new Point((short)(packed&0xffff),(short)((packed>>16)&0xffff));
                    if(landing || !OverFace(PointToClient(p))) { m.Result=new IntPtr(-1); return; }
                }
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(recalling || landing || e.Button!=MouseButtons.Left) return;
            if(!OverAnchor(e.Location)) { taps.Clear(); return; }
            anchorHelp.Hide(this);
            down=Cursor.Position; windowStart=displayedPosition; pressed=true; moved=false;
            targetPressed=OverTarget(e.Location); Capture=true;
            pressFeedback.Trigger(SystemInformation.IsMenuAnimationEnabled);
            if(!frames.Enabled) frames.Start();
            RefreshSurface();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(pressed) {
                var delta=(Size)Cursor.Position-(Size)down;
                if(!moved && Math.Abs(delta.Width)+Math.Abs(delta.Height)<SystemInformation.DragSize.Width) return;
                moved=true; taps.Clear();
                MoveAnchor(windowStart+delta);
                return;
            }
            SetHover(OverAnchor(e.Location),OverStatus(e.Location));
        }
        void SetHover(bool anchor,bool task) {
            if(recalling || landing || (anchor==anchorHover && task==statusHover)) return;
            anchorHover=anchor; statusHover=task;
            Cursor=anchor?AnchorCursor():task?Cursors.Hand:Cursors.Default;
            anchorHelp.SetToolTip(this,anchor?"拖动 · 三连击回收":task?"点击调整时间":null);
        }
        Cursor AnchorCursor() {
            if(Expired) {
                if(warningCursor==null) warningCursor=new SatelliteCursor(SatelliteLook.WarningTone,zoom);
                return warningCursor.Pointer;
            }
            if(starCursor==null) starCursor=new SatelliteCursor(Tone,zoom);
            return starCursor.Pointer;
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHover(false,false); }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture) pressed=false;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(recalling || landing || e.Button!=MouseButtons.Left) return;
            if(!pressed) {
                if(OverStatus(e.Location)) OpenScheduleEditor();
                return;
            }
            if(moved) MoveAnchor(windowStart+((Size)Cursor.Position-(Size)down));
            pressed=false; Capture=false;
            if(moved || !OverAnchor(e.Location)) { taps.Clear(); return; }
            if(!targetPressed || !OverTarget(e.Location)) taps.Clear();
            else if(taps.Register()) Recall();
        }
        float TaskEase {
            get { return taskChange.IsRunning?Smooth(Fraction(taskChange.ElapsedMilliseconds/190f)):1; }
        }
        void SetStatusAccessibility() {
            AccessibleDescription=status;
        }
        void OpenScheduleEditor() {
            anchorHelp.Hide(this);
            if(scheduleEditor==null)
                scheduleEditor=new SatelliteScheduleEditor(shelf,zoom,StartTimer,StartDeadline,
                    delegate { DismissScheduleEditor(true); },null);
            scheduleEditor.Open(this,schedule,FaceOnScreen);
        }
        void DismissScheduleEditor(bool animate) {
            if(scheduleEditor!=null) scheduleEditor.Dismiss(animate);
        }
        void StartTimer(int minutes) {
            if(schedule.ChooseTimer(minutes)) StartSchedule(DateTimeOffset.Now);
        }
        string StartDeadline(string time) {
            var now=DateTimeOffset.Now;
            string error=schedule.ChooseDeadline(time,now,TimeZoneInfo.Local);
            if(error==null) StartSchedule(now);
            return error;
        }
        void StartSchedule(DateTimeOffset now) {
            schedule.Begin(now);
            StopResultMotion();
            UpdateTaskDisplay(now,true);
            DismissScheduleEditor(true);
            shelf.UpdateSatelliteScheduleTimer();
        }
        float ExpiryPhase {
            get { return expiryMotion.IsRunning?Fraction(expiryMotion.ElapsedMilliseconds/(float)ExpiryMotionMs):1; }
        }
        void UpdateFrameRate() {
            int interval=expiryMotion.IsRunning?WarningFrameMs:
                Completed && !SystemInformation.IsMenuAnimationEnabled?125:ParkedFrameMs;
            if(frames.Interval!=interval) frames.Interval=interval;
        }
        void AdvanceFrame() {
            if(Completed) {
                bool adjusting=pressed || (scheduleEditor!=null && scheduleEditor.Visible);
                if(adjusting) completionHold.Stop();
                else {
                    completionHold.Start();
                    if(completionHold.ElapsedMilliseconds>=CompletionHoldMs) {
                        Recall();
                        if(recalling) return;
                    }
                }
            }
            RefreshSurface();
            if(!Completed && !expiryMotion.IsRunning &&
                (Expired || !layer.Available || !orbit.IsRunning) && TaskEase>=1 && !pressFeedback.Active) frames.Stop();
        }
        void StartResultMotion() {
            StopResultMotion();
            bool animate=SystemInformation.IsMenuAnimationEnabled;
            if(Completed) completionHold.Start();
            else if(Expired && animate) {
                expiryWork=Screen.FromRectangle(parkedBounds).WorkingArea;
                fineWarningTimer=timeBeginPeriod(1)==0;
                expiryMotion.Restart();
            } else return;
            UpdateFrameRate();
            if(!frames.Enabled) frames.Start();
        }
        void StopResultMotion() {
            expiryMotion.Reset(); completionHold.Reset();
            ReleaseWarningResources();
            UpdateFrameRate();
        }
        void ReleaseWarningResources() {
            if(fineWarningTimer) { timeEndPeriod(1); fineWarningTimer=false; }
            if(warningArt!=null) { warningArt.Dispose(); warningArt=null; }
            cachedWarning=false;
        }
        float WarningShift() {
            float tail=1-ExpiryPhase;
            double phase=expiryMotion.Elapsed.TotalSeconds*WarningShakeHz*2*Math.PI;
            return (float)Math.Sin(phase)*(1.7f+.9f*tail*tail)*zoom;
        }
        Point DisplayPosition() {
            if(pressed) return displayedPosition;
            if(layer.Available || !Expired || !expiryMotion.IsRunning) return parkedBounds.Location;
            int offset=(int)Math.Round(WarningShift());
            return PositionInside(new Point(parkedBounds.X+offset,parkedBounds.Y),expiryWork,parkedBounds.Size);
        }
        public void CheckSchedule(DateTimeOffset now) {
            if(!HasSchedule) return;
            bool completed=schedule.Complete(now);
            if(completed) StartResultMotion();
            UpdateTaskDisplay(now,completed);
            if(completed) shelf.Notify(message+" · "+status);
        }
        void UpdateTaskDisplay(DateTimeOffset now,bool transitionRequested) {
            string next=schedule.Status(now);
            float target=schedule.Running?1:0;
            float amount=target>0?schedule.Remaining(now):rimAmount;
            bool changed=next!=status;
            if(!changed && target==rimTo && amount==rimAmount) return;
            bool transition=transitionRequested && (changed || target!=rimTo);
            if(transition && SystemInformation.IsMenuAnimationEnabled) {
                previousStatus=changed?status:null;
                rimFrom=Mix(rimFrom,rimTo,TaskEase);
                taskChange.Restart();
                if(!frames.Enabled) frames.Start();
            } else if(transition) {
                previousStatus=null; taskChange.Reset(); rimFrom=target;
            }
            status=next; rimTo=target; rimAmount=amount;
            if(changed) {
                SetStatusAccessibility();
                if(anchorHover) Cursor=AnchorCursor();
            }
            // The active frame timer already paints regular countdown updates.
            if(transitionRequested || !frames.Enabled) RefreshSurface();
        }
        void Recall() {
            if(CanRecall) shelf.RequestSatelliteRecall(schedule,BeginRecall);
        }
        public void BeginRecall() {
            var from=DisplayedFace;
            recalling=true;
            if(Capture) Capture=false;
            StopResultMotion();
            shelf.UpdateSatelliteScheduleTimer();
            frames.Stop(); anchorHelp.Hide(this);
            if(scheduleEditor!=null) scheduleEditor.RetractForRecall(from,delegate { BeginRecallFlight(from); });
            else BeginRecallFlight(from);
        }
        void BeginRecallFlight(RectangleF from) {
            if(IsDisposed || Disposing || shelf.shuttingDown) return;
            shelf.FlySatellite(SatelliteMotion.Recall,zoom,from,from,shelf.SatelliteOrigin(),Tone,this,
                delegate { if(!IsDisposed && !Disposing) Close(); });
            if(!IsDisposed) Hide();
        }
        public void PaintContents(Graphics g,RectangleF bounds,float opacity) {
            SatelliteLook.PaintTitle(g,bounds,message,titleFont,textHeight,opacity,shelf.daylight);
            if(SatelliteLook.TextWidth(bounds.Width)<=8) return;
            var point=SatelliteLook.StatusPosition(bounds,textHeight);
            float available=bounds.Right-SatelliteLook.Padding-point.X;
            float t=recalling?1:TaskEase;
            float incoming=1;
            if(previousStatus!=null && t<1) {
                float outgoing=Fraction(t/.58f);
                SatelliteLook.PaintStatus(g,new PointF(point.X,point.Y-3*outgoing),previousStatus,Tone,
                    opacity*(1-outgoing),shelf.daylight,false,false,available);
                incoming=Fraction((t-.35f)/.65f);
                point.Y+=3*(1-incoming);
            }
            SatelliteLook.PaintStatus(g,point,status,Tone,opacity*incoming,shelf.daylight,Expired,false,available);
        }
        public void RefreshAppearance() {
            if(scheduleEditor!=null && scheduleEditor.Visible) scheduleEditor.ApplyTheme();
            RefreshSurface();
        }
        public void RefreshSurface() {
            if(!Visible || IsDisposed || recalling || landing) return;
            var position=DisplayPosition();
            if(!layer.Available) {
                if(Location!=position) Location=position;
                displayedPosition=position;
                Invalidate();
            } else if(!Present(position)) FallbackSurface();
        }
        bool Present(Point position,float orbitOpen=1) {
            if(Expired && expiryMotion.IsRunning) return PresentWarning(position);
            var g=layer.Graphics;
            backdrop.Paint(g,shelf.daylight);
            PaintReminderContents(g,orbitOpen);
            if(!layer.Present(Handle,position)) return false;
            displayedPosition=position;
            displayedShift=0;
            return true;
        }
        bool PresentWarning(Point position) {
            if(warningArt==null) warningArt=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            bool repaint=!cachedWarning || warningDaylight!=shelf.daylight ||
                ExpiryPhase<1 || TaskEase<1 || pressFeedback.Active;
            if(repaint) {
                using(var art=Graphics.FromImage(warningArt)) {
                    backdrop.Paint(art,shelf.daylight);
                    PaintReminderContents(art);
                }
                cachedWarning=ExpiryPhase>=1 && TaskEase>=1 && !pressFeedback.Active;
                warningDaylight=shelf.daylight;
            }
            // Keep the window and editor anchored. Translate the cached warning at fractional pixels.
            float shift=pressed?displayedShift:WarningShift();
            if(!repaint && shift==displayedShift && position==displayedPosition) return true;
            var surface=layer.Graphics;
            surface.ResetTransform();
            surface.CompositingMode=CompositingMode.SourceCopy;
            surface.Clear(Color.Transparent);
            surface.PixelOffsetMode=PixelOffsetMode.Half;
            surface.InterpolationMode=InterpolationMode.Bilinear;
            surface.DrawImage(warningArt,new RectangleF(shift,0,warningArt.Width,warningArt.Height));
            surface.CompositingMode=CompositingMode.SourceOver;
            bool presented=position==displayedPosition?layer.Present(Handle,ClientRectangle):layer.Present(Handle,position);
            if(!presented) return false;
            displayedPosition=position;
            displayedShift=shift;
            return true;
        }
        void FallbackSurface() {
            frames.Stop(); layer.Dispose();
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~Layered);
            Bounds=parkedBounds;
            displayedPosition=parkedBounds.Location;
            displayedShift=0;
            UseRegion(); Invalidate();
            if(Completed || expiryMotion.IsRunning || TaskEase<1 || pressFeedback.Active) frames.Start();
        }
        void PaintReminderContents(Graphics g,float orbitOpen=1) {
            var motion=Motion;
            var core=SatelliteLook.CoreCenter(face);
            if(Expired) {
                float flash=Math.Max(1-Smooth(ExpiryPhase),motion.Heartbeat*.6f);
                SatelliteLook.PaintWarningShell(g,face,shelf.daylight,1,flash);
                SatelliteLook.PaintWarningMark(g,core,1,shelf.daylight,1,flash);
            } else if(Completed) {
                SatelliteLook.PaintResultStar(g,core,1,Tone,shelf.daylight,1,.51f,motion.Seconds);
            } else {
                SatelliteLook.PaintRimReflection(g,face,Tone,shelf.daylight,motion);
                float reveal=Mix(rimFrom,rimTo,TaskEase);
                float remaining=schedule.Running?schedule.Remaining(DateTimeOffset.UtcNow):rimAmount;
                scheduleRim.Paint(g,Tone,shelf.daylight,remaining*reveal,reveal);
                SatelliteLook.PaintCore(g,core,1,Tone,motion,shelf.daylight,orbitOpen);
            }
            PaintContents(g,face,1);
        }
        protected override void OnPaint(PaintEventArgs e) {
            SatelliteLook.Setup(e.Graphics,zoom);
            SatelliteLook.PaintShell(e.Graphics,face,1,shelf.daylight,Tone,true);
            PaintReminderContents(e.Graphics);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                ReleaseWarningResources();
                frames.Dispose(); anchorHelp.Dispose();
                if(scheduleEditor!=null) scheduleEditor.Dispose();
                Cursor=Cursors.Default;
                if(starCursor!=null) starCursor.Dispose();
                if(warningCursor!=null) warningCursor.Dispose();
                if(scheduleRim!=null) scheduleRim.Dispose();
                if(layer!=null) layer.Dispose();
                if(backdrop!=null) backdrop.Dispose();
                if(titleFont!=null) titleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
