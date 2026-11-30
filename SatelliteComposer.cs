using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    sealed class SatelliteComposer : Form
    {
        const int FocusedFrameMs=15, IdleFrameMs=33;
        const string WindowTitle="创建游离卫星";
        readonly Shelf shelf;
        readonly ReminderInput input;
        readonly ConfirmButton confirm;
        Font inputFont;
        readonly ToolTip hints=new ToolTip();
        readonly SatellitePressFeedback pressFeedback=new SatellitePressFeedback();
        readonly SatelliteSchedule schedule=new SatelliteSchedule();
        readonly Stopwatch scheduleChange=new Stopwatch();
        readonly SatelliteNucleusMorph nucleusMorph=new SatelliteNucleusMorph();
        SatelliteScheduleEditor scheduleEditor;
        string scheduleMark,previousScheduleMark;
        SatelliteCursor starCursor;
        readonly Stopwatch orbit=new Stopwatch();
        readonly SatelliteDraftMotion draftMotion=new SatelliteDraftMotion();
        readonly Timer frames=new Timer { Interval=IdleFrameMs };
        readonly int shadowPad;
        readonly RectangleF face;
        readonly Rectangle inputMask;
        ComposerUnderlay underlay;
        readonly RecallTaps taps=new RecallTaps();
        bool submitting,showInactive;
        bool launching,submitOnArrival;
        bool dragging,dragMoved,targetPressed,paintedFeedback;
        Point dragOrigin,windowOrigin;
        float inputSize=SatelliteLook.TitleSize;
        float controlDaylight=-1;
        public float Zoom { get; private set; }
        public Color Tone { get; private set; }
        public SatelliteSchedule Schedule { get { return schedule; } }
        public bool CanRecall { get { return Visible && !launching && !submitting && !IsDisposed && !Disposing; } }
        public string ReminderText { get { return input.Text.Trim(); } }
        Cursor StarPointer {
            get {
                if(starCursor==null) starCursor=new SatelliteCursor(Tone,Zoom);
                return starCursor.Pointer;
            }
        }
        public float ReminderSize { get { return inputSize; } }
        public Rectangle PlacementBounds {
            get { var bounds=Bounds; bounds.Inflate(shadowPad,shadowPad); return bounds; }
        }
        public RectangleF FaceOnScreen {
            get { return new RectangleF(Left+face.X*Zoom,Top+face.Y*Zoom,face.Width*Zoom,face.Height*Zoom); }
        }

        public SatelliteComposer(Shelf shelf,Rectangle work,float scale,Color tone) {
            this.shelf=shelf;
            Zoom=SatelliteLook.FitZoom(work,scale);
            shadowPad=(int)Math.Ceiling(SatelliteLook.ShadowPad*Zoom);
            Tone=tone;
            Text=WindowTitle; AccessibleName=Text; AccessibleDescription=SatelliteLook.DraftStatusText;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            ClientSize=new Size(Px(SatelliteLook.Width),Px(SatelliteLook.Height));
            var size=PlacementBounds.Size;
            var preferred=new Point(work.Left+(work.Width-size.Width)/2,work.Top+(work.Height-size.Height)/2);
            var placed=shelf.FindSatelliteAnchor(work,size,preferred,Zoom);
            Location=new Point(placed.X+shadowPad,placed.Y+shadowPad);
            face=new RectangleF(.5f/Zoom,.5f/Zoom,(Width-1)/Zoom,(Height-1)/Zoom);
            inputFont=SatelliteLook.MakeTitleFont(SatelliteLook.TitleSize*Zoom);
            input=new ReminderInput(shelf) { BorderStyle=BorderStyle.None,MaxLength=60,Font=inputFont,
                AccessibleName="提醒内容",TabIndex=0 };
            float titleTop=SatelliteLook.TopOfText(face,SatelliteLook.TitleLineHeight);
            input.Bounds=new Rectangle(Px(SatelliteLook.TextStart+2),
                Px(titleTop+SatelliteLook.TitleLineHeight/2)-input.PreferredHeight/2,
                Px(SatelliteLook.ConfirmBox(face).Left-SatelliteLook.TextStart-9),input.PreferredHeight);
            inputMask=input.Bounds;
            input.GotFocus+=delegate { UpdateFrameRate(); RefreshAppearance(); };
            input.LostFocus+=delegate { UpdateFrameRate(); RefreshAppearance(); };
            confirm=new ConfirmButton(this) { Text="确认",AccessibleName="确认提醒",TabIndex=1,Enabled=false };
            var center=Center(SatelliteLook.ConfirmBox(face));
            confirm.Bounds=new Rectangle(Px(center.X-14),Px(center.Y-14),Px(28),Px(28));
            confirm.GotFocus+=delegate { RefreshAppearance(); };
            confirm.LostFocus+=delegate { RefreshAppearance(); };
            hints.SetToolTip(confirm,"确认 · Enter");
            confirm.Click+=delegate { ConfirmReminder(); };
            input.TextChanged+=delegate {
                taps.Clear();
                confirm.Enabled=!string.IsNullOrWhiteSpace(input.Text);
                draftMotion.SetWaiting(!confirm.Enabled,orbit.Elapsed.TotalSeconds);
                confirm.Invalidate();
                FitInput();
                RefreshAppearance();
            };
            input.MouseDown+=delegate { taps.Clear(); };
            Controls.AddRange(new Control[]{input,confirm});
            AcceptButton=confirm;
            UpdateControlColors();
            frames.Tick+=delegate {
                nucleusMorph.Advance();
                UpdateFrameRate();
                MoveStar();
                UpdateControlColors();
                bool feedback=HasTransientFeedback;
                if(underlay==null) Invalidate();
                else if(orbit.IsRunning || dragging || input.NeedsFrame || feedback || paintedFeedback) {
                    if(!underlay.Present()) UseFallback();
                }
                paintedFeedback=feedback;
                if(underlay==null && !orbit.IsRunning && !dragging && !feedback) frames.Stop();
            };
        }
        void ConfirmReminder() {
            string message=input.Text.Trim();
            if(submitting || message.Length==0) return;
            if(launching) { submitOnArrival=true; return; }
            var now=DateTimeOffset.Now;
            if(schedule.DeadlinePassed(now)) {
                OpenScheduleEditor();
                scheduleEditor.ShowError("截止已过，请重新选择");
                return;
            }
            submitting=true;
            DismissScheduleEditor(false);
            shelf.PublishSatellite(this,message,schedule,now);
        }
        int Px(float value) { return (int)Math.Round(value*Zoom); }
        void FitInput() {
            float size;
            using(var measure=input.CreateGraphics())
                size=SatelliteLook.FitTitleSize(measure,input.Text,input.ClientSize.Width-3,Zoom);
            if(size==inputSize) return;
            var previous=inputFont;
            int start=input.SelectionStart,length=input.SelectionLength;
            inputSize=size;
            inputFont=SatelliteLook.MakeTitleFont(size*Zoom);
            input.Font=inputFont;
            float titleCenter=SatelliteLook.TopOfText(face,SatelliteLook.TitleLineHeight)+SatelliteLook.TitleLineHeight/2;
            input.Top=Px(titleCenter)-input.PreferredHeight/2;
            input.Select(start,length);
            previous.Dispose();
        }
        public SatelliteFrame Motion {
            get {
                return pressFeedback.Apply(draftMotion.Read(orbit.Elapsed.TotalSeconds,orbit.IsRunning))
                    .WithNucleus(nucleusMorph.Current,schedule.Mode==SatelliteTaskMode.Reminder);
            }
        }
        void UpdateControlColors() {
            float daylight=shelf.daylight;
            if(controlDaylight==daylight) return;
            controlDaylight=daylight;
            BackColor=SatelliteLook.EditorBackground(daylight);
            if(!input.IsInline) input.SetInline(false);
            if(scheduleEditor!=null && scheduleEditor.Visible) scheduleEditor.ApplyTheme();
            confirm.Invalidate();
        }
        public void RefreshAppearance() {
            if(!Visible || IsDisposed || submitting || launching) return;
            UpdateControlColors();
            if(underlay==null) Invalidate();
            else if(!underlay.Present()) UseFallback();
        }
        public Form PrepareLaunch() {
            underlay=new ComposerUnderlay(this,face);
            return underlay.Available?underlay:null;
        }
        public void FocusDuringLaunch() {
            if(IsDisposed || Visible) return;
            launching=true;
            Text="Orbit 卫星动效";
            Opacity=0;
            ActiveControl=input;
            Show();
            FocusInput();
        }
        public bool PresentArrival(float orbitOpen) { return underlay.Present(orbitOpen); }
        protected override bool ShowWithoutActivation { get { return showInactive; } }
        public void Open(bool focus) {
            if(IsDisposed) return;
            launching=false;
            UpdateControlColors();
            if(underlay!=null && underlay.Open()) {
                // Keep the native controls in the input path. The underlay paints the visible editor.
                Opacity=1d/255;
                input.SetInline(true);
                var mask=new Region(inputMask);
                var check=confirm.Bounds;
                check.Inflate(-Px(2),-Px(2));
                using(var shape=new GraphicsPath()) {
                    shape.AddEllipse(check);
                    mask.Union(shape);
                }
                Region=mask;
            } else UseFallback();
            if(SystemInformation.IsMenuAnimationEnabled) orbit.Start();
            if(underlay!=null || orbit.IsRunning) frames.Start();
            Text=WindowTitle;
            if(!Visible) {
                showInactive=!focus;
                ActiveControl=input;
                Show();
            }
            if(focus) FocusInput();
            if(submitOnArrival) { submitOnArrival=false; ConfirmReminder(); }
        }
        void UseFallback() {
            if(underlay!=null) { underlay.Dispose(); underlay=null; }
            input.SetInline(false);
            Opacity=1;
            if(!orbit.IsRunning && !dragging && !HasTransientFeedback) frames.Stop();
            var old=Region;
            using(var path=Rounded(new RectangleF(0,0,Width,Height),SatelliteLook.Radius*Zoom))
                Region=new Region(path);
            if(old!=null) old.Dispose();
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keys) {
            if(keys!=Keys.Escape) return base.ProcessCmdKey(ref msg,keys);
            Close(); return true;
        }
        bool IsDragPoint(RectangleF bounds,Point p) {
            return SatelliteLook.IsOnCore(bounds,new PointF(p.X/Zoom,p.Y/Zoom),
                SatelliteLook.CoreRadius*SatelliteLook.OrbitReach+3);
        }
        bool IsTarget(RectangleF bounds,Point p) {
            return SatelliteLook.IsOnCore(bounds,new PointF(p.X/Zoom,p.Y/Zoom),SatelliteLook.TargetRadius+2);
        }
        bool OverFace(RectangleF bounds,Point p) {
            return SatelliteLook.Contains(bounds,new PointF(p.X/Zoom,p.Y/Zoom));
        }
        bool OverScheduleStatus(RectangleF bounds,Point p) {
            if(schedule.Mode==SatelliteTaskMode.Reminder) return false;
            var status=SatelliteLook.StatusPosition(bounds,SatelliteLook.TitleLineHeight);
            var area=RectangleF.FromLTRB(status.X,status.Y,SatelliteLook.ConfirmBox(bounds).Left,
                status.Y+SatelliteLook.StatusLineHeight);
            return area.Contains(p.X/Zoom,p.Y/Zoom);
        }
        Cursor PointerAt(RectangleF bounds,Point p) {
            return IsDragPoint(bounds,p)?StarPointer:OverScheduleStatus(bounds,p)?Cursors.Hand:Cursors.Default;
        }
        void UpdateFrameRate() {
            int interval=dragging || input.Focused || nucleusMorph.Active?FocusedFrameMs:IdleFrameMs;
            if(frames.Interval!=interval) frames.Interval=interval;
        }
        string ScheduleDetail { get { return scheduleMark==null?null:"· "+scheduleMark; } }
        bool HasTransientFeedback {
            get { return pressFeedback.Active || ScheduleEase<1 || nucleusMorph.Active; }
        }
        float ScheduleEase {
            get { return scheduleChange.IsRunning?Smooth(Fraction(scheduleChange.ElapsedMilliseconds/160f)):1; }
        }
        void CycleTask() {
            if(submitting || dragging) return;
            taps.Clear();
            schedule.Next();
            UpdateScheduleMark();
            FlashStar();
            if(schedule.Mode==SatelliteTaskMode.Reminder) DismissScheduleEditor(true);
            else OpenScheduleEditor();
        }
        void ToggleOutcome() {
            if(submitting || dragging) return;
            schedule.ToggleOutcome();
            nucleusMorph.ChangeTo(SatelliteNucleusShape.FromSchedule(schedule));
            if(scheduleEditor!=null) scheduleEditor.SetOutcome(schedule);
            paintedFeedback=true;
            UpdateFrameRate();
            if(!frames.Enabled) frames.Start();
            RefreshAppearance();
        }
        void HandleRightClick(RectangleF bounds,Point location) {
            if(IsDragPoint(bounds,location)) CycleTask();
            else if(OverFace(bounds,location)) ToggleOutcome();
        }
        void OpenScheduleEditor() {
            if(submitting) return;
            if(scheduleEditor==null)
                scheduleEditor=new SatelliteScheduleEditor(shelf,Zoom,SelectTimer,SelectDeadline,
                    delegate { DismissScheduleEditor(true); },ToggleOutcome);
            scheduleEditor.Open(this,schedule,FaceOnScreen);
        }
        void DismissScheduleEditor(bool animate) {
            if(scheduleEditor==null || !scheduleEditor.Visible) return;
            scheduleEditor.Dismiss(animate);
            if(animate) FocusInput();
        }
        void SelectTimer(int minutes) {
            if(!schedule.ChooseTimer(minutes)) return;
            UpdateScheduleMark();
            DismissScheduleEditor(true);
        }
        string SelectDeadline(string time) {
            string error=schedule.ChooseDeadline(time,DateTimeOffset.Now,TimeZoneInfo.Local);
            if(error==null) {
                UpdateScheduleMark();
                DismissScheduleEditor(true);
            }
            return error;
        }
        void UpdateScheduleMark() {
            nucleusMorph.ChangeTo(SatelliteNucleusShape.FromSchedule(schedule));
            string next=schedule.DraftLabel;
            if(next==scheduleMark) return;
            previousScheduleMark=scheduleMark;
            scheduleMark=next;
            if(SystemInformation.IsMenuAnimationEnabled) scheduleChange.Restart();
            else scheduleChange.Reset();
            AccessibleDescription=SatelliteLook.DraftStatusText+(next==null?"":" · "+next);
            paintedFeedback=true;
            UpdateFrameRate();
            if(!frames.Enabled) frames.Start();
            RefreshAppearance();
        }
        void FlashStar() {
            pressFeedback.Trigger(SystemInformation.IsMenuAnimationEnabled);
            paintedFeedback=true;
            if(!frames.Enabled) frames.Start();
            RefreshAppearance();
        }
        void StartDrag(bool onTarget) {
            FlashStar();
            dragMoved=false; targetPressed=onTarget;
            if(!onTarget) taps.Clear();
            dragging=true; dragOrigin=Cursor.Position; windowOrigin=Location;
            UpdateFrameRate();
            frames.Start();
        }
        void EndDrag(bool onAnchor,bool onTarget) {
            if(!dragging) return;
            MoveStar();
            bool click=!dragMoved && onAnchor;
            bool recall=click && targetPressed && onTarget && taps.Register();
            if(!click || !targetPressed || !onTarget) taps.Clear();
            StopDrag();
            if(recall && CanRecall) shelf.RequestSatelliteRecall(schedule,BeginRecall);
        }
        public void BeginRecall() {
            submitting=true;
            if(Capture) Capture=false;
            if(underlay!=null && underlay.Capture) underlay.Capture=false;
            StopDrag();
            frames.Stop();
            var from=FaceOnScreen;
            if(scheduleEditor!=null) scheduleEditor.RetractForRecall(from,delegate { BeginRecallFlight(from); });
            else BeginRecallFlight(from);
        }
        void BeginRecallFlight(RectangleF from) {
            if(IsDisposed || Disposing || shelf.shuttingDown) return;
            shelf.FlySatellite(SatelliteMotion.Recall,Zoom,from,from,shelf.SatelliteOrigin(),Tone,null,
                delegate { if(!IsDisposed && !Disposing) Close(); },null,this);
            if(IsDisposed) return;
            if(underlay!=null) underlay.Hide();
            Hide();
        }
        void StopDrag() {
            if(!dragging) return;
            dragging=false;
            if(!orbit.IsRunning && underlay==null && !HasTransientFeedback) frames.Stop();
            if(scheduleEditor==null || !scheduleEditor.Visible) FocusInput();
        }
        void FocusInput() {
            if(Visible && !submitting) { Activate(); input.Focus(); }
        }
        void MoveStar() {
            if(!dragging || submitting) return;
            var delta=(Size)Cursor.Position-(Size)dragOrigin;
            if(!dragMoved) {
                if(Math.Abs(delta.Width)+Math.Abs(delta.Height)<SystemInformation.DragSize.Width) return;
                dragMoved=true; taps.Clear();
            }
            var p=windowOrigin+delta;
            var work=Screen.FromPoint(new Point(p.X+Width/2,p.Y+Height/2)).WorkingArea;
            var target=PositionInside(p,work,Size);
            if(target==Location) return;
            Location=target;
            if(underlay!=null) underlay.ShowAt(target);
            if(scheduleEditor!=null) scheduleEditor.Follow(FaceOnScreen);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(!submitting && underlay==null && e.Button==MouseButtons.Left && IsDragPoint(face,e.Location)) {
                StartDrag(IsTarget(face,e.Location)); Capture=true;
            } else if(e.Button==MouseButtons.Left) {
                taps.Clear();
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(underlay==null) {
                Cursor=PointerAt(face,e.Location);
                MoveStar();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(underlay!=null) return;
            if(e.Button==MouseButtons.Right) HandleRightClick(face,e.Location);
            if(e.Button==MouseButtons.Left) {
                if(!dragging && OverScheduleStatus(face,e.Location)) OpenScheduleEditor();
                else EndDrag(IsDragPoint(face,e.Location),IsTarget(face,e.Location));
                if(!IsDisposed) Capture=false;
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture && underlay==null) StopDrag();
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(underlay!=null) return;
            var g=e.Graphics;
            SatelliteLook.Setup(g,Zoom);
            SatelliteLook.PaintShell(g,face,1,shelf.daylight,Tone,true);
            var motion=Motion;
            SatelliteLook.PaintRimReflection(g,face,Tone,shelf.daylight,motion);
            SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,Tone,motion,shelf.daylight);
            PaintEditor(g,face,1);
        }
        public void PaintEditor(Graphics g,RectangleF face,float opacity) {
            if(opacity<=0) return;
            float daylight=shelf.daylight;
            if(underlay!=null) {
                var textOrigin=new PointF(input.Left/Zoom+face.Left-this.face.Left,input.Top/Zoom+face.Top-this.face.Top);
                input.PaintInline(g,textOrigin,Zoom,opacity);
            }
            var status=SatelliteLook.StatusPosition(face,SatelliteLook.TitleLineHeight);
            SatelliteLook.PaintStatus(g,status,SatelliteLook.DraftStatusText,Tone,opacity,daylight);
            var detail=new PointF(status.X+76,status.Y);
            float available=SatelliteLook.ConfirmBox(face).Left-detail.X;
            float ease=ScheduleEase;
            if(previousScheduleMark!=null && ease<.55f)
                SatelliteLook.PaintStatus(g,detail,"· "+previousScheduleMark,Tone,
                    opacity*(1-ease/.55f),daylight,false,true,available);
            if(scheduleMark!=null)
                SatelliteLook.PaintStatus(g,detail,ScheduleDetail,Tone,
                    opacity*Fraction((ease-.35f)/.65f),daylight,false,true,available);
            var checkCenter=new PointF((confirm.Left+confirm.Width*.5f)/Zoom,(confirm.Top+confirm.Height*.5f)/Zoom);
            checkCenter.X+=face.Left-this.face.Left;
            checkCenter.Y+=face.Top-this.face.Top;
            confirm.PaintCheck(g,checkCenter,opacity);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) {
                nucleusMorph.Dispose(); frames.Dispose(); hints.Dispose();
                if(scheduleEditor!=null && !scheduleEditor.IsDisposed) scheduleEditor.Dispose();
                if(underlay!=null) underlay.Dispose();
                if(starCursor!=null) starCursor.Dispose();
                if(inputFont!=null) inputFont.Dispose();
            }
        }
        sealed class ReminderInput : TextBox
        {
            const string Cue="输入提醒";
            const int PrintClient=0x0318,PaintMessage=0x000f,ImeStart=0x010d,ImeEnd=0x010e,ImeComposition=0x010f;
            static readonly Color MaskBackground=Color.Magenta;
            [DllImport("user32.dll",CharSet=CharSet.Unicode)]
            static extern IntPtr SendMessage(IntPtr window,int message,IntPtr param,IntPtr flags);
            [DllImport("user32.dll")] static extern uint GetCaretBlinkTime();
            [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
            [StructLayout(LayoutKind.Sequential)]
            struct GuiThreadInfo {
                public int Size,Flags;
                public IntPtr Active,Focus,Capture,MenuOwner,MoveSize,CaretWindow;
                public Edges Caret;
            }

            readonly Shelf shelf;
            readonly Stopwatch caretClock=Stopwatch.StartNew();
            readonly uint caretBlinkTime=GetCaretBlinkTime();
            Bitmap glyphs;
            Color glyphInk;
            bool composing,dirty=true,caretPainted;

            public ReminderInput(Shelf shelf) { this.shelf=shelf; }
            public bool IsInline { get; private set; }
            public bool NeedsFrame { get { return dirty || caretPainted!=ShowCaretNow; } }
            bool ShowCaretNow {
                get {
                    return Focused && (caretBlinkTime==0 || caretBlinkTime==uint.MaxValue ||
                        caretClock.ElapsedMilliseconds/caretBlinkTime%2==0);
                }
            }
            public void SetInline(bool inline) {
                IsInline=inline;
                BackColor=inline?MaskBackground:SatelliteLook.EditorBackground(shelf.daylight);
                ForeColor=inline?Color.Black:SatelliteLook.TitleInk(shelf.daylight);
                dirty=true;
            }
            protected override void OnTextChanged(EventArgs e) {
                dirty=true; caretClock.Restart();
                base.OnTextChanged(e);
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==ImeStart) composing=true;
                base.WndProc(ref m);
                switch(m.Msg) {
                    case ImeEnd:
                        composing=false;
                        Invalidate();
                        goto case ImeComposition;
                    case ImeStart: case ImeComposition: case 0x0100: case 0x0201: case 0x0202:
                    case 0x0007: case 0x0008:
                        caretClock.Restart(); dirty=true;
                        break;
                    case PaintMessage: case 0x00b1: case 0x0114:
                        dirty=true;
                        break;
                }
                if(m.Msg!=PaintMessage || IsInline || composing || TextLength!=0) return;
                using(var g=Graphics.FromHwnd(Handle))
                    TextRenderer.DrawText(g,Cue,Font,ClientRectangle,SatelliteLook.CueInk(shelf.daylight),
                        TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            }
            public void PaintInline(Graphics g,PointF origin,float zoom,float opacity) {
                var state=g.Save();
                try {
                    g.TranslateTransform(origin.X,origin.Y);
                    g.ScaleTransform(1/zoom,1/zoom);
                    if(TextLength==0 && !composing) {
                        using(var ink=new SolidBrush(Alpha(SatelliteLook.CueInk(shelf.daylight),opacity)))
                        using(var layout=new StringFormat(StringFormatFlags.NoWrap) { LineAlignment=StringAlignment.Center })
                            g.DrawString(Cue,Font,ink,ClientRectangle,layout);
                        dirty=false;
                    } else if(IsInline && IsHandleCreated && ClientSize.Width>0 && ClientSize.Height>0) {
                        UpdateGlyphs();
                        g.DrawImageUnscaled(glyphs,Point.Empty);
                    }
                    caretPainted=ShowCaretNow;
                    if(caretPainted && IsInline) PaintCaret(g);
                } finally { g.Restore(state); }
            }
            void PaintCaret(Graphics g) {
                var info=new GuiThreadInfo { Size=Marshal.SizeOf(typeof(GuiThreadInfo)) };
                if(!GetGUIThreadInfo(0,ref info) || info.CaretWindow!=Handle) return;
                var bounds=Rectangle.Intersect(ClientRectangle,new Rectangle(info.Caret.Left,info.Caret.Top,
                    Math.Max(1,info.Caret.Right-info.Caret.Left),info.Caret.Bottom-info.Caret.Top));
                if(bounds.IsEmpty) return;
                using(var ink=new SolidBrush(SatelliteLook.TitleInk(shelf.daylight))) g.FillRectangle(ink,bounds);
            }
            void UpdateGlyphs() {
                var ink=SatelliteLook.TitleInk(shelf.daylight);
                if(glyphs==null || glyphs.Size!=ClientSize) {
                    if(glyphs!=null) glyphs.Dispose();
                    glyphs=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppPArgb);
                    dirty=true;
                }
                if(!dirty && glyphInk==ink) return;
                using(var g=Graphics.FromImage(glyphs)) {
                    g.Clear(MaskBackground);
                    var dc=g.GetHdc();
                    try { SendMessage(Handle,PrintClient,dc,new IntPtr(0x0c)); }
                    finally { g.ReleaseHdc(dc); }
                }
                TintNativeTextMask(glyphs,ink);
                if(shelf.lowMemory) ReleaseTextMaskScratch();
                glyphInk=ink; dirty=false;
            }
            protected override void Dispose(bool disposing) {
                if(disposing && glyphs!=null) glyphs.Dispose();
                base.Dispose(disposing);
            }
        }
        sealed class ComposerUnderlay : Form
        {
            readonly CapsuleLayer layer;
            readonly SatelliteBackdrop backdrop;
            readonly RectangleF face;
            readonly float zoom;
            readonly Color tone;
            readonly SatelliteComposer owner;
            readonly int pad;
            Point surfacePosition;
            bool awaitingEditor=true;
            public bool Available { get { return layer.Available; } }

            public ComposerUnderlay(SatelliteComposer owner,RectangleF face) {
                this.owner=owner;
                zoom=owner.Zoom; tone=owner.Tone;
                pad=owner.shadowPad;
                face.Offset(pad/zoom,pad/zoom);
                this.face=face;
                Text="Orbit 卫星动效";
                FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
                StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
                var bounds=owner.Bounds;
                bounds.Inflate(pad,pad);
                Bounds=bounds;
                surfacePosition=bounds.Location;
                layer=new CapsuleLayer(ClientSize);
                backdrop=new SatelliteBackdrop(ClientSize,face,zoom,tone);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams {
                get {
                    var p=base.CreateParams;
                    p.ExStyle|=Layered|0x08000080;
                    if(awaitingEditor) p.ExStyle|=SatellitePassThrough;
                    return p;
                }
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x007b) return;
                if(m.Msg==0x0021) { m.Result=new IntPtr(3); return; } // MA_NOACTIVATE
                if(m.Msg==0x0084 && !Capture) {
                    long packed=m.LParam.ToInt64();
                    var pointer=new Point((short)(packed&0xffff),(short)((packed>>16)&0xffff));
                    if(awaitingEditor || !owner.OverFace(face,PointToClient(pointer))) { m.Result=new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }
            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if(!owner.submitting && e.Button==MouseButtons.Left && owner.IsDragPoint(face,e.Location)) {
                    owner.StartDrag(owner.IsTarget(face,e.Location)); Capture=true;
                }
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                Cursor=owner.PointerAt(face,e.Location);
                if(Capture) owner.MoveStar();
            }
            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                if(e.Button==MouseButtons.Right) {
                    owner.HandleRightClick(face,e.Location); return;
                }
                if(e.Button!=MouseButtons.Left) return;
                if(!owner.dragging) {
                    if(owner.OverScheduleStatus(face,e.Location)) owner.OpenScheduleEditor();
                    return;
                }
                owner.EndDrag(owner.IsDragPoint(face,e.Location),owner.IsTarget(face,e.Location));
                if(!IsDisposed) Capture=false;
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if(!Capture) owner.StopDrag();
            }
            public void ShowAt(Point editorLocation) {
                surfacePosition=new Point(editorLocation.X-pad,editorLocation.Y-pad);
                if(!layer.Present(Handle,surfacePosition)) owner.UseFallback();
            }
            public bool Open() {
                awaitingEditor=false;
                Text=string.Empty;
                SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~SatellitePassThrough);
                if(!Present()) return false;
                if(!Visible) Show();
                return true;
            }
            public bool Present(float orbitOpen=1) {
                if(!layer.Available) return false;
                float daylight=owner.shelf.daylight;
                var g=layer.Graphics;
                backdrop.Paint(g,daylight);
                var motion=owner.Motion;
                SatelliteLook.PaintRimReflection(g,face,tone,daylight,motion);
                SatelliteLook.PaintCore(g,SatelliteLook.CoreCenter(face),1,tone,motion,daylight,orbitOpen);
                owner.PaintEditor(g,face,1);
                return layer.Present(Handle,surfacePosition);
            }
            protected override void Dispose(bool disposing) {
                if(disposing) {
                    layer.Dispose();
                    backdrop.Dispose();
                }
                base.Dispose(disposing);
            }
        }
        sealed class ConfirmButton : Button
        {
            readonly SatelliteComposer owner;
            public ConfirmButton(SatelliteComposer owner) {
                this.owner=owner;
                FlatStyle=FlatStyle.Flat;
                SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.Clear(SatelliteLook.EditorBackground(owner.shelf.daylight));
                SatelliteLook.Setup(g,owner.Zoom);
                PaintCheck(g,new PointF(Width/(2*owner.Zoom),Height/(2*owner.Zoom)),1);
            }
            public void PaintCheck(Graphics g,PointF c,float opacity) {
                float daylight=owner.shelf.daylight;
                var box=Centered(new SizeF(26,26),c);
                var fill=SatelliteLook.ConfirmColor(owner.Tone,daylight,Enabled);
                var ink=Enabled?SatelliteLook.TitleInk(1-daylight):SatelliteLook.StatusInk(owner.Tone,daylight);
                using(var bg=new SolidBrush(Alpha(fill,opacity))) g.FillEllipse(bg,box);
                if(Focused) using(var border=new Pen(Alpha(SatelliteLook.TitleInk(daylight),opacity),1))
                    g.DrawEllipse(border,box);
                using(var pen=new Pen(Alpha(ink,opacity),1.65f) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
                }) g.DrawLines(pen,new[]{new PointF(c.X-4,c.Y),new PointF(c.X-1,c.Y+3),new PointF(c.X+5,c.Y-4)});
            }
        }
    }

    sealed class CapsuleLayer : IDisposable
    {
        [DllImport("OrbitLayout.dll")] static extern IntPtr CreateSatelliteLayer(int width,int height,out IntPtr pixels);
        [DllImport("OrbitLayout.dll")] static extern bool MoveSatelliteLayer(IntPtr layer,IntPtr window,int x,int y);
        [DllImport("OrbitLayout.dll")] static extern bool PresentShelfLayer(IntPtr layer,IntPtr window,int left,int top,int right,int bottom);
        [DllImport("OrbitLayout.dll")] static extern void FreeSatelliteLayer(IntPtr layer);
        [DllImport("OrbitLayout.dll")] static extern bool PresentShelfExtent(IntPtr layer,IntPtr window,int width,int height);
        [DllImport("OrbitLayout.dll")] static extern bool PlaceShelfExtent(IntPtr layer,IntPtr window,int x,int y,int width,int height);
        IntPtr native;
        readonly Bitmap surface;
        public readonly Graphics Graphics;
        public CapsuleLayer(Size size) {
            IntPtr pixels;
            native=CreateSatelliteLayer(size.Width,size.Height,out pixels);
            if(native==IntPtr.Zero) return;
            surface=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,pixels);
            Graphics=Graphics.FromImage(surface);
        }
        public bool Available { get { return native!=IntPtr.Zero; } }
        public bool Present(IntPtr window,Point location) {
            Graphics.Flush(FlushIntention.Sync);
            return MoveSatelliteLayer(native,window,location.X,location.Y);
        }
        public bool Present(IntPtr window,Rectangle dirty) {
            Graphics.Flush(FlushIntention.Sync);
            return PresentShelfLayer(native,window,dirty.Left,dirty.Top,dirty.Right,dirty.Bottom);
        }
        public Bitmap Snapshot(Rectangle area) {
            Graphics.Flush(FlushIntention.Sync);
            return surface.Clone(area,PixelFormat.Format32bppPArgb);
        }
        public bool PresentPlacement(IntPtr window,Rectangle bounds) {
            Graphics.Flush(FlushIntention.Sync);
            return PlaceShelfExtent(native,window,bounds.X,bounds.Y,bounds.Width,bounds.Height);
        }
        public bool PresentViewport(IntPtr window,Size size) {
            Graphics.Flush(FlushIntention.Sync);
            return PresentShelfExtent(native,window,size.Width,size.Height);
        }
        public void Dispose() {
            if(native==IntPtr.Zero) return;
            Graphics.Dispose(); surface.Dispose(); FreeSatelliteLayer(native);
            native=IntPtr.Zero;
        }
    }

    enum SatelliteMotion { Launch, Deploy, Recall }

    sealed class SatelliteReceiver : Form
    {
        const float ReceiverMs=465, AfterimageMs=760;
        const float VortexOpenMs=180, VortexHoldMs=105, VortexCloseMs=470, HandoffPauseMs=24;
        readonly Shelf shelf;
        readonly Timer frames=new Timer { Interval=16 };
        readonly Stopwatch visibleFor=new Stopwatch(), sinceLanding=new Stopwatch();
        readonly Stopwatch vortexClock=new Stopwatch(), vortexChange=new Stopwatch(), sinceSwallow=new Stopwatch();
        readonly Stopwatch impactHandoff=new Stopwatch();
        readonly CapsuleLayer layer;
        readonly Color panel,ink,edge;
        readonly Point position;
        readonly float impactReach;
        int returning,vortexIncoming;
        float vortexFrom,vortexHold,vortexDuration;
        Color tone;
        bool directArrival;
        public Point Origin { get; private set; }
        public float Zoom { get; private set; }

        public SatelliteReceiver(Shelf shelf,Point origin,float zoom,Color panel,Color ink,Color edge) {
            this.shelf=shelf;
            Origin=origin; Zoom=zoom; this.panel=panel; this.ink=ink; this.edge=edge;
            Text="Orbit 卫星接收";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            impactReach=Math.Max(12,Math.Min(34,(origin.Y-Screen.FromPoint(origin).Bounds.Top)/zoom-2));
            int half=(int)Math.Ceiling(38*zoom);
            ClientSize=new Size(2*half,2*half);
            position=new Point(origin.X-half,origin.Y-half);
            Location=position;
            layer=new CapsuleLayer(ClientSize);
            frames.Tick+=delegate { if(!Render()) Dispose(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=Layered|0x080000a0; return p; }
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
            if(m.Msg==0x0084) { m.Result=new IntPtr(-1); return; }
            base.WndProc(ref m);
        }
        public void WaitForSatellite() {
            if(!layer.Available) { Dispose(); return; }
            returning++;
            if(Visible) return;
            visibleFor.Restart();
            if(!Render()) { Dispose(); return; }
            Show(); frames.Start();
        }
        float VortexOpacity {
            get {
                if(!vortexChange.IsRunning) return 0;
                float ms=(float)vortexChange.Elapsed.TotalMilliseconds-vortexHold;
                return Mix(vortexFrom,vortexIncoming>0?1:0,Smooth(Fraction(ms/vortexDuration)));
            }
        }
        public void OpenVortex(float duration=VortexOpenMs) {
            if(vortexIncoming==0) {
                vortexFrom=VortexOpacity;
                vortexHold=0; vortexDuration=duration;
                vortexChange.Restart();
                vortexClock.Start();
            }
            vortexIncoming++;
        }
        public void PrepareArrival(bool overdue) {
            if(sinceLanding.IsRunning && sinceLanding.ElapsedMilliseconds<AfterimageMs) impactHandoff.Restart();
            if(overdue) {
                OpenVortex(SatelliteFlight.ArrivalLeadMs-10);
                return;
            }
            if(vortexIncoming>0 || !vortexChange.IsRunning) return;
            float available=SatelliteFlight.ArrivalLeadMs-8;
            if(vortexChange.Elapsed.TotalMilliseconds+available>=vortexHold+vortexDuration) return;
            // Finish fading the previous black hole before the next regular impact.
            vortexFrom=VortexOpacity;
            vortexHold=HandoffPauseMs; vortexDuration=available-vortexHold;
            vortexChange.Restart();
        }
        public void Receive(Color arriving,bool reached,bool vortexPrepared,bool directImpact=false) {
            returning--;
            if(vortexPrepared) {
                float opacity=VortexOpacity;
                if(--vortexIncoming==0) {
                    vortexFrom=opacity;
                    vortexHold=VortexHoldMs; vortexDuration=VortexCloseMs-vortexHold;
                    vortexChange.Restart();
                }
                if(reached) sinceSwallow.Restart();
            } else if(reached) {
                tone=arriving;
                directArrival=directImpact;
                impactHandoff.Reset();
                sinceLanding.Restart();
            }
        }
        bool Render() {
            if(!shelf.ready) return false;
            float landing=sinceLanding.IsRunning?(float)sinceLanding.Elapsed.TotalMilliseconds:AfterimageMs;
            float vortex=VortexOpacity;
            float impactOpacity=impactHandoff.IsRunning?
                1-Smooth(Fraction(impactHandoff.ElapsedMilliseconds/(float)SatelliteFlight.ArrivalLeadMs)):1;
            bool impact=landing<AfterimageMs && impactOpacity>0;
            if(returning==0 && !impact && vortex<=0) return false;
            float appearance=Smooth(Fraction((float)visibleFor.Elapsed.TotalMilliseconds/115));
            float fade=appearance*(1-vortex);
            if(returning==0) fade*=1-Smooth(Fraction((landing-185)/(ReceiverMs-185)));
            float echo=(1-Smooth(Fraction(landing/340)))*impactOpacity;
            Color accent=directArrival?tone:SatelliteLook.OrbitColor(tone);
            Color surfaceColor=shelf.IsDay?panel:Color.FromArgb((int)Mix(panel.R,34,.58f*echo),
                (int)Mix(panel.G,40,.58f*echo),(int)Mix(panel.B,47,.58f*echo));
            var g=layer.Graphics;
            g.Clear(Color.Transparent); SatelliteLook.Setup(g,Zoom);
            var center=new PointF(ClientSize.Width/(2*Zoom),ClientSize.Height/(2*Zoom));
            if(fade>0) {
                if(!shelf.IsDay) using(var plate=Rounded(Centered(new SizeF(31,30),center),9))
                using(var fill=new SolidBrush(Alpha(surfaceColor,.96f*fade)))
                using(var outline=new Pen(Alpha(edge,.20f*fade),1/Zoom)) {
                    g.FillPath(fill,plate); g.DrawPath(outline,plate);
                }
                if(echo>0) {
                    float radius=11+19*Smooth(Fraction(landing/325));
                    using(var ring=new Pen(Alpha(accent,.50f*echo*fade),1.35f))
                        g.DrawEllipse(ring,center.X-radius,center.Y-radius,2*radius,2*radius);
                    using(var inner=new SolidBrush(Alpha(accent,.16f*echo*fade)))
                        g.FillEllipse(inner,center.X-10,center.Y-10,20,20);
                }
                PaintSatelliteGlyph(g,center,shelf.HeaderAnimationSeconds,Alpha(ink,fade),
                    Alpha(echo>0?SatelliteLook.CoreDotColor(tone):ink,fade),echo);
            }
            if(vortex>0) PaintVortex(g,center,vortex);
            if(impact) PaintImpact(g,center,accent,landing,appearance*(1-vortex)*impactOpacity,impactReach,directArrival?.14f:.6666667f);
            return layer.Present(Handle,position);
        }
        void PaintVortex(Graphics g,PointF center,float alpha) {
            float elapsed=sinceSwallow.IsRunning?(float)sinceSwallow.Elapsed.TotalMilliseconds:VortexCloseMs;
            float pull=1-Smooth(Fraction(elapsed/285));
            using(var plate=Rounded(Centered(new SizeF(31,30),center),9))
            using(var brush=new SolidBrush(Alpha(panel,alpha*.94f))) g.FillPath(brush,plate);
            double flow=vortexClock.Elapsed.TotalSeconds*1.16;
            shelf.PaintNebula(g,center,alpha,pull,true,flow);
            shelf.PaintDust(g,center,alpha*.82f,pull,flow);
            if(elapsed<VortexCloseMs) shelf.PaintIntakeSurge(g,center,2.8,elapsed,SatelliteLook.WarningTone,alpha);
        }
        public static void PaintImpact(Graphics g,PointF center,Color accent,float milliseconds,float appearance,float maxReach,float whiten=.6666667f) {
            float bloom=Smooth(Fraction((milliseconds+17)/51))*appearance;
            float settle=Smooth(Fraction((milliseconds-88)/246));
            float intensity=bloom*Mix(1,.38f,settle)*(1-Smooth(Fraction((milliseconds-360)/(AfterimageMs-360))));
            float spillStrength=bloom*(1-Smooth(Fraction((milliseconds-95)/255)));
            float reach=Mix(14,maxReach,Smooth(Fraction((milliseconds+28)/108)));
            float across=reach*.78f;
            float waist=Mix(4.7f,2.15f,settle);
            float x=center.X,y=center.Y;
            float radius=Mix(16,33,Smooth(Fraction(milliseconds/190)));
            if(spillStrength>.005f) {
                using(var halo=new GraphicsPath()) {
                    halo.AddEllipse(x-radius,y-radius,radius*2,radius*2);
                    using(var diffuse=new PathGradientBrush(halo) {
                        CenterColor=Alpha(accent,.69f*spillStrength),SurroundColors=new[]{Alpha(accent,0)}
                    }) g.FillPath(diffuse,halo);
                }
                using(var flare=ImpactStar(center,reach,across,waist+2.6f))
                using(var spill=new PathGradientBrush(flare) {
                    CenterPoint=center,CenterColor=Alpha(accent,.83f*spillStrength),
                    SurroundColors=new[]{Alpha(accent,.12f*spillStrength)}
                }) g.FillPath(spill,flare);
            }
            Color light=Color.FromArgb((int)Mix(accent.R,255,whiten),(int)Mix(accent.G,255,whiten),(int)Mix(accent.B,255,whiten));
            using(var star=ImpactStar(center,reach*.97f,across*.97f,waist))
            using(var shine=new PathGradientBrush(star) {
                CenterPoint=center,CenterColor=Alpha(light,intensity),
                SurroundColors=new[]{Alpha(accent,.56f*intensity)}
            }) g.FillPath(shine,star);
            using(var core=new SolidBrush(Alpha(light,intensity*(.81f-.35f*settle)))) {
                float r=Mix(2.05f,1.30f,settle);
                g.FillEllipse(core,x-r,y-r,2*r,2*r);
            }
        }
        static GraphicsPath ImpactStar(PointF center,float reach,float across,float waist) {
            float x=center.X,y=center.Y;
            var path=new GraphicsPath();
            path.AddPolygon(new[]{new PointF(x,y-reach),new PointF(x+waist,y-waist),new PointF(x+across,y),
                new PointF(x+waist,y+waist),new PointF(x,y+reach),new PointF(x-waist,y+waist),
                new PointF(x-across,y),new PointF(x-waist,y-waist)});
            return path;
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { frames.Dispose(); layer.Dispose(); }
            base.Dispose(disposing);
        }
    }

    sealed class SatelliteFlight : Form
    {
        const int LaunchFoldMs=125,TravelMs=510,ExpandWidthMs=187,ExpandMs=225;
        const int DeployFoldMs=100,DeployMs=220,DeployOpenMs=168,CollapseMs=190,ReturnMs=535;
        const int RecallMs=CollapseMs+ReturnMs;
        public const int ArrivalLeadMs=135;
        const float MeteorReach=390, MeteorHistory=.65f;
        readonly Shelf shelf;
        readonly SatelliteMotion mode;
        readonly RectangleF start,end;
        readonly Point origin;
        readonly Satellite reminder;
        readonly Form destination;
        readonly SatelliteComposer draft;
        readonly float zoom;
        readonly float padLeft,padTop,bodyHeight;
        readonly Color tone;
        readonly SatelliteFrame draftMotion;
        readonly string draftText;
        readonly Font draftFont;
        readonly Timer frames=new Timer { Interval=10 };
        readonly Stopwatch clock=new Stopwatch();
        readonly CapsuleLayer layer;
        Action<bool> arrived;
        Action prepareArrival;
        readonly bool overdueRecall,completedRecall;
        bool fineTimer;
        public SatelliteSchedule RecallSchedule {
            get {
                if(mode!=SatelliteMotion.Recall) return null;
                return reminder!=null?reminder.Schedule:draft.Schedule;
            }
        }
        public bool HasLaunched { get; private set; }

        public SatelliteFlight(Shelf shelf,SatelliteMotion mode,float zoom,RectangleF start,RectangleF end,Point origin,Color tone,Satellite item,
            Form destination,SatelliteComposer draft) {
            this.shelf=shelf; this.destination=destination; this.draft=draft;
            this.mode=mode; this.start=start; this.end=end; this.zoom=zoom; this.origin=origin; this.tone=tone; reminder=item;
            overdueRecall=mode==SatelliteMotion.Recall && item!=null && item.Expired;
            completedRecall=mode==SatelliteMotion.Recall && item!=null && item.Completed;
            if(draft!=null) draftMotion=draft.Motion;
            if(mode==SatelliteMotion.Recall && draft!=null) {
                draftText=draft.ReminderText.Length==0?"输入提醒":draft.ReminderText;
                draftFont=SatelliteLook.MakeTitleFont(draft.ReminderSize);
            }
            Text="Orbit 卫星动效";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            bodyHeight=Math.Max(start.Height,end.Height)/zoom;
            padLeft=padTop=16;
            float padRight=16,padBottom=16;
            if(mode!=SatelliteMotion.Deploy) {
                var a=mode==SatelliteMotion.Launch?origin:CoreAnchor(start);
                var b=mode==SatelliteMotion.Launch?CoreAnchor(end):origin;
                float dx=(b.X-a.X)/zoom,dy=(b.Y-a.Y)/zoom;
                float horizontal=Math.Min(MeteorReach,Math.Abs(dx)),vertical=Math.Min(MeteorReach,Math.Abs(dy));
                // The long wake stays behind the direction of flight. Reserve extra vertical room for the curve.
                if(dx>=0) padLeft+=horizontal; else padRight+=horizontal;
                if(dy>=0) padTop+=vertical; else padBottom+=vertical;
                padTop+=53; padBottom+=53;
            }
            ClientSize=new Size((int)Math.Ceiling(Math.Max(start.Width,end.Width)+(padLeft+padRight)*zoom),
                (int)Math.Ceiling((bodyHeight+padTop+padBottom)*zoom));
            layer=new CapsuleLayer(ClientSize);
            frames.Tick+=delegate { RenderFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=Layered|0x080000a0; return p; }
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
            base.WndProc(ref m);
        }
        public void Start(Action<bool> finish,Action onApproach) {
            arrived=finish;
            prepareArrival=onApproach;
            if(!layer.Available) { Finish(false); return; }
            RenderFrame();
            if(IsDisposed) return;
            (destination??this).Show();
            fineTimer=timeBeginPeriod(1)==0;
            clock.Start(); frames.Start();
        }
        PointF CoreAnchor(RectangleF rect) { return new PointF(rect.Left+SatelliteLook.CoreOffset*zoom,Center(rect).Y); }
        PointF Travel(PointF a,PointF b,float t) {
            float k=Smooth(t);
            var point=new PointF(Mix(a.X,b.X,k),Mix(a.Y,b.Y,k)-(float)Math.Sin(k*Math.PI)*48*zoom);
            if(overdueRecall && t>.76f) {
                float entry=Fraction((t-.76f)/.24f);
                float reach=11*zoom*(float)Math.Sin(entry*Math.PI);
                double twist=Math.Atan2(b.Y-a.Y,b.X-a.X)+entry*4.5;
                point=VortexPoint(point,reach,twist);
            }
            return point;
        }
        void RenderFrame() {
            var surface=destination??this;
            if(surface.IsDisposed || (reminder!=null && (reminder.IsDisposed || reminder.Disposing))) {
                Finish(false);
                return;
            }
            float ms=(float)clock.Elapsed.TotalMilliseconds;
            float minWidth=SatelliteLook.CoreOffset*2;
            float w=start.Width/zoom,h=start.Height/zoom;
            float coreScale=1,shellAlpha=1,contentAlpha=1,orbitOpen=1;
            float travel=0;
            PointF flightFrom=PointF.Empty,flightTo=PointF.Empty;
            PointF anchor;
            bool done;
            bool bodyInPlace=false;
            switch(mode) {
                case SatelliteMotion.Launch:
                    float leave=ms-LaunchFoldMs, landed=leave-TravelMs;
                    travel=Fraction(leave/TravelMs);
                    float grow=Smooth(Fraction(landed/ExpandWidthMs));
                    orbitOpen=leave<0?1-Smooth(Fraction(ms/LaunchFoldMs)):Smooth(Fraction((landed-24)/185));
                    flightFrom=origin; flightTo=CoreAnchor(end);
                    anchor=Travel(flightFrom,flightTo,travel);
                    coreScale=Mix(.36f,1,Smooth(travel));
                    w=Mix(minWidth,end.Width/zoom,grow);
                    shellAlpha=Smooth(Fraction(grow*3));
                    contentAlpha=Smooth(Fraction((grow-.58f)/.42f));
                    bodyInPlace=landed>=ExpandWidthMs;
                    done=landed>=ExpandMs;
                    break;
                case SatelliteMotion.Recall:
                    if(!HasLaunched && ms>=CollapseMs) {
                        HasLaunched=true;
                        shelf.QueueNextSatelliteRecall();
                    }
                    if(prepareArrival!=null && ms>=RecallMs-ArrivalLeadMs) {
                        var approach=prepareArrival; prepareArrival=null;
                        approach();
                    }
                    float collapse=Smooth(Fraction(ms/CollapseMs));
                    orbitOpen=1-Smooth(Fraction(ms/(CollapseMs-22)));
                    travel=Fraction((ms-CollapseMs)/ReturnMs);
                    flightFrom=CoreAnchor(start); flightTo=origin;
                    anchor=Travel(flightFrom,flightTo,travel);
                    w=Mix(start.Width/zoom,minWidth,collapse);
                    h=Mix(start.Height/zoom,SatelliteLook.Height,collapse);
                    contentAlpha=1-Smooth(Fraction(collapse/.58f));
                    shellAlpha=1-Smooth(Fraction((collapse-.45f)/.55f));
                    coreScale=Mix(1,.32f,Smooth(travel));
                    done=ms>=RecallMs;
                    break;
                default:
                    float shift=ms-DeployFoldMs;
                    float settle=Smooth(Fraction(shift/DeployMs));
                    orbitOpen=shift<0?1-Smooth(Fraction(ms/DeployFoldMs)):Smooth(Fraction((shift-DeployMs)/DeployOpenMs));
                    var a=CoreAnchor(start); var b=CoreAnchor(end);
                    anchor=new PointF(Mix(a.X,b.X,settle),Mix(a.Y,b.Y,settle));
                    w=Mix(start.Width,end.Width,settle)/zoom;
                    h=Mix(start.Height,end.Height,settle)/zoom;
                    bodyInPlace=shift>=DeployMs;
                    done=shift>=DeployMs+DeployOpenMs;
                    break;
            }
            // The destination presents its final layout on the HWND already displaying the animation.
            if(done && destination!=null) { Finish(true); return; }
            if(bodyInPlace && destination!=null) {
                bool ready=mode==SatelliteMotion.Deploy?reminder.PresentLanding(orbitOpen):draft.PresentArrival(orbitOpen);
                if(!ready) Finish(false);
                return;
            }
            float faceLeft=anchor.X-SatelliteLook.CoreOffset*zoom,faceTop=anchor.Y-h*zoom/2;
            var position=new Point((int)Math.Round(faceLeft-padLeft*zoom),
                (int)Math.Round(faceTop-(padTop+(bodyHeight-h)/2)*zoom));
            var face=new RectangleF((faceLeft-position.X)/zoom,(faceTop-position.Y)/zoom,w,h);
            var core=SatelliteLook.CoreCenter(face);
            var g=layer.Graphics;
            g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            float daylight=shelf.daylight;
            bool warning=reminder!=null && reminder.Expired;
            var motion=(reminder==null?draftMotion:reminder.Motion).Fade(shellAlpha);
            if(warning) SatelliteLook.PaintWarningShell(g,face,daylight,shellAlpha,0);
            else {
                SatelliteLook.PaintShell(g,face,shellAlpha,daylight,tone);
                SatelliteLook.PaintRimReflection(g,face,tone,daylight,motion);
            }
            if(travel>0 && travel<1) PaintMeteor(g,core,anchor,flightFrom,flightTo,travel);
            if(overdueRecall) {
                float change=Smooth(Fraction((ms-21)/134));
                float consumed=Smooth(Fraction((travel-.82f)/.18f));
                SatelliteLook.PaintWarningMark(g,core,coreScale*Mix(1,.65f,change),daylight,1-change,0);
                SatelliteLook.PaintResultStar(g,core,coreScale*Mix(.66f,1,change)*Mix(1,.18f,consumed),
                    SatelliteLook.WarningTone,daylight,change*(1-consumed),.76f);
            } else if(completedRecall || (reminder!=null && reminder.Completed)) {
                SatelliteLook.PaintResultStar(g,core,coreScale,tone,daylight,1,.44f);
            } else if(warning) SatelliteLook.PaintWarningMark(g,core,coreScale,daylight,1,0);
            else SatelliteLook.PaintCore(g,core,coreScale,tone,motion,daylight,orbitOpen);
            if(reminder!=null) reminder.PaintContents(g,face,contentAlpha);
            else if(mode==SatelliteMotion.Launch) draft.PaintEditor(g,face,contentAlpha);
            else if(draftFont!=null) {
                SatelliteLook.PaintTitle(g,face,draftText,draftFont,SatelliteLook.TitleLineHeight,contentAlpha,daylight);
                var status=SatelliteLook.StatusPosition(face,SatelliteLook.TitleLineHeight);
                SatelliteLook.PaintStatus(g,status,SatelliteLook.DraftStatusText,tone,contentAlpha,daylight);
            }
            bool presented=layer.Present(surface.Handle,position);
            if(!presented || done) Finish(presented && done);
        }
        void PaintMeteor(Graphics g,PointF core,PointF anchor,PointF from,PointF to,float progress) {
            const int segments=16;
            var points=new PointF[segments+1];
            points[0]=core;
            float oldest=Math.Max(0,progress-MeteorHistory),recent=progress;
            // Keep the tail on the actual curve, including on long flights across the desktop.
            float limit=MeteorReach*zoom;
            var earliest=Travel(from,to,oldest);
            float sx=earliest.X-anchor.X,sy=earliest.Y-anchor.Y;
            float tailStart=oldest;
            if(sx*sx+sy*sy>limit*limit) {
                for(int i=0;i<9;i++) {
                    float sample=(oldest+recent)/2;
                    var p=Travel(from,to,sample);
                    float x=p.X-anchor.X,y=p.Y-anchor.Y;
                    if(x*x+y*y>limit*limit) oldest=sample;
                    else recent=sample;
                }
                tailStart=recent;
            }
            for(int i=1;i<=segments;i++) {
                var earlier=Travel(from,to,Mix(progress,tailStart,i/(float)segments));
                float x=(earlier.X-anchor.X)/zoom,y=(earlier.Y-anchor.Y)/zoom;
                points[i]=new PointF(core.X+x,core.Y+y);
            }
            var tail=points[segments];
            float dx=core.X-tail.X,dy=core.Y-tail.Y;
            float reach=(float)Math.Sqrt(dx*dx+dy*dy);
            if(reach<1) return;
            float strength=Smooth(Fraction(progress/.055f))*(1-Smooth(Fraction((progress-.92f)/.08f)));
            float nx=-dy/reach,ny=dx/reach;
            if(completedRecall) strength*=.72f;
            var flame=SatelliteLook.OrbitColor(overdueRecall?SatelliteLook.WarningTone:tone);
            var hot=ParticleColor(flame,Color.White,overdueRecall?.53f:.75f);
            PaintStreak(g,points,nx,ny,32,Alpha(flame,.075f*strength));
            PaintStreak(g,points,nx,ny,23,Alpha(flame,.14f*strength));
            PaintStreak(g,points,nx,ny,15,Alpha(flame,.30f*strength));
            PaintStreak(g,points,nx,ny,9,Alpha(flame,.98f*strength));
            PaintStreak(g,points,nx,ny,3.9f,Alpha(hot,strength));
            PaintSparks(g,points,nx,ny,flame,strength);
            using(var orb=new GraphicsPath()) {
                orb.AddEllipse(core.X-42,core.Y-42,84,84);
                using(var flare=new PathGradientBrush(orb) {
                    CenterColor=Alpha(flame,.85f*strength),SurroundColors=new[]{Alpha(flame,0)}
                }) g.FillPath(flare,orb);
            }
        }
        static void PaintSparks(Graphics g,PointF[] spine,float nx,float ny,Color color,float strength) {
            for(int i=2;i<spine.Length-2;i+=2) {
                float progress=i/(float)(spine.Length-1);
                float opacity=(1-progress)*strength;
                float separation=(i%4==0?-1:1)*Mix(13,28,progress);
                var p=spine[i]; var q=spine[i+1];
                using(var ink=new Pen(Alpha(color,.85f*opacity),Mix(2,1,progress)) { StartCap=LineCap.Round,EndCap=LineCap.Round })
                    g.DrawLine(ink,p.X+nx*separation,p.Y+ny*separation,
                        Mix(p.X,q.X,.68f)+nx*separation,Mix(p.Y,q.Y,.68f)+ny*separation);
            }
        }
        public static void PaintStreak(Graphics g,PointF[] spine,float nx,float ny,float width,Color ink) {
            int last=spine.Length-1;
            var ribbon=new PointF[spine.Length*2];
            for(int i=0;i<=last;i++) {
                float half=width*(1-i/(float)last);
                var p=spine[i];
                ribbon[i]=new PointF(p.X+nx*half,p.Y+ny*half);
                ribbon[ribbon.Length-1-i]=new PointF(p.X-nx*half,p.Y-ny*half);
            }
            float dx=spine[last].X-spine[0].X,dy=spine[last].Y-spine[0].Y;
            float length=(float)Math.Sqrt(dx*dx+dy*dy);
            using(var fade=new LinearGradientBrush(new RectangleF(0,-1,length,2),ink,Alpha(ink,0),LinearGradientMode.Horizontal)) {
                fade.RotateTransform((float)(Math.Atan2(dy,dx)*180/Math.PI));
                fade.TranslateTransform(spine[0].X,spine[0].Y,MatrixOrder.Append);
                fade.WrapMode=WrapMode.TileFlipX;
                fade.InterpolationColors=new ColorBlend {
                    Positions=new[]{0f,.25f,.55f,.83f,1f},
                    Colors=new[]{ink,Alpha(ink,ink.A/255f*.96f),Alpha(ink,ink.A/255f*.73f),Alpha(ink,ink.A/255f*.26f),Alpha(ink,0)}
                };
                g.FillPolygon(fade,ribbon);
            }
        }
        void Finish(bool reached) {
            frames.Stop();
            var done=arrived; arrived=null;
            Dispose();
            if(done!=null) done(reached);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                frames.Dispose(); layer.Dispose();
                if(draftFont!=null) draftFont.Dispose();
                if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
            }
            base.Dispose(disposing);
        }
    }
}
