using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int SatelliteLimit=3;
    readonly List<Satellite> satellites=new List<Satellite>();
    bool satelliteHover;

    static bool SatelliteHit(Point p) {
        return p.Y>=0 && p.Y<Header && p.X>=W-82 && p.X<W-45;
    }
    string SatelliteHelp() { return "游离卫星 · "+satellites.Count+" / "+SatelliteLimit; }
    void DrawSatelliteButton(Graphics g,float mid) {
        if(satelliteHover) {
            using(var shape=Rounded(new RectangleF(W-82,mid-15,31,30),9))
            using(var fill=new SolidBrush(Color.FromArgb(21,LineColor))) g.FillPath(fill,shape);
        }
        var state=g.Save();
        g.TranslateTransform(W-66,mid); g.RotateTransform(-38);
        using(var pen=new Pen(satellites.Count==SatelliteLimit?Muted:Ice,1.2f)) {
            pen.LineJoin=LineJoin.Round; pen.StartCap=pen.EndCap=LineCap.Round;
            g.DrawRectangle(pen,-3,-3,6,6);
            g.DrawRectangle(pen,-10,-2,5,4); g.DrawRectangle(pen,5,-2,5,4);
            g.DrawLine(pen,-5,0,-3,0); g.DrawLine(pen,3,0,5,0);
            g.DrawLine(pen,0,3,0,6); g.DrawArc(pen,-3,3,6,6,26,128);
        }
        g.Restore(state);
    }
    void CreateSatellite() {
        if(satellites.Count>=SatelliteLimit) { Notify("最多同时显示 3 个游离卫星。"); return; }
        tip.Hide(this);
        string message;
        using(var dialog=new Form {
            Text="创建游离卫星", ClientSize=new Size(340,145), AutoScaleMode=AutoScaleMode.Dpi,
            FormBorderStyle=FormBorderStyle.FixedDialog, MinimizeBox=false, MaximizeBox=false,
            ShowInTaskbar=false, StartPosition=FormStartPosition.CenterScreen, TopMost=true,
            BackColor=PanelColor, ForeColor=Ink, Font=new Font("Microsoft YaHei UI",10)
        }) {
            var label=new Label { Text="始终显示在屏幕上的提示", AutoSize=true, Location=new Point(16,15) };
            var input=new TextBox { Location=new Point(16,43), Width=308, MaxLength=60,
                BackColor=PanelColor, ForeColor=Ink, AccessibleName="提示内容" };
            var add=new Button { Text="创建", Location=new Point(246,95), Size=new Size(78,32),
                Enabled=false, DialogResult=DialogResult.OK };
            var cancel=new Button { Text="取消", Location=new Point(159,95), Size=new Size(78,32),
                DialogResult=DialogResult.Cancel };
            input.TextChanged+=delegate { add.Enabled=!string.IsNullOrWhiteSpace(input.Text); };
            dialog.Controls.AddRange(new Control[]{label,input,add,cancel});
            dialog.AcceptButton=add; dialog.CancelButton=cancel; dialog.ActiveControl=input;
            if(dialog.ShowDialog()!=DialogResult.OK) return;
            message=input.Text.Trim();
        }
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        var satellite=new Satellite(this,message);
        satellite.Place(work);
        satellites.Add(satellite);
        satellite.FormClosed+=delegate { satellites.Remove(satellite); Invalidate(); };
        satellite.Show(); Invalidate();
    }
    void RefreshSatellites() { foreach(var satellite in satellites) satellite.Invalidate(); }
    void CloseSatellites() { foreach(var satellite in satellites.ToArray()) satellite.Close(); }

    sealed class Satellite : Form
    {
        readonly Shelf shelf;
        readonly string message;
        readonly Timer frames=new Timer { Interval=16 };
        readonly Stopwatch animation=new Stopwatch();
        readonly Queue<long> taps=new Queue<long>();
        readonly ToolTip anchorHelp=new ToolTip();
        const int ParticleMargin=12, AnchorWidth=31, ClicksToDismiss=4, TapWindowMs=750;
        Point down,windowStart;
        bool pressed,anchorPressed,moved,anchorHover;
        float zoom=1;
        Bitmap burstSurface;

        public Satellite(Shelf shelf,string message) {
            this.shelf=shelf; this.message=message; Text="Orbit 游离卫星";
            AccessibleName=message;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
            TopMost=true; StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            frames.Tick+=delegate { if(animation.ElapsedMilliseconds>=340) Close(); else PresentBubbles(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var cp=base.CreateParams; cp.ExStyle|=0x08000080; return cp; }
        }
        RectangleF Pill {
            get { return new RectangleF(ParticleMargin,ParticleMargin,Width/zoom-ParticleMargin*2,Height/zoom-ParticleMargin*2); }
        }
        public void Place(Rectangle work) {
            zoom=shelf.scale;
            int maxWidth=Math.Min(320,(int)(work.Width/zoom)-ParticleMargin*2-24);
            using(var font=new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel)) {
                int width=Math.Min(maxWidth,Math.Max(132,TextRenderer.MeasureText(message,font).Width+AnchorWidth+18));
                int textWidth=width-AnchorWidth-15;
                var measured=TextRenderer.MeasureText(message,font,new Size(textWidth,int.MaxValue),
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPadding);
                ClientSize=new Size((int)Math.Ceiling((width+ParticleMargin*2)*zoom),
                    (int)Math.Ceiling((Math.Max(38,measured.Height+18)+ParticleMargin*2)*zoom));
            }
            var origin=new Point(work.Left+(int)(16*zoom),work.Top+(int)(12*zoom));
            var candidate=new Rectangle(origin,Size);
            for(int i=0;i<shelf.satellites.Count;i++) {
                var overlap=shelf.satellites.Find(other=>candidate.IntersectsWith(other.Bounds));
                if(overlap==null) break;
                candidate.Y=overlap.Bottom+(int)(4*zoom);
            }
            Location=ClampLocation(candidate.Location);
            SetShape();
        }
        Point ClampLocation(Point position) {
            var monitor=Screen.FromPoint(new Point(position.X+Width/2,position.Y+Height/2)).WorkingArea;
            return new Point(Math.Max(monitor.Left,Math.Min(monitor.Right-Width,position.X)),
                Math.Max(monitor.Top,Math.Min(monitor.Bottom-Height,position.Y)));
        }
        void SetShape() {
            var rect=Pill;
            rect.X*=zoom; rect.Y*=zoom; rect.Width*=zoom; rect.Height*=zoom;
            using(var outline=Rounded(rect,Math.Min(rect.Height/2,20*zoom))) {
                var old=Region; Region=new Region(outline); if(old!=null) old.Dispose();
            }
        }
        bool OverAnchor(Point location) { return location.X/zoom<Pill.Left+AnchorWidth; }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left || animation.IsRunning) return;
            down=Cursor.Position; windowStart=Location; pressed=true; moved=false;
            anchorPressed=OverAnchor(e.Location); Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(pressed) {
                var delta=(Size)Cursor.Position-(Size)down;
                if(!moved && Math.Abs(delta.Width)+Math.Abs(delta.Height)<SystemInformation.DragSize.Width) return;
                moved=true; taps.Clear();
                if(anchorPressed) Location=ClampLocation(windowStart+delta);
                return;
            }
            bool over=OverAnchor(e.Location);
            if(over==anchorHover) return;
            anchorHover=over; Cursor=over?Cursors.SizeAll:Cursors.Default;
            anchorHelp.SetToolTip(this,over?"拖动锚点移动卫星":null);
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e); anchorHover=false; Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e); if(!Capture) pressed=false;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left || !pressed) return;
            if(moved && anchorPressed) Location=ClampLocation(windowStart+((Size)Cursor.Position-(Size)down));
            pressed=false; Capture=false;
            if(moved || !ClientRectangle.Contains(e.Location)) return;
            long now=Stopwatch.GetTimestamp();
            while(taps.Count>0 && now-taps.Peek()>Stopwatch.Frequency*TapWindowMs/1000) taps.Dequeue();
            taps.Enqueue(now);
            if(taps.Count<ClicksToDismiss) return;
            if(!SystemInformation.IsMenuAnimationEnabled) { Close(); return; }
            anchorHelp.Hide(this);
            var old=Region; Region=null; if(old!=null) old.Dispose();
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
            burstSurface=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            animation.Start(); PresentBubbles();
            if(!IsDisposed) frames.Start();
        }
        protected override void OnPaintBackground(PaintEventArgs e) {
            if(!animation.IsRunning) e.Graphics.Clear(shelf.PanelColor);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.ScaleTransform(zoom,zoom); g.SmoothingMode=SmoothingMode.AntiAlias;
            if(animation.IsRunning) return;
            var rect=Pill;
            float mid=rect.Top+rect.Height/2;
            using(var outline=Rounded(rect,Math.Min(rect.Height/2,20)))
            using(var fill=new SolidBrush(shelf.PanelColor))
            using(var edge=new Pen(Color.FromArgb(90,shelf.Muted),1/zoom)) { g.FillPath(fill,outline); g.DrawPath(edge,outline); }
            using(var dots=new SolidBrush(anchorHover?shelf.Ice:shelf.Muted))
                for(int col=0;col<2;col++) for(int row=0;row<3;row++)
                    g.FillEllipse(dots,rect.Left+12+col*4,mid-5+row*4,2,2);
            using(var divider=new Pen(Color.FromArgb(42,shelf.Muted),1/zoom))
                g.DrawLine(divider,rect.Left+AnchorWidth-5,mid-7,rect.Left+AnchorWidth-5,mid+7);
            using(var font=new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(shelf.Ink))
            using(var format=new StringFormat { LineAlignment=StringAlignment.Center })
                g.DrawString(message,font,brush,new RectangleF(rect.X+AnchorWidth,rect.Y+4,
                    rect.Width-AnchorWidth-13,rect.Height-8),format);
        }
        void PresentBubbles() {
            using(var g=Graphics.FromImage(burstSurface)) {
                g.Clear(Color.Transparent);
                g.ScaleTransform(zoom,zoom); g.SmoothingMode=SmoothingMode.AntiAlias;
                DrawBubbles(g);
            }
            var data=burstSurface.LockBits(ClientRectangle,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            bool ok;
            try { ok=PresentSurface(Handle,Width,Height,data.Scan0,data.Stride); }
            finally { burstSurface.UnlockBits(data); }
            if(!ok) Close();
        }
        void DrawBubbles(Graphics g) {
            var rect=Pill;
            float t=Math.Min(1,animation.ElapsedMilliseconds/340f);
            float fade=(1-t)*(1-t);
            using(var edge=new Pen(Color.FromArgb((int)(220*fade),shelf.Ice),1.35f))
            using(var fill=new SolidBrush(Color.FromArgb((int)(120*fade),shelf.Ice))) {
                for(int i=0;i<16;i++) {
                    float x=rect.Left+(i+.5f)*rect.Width/16+(i%3-1)*8*t;
                    float y=rect.Top+rect.Height/2+(i%2==0?-1:1)*(4+t*rect.Height*.4f);
                    float r=(3+i%4)*(1+.55f*t);
                    g.FillEllipse(fill,x-r,y-r,r*2,r*2); g.DrawEllipse(edge,x-r,y-r,r*2,r*2);
                }
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { frames.Dispose(); anchorHelp.Dispose(); if(burstSurface!=null) burstSurface.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
