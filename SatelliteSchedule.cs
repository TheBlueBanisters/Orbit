using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

sealed partial class Shelf
{
    enum SatelliteTaskMode { Reminder, Timer, Deadline }

    sealed class SatelliteSchedule
    {
        public SatelliteTaskMode Mode { get; private set; }
        public DateTimeOffset End { get; private set; }
        public bool Running { get { return End!=default(DateTimeOffset) && !finished; } }
        public bool Finished { get { return finished; } }
        DateTimeOffset start,deadline;
        int minutes;
        bool finished;

        public string DraftLabel {
            get {
                if(Mode==SatelliteTaskMode.Timer) return minutes>0?TimerLabel(minutes):"定时";
                if(Mode==SatelliteTaskMode.Deadline)
                    return deadline==default(DateTimeOffset)?"今日截止":"截止 "+deadline.ToString("HH:mm",CultureInfo.InvariantCulture);
                return null;
            }
        }

        public void Next() {
            Mode=(SatelliteTaskMode)(((int)Mode+1)%3);
            End=deadline=default(DateTimeOffset);
            minutes=0;
            finished=false;
        }
        public void ChooseTimer(int duration) {
            Mode=SatelliteTaskMode.Timer;
            minutes=duration;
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
            DateTimeOffset selected;
            string error=ValidateDeadline(text,now,zone,out selected);
            if(error==null) { Mode=SatelliteTaskMode.Deadline; deadline=selected; }
            return error;
        }
        public bool DeadlinePassed(DateTimeOffset now) {
            return Mode==SatelliteTaskMode.Deadline && deadline!=default(DateTimeOffset) &&
                (deadline<=now || deadline.Date!=now.Date);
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

    sealed class DeadlineRim : IDisposable
    {
        readonly GraphicsPath track=new GraphicsPath(), fill=new GraphicsPath();
        readonly PointF[] points;
        readonly float[] distances;
        readonly float perimeter;
        float last=-1;

        public DeadlineRim(RectangleF rim,float r) {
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
                if(t>0) fill.AddLine(a,new PointF(Mix(a.X,b.X,t),Mix(a.Y,b.Y,t)));
                break;
            }
        }
        public void Paint(Graphics g,Color tone,float daylight,float amount,float opacity) {
            if(opacity<.005f) return;
            var ink=SatelliteLook.StatusInk(tone,daylight);
            var light=SatelliteLook.OrbitColor(tone);
            var stroke=Color.FromArgb((ink.R+light.R)/2,(ink.G+light.G)/2,(ink.B+light.B)/2);
            using(var basePen=new Pen(Alpha(ink,.27f*opacity),1.15f)) g.DrawPath(basePen,track);
            if(amount<=0) return;
            SetFill(amount);
            var path=amount>=.999f?track:fill;
            using(var halo=new Pen(Alpha(light,.20f*opacity),4.5f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
            using(var center=new Pen(Alpha(stroke,.98f*opacity),1.7f) { StartCap=LineCap.Round,EndCap=LineCap.Round }) {
                g.DrawPath(halo,path); g.DrawPath(center,path);
            }
        }
        public void Dispose() { track.Dispose(); fill.Dispose(); }
    }

    sealed class SatelliteScheduleEditor : Form
    {
        const int LogicalWidth=306;
        const float DeadlineRow=14, DurationRow=36, ControlHeight=24;
        const float FieldX=176, FieldWidth=70, ConfirmX=253, ConfirmWidth=41;
        const float PresetX=117, PresetWidth=56, PresetPitch=61;
        static readonly int[] Minutes={30,90,120};
        readonly Shelf shelf;
        readonly Color tone;
        readonly float scale;
        readonly Font ui,clock;
        readonly Label title=new Label(), hint=new Label();
        readonly TextBox time=new TextBox();
        readonly ScheduleButton[] presets=new ScheduleButton[Minutes.Length];
        readonly ScheduleButton confirm=new ScheduleButton(true);
        readonly Timer frames=new Timer { Interval=16 };
        readonly Stopwatch elapsed=new Stopwatch();
        readonly Action<int> selectTimer;
        readonly Func<string,string> setDeadline;
        readonly Action dismissed;
        Point resting;
        int direction;
        double from;
        bool open,error;
        SatelliteTaskMode mode;
        Color fieldColor;

        public SatelliteScheduleEditor(Shelf shelf,Color tone,float scale,Action<int> selectTimer,
            Func<string,string> setDeadline,Action dismissed) {
            this.shelf=shelf; this.tone=tone; this.scale=scale;
            this.selectTimer=selectTimer; this.setDeadline=setDeadline; this.dismissed=dismissed;
            ui=new Font("Microsoft YaHei UI",12*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            clock=new Font("Segoe UI",14.5f*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            Text="Orbit 卫星任务";
            FormBorderStyle=FormBorderStyle.None; StartPosition=FormStartPosition.Manual; TopMost=true;
            ShowInTaskbar=false; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            Font=ui;
            title.TextAlign=ContentAlignment.MiddleLeft; title.TabStop=false;
            hint.TextAlign=ContentAlignment.MiddleLeft; hint.TabStop=false; hint.AutoEllipsis=true;
            time.BorderStyle=BorderStyle.None; time.Font=clock; time.TextAlign=HorizontalAlignment.Center;
            time.ImeMode=ImeMode.Disable;
            time.MaxLength=16;
            time.GotFocus+=delegate { Invalidate(); };
            time.LostFocus+=delegate { Invalidate(); };
            time.TextChanged+=delegate { if(error) DisplayHint(null); };
            confirm.Text="确定"; confirm.Click+=delegate { Submit(); };
            Controls.AddRange(new Control[]{title,hint,time,confirm});
            for(int i=0;i<Minutes.Length;i++) {
                int duration=Minutes[i];
                var button=new ScheduleButton(false) {
                    Text=duration+" 分钟", AccessibleName=duration+" 分钟", TabIndex=i
                };
                button.Click+=delegate { if(open) this.selectTimer(duration); };
                presets[i]=button;
                Controls.Add(button);
            }
            frames.Tick+=delegate { PaintEntrance(); };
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
        float EditRow { get { return Deadline?DeadlineRow:DurationRow; } }
        void DisplayHint(string failure) {
            error=failure!=null;
            hint.Text=failure??(Deadline?"24 小时制  ·  仅限今天":"自定义时长  ·  分钟或 时:分");
            time.AccessibleDescription=failure;
            ApplyTheme();
        }
        void Submit() {
            if(!open) return;
            if(Deadline) {
                string failure=setDeadline(time.Text);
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
            DisplayHint(failure); time.Focus();
        }
        public void Open(Form owner,SatelliteSchedule schedule,RectangleF anchor) {
            bool wasOpen=Visible;
            open=true;
            mode=schedule.Mode==SatelliteTaskMode.Reminder?SatelliteTaskMode.Timer:schedule.Mode;
            bool deadline=Deadline;
            string selected=deadline?schedule.DeadlineEntry(DateTimeOffset.Now):schedule.TimerEntry;
            SuspendLayout();
            ClientSize=new Size(Pixels(LogicalWidth),Pixels(deadline?52:68));
            var border=new RectangleF(0,0,ClientSize.Width,ClientSize.Height);
            using(var shape=Rounded(border,10*scale)) Region=new Region(shape);
            title.Text=deadline?"今日截止":"定时任务";
            title.Bounds=Row(31,deadline?6:7,82,24);
            hint.Bounds=deadline?Row(31,27,FieldX-36,17):Row(15,EditRow,FieldX-21,ControlHeight);
            var edit=Row(FieldX,EditRow,FieldWidth,ControlHeight);
            int height=time.PreferredHeight;
            time.Bounds=new Rectangle(edit.Left+Pixels(6),edit.Top+(edit.Height-height)/2,edit.Width-Pixels(12),height);
            confirm.Bounds=Row(ConfirmX,EditRow,ConfirmWidth,ControlHeight);
            time.TabIndex=deadline?0:presets.Length;
            confirm.TabIndex=time.TabIndex+1;
            time.AccessibleName=deadline?"今日截止时间，24 小时制":"自定义时长，分钟数或小时冒号分钟";
            error=false;
            time.Text=selected;
            for(int i=0;i<presets.Length;i++) {
                presets[i].Bounds=Row(PresetX+i*PresetPitch,8,PresetWidth,22);
                presets[i].Selected=!deadline && selected==Minutes[i].ToString(CultureInfo.InvariantCulture);
                presets[i].Visible=!deadline;
            }
            AcceptButton=confirm;
            ActiveControl=time;
            ResumeLayout(false);
            DisplayHint(null);
            if(deadline && selected.Length==0) hint.Text="今天已无可选时间";
            Follow(anchor);
            bool animate=SystemInformation.IsMenuAnimationEnabled;
            from=wasOpen?Math.Min(Opacity,.72):.15;
            Opacity=animate?from:1;
            if(!wasOpen) Show(owner);
            time.Select(time.TextLength,0);
            if(animate) { elapsed.Restart(); frames.Start(); PaintEntrance(); }
            else { frames.Stop(); Location=resting; }
        }
        public void Follow(RectangleF face) {
            if(!open) return;
            var bounds=Rectangle.Round(face);
            var work=Screen.FromRectangle(bounds).WorkingArea;
            int gap=Pixels(7);
            direction=bounds.Bottom+gap+Height<=work.Bottom?1:-1;
            int y=direction>0?bounds.Bottom+gap:bounds.Top-gap-Height;
            int x=(int)Math.Round(face.Left+(face.Width-Width)*.5f);
            resting=PositionInside(new Point(x,y),work,Size);
            if(!frames.Enabled) Location=resting;
        }
        public void Dismiss(bool animate) {
            if(!open && animate) return;
            open=false;
            if(!Visible) return;
            if(animate && SystemInformation.IsMenuAnimationEnabled) {
                from=Opacity; elapsed.Restart(); frames.Start();
            } else { frames.Stop(); Hide(); }
        }
        void PaintEntrance() {
            float t=Fraction(elapsed.ElapsedMilliseconds/(open?175f:125f));
            float eased=open?1-(1-t)*(1-t)*(1-t):Smooth(t);
            Opacity=Mix((float)from,open?1:.06f,eased);
            int offset=Pixels((float)(1-Opacity)*6);
            Location=new Point(resting.X,resting.Y-direction*offset);
            if(t<1) return;
            frames.Stop();
            if(!open) Hide();
        }
        public void ApplyTheme() {
            BackColor=shelf.ThemeColor(0x252a31,0xf2f6f8);
            fieldColor=shelf.ThemeColor(0x2d333b,0xfcfdff);
            ForeColor=shelf.Ink; title.ForeColor=shelf.Ink;
            hint.ForeColor=error?shelf.ThemeColor(0xf1a8a2,0x9c3934):shelf.Muted;
            time.BackColor=fieldColor; time.ForeColor=shelf.Ink;
            Color accent=SatelliteLook.StatusInk(tone,shelf.daylight);
            foreach(var button in presets) button.SetColors(shelf.Ink,accent);
            confirm.SetColors(shelf.Ink,accent);
            Invalidate();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys data) {
            if(data==Keys.Escape) { dismissed(); return true; }
            return base.ProcessCmdKey(ref msg,data);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics; SatelliteLook.Setup(g,scale);
            var frame=new RectangleF(.5f/scale,.5f/scale,(Width-1)/scale,(Height-1)/scale);
            using(var shell=Rounded(frame,10))
            using(var edge=new Pen(Color.FromArgb(54,shelf.Muted),1/scale)) g.DrawPath(edge,shell);
            Color accent=SatelliteLook.StatusInk(tone,shelf.daylight);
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
            using(var box=Rounded(new RectangleF(FieldX,EditRow,FieldWidth,ControlHeight),6))
            using(var interior=new SolidBrush(fieldColor))
            using(var edge=new Pen(error?hint.ForeColor:time.Focused?accent:Color.FromArgb(65,shelf.Muted),1/scale)) {
                g.FillPath(interior,box); g.DrawPath(edge,box);
            }
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing) { frames.Dispose(); ui.Dispose(); clock.Dispose(); }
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
                if(fill>0 || Focused) using(var path=Rounded(rect,Math.Min(7,Height*.24f))) {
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
