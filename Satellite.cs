using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed partial class Shelf
{
    const int SatelliteLimit=3;
    const int SatelliteButtonCenter=W-66;
    readonly List<Satellite> satellites=new List<Satellite>();
    SatelliteComposer composer;
    SatelliteFlight satelliteFlight;
    bool satelliteHover;

    static bool SatelliteHit(Point p) {
        return p.Y>=0 && p.Y<Header && p.X>=W-82 && p.X<W-45;
    }
    string SatelliteHelp() { return "创建游离卫星 · "+satellites.Count+" / "+SatelliteLimit; }
    void DrawSatelliteButton(Graphics g,float mid) {
        if(satelliteHover) {
            using(var shape=Rounded(new RectangleF(W-82,mid-15,31,30),9))
            using(var fill=new SolidBrush(Color.FromArgb(21,LineColor))) g.FillPath(fill,shape);
        }
        DrawMoonMark(g,new PointF(SatelliteButtonCenter,mid),.86f,satellites.Count==SatelliteLimit?Muted:Ice);
    }
    static void DrawMoonMark(Graphics g,PointF center,float size,Color color) {
        var state=g.Save();
        g.TranslateTransform(center.X,center.Y); g.ScaleTransform(size,size); g.RotateTransform(-31);
        using(var stroke=new Pen(color,1.4f))
        using(var moon=new SolidBrush(color)) {
            stroke.StartCap=stroke.EndCap=LineCap.Round;
            g.DrawEllipse(stroke,-5.8f,-5.8f,11.6f,11.6f);
            g.DrawArc(stroke,-11,-4.2f,22,8.4f,9,176);
            g.DrawArc(stroke,-11,-4.2f,22,8.4f,188,47);
            g.DrawArc(stroke,-11,-4.2f,22,8.4f,315,23);
            g.FillEllipse(moon,8.1f,-4.3f,3.8f,3.8f);
        }
        g.Restore(state);
    }
    void CreateSatellite() {
        if(satelliteFlight!=null) return;
        if(composer!=null) { composer.Activate(); return; }
        if(satellites.Count>=SatelliteLimit) { Notify("最多同时显示 3 个游离卫星。"); return; }
        tip.Hide(this);
        var source=PointToScreen(new Point((int)Math.Round(SatelliteButtonCenter*scale),
            (int)Math.Round(HeaderCenter(composition?ShadowInset:0)*scale)));
        var work=Screen.FromPoint(source).WorkingArea;
        var draft=new SatelliteComposer(this,work,scale);
        composer=draft;
        draft.FormClosed+=delegate { if(composer==draft) composer=null; };
        const int SeedDiameter=28,SeedSeam=4;
        var seed=Centered(new SizeF((SeedDiameter+SeedSeam)*draft.Zoom,SeedDiameter*draft.Zoom),source);
        FlySatellite(seed,draft.FaceOnScreen,draft.Zoom,null,draft.Open);
    }
    void PublishSatellite(SatelliteComposer draft,string message) {
        var from=draft.FaceOnScreen;
        var work=Screen.FromRectangle(draft.Bounds).WorkingArea;
        var satellite=new Satellite(this,message);
        satellite.Place(work,draft.Zoom,Point.Round(Center(from)));
        satellites.Add(satellite);
        satellite.FormClosed+=delegate { satellites.Remove(satellite); Invalidate(); };
        FlySatellite(from,satellite.FaceOnScreen,draft.Zoom,satellite,satellite.Show);
        draft.Close();
        Invalidate();
    }
    void FlySatellite(RectangleF from,RectangleF to,float zoom,Satellite satellite,Action finish) {
        if(!SystemInformation.IsMenuAnimationEnabled) { finish(); return; }
        var flight=new SatelliteFlight(this,from,to,zoom,satellite);
        satelliteFlight=flight;
        flight.Start(delegate { satelliteFlight=null; finish(); });
    }
    static RectangleF Centered(SizeF size,PointF center) {
        return new RectangleF(center.X-size.Width/2,center.Y-size.Height/2,size.Width,size.Height);
    }
    void RefreshSatellites() {
        if(composer!=null) composer.UpdateColors();
        foreach(var satellite in satellites) satellite.RefreshSurface();
    }
    void CloseSatellites() {
        if(satelliteFlight!=null) satelliteFlight.Dispose();
        if(composer!=null) composer.Dispose();
        foreach(var satellite in satellites.ToArray()) {
            if(satellite.Visible) satellite.Close();
            else satellite.Dispose();
        }
    }

    sealed class Satellite : Form
    {
        const int MarginX=18,ClicksToDismiss=4,TapWindowMs=750,BurstMs=340;
        const float OrbitTilt=-22;
        const float RevolutionMs=4600;
        readonly Shelf shelf;
        readonly string message;
        readonly Timer frames=new Timer { Interval=16 };
        readonly Stopwatch orbit=new Stopwatch();
        readonly Stopwatch burst=new Stopwatch();
        readonly Queue<long> taps=new Queue<long>();
        readonly ToolTip anchorHelp=new ToolTip();
        Point down,windowStart;
        bool pressed,anchorPressed,moved,anchorHover;
        float zoom=1;
        RectangleF face;
        SizeF textSize;
        CapsuleLayer layer;

        public Satellite(Shelf shelf,string message) {
            this.shelf=shelf; this.message=message; Text="Orbit 游离卫星"; AccessibleName=message;
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
            TopMost=true; StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None; DoubleBuffered=true;
            frames.Tick+=delegate {
                if(burst.ElapsedMilliseconds>=BurstMs) Close();
                else RefreshSurface();
            };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var cp=base.CreateParams; cp.ExStyle|=0x08000080; return cp; }
        }
        public RectangleF FaceOnScreen {
            get { return new RectangleF(Left+face.Left*zoom,Top+face.Top*zoom,face.Width*zoom,face.Height*zoom); }
        }
        public void Place(Rectangle work,float scale,Point center) {
            zoom=scale;
            int maxWidth=Math.Min(268,Math.Max(90,(int)(work.Width/zoom)-128));
            int middleWidth,faceHeight;
            using(var measure=Graphics.FromHwnd(IntPtr.Zero)) {
                float text=measure.MeasureString(message,SatelliteFont).Width;
                middleWidth=(int)Math.Ceiling(Math.Min(maxWidth,Math.Max(112,text+24)));
                textSize=measure.MeasureString(message,SatelliteFont,middleWidth-24);
                faceHeight=(int)Math.Ceiling(Math.Max(43,textSize.Height+22));
            }
            float faceWidth=middleWidth+2*CapsuleParts.RailWidth(faceHeight);
            int verticalMargin=(int)Math.Ceiling(OrbitHeight(faceWidth,faceHeight)/2-faceHeight/2);
            face=new RectangleF(MarginX,verticalMargin,faceWidth,faceHeight);
            ClientSize=new Size((int)Math.Ceiling((faceWidth+MarginX*2)*zoom),
                (int)Math.Ceiling((faceHeight+verticalMargin*2)*zoom));
            int x=center.X-Width/2, y=center.Y-Height/2-(int)(52*zoom);
            Location=ClampLocation(new Point(x,y),work);
            int stride=(int)Math.Ceiling((faceHeight+2*verticalMargin+5)*zoom);
            for(int i=0;i<=shelf.satellites.Count*2;i++) {
                int step=(i+1)/2*(i%2==0?1:-1);
                var target=ClampLocation(new Point(x,y+step*stride),work);
                var candidate=FaceOnScreen; candidate.Offset(target.X-Left,target.Y-Top);
                candidate.Inflate(4*zoom,13*zoom);
                if(!shelf.satellites.Exists(other=>other.FaceOnScreen.IntersectsWith(candidate))) {
                    Location=target; break;
                }
            }
            layer=new CapsuleLayer(ClientSize);
            if(layer.Available) SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)|Layered);
            else Region=CapsuleMask(new CapsuleParts(face),zoom);
        }
        public static float OrbitHeight(float width,float height) {
            double angle=OrbitTilt*Math.PI/180;
            double x=(width/2+11)*Math.Sin(angle),y=(height*.61f+8)*Math.Cos(angle);
            return (float)(Math.Sqrt(x*x+y*y)*2+14);
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            if(layer.Available && SystemInformation.IsMenuAnimationEnabled) {
                orbit.Start();
                frames.Start();
            }
            RefreshSurface();
        }
        Point ClampLocation(Point position) {
            var monitor=Screen.FromPoint(new Point(position.X+Width/2,position.Y+Height/2)).WorkingArea;
            return ClampLocation(position,monitor);
        }
        Point ClampLocation(Point position,Rectangle monitor) {
            // Keep the readable capsule on-screen. Its diffuse halo can reach an edge.
            int left=(int)Math.Floor(face.Left*zoom), top=(int)Math.Floor(face.Top*zoom);
            return new Point(Math.Max(monitor.Left-left,Math.Min(monitor.Right-Width+left,position.X)),
                Math.Max(monitor.Top-top,Math.Min(monitor.Bottom-Height+top,position.Y)));
        }
        bool OverAnchor(Point location) {
            return new CapsuleParts(face).Left.Contains(location.X/zoom,location.Y/zoom);
        }
        bool OverCapsule(Point location) {
            float x=location.X/zoom,y=location.Y/zoom;
            float radius=face.Height/2;
            float dx=x-Math.Max(face.Left+radius,Math.Min(face.Right-radius,x));
            float dy=y-Center(face).Y;
            return dx*dx+dy*dy<=radius*radius;
        }
        protected override void WndProc(ref Message m) {
            if(layer!=null && layer.Available) {
                if(m.Msg==0x000f) { ValidateRect(m.HWnd,IntPtr.Zero); return; }
                if(m.Msg==0x0084) {
                    long packed=m.LParam.ToInt64();
                    var position=new Point((short)(packed&0xffff),(short)((packed>>16)&0xffff));
                    if(burst.IsRunning || !OverCapsule(PointToClient(position))) { m.Result=new IntPtr(-1); return; }
                }
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left || burst.IsRunning || !OverCapsule(e.Location)) return;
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
            SetAnchorHover(OverAnchor(e.Location));
        }
        void SetAnchorHover(bool over) {
            if(over==anchorHover) return;
            anchorHover=over; Cursor=over?Cursors.SizeAll:Cursors.Default;
            anchorHelp.SetToolTip(this,over?"拖动锚点移动卫星":null);
            RefreshSurface();
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e); SetAnchorHover(false);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e); if(!Capture) pressed=false;
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left || !pressed) return;
            if(moved && anchorPressed) Location=ClampLocation(windowStart+((Size)Cursor.Position-(Size)down));
            pressed=false; Capture=false;
            if(moved || !OverCapsule(e.Location)) return;
            long now=Stopwatch.GetTimestamp();
            while(taps.Count>0 && now-taps.Peek()>Stopwatch.Frequency*TapWindowMs/1000) taps.Dequeue();
            taps.Enqueue(now);
            if(taps.Count<ClicksToDismiss) return;
            if(!SystemInformation.IsMenuAnimationEnabled || !layer.Available) { Close(); return; }
            anchorHelp.Hide(this); burst.Start(); frames.Start(); RefreshSurface();
        }
        public void RefreshSurface() {
            if(!Visible || IsDisposed) return;
            if(!layer.Available) { Invalidate(); return; }
            var g=layer.Graphics;
            g.Clear(Color.Transparent); ConfigureCapsuleGraphics(g,zoom);
            if(burst.IsRunning) DrawBubbles(g);
            else PaintReminder(g,new CapsuleParts(face),(orbit.ElapsedMilliseconds%RevolutionMs)/RevolutionMs,0);
            if(layer.Present(Handle,Location)) return;
            frames.Stop(); layer.Dispose();
            if(burst.IsRunning) { Close(); return; }
            SetWindowLong(Handle,-20,GetWindowLong(Handle,-20)&~Layered);
            Region=CapsuleMask(new CapsuleParts(face),zoom);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            ConfigureCapsuleGraphics(e.Graphics,zoom);
            PaintReminder(e.Graphics,new CapsuleParts(face),0,0);
        }
        public void PaintReminder(Graphics g,CapsuleParts parts,float phase,float confirm) {
            var envelope=parts.Face;
            PaintOrbit(g,envelope,phase,false,1-confirm);
            shelf.PaintCapsule(g,envelope,false,false,zoom);
            PaintEndCaps(g,parts,1-confirm);
            var c=Center(parts.Left);
            if(anchorHover) shelf.PaintActionDisc(g,c,26,0,.08f,false);
            using(var dots=new SolidBrush(Alpha(anchorHover?shelf.Ice:shelf.Muted,1-.75f*confirm)))
                for(int col=0;col<2;col++) for(int row=0;row<3;row++)
                    g.FillEllipse(dots,c.X-3+col*4,c.Y-5+row*4,2,2);
            if(confirm>0) {
                var end=Center(parts.Right);
                shelf.PaintActionDisc(g,end,26,confirm*.94f,0,false);
                PaintCheck(g,end,Alpha(shelf.CapsuleAccentInk,confirm));
            }
            var text=parts.Middle; text.Inflate(-12,-4);
            var clip=g.Save();
            if(text.Width>1 && text.Height>1) {
                float height=Math.Min(text.Height,textSize.Height)+3;
                var keepTextClear=new RectangleF(text.Left-1,Center(text).Y-height/2,
                    Math.Min(text.Width,textSize.Width)+2,height);
                g.SetClip(keepTextClear,CombineMode.Exclude);
            }
            PaintOrbit(g,envelope,phase,true,1-confirm);
            g.Restore(clip);
            if(text.Width>1 && text.Height>1)
                using(var brush=new SolidBrush(shelf.Ink))
                using(var format=new StringFormat { LineAlignment=StringAlignment.Center })
                    g.DrawString(message,SatelliteFont,brush,text,format);
        }
        void PaintEndCaps(Graphics g,CapsuleParts parts,float opacity) {
            if(opacity<=0) return;
            var state=g.Save();
            using(var outline=Rounded(parts.Face,parts.Face.Height/2)) {
                g.SetClip(outline,CombineMode.Intersect);
                var top=Alpha(shelf.ThemeColor(0x678992,0xb4d0d9),.44f*opacity);
                var bottom=Alpha(shelf.ThemeColor(0x46606c,0x99b8c5),.23f*opacity);
                using(var fill=new LinearGradientBrush(parts.Left,top,bottom,LinearGradientMode.Vertical)) {
                    g.FillRectangle(fill,parts.Left);
                    g.FillRectangle(fill,parts.Right);
                }
                var seam=shelf.ThemeColor(0x94bec9,0x769eaa);
                float y=parts.Face.Top, h=parts.Face.Height;
                using(var shading=new LinearGradientBrush(parts.Left,Alpha(seam,0),Alpha(seam,0),LinearGradientMode.Vertical)) {
                    shading.InterpolationColors=new ColorBlend {
                        Positions=new[]{0f,.22f,.78f,1f},
                        Colors=new[]{Alpha(seam,0),Alpha(seam,.46f*opacity),Alpha(seam,.46f*opacity),Alpha(seam,0)}
                    };
                    using(var line=new Pen(shading,1/zoom)) {
                        g.DrawLine(line,parts.Left.Right,y,parts.Left.Right,y+h);
                        g.DrawLine(line,parts.Right.Left,y,parts.Right.Left,y+h);
                    }
                }
            }
            g.Restore(state);
        }
        void PaintOrbit(Graphics g,RectangleF bounds,float phase,bool front,float opacity) {
            if(opacity<.01f) return;
            var state=g.Save();
            var c=Center(bounds);
            g.TranslateTransform(c.X,c.Y); g.RotateTransform(OrbitTilt);
            float rx=bounds.Width/2+11,ry=bounds.Height*.61f+8;
            var ring=new RectangleF(-rx,-ry,2*rx,2*ry);
            var blue=shelf.ThemeColor(0x83c8d9,0x4f91a8);
            var light=shelf.ThemeColor(0xddfaff,0x176b88);
            float depth=(front?1:.60f)*opacity;
            float start=front?0:180;
            using(var halo=new Pen(Alpha(blue,.08f*depth),7))
            using(var glow=new Pen(Alpha(blue,.14f*depth),4.7f))
            using(var band=new Pen(Alpha(blue,.52f*depth),2.15f))
            using(var silk=new Pen(Alpha(light,.24f*depth),.85f)) {
                g.DrawArc(halo,ring,start,180);
                g.DrawArc(glow,ring,start,180);
                g.DrawArc(band,ring,start,180);
                g.DrawArc(silk,ring,start,180);
            }
            // Paint the reflection as one curved sweep with a graded tail.
            float head=(phase*360+28)%360;
            for(int turn=-1;turn<=1;turn++) {
                float end=head+turn*360+13, begin=end-76;
                float visibleStart=Math.Max(begin,start), visibleEnd=Math.Min(end,start+180);
                if(visibleEnd<=visibleStart) continue;
                var p=OrbitPoint(rx,ry,begin);
                var q=OrbitPoint(rx,ry,end);
                using(var tint=new LinearGradientBrush(p,q,Alpha(light,0),Alpha(light,0))) {
                    tint.InterpolationColors=new ColorBlend {
                        Positions=new[]{0f,.35f,.75f,.89f,1f},
                        Colors=new[]{Alpha(light,0),Alpha(light,.20f*depth),Alpha(light,.91f*depth),
                            Alpha(light,.69f*depth),Alpha(light,0)}
                    };
                    using(var flare=new Pen(tint,2.7f) { StartCap=LineCap.Round,EndCap=LineCap.Round })
                        g.DrawArc(flare,ring,visibleStart,visibleEnd-visibleStart);
                }
            }
            g.Restore(state);
        }
        static PointF OrbitPoint(float rx,float ry,float degrees) {
            double angle=degrees*Math.PI/180;
            return new PointF(rx*(float)Math.Cos(angle),ry*(float)Math.Sin(angle));
        }
        void DrawBubbles(Graphics g) {
            float t=Fraction(burst.ElapsedMilliseconds/(float)BurstMs);
            float fade=(1-t)*(1-t);
            using(var edge=new Pen(Color.FromArgb((int)(205*fade),shelf.Ice),1.2f))
            using(var fill=new SolidBrush(Color.FromArgb((int)(86*fade),shelf.Ice))) {
                for(int i=0;i<17;i++) {
                    float x=face.Left+(i+.5f)*face.Width/17+(i%5-2)*6*t;
                    float y=Center(face).Y+(i%2==0?-1:1)*(3+t*face.Height*(.31f+.04f*(i%4)));
                    float r=(2.4f+i%5*.88f)*(1+.55f*t);
                    g.FillEllipse(fill,x-r,y-r,r*2,r*2); g.DrawEllipse(edge,x-r,y-r,r*2,r*2);
                }
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { frames.Dispose(); anchorHelp.Dispose(); if(layer!=null) layer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
