using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

sealed partial class Shelf
{
    enum SatelliteTaskMode { Reminder, Timer, Deadline }
    enum SatelliteOutcome { TimeLimit, Completion }

    sealed class SatelliteSchedule
    {
        public SatelliteTaskMode Mode { get; private set; }
        public SatelliteOutcome Outcome { get; private set; }
        public string OutcomeLabel { get { return Outcome==SatelliteOutcome.Completion?"完成提示":"超时警示"; } }
        public DateTimeOffset End { get; private set; }
        public bool Running { get { return End!=default(DateTimeOffset) && !finished; } }
        public bool Finished { get { return finished; } }
        DateTimeOffset start,deadline;
        int minutes;
        bool finished,confirmed;

        public string DraftLabel {
            get {
                if(Mode==SatelliteTaskMode.Timer) return minutes>0?TimerLabel(minutes):"定时";
                if(Mode==SatelliteTaskMode.Deadline)
                    return deadline==default(DateTimeOffset)?"今日截止":"截止 "+deadline.ToString("HH:mm",CultureInfo.InvariantCulture);
                return null;
            }
        }

        public void ToggleOutcome() {
            if(confirmed) return;
            Outcome=Outcome==SatelliteOutcome.Completion?SatelliteOutcome.TimeLimit:SatelliteOutcome.Completion;
        }
        public void Next() {
            if(confirmed) return;
            Mode=(SatelliteTaskMode)(((int)Mode+1)%3);
            End=deadline=default(DateTimeOffset);
            minutes=0;
            finished=false;
        }
        public bool ChooseTimer(int duration) {
            if(confirmed && Mode!=SatelliteTaskMode.Timer) return false;
            Mode=SatelliteTaskMode.Timer;
            minutes=duration;
            return true;
        }
        public string TimerEntry {
            get { return minutes>0?minutes.ToString(CultureInfo.InvariantCulture):""; }
        }
        static string TimerLabel(int minutes) {
            if(minutes<24*60) return minutes.ToString(CultureInfo.InvariantCulture)+" 分钟";
            return string.Format(CultureInfo.InvariantCulture,"{0}天 {1}时",minutes/(24*60),minutes/60%24);
        }
        public static bool TryParseDuration(string text,out int duration) {
            string input=text.Trim().Replace('：',':');
            if(int.TryParse(input,NumberStyles.None,CultureInfo.InvariantCulture,out duration)) return duration>0;
            var parts=input.Split(':');
            int hours,minutes;
            if(parts.Length!=2 || !int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out hours) ||
                !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out minutes) || minutes>=60) return false;
            long total=hours*60L+minutes;
            if(total<=0 || total>int.MaxValue) return false;
            duration=(int)total;
            return true;
        }
        public string ChooseDeadline(string text,DateTimeOffset now,TimeZoneInfo zone) {
            if(confirmed && Mode!=SatelliteTaskMode.Deadline) return "任务类型已固定";
            DateTimeOffset selected;
            string error=ValidateDeadline(text,now,zone,out selected);
            if(error==null) { Mode=SatelliteTaskMode.Deadline; deadline=selected; }
            return error;
        }
        public bool DeadlinePassed(DateTimeOffset now) {
            return Mode==SatelliteTaskMode.Deadline && deadline!=default(DateTimeOffset) &&
                (deadline<=now || deadline.Date!=now.Date);
        }
        public void Confirm(DateTimeOffset now) {
            confirmed=true;
            Begin(now);
        }
        public void Begin(DateTimeOffset now) {
            if(Mode==SatelliteTaskMode.Timer && minutes>0) Start(now,now.AddMinutes(minutes));
            else if(Mode==SatelliteTaskMode.Deadline && deadline!=default(DateTimeOffset) && !DeadlinePassed(now))
                Start(now,deadline);
        }
        void Start(DateTimeOffset now,DateTimeOffset end) {
            start=now; End=end; finished=false;
        }
        public string DeadlineEntry(DateTimeOffset now) {
            return Mode==SatelliteTaskMode.Deadline && deadline!=default(DateTimeOffset) && !DeadlinePassed(now)
                ? deadline.ToString("HH:mm",CultureInfo.InvariantCulture):SuggestedDeadline(now);
        }
        public bool Complete(DateTimeOffset now) {
            if(!Running || now<End) return false;
            finished=true;
            return true;
        }
        public float Remaining(DateTimeOffset now) {
            return Running?Fraction((float)((End-now).TotalSeconds/(End-start).TotalSeconds)):0;
        }
        public string Status(DateTimeOffset now) {
            if(Mode==SatelliteTaskMode.Reminder) return SatelliteLook.StatusText;
            if(finished && Outcome==SatelliteOutcome.Completion) return "计时完成";
            if(Mode==SatelliteTaskMode.Deadline)
                return finished?"已到截止时间":Running?"截止 "+End.ToString("HH:mm",CultureInfo.InvariantCulture):"设置今日截止";
            if(finished) return "定时已到期";
            if(!Running) return "选择定时时长";
            long left=(long)Math.Ceiling(Math.Max(0,(End-now).TotalSeconds));
            if(left>=86400) return "剩余 "+TimerLabel((int)(left/60));
            return string.Format(CultureInfo.InvariantCulture,"剩余 {0:00}:{1:00}",left/60,left%60);
        }
        public static string ValidateDeadline(string text,DateTimeOffset now,TimeZoneInfo zone,out DateTimeOffset end) {
            end=default(DateTimeOffset);
            DateTime time;
            if(!DateTime.TryParseExact(text.Trim().Replace('：',':'),"H:mm",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out time)) return "请输入有效时间，例如 21:30";
            var wall=DateTime.SpecifyKind(now.Date+time.TimeOfDay,DateTimeKind.Unspecified);
            if(wall<=now.DateTime) return "请选择今天尚未到达的时间";
            if(zone.IsInvalidTime(wall)) return "当地时钟会跳过这个时间";
            end=new DateTimeOffset(wall,zone.GetUtcOffset(wall));
            return end>now?null:"请选择今天尚未到达的时间";
        }
        public static string SuggestedDeadline(DateTimeOffset now) {
            var next=now.AddMinutes(30);
            var last=now.Date.AddHours(23).AddMinutes(59);
            var pick=next.DateTime<last?next.DateTime:last;
            pick=new DateTime(pick.Year,pick.Month,pick.Day,pick.Hour,pick.Minute,0);
            return pick>now.DateTime?pick.ToString("HH:mm",CultureInfo.InvariantCulture):"";
        }
    }

    sealed class ScheduleRim : IDisposable
    {
        readonly GraphicsPath track=new GraphicsPath(), fill=new GraphicsPath();
        readonly PointF[] points;
        readonly float[] distances;
        readonly float perimeter;
        float last=-1;
        PointF tip;

        public ScheduleRim(RectangleF rim,float r) {
            float d=2*r;
            track.AddLine(Center(rim).X,rim.Top,rim.Right-r,rim.Top);
            track.AddArc(rim.Right-d,rim.Top,d,d,270,90);
            track.AddArc(rim.Right-d,rim.Bottom-d,d,d,0,90);
            track.AddArc(rim.Left,rim.Bottom-d,d,d,90,90);
            track.AddArc(rim.Left,rim.Top,d,d,180,90);
            track.AddLine(rim.Left+r,rim.Top,Center(rim).X,rim.Top);
            track.CloseFigure();
            using(var segments=(GraphicsPath)track.Clone()) {
                segments.Flatten(null,.12f);
                points=segments.PathPoints;
            }
            distances=new float[points.Length];
            for(int i=1;i<points.Length;i++) {
                float dx=points[i].X-points[i-1].X,dy=points[i].Y-points[i-1].Y;
                distances[i]=distances[i-1]+(float)Math.Sqrt(dx*dx+dy*dy);
            }
            perimeter=distances[distances.Length-1];
        }
        void SetFill(float amount) {
            if(last>=0 && Math.Abs(last-amount)<.0003f) return;
            last=amount; fill.Reset();
            float stop=perimeter*amount;
            for(int i=1;i<points.Length;i++) {
                if(distances[i]<=stop) { fill.AddLine(points[i-1],points[i]); continue; }
                var a=points[i-1]; var b=points[i];
                float t=(stop-distances[i-1])/(distances[i]-distances[i-1]);
                tip=new PointF(Mix(a.X,b.X,t),Mix(a.Y,b.Y,t));
                if(t>0) fill.AddLine(a,tip);
                break;
            }
        }
        public void Paint(Graphics g,Color tone,float daylight,float amount,float opacity) {
            if(opacity<.005f) return;
            var ink=SatelliteLook.StatusInk(tone,daylight);
            var light=SatelliteLook.OrbitColor(tone);
            var stroke=ParticleColor(ink,light,Mix(.68f,.32f,daylight));
            using(var basePen=new Pen(Alpha(SatelliteLook.TitleInk(daylight),.24f*opacity),1.1f))
                g.DrawPath(basePen,track);
            if(amount<=0) return;
            bool full=amount>=.999f;
            if(!full) SetFill(amount);
            var path=full?track:fill;
            using(var halo=new Pen(Alpha(light,.25f*opacity),4.3f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
            using(var center=new Pen(Alpha(stroke,opacity),1.9f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
                g.DrawPath(halo,path); g.DrawPath(center,path);
            }
            if(!full && amount>.004f)
                using(var head=new SolidBrush(Alpha(ParticleColor(stroke,Color.White,Mix(.53f,.15f,daylight)),opacity)))
                    g.FillEllipse(head,tip.X-1.7f,tip.Y-1.7f,3.4f,3.4f);
        }
        public void Dispose() { track.Dispose(); fill.Dispose(); }
    }

    sealed class SatelliteScheduleEditor : Form
    {
        const int LogicalWidth=306, ContentInset=4, PanelCorner=13;
        const float PanelOpacity=.90f;
        const int RetractionMs=210;
        const float DeadlineRow=14, DurationRow=36, ControlHeight=24;
        const float FieldX=176, FieldWidth=70, ConfirmX=253, ConfirmWidth=41;
        const float PresetX=117, PresetWidth=56, PresetPitch=61;
        static readonly int[] Minutes={30,90,120};
        readonly Shelf shelf;
        readonly float scale;
        readonly Font ui,heading,outcomeFont,clock;
        readonly Label title=new Label(), hint=new Label(), outcomeLabel=new Label();
        readonly TextBox time=new TextBox();
        readonly DeadlineInput deadlineTime=new DeadlineInput();
        readonly ScheduleButton[] presets=new ScheduleButton[Minutes.Length];
        readonly ScheduleButton confirm=new ScheduleButton(true);
        readonly Timer frames=new Timer { Interval=16 };
        readonly Stopwatch entrance=new Stopwatch(), paletteChange=new Stopwatch();
        readonly Action<int> selectTimer;
        readonly Func<string,string> setDeadline;
        readonly Action dismissed,toggleOutcome;
        Point resting,retractFrom;
        int direction,retractEdge;
        int? occlusionLine;
        Action retracted;
        float reveal=1,revealFrom,paletteFrom;
        bool open,error,retractFineTimer;
        SatelliteTaskMode mode;
        SatelliteOutcome outcome;
        Color fieldColor,outcomeInk,outcomeLight;
        ScheduleShell shell;

        public SatelliteScheduleEditor(Shelf shelf,float scale,Action<int> selectTimer,
            Func<string,string> setDeadline,Action dismissed,Action toggleOutcome) {
            this.shelf=shelf; this.scale=scale;
            this.selectTimer=selectTimer; this.setDeadline=setDeadline; this.dismissed=dismissed; this.toggleOutcome=toggleOutcome;
            ui=SatelliteLook.MakeStatusFont(12*scale);
            heading=SatelliteLook.MakeTitleFont(13*scale,FontStyle.Bold);
            outcomeFont=SatelliteLook.MakeStatusFont(12*scale,FontStyle.Bold);
            clock=SatelliteLook.MakeClockFont(14.25f*scale);
            Text="Orbit 卫星任务";
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual; TopMost=true;
            ShowInTaskbar=false; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            Font=ui;
            title.Font=heading; title.TextAlign=ContentAlignment.MiddleLeft; title.TabStop=false;
            hint.TextAlign=ContentAlignment.MiddleLeft; hint.TabStop=false; hint.AutoEllipsis=true;
            outcomeLabel.Font=outcomeFont; outcomeLabel.TextAlign=ContentAlignment.MiddleRight; outcomeLabel.TabStop=false;
            outcomeLabel.AccessibleName=toggleOutcome==null?"到期方式":"到期方式，右键切换";
            time.TextAlign=HorizontalAlignment.Center;
            time.AccessibleName="自定义时长，分钟数或小时冒号分钟";
            time.MaxLength=16;
            foreach(TextBoxBase editor in new TextBoxBase[]{time,deadlineTime}) {
                editor.BorderStyle=BorderStyle.None; editor.Font=clock; editor.ImeMode=ImeMode.Disable;
                editor.GotFocus+=delegate { Invalidate(); };
                editor.LostFocus+=delegate { Invalidate(); };
                editor.TextChanged+=delegate { if(error) DisplayHint(null); };
            }
            confirm.Text="确定"; confirm.Click+=delegate { Submit(); };
            Controls.AddRange(new Control[]{title,hint,outcomeLabel,time,deadlineTime,confirm});
            foreach(Control control in new Control[]{this,title,hint,outcomeLabel,confirm}) control.MouseUp+=OnFrameMouseUp;
            for(int i=0;i<Minutes.Length;i++) {
                int duration=Minutes[i];
                var button=new ScheduleButton(false) {
                    Text=duration+" 分钟", AccessibleName=duration+" 分钟", TabIndex=i
                };
                button.Click+=delegate { if(open) this.selectTimer(duration); };
                button.MouseUp+=OnFrameMouseUp;
                presets[i]=button;
                Controls.Add(button);
            }
            frames.Tick+=delegate { AdvanceFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var cp=base.CreateParams; cp.ExStyle|=0x80; return cp; }
        }
        int Pixels(float n) { return (int)Math.Round(n*scale); }
        Rectangle Row(float x,float y,float w,float h) {
            return Rectangle.FromLTRB(Pixels(x),Pixels(y),Pixels(x+w),Pixels(y+h));
        }
        bool Deadline { get { return mode==SatelliteTaskMode.Deadline; } }
        TextBoxBase TimeField { get { return Deadline?(TextBoxBase)deadlineTime:time; } }
        float EditRow { get { return Deadline?DeadlineRow:DurationRow; } }
        float PaletteMix {
            get {
                float target=outcome==SatelliteOutcome.Completion?1:0;
                if(!paletteChange.IsRunning) return target;
                float t=Fraction(paletteChange.ElapsedMilliseconds/(float)SatelliteOutcomeHint.SweepMs);
                return Mix(paletteFrom,target,Smooth(t));
            }
        }
        Color PaletteColor(int warningNight,int warningDay,int completionNight,int completionDay,float blend) {
            return SatelliteLook.Tint(shelf.ThemeColor(warningNight,warningDay),
                shelf.ThemeColor(completionNight,completionDay),blend);
        }
        void OnFrameMouseUp(object sender,MouseEventArgs e) {
            if(open && e.Button==MouseButtons.Right && toggleOutcome!=null) toggleOutcome();
        }
        public void SetOutcome(SatelliteSchedule schedule) {
            string name=schedule.OutcomeLabel;
            if(outcomeLabel.Text==name) return;
            paletteFrom=PaletteMix;
            outcome=schedule.Outcome;
            outcomeLabel.Text=name;
            outcomeLabel.AccessibleDescription=name;
            if(!Visible || !open) { paletteChange.Reset(); return; }
            if(SystemInformation.IsMenuAnimationEnabled) {
                paletteChange.Restart();
                frames.Start();
            } else {
                paletteChange.Reset();
                ApplyTheme();
            }
        }
        void DisplayHint(string failure) {
            error=failure!=null;
            hint.Bounds=Deadline?Row(31,27,error?FieldX-36:72,17):
                Row(15,EditRow,error?FieldX-21:84,ControlHeight);
            outcomeLabel.Visible=!error;
            hint.Text=failure??(Deadline?"24 小时制":"自定义时长");
            TimeField.AccessibleDescription=failure;
            ApplyTheme();
        }
        void Submit() {
            if(!open) return;
            if(Deadline) {
                string failure=deadlineTime.MaskCompleted?setDeadline(deadlineTime.Text):"请输入完整时间";
                if(failure!=null) ShowError(failure);
                return;
            }
            int duration;
            if(!SatelliteSchedule.TryParseDuration(time.Text,out duration)) {
                ShowError("请输入有效时长，如 1:15");
                return;
            }
            if(duration>(DateTimeOffset.MaxValue-DateTimeOffset.UtcNow).TotalMinutes) {
                ShowError("时长超出支持范围");
                return;
            }
            selectTimer(duration);
        }
        public void ShowError(string failure) {
            DisplayHint(failure); TimeField.Focus();
        }
        public void Open(Form owner,SatelliteSchedule schedule,RectangleF anchor) {
            if(retracted!=null) return;
            bool wasOpen=Visible;
            Owner=owner;
            open=true;
            mode=schedule.Mode==SatelliteTaskMode.Reminder?SatelliteTaskMode.Timer:schedule.Mode;
            bool deadline=Deadline;
            string selected=deadline?schedule.DeadlineEntry(DateTimeOffset.Now):schedule.TimerEntry;
            SuspendLayout();
            ClientSize=new Size(Pixels(LogicalWidth),Pixels(deadline?52:68));
            if(shell==null) shell=new ScheduleShell(scale);
            if(!shell.Prepare(ClientSize)) { shell.Dispose(); shell=null; }
            SetContentRegion();
            title.Text=deadline?"今日截止":"定时任务";
            title.Bounds=Row(31,deadline?6:7,82,24);
            outcomeLabel.Bounds=deadline?Row(104,27,59,17):Row(104,EditRow,59,ControlHeight);
            SetOutcome(schedule);
            var edit=Row(FieldX,EditRow,FieldWidth,ControlHeight);
            time.Visible=!deadline; deadlineTime.Visible=deadline;
            var editor=TimeField;
            int height=editor.PreferredHeight;
            editor.Bounds=new Rectangle(edit.Left+Pixels(6),edit.Top+(edit.Height-height)/2,edit.Width-Pixels(12),height);
            confirm.Bounds=Row(ConfirmX,EditRow,ConfirmWidth,ControlHeight);
            editor.TabIndex=deadline?0:presets.Length;
            confirm.TabIndex=editor.TabIndex+1;
            error=false;
            editor.Text=selected;
            for(int i=0;i<presets.Length;i++) {
                presets[i].Bounds=Row(PresetX+i*PresetPitch,8,PresetWidth,22);
                presets[i].Selected=!deadline && selected==Minutes[i].ToString(CultureInfo.InvariantCulture);
                presets[i].Visible=!deadline;
            }
            AcceptButton=confirm;
            ActiveControl=editor;
            ResumeLayout(false);
            DisplayHint(deadline && selected.Length==0?"今天已无可选时间":null);
            Follow(anchor);
            bool animate=SystemInformation.IsMenuAnimationEnabled;
            revealFrom=wasOpen?Math.Min(reveal,.72f):.15f;
            if(animate) { entrance.Restart(); frames.Start(); AdvanceFrame(); }
            else {
                entrance.Reset(); paletteChange.Reset(); frames.Stop();
                UpdateColors();
                SetReveal(1); Place(resting);
            }
            if(!wasOpen) Show();
            Activate();
            editor.Focus();
            editor.Select(deadline?0:editor.TextLength,0);
        }
        void SetContentRegion() {
            var rect=new RectangleF(0,0,ClientSize.Width,ClientSize.Height);
            float radius=PanelCorner*scale;
            int inset=shell==null?0:Pixels(ContentInset);
            rect.Inflate(-inset,-inset);
            var previous=Region;
            using(var outline=Rounded(rect,radius-inset)) {
                var content=new Region(outline);
                if(occlusionLine.HasValue) {
                    int line=Math.Max(0,Math.Min(ClientSize.Height,occlusionLine.Value));
                    content.Intersect(direction>0
                        ? Rectangle.FromLTRB(0,line,ClientSize.Width,ClientSize.Height)
                        : Rectangle.FromLTRB(0,0,ClientSize.Width,line));
                }
                Region=content;
            }
            if(previous!=null) previous.Dispose();
        }
        void Place(Point position) {
            if(Location!=position) Location=position;
            if(shell==null) return;
            if(shell.Present(Owner,position,ClientSize,Region,BackColor,outcomeLight,(float)Opacity,
                occlusionLine,direction)) return;
            shell.Dispose(); shell=null;
            SetContentRegion(); Invalidate();
        }
        public void Follow(RectangleF face) {
            if(!open) return;
            var bounds=Rectangle.Round(face);
            var work=Screen.FromRectangle(bounds).WorkingArea;
            int gap=Pixels(13);
            direction=bounds.Bottom+gap+Height<=work.Bottom?1:-1;
            int y=direction>0?bounds.Bottom+gap:bounds.Top-gap-Height;
            int x=(int)Math.Round(face.Left+(face.Width-Width)*.5f);
            resting=PositionInside(new Point(x,y),work,Size);
            if(Visible && !entrance.IsRunning) Place(resting);
        }
        public void Dismiss(bool animate) {
            if(retracted!=null || (!open && animate)) return;
            open=false;
            if(!Visible) return;
            if(animate && SystemInformation.IsMenuAnimationEnabled) {
                revealFrom=reveal; entrance.Restart(); frames.Start();
            } else HideEditor();
        }
        public void RetractForRecall(RectangleF anchor,Action finish) {
            if(retracted!=null) return;
            if(!Visible || !SystemInformation.IsMenuAnimationEnabled) {
                Dismiss(false);
                finish();
                return;
            }
            open=false;
            paletteChange.Reset();
            retractFrom=Location;
            retractEdge=(int)Math.Round(direction>0?anchor.Bottom:anchor.Top);
            revealFrom=reveal;
            retracted=finish;
            retractFineTimer=timeBeginPeriod(1)==0;
            entrance.Restart();
            frames.Start();
        }
        void AdvanceRetraction() {
            float t=Fraction(entrance.ElapsedMilliseconds/(float)RetractionMs);
            if(t>=1) {
                var complete=retracted;
                HideEditor();
                complete();
                return;
            }
            float eased=Smooth(t);
            int target=direction>0?retractEdge-Height:retractEdge;
            int y=(int)Math.Round(Mix(retractFrom.Y,target,eased));
            int line=retractEdge-y;
            if(occlusionLine!=line) { occlusionLine=line; SetContentRegion(); }
            SetReveal(revealFrom*Mix(1,.70f,Smooth(Fraction((t-.35f)/.65f))));
            Place(new Point(retractFrom.X,y));
        }
        void StopRetraction() {
            retracted=null;
            if(retractFineTimer) { timeEndPeriod(1); retractFineTimer=false; }
        }
        void HideEditor() {
            frames.Stop(); entrance.Reset(); paletteChange.Reset();
            StopRetraction();
            Hide();
            if(shell!=null) shell.Hide();
            if(occlusionLine.HasValue) { occlusionLine=null; SetContentRegion(); }
        }
        void SetReveal(float value) {
            reveal=value;
            Opacity=PanelOpacity*value;
        }
        void AdvanceFrame() {
            if(retracted!=null) { AdvanceRetraction(); return; }
            if(paletteChange.IsRunning) {
                if(paletteChange.ElapsedMilliseconds>=SatelliteOutcomeHint.SweepMs) paletteChange.Reset();
                UpdateColors();
            }
            if(entrance.IsRunning) {
                float t=Fraction(entrance.ElapsedMilliseconds/(open?175f:125f));
                float eased=open?1-(1-t)*(1-t)*(1-t):Smooth(t);
                SetReveal(Mix(revealFrom,open?1:.06f,eased));
                if(t>=1) {
                    entrance.Reset();
                    if(!open) { HideEditor(); return; }
                }
            }
            int offset=Pixels((1-reveal)*6);
            Place(new Point(resting.X,resting.Y-direction*offset));
            if(!entrance.IsRunning && !paletteChange.IsRunning) frames.Stop();
        }
        public void ApplyTheme() {
            UpdateColors();
            if(Visible && open) Place(Location);
        }
        void UpdateColors() {
            float blend=PaletteMix;
            BackColor=PaletteColor(0x38252d,0xfff0f3,0x21352b,0xecfdf4,blend);
            fieldColor=PaletteColor(0x453039,0xfffafb,0x2a4035,0xf7fffa,blend);
            outcomeInk=PaletteColor(0xffacbd,0xa02947,0x9ceac0,0x166545,blend);
            outcomeLight=PaletteColor(0xff5378,0xe93762,0x58f7a8,0x15af6b,blend);
            ForeColor=shelf.Ink; title.ForeColor=shelf.Ink;
            hint.ForeColor=error?shelf.ThemeColor(0xf1a8a2,0x9c3934):shelf.Muted;
            time.BackColor=deadlineTime.BackColor=fieldColor;
            time.ForeColor=deadlineTime.ForeColor=shelf.Ink;
            outcomeLabel.ForeColor=outcomeInk;
            foreach(var button in presets) button.SetColors(shelf.Ink,outcomeInk);
            confirm.SetColors(shelf.Ink,outcomeInk);
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys data) {
            if(data==Keys.Escape) { dismissed(); return true; }
            return base.ProcessCmdKey(ref msg,data);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics; SatelliteLook.Setup(g,scale);
            if(shell==null) {
                var frame=new RectangleF(.5f/scale,.5f/scale,(Width-1)/scale,(Height-1)/scale);
                using(var outline=Rounded(frame,PanelCorner))
                using(var edge=new Pen(Alpha(outcomeLight,.78f),1/scale)) g.DrawPath(edge,outline);
            }
            Color accent=outcomeInk;
            using(var pen=new Pen(accent,1.2f) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round }) {
                if(Deadline) {
                    g.DrawLine(pen,15,12.5f,15,23.5f);
                    g.DrawLines(pen,new[]{new PointF(15,12.5f),new PointF(24,12.5f),new PointF(21,16),
                        new PointF(24,19.5f),new PointF(15,19.5f)});
                } else {
                    g.DrawEllipse(pen,13.5f,13,12,12);
                    g.DrawLines(pen,new[]{new PointF(19.5f,16),new PointF(19.5f,19),new PointF(22,20)});
                }
            }
            if(!Deadline) using(var divider=new Pen(Color.FromArgb(60,shelf.Muted),1/scale)) {
                for(int i=1;i<presets.Length;i++) {
                    float x=PresetX+i*PresetPitch-(PresetPitch-PresetWidth)/2;
                    g.DrawLine(divider,x,15,x,23);
                }
            }
            using(var box=Rounded(new RectangleF(FieldX,EditRow,FieldWidth,ControlHeight),ControlHeight*.44f))
            using(var interior=new SolidBrush(fieldColor))
            using(var edge=new Pen(error?hint.ForeColor:TimeField.Focused?accent:Color.FromArgb(65,shelf.Muted),1/scale)) {
                g.FillPath(interior,box); g.DrawPath(edge,box);
            }
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) {
                StopRetraction();
                frames.Dispose(); ui.Dispose(); heading.Dispose(); outcomeFont.Dispose(); clock.Dispose();
                if(shell!=null && !shell.IsDisposed) shell.Dispose();
            }
        }

        // The inset window keeps the native edit controls and keyboard focus. This layer paints its soft outer edge.
        sealed class ScheduleShell : Form
        {
            readonly float zoom;
            readonly int pad;
            CapsuleLayer layer;
            int lastAlpha=-1,lastDirection;
            int? lastOcclusion;
            Color lastPaper,lastEdge;
            Point lastPosition;
            public ScheduleShell(float zoom) {
                this.zoom=zoom;
                pad=(int)Math.Ceiling(SatelliteLook.ShadowPad*zoom);
                FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
                StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams {
                get {
                    var cp=base.CreateParams;
                    cp.ExStyle|=Layered|SatellitePassThrough|0x08000080;
                    return cp;
                }
            }
            protected override void WndProc(ref Message m) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x0084) { m.Result=new IntPtr(-1); return; }
                base.WndProc(ref m);
            }
            public bool Prepare(Size body) {
                var size=new Size(body.Width+2*pad,body.Height+2*pad);
                if(layer!=null && ClientSize==size) return layer.Available;
                if(layer!=null) layer.Dispose();
                ClientSize=size;
                lastAlpha=-1;
                layer=new CapsuleLayer(size);
                return layer.Available;
            }
            public bool Present(Form owner,Point position,Size body,Region content,Color paper,Color edge,float opacity,
                int? occlusion,int direction) {
                int alpha=(int)(opacity*255);
                bool changed=alpha!=lastAlpha || paper!=lastPaper || edge!=lastEdge ||
                    occlusion!=lastOcclusion || direction!=lastDirection;
                if(changed) {
                    PaintEdge(body,content,paper,edge,alpha/255f,occlusion,direction);
                    lastAlpha=alpha; lastPaper=paper; lastEdge=edge;
                    lastOcclusion=occlusion; lastDirection=direction;
                }
                var target=new Point(position.X-pad,position.Y-pad);
                if(Visible && target==lastPosition)
                    return !changed || layer.Present(Handle,ClientRectangle);
                if(!Visible) Location=target;
                if(!layer.Present(Handle,target)) return false;
                lastPosition=target;
                if(!Visible) Show(owner);
                return true;
            }
            void PaintEdge(Size body,Region content,Color paper,Color edge,float opacity,int? occlusion,int direction) {
                var g=layer.Graphics;
                g.ResetClip();
                g.CompositingMode=CompositingMode.SourceOver;
                g.Clear(Color.Transparent);
                SatelliteLook.Setup(g,zoom);
                var face=new RectangleF(pad/zoom,pad/zoom,body.Width/zoom,body.Height/zoom);
                using(var outline=Rounded(face,PanelCorner))
                using(var fill=new SolidBrush(Alpha(paper,opacity)))
                using(var rim=new Pen(Alpha(edge,.78f*opacity),1/zoom)) {
                    using(var soft=new Pen(Color.FromArgb((int)(10*opacity),10,16,22),7))
                    using(var shade=new Pen(Color.FromArgb((int)(15*opacity),10,16,22),3.5f)) {
                        g.DrawPath(soft,outline); g.DrawPath(shade,outline);
                    }
                    g.FillPath(fill,outline);
                    using(var halo=new Pen(Alpha(edge,.10f*opacity),5.6f))
                    using(var bleed=new Pen(Alpha(edge,.15f*opacity),2.7f)) {
                        g.DrawPath(halo,outline); g.DrawPath(bleed,outline);
                    }
                    g.DrawPath(rim,outline);
                }
                g.ResetTransform();
                g.SmoothingMode=SmoothingMode.None;
                g.PixelOffsetMode=PixelOffsetMode.None;
                g.CompositingMode=CompositingMode.SourceCopy;
                // Use the input window's exact mask so paper opacity is applied once across the join.
                using(var cut=content.Clone()) {
                    cut.Translate(pad,pad);
                    g.FillRegion(Brushes.Transparent,cut);
                }
                if(occlusion.HasValue) {
                    int line=Math.Max(0,Math.Min(ClientSize.Height,pad+occlusion.Value));
                    int top=direction>0?0:line;
                    int bottom=direction>0?line:ClientSize.Height;
                    if(bottom>top) g.FillRectangle(Brushes.Transparent,0,top,ClientSize.Width,bottom-top);
                }
            }
            protected override void Dispose(bool disposing) {
                if(disposing && layer!=null) { layer.Dispose(); layer=null; }
                base.Dispose(disposing);
            }
        }

        sealed class DeadlineInput : MaskedTextBox
        {
            public DeadlineInput() {
                Culture=CultureInfo.InvariantCulture;
                Mask=@"00\:00";
                PromptChar=' ';
                TextMaskFormat=MaskFormat.IncludePromptAndLiterals;
                InsertKeyMode=InsertKeyMode.Overwrite;
                TextAlign=HorizontalAlignment.Center;
                AccessibleName="今日截止时间，24 小时制";
            }
            protected override void WndProc(ref Message m) {
                bool hourDigit=false;
                if(m.Msg==0x0102) {
                    int key=m.WParam.ToInt32();
                    if(key=='：') { key=':'; m.WParam=new IntPtr(key); }
                    if(key==':' && SelectionStart==1 && SelectionLength==0) {
                        string value=Text;
                        if(value.Length==5 && value[0]>='0' && value[0]<='9') {
                            Text="0"+value[0]+value.Substring(2);
                            Select(3,0);
                            return;
                        }
                    }
                    hourDigit=key>='0' && key<='9' && SelectionStart<2;
                }
                base.WndProc(ref m);
                if(hourDigit && SelectionStart==2) Select(3,0);
            }
        }

        sealed class ScheduleButton : Button
        {
            readonly bool primary;
            Color ink,accent;
            bool hover,pressed;
            public bool Selected { get; set; }
            public ScheduleButton(bool primary) {
                this.primary=primary;
                FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
                Cursor=Cursors.Hand; UseVisualStyleBackColor=false;
            }
            public void SetColors(Color ink,Color accent) {
                if(this.ink==ink && this.accent==accent) return;
                this.ink=ink; this.accent=accent;
                Invalidate();
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=pressed=false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed=true; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics; g.Clear(Parent.BackColor); g.SmoothingMode=SmoothingMode.AntiAlias;
                var rect=new RectangleF(.6f,.6f,Width-1.2f,Height-1.2f);
                int fill=pressed?75:hover?46:primary?36:Selected?30:0;
                if(fill>0 || Focused) using(var path=Rounded(rect,Math.Min(rect.Width,rect.Height)*.46f)) {
                    using(var activeInk=new SolidBrush(Color.FromArgb(fill,accent))) g.FillPath(activeInk,path);
                    if(Focused || primary)
                        using(var edge=new Pen(Focused?accent:Color.FromArgb(100,accent),1)) g.DrawPath(edge,path);
                }
                TextRenderer.DrawText(g,Text,Font,ClientRectangle,primary || Selected?accent:ink,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
            }
        }
    }
}
