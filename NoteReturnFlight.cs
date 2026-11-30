using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

sealed partial class Shelf
{
    sealed class NoteReturnFlight : Form
    {
        const float CollapseMs=260, TravelMs=460, TrailMs=210;
        readonly Shelf shelf;
        readonly Bitmap card;
        readonly PointF source,target;
        readonly Rectangle sourceBounds;
        readonly float zoom;
        readonly Color accent;
        readonly CapsuleLayer collapseLayer,flightLayer;
        readonly PointF[] spine=new PointF[22];
        readonly Timer frames=new Timer { Interval=15 };
        readonly Stopwatch clock=new Stopwatch();
        Action<bool> finished;
        Action releaseSpace,handoff;
        bool fineTimer,launched;
        public string EntryId { get; private set; }
        public bool HandoffReady { get; private set; }

        public NoteReturnFlight(Shelf shelf,string id,Bitmap card,Rectangle bounds,Point end,float zoom,Color accent) {
            this.shelf=shelf; this.card=card; this.zoom=zoom; this.accent=accent;
            EntryId=id; sourceBounds=bounds;
            source=new PointF(bounds.Left+bounds.Width*.5f,bounds.Top+bounds.Height*.5f);
            target=end;
            Text="Orbit 条目回收"; FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            int padding=(int)Math.Ceiling(30*zoom);
            ClientSize=new Size(card.Width+2*padding,card.Height+2*padding);
            Location=new Point(bounds.Left-padding,bounds.Top-padding);
            collapseLayer=new CapsuleLayer(ClientSize);
            flightLayer=new CapsuleLayer(new Size((int)Math.Ceiling(320*zoom),(int)Math.Ceiling(280*zoom)));
            frames.Tick+=delegate { RenderFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=Layered|0x080000a0; return p; }
        }
        protected override void WndProc(ref Message message) {
            if(message.Msg==0x000f) { ValidateRect(Handle,IntPtr.Zero); return; }
            if(message.Msg==0x0084) { message.Result=new IntPtr(-1); return; }
            base.WndProc(ref message);
        }
        public void Start(Action<bool> finish,Action release,Action next) {
            finished=finish; releaseSpace=release; handoff=next;
            if(!collapseLayer.Available || !flightLayer.Available) { Complete(false); return; }
            RenderFrame();
            if(IsDisposed) return;
            Show();
            clock.Start();
            fineTimer=timeBeginPeriod(1)==0;
            frames.Start();
        }
        public void Cancel() { Complete(false); }
        PointF Position(float progress) {
            float t=Smooth(Fraction(progress));
            return new PointF(Mix(source.X,target.X,t),Mix(source.Y,target.Y,t)-
                (float)Math.Sin(t*Math.PI)*Math.Min(42*zoom,Math.Abs(source.Y-target.Y)*.23f));
        }
        void RenderFrame() {
            if(!shelf.ready || shelf.shuttingDown) { Complete(false); return; }
            float ms=(float)clock.Elapsed.TotalMilliseconds;
            bool presented;
            if(ms<CollapseMs) presented=PaintCollapse(ms);
            else {
                if(!launched) {
                    launched=true;
                    ClientSize=new Size((int)Math.Ceiling(320*zoom),(int)Math.Ceiling(280*zoom));
                }
                presented=PaintFlight(ms-CollapseMs);
            }
            // Let the next card lift off during the current meteor's final approach.
            if(!HandoffReady && ms>=CollapseMs+TravelMs*.64f) {
                HandoffReady=true;
                var next=handoff; handoff=null;
                if(next!=null) next();
            }
            // Keep the empty slot stable until the meteor is approaching the header.
            if(ms>=CollapseMs+TravelMs*.80f) ReleaseSpace();
            if(!presented || ms>=CollapseMs+TravelMs) Complete(presented);
        }
        bool PaintCollapse(float ms) {
            float phase=Fraction(ms/CollapseMs),ease=Smooth(phase);
            var g=collapseLayer.Graphics;
            g.ResetTransform(); g.ResetClip(); g.Clear(Color.Transparent);
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            float width=Mix(card.Width,3*zoom,ease),height=Mix(card.Height,3*zoom,ease);
            var center=new PointF(ClientSize.Width*.5f,ClientSize.Height*.5f);
            float opacity=1-Smooth(Fraction(phase/.79f));
            if(opacity>0) using(var attrs=new ImageAttributes()) {
                attrs.SetColorMatrix(new ColorMatrix { Matrix33=opacity });
                g.DrawImage(card,new[]{new PointF(center.X-width/2,center.Y-height/2),
                    new PointF(center.X+width/2,center.Y-height/2),new PointF(center.X-width/2,center.Y+height/2)},
                    new RectangleF(0,0,card.Width,card.Height),GraphicsUnit.Pixel,attrs);
            }
            SatelliteLook.Setup(g,zoom);
            var local=new PointF(center.X/zoom,center.Y/zoom);
            float star=Smooth(Fraction((phase-.12f)/.7f));
            PaintNoteFlightStar(g,local,accent,Mix(12,19,star),star,ms*.028f);
            return collapseLayer.Present(Handle,new Point(sourceBounds.Left-(int)Math.Ceiling(30*zoom),
                sourceBounds.Top-(int)Math.Ceiling(30*zoom)));
        }
        bool PaintFlight(float ms) {
            float progress=Fraction(ms/TravelMs);
            var point=Position(progress);
            var origin=new Point((int)Math.Round(point.X-278*zoom),(int)Math.Round(point.Y-38*zoom));
            var g=flightLayer.Graphics;
            g.ResetTransform(); g.ResetClip(); g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            var center=new PointF((point.X-origin.X)/zoom,(point.Y-origin.Y)/zoom);
            const int samples=22;
            float distance=(float)Math.Sqrt((target.X-source.X)*(target.X-source.X)+(target.Y-source.Y)*(target.Y-source.Y))/zoom;
            float history=Math.Min(TrailMs/TravelMs,180/(distance*1.55f+85));
            for(int i=0;i<samples;i++) {
                float then=Math.Max(0,progress-history*i/(samples-1));
                var past=Position(then);
                spine[i]=new PointF(center.X+(past.X-point.X)/zoom,center.Y+(past.Y-point.Y)/zoom);
            }
            float dx=spine[samples-1].X-spine[0].X,dy=spine[samples-1].Y-spine[0].Y;
            float length=(float)Math.Sqrt(dx*dx+dy*dy);
            float wake=Smooth(Fraction(progress/.08f))*(1-Smooth(Fraction((progress-.93f)/.07f)));
            if(length>1 && wake>0) {
                float nx=-dy/length,ny=dx/length;
                SatelliteFlight.PaintStreak(g,spine,nx,ny,15,Alpha(accent,.07f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,8,Alpha(accent,.16f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,3.5f,Alpha(accent,.66f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,1.1f,Alpha(accent,wake));
            }
            float size=Mix(18,9.5f,Smooth(progress));
            PaintNoteFlightStar(g,center,accent,size,1,ms*.032f);
            return flightLayer.Present(Handle,origin);
        }
        void ReleaseSpace() {
            var release=releaseSpace; releaseSpace=null;
            if(release!=null) release();
        }
        void Complete(bool reached) {
            frames.Stop();
            ReleaseSpace();
            var callback=finished;
            finished=null;
            Dispose();
            if(callback!=null) callback(reached);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                frames.Dispose();
                if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
                collapseLayer.Dispose(); flightLayer.Dispose(); card.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    sealed class NoteRestoreFlight : Form
    {
        const float TravelMs=400, MaterializeMs=200, TrailMs=190;
        const int Samples=22;
        readonly Shelf shelf;
        readonly PointF source,target;
        readonly Rectangle targetBounds;
        readonly float zoom;
        readonly Color accent,surface;
        readonly CapsuleLayer layer;
        readonly PointF[] spine=new PointF[Samples];
        readonly Timer frames;
        readonly Stopwatch clock=new Stopwatch();
        Action finished,makeRoom;
        bool fineTimer,roomOpened;
        public string EntryId { get; private set; }

        public NoteRestoreFlight(Shelf shelf,string id,Point start,Rectangle endBounds,float zoom,Color accent,Color surface) {
            this.shelf=shelf; EntryId=id; source=start; targetBounds=endBounds;
            target=new PointF(endBounds.Left+endBounds.Width*.5f,endBounds.Top+endBounds.Height*.5f);
            this.zoom=zoom; this.accent=accent; this.surface=surface;
            Text="Orbit 条目恢复"; FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true;
            StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
            int pad=(int)Math.Ceiling(24*zoom);
            ClientSize=new Size(Math.Max((int)Math.Ceiling(260*zoom),endBounds.Width+2*pad),
                Math.Max((int)Math.Ceiling(220*zoom),endBounds.Height+2*pad));
            layer=new CapsuleLayer(ClientSize);
            frames=new Timer { Interval=shelf.lowMemory?24:15 };
            frames.Tick+=delegate { RenderFrame(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p=base.CreateParams; p.ExStyle|=Layered|0x080000a0; return p; }
        }
        protected override void WndProc(ref Message message) {
            if(message.Msg==0x000f) { ValidateRect(Handle,IntPtr.Zero); return; }
            if(message.Msg==0x0084) { message.Result=new IntPtr(-1); return; }
            base.WndProc(ref message);
        }
        public void Start(Action openSpace,Action finish) {
            makeRoom=openSpace; finished=finish;
            if(!layer.Available) { Complete(); return; }
            RenderFrame();
            if(IsDisposed) return;
            Show();
            clock.Start();
            if(!shelf.lowMemory) fineTimer=timeBeginPeriod(1)==0;
            frames.Start();
        }
        public void Cancel() { Complete(); }
        PointF Position(float progress) {
            float t=Smooth(Fraction(progress));
            return new PointF(Mix(source.X,target.X,t),Mix(source.Y,target.Y,t)-
                (float)Math.Sin(t*Math.PI)*Math.Min(38*zoom,Math.Abs(source.Y-target.Y)*.20f));
        }
        void OpenSpace() {
            if(roomOpened) return;
            roomOpened=true;
            var action=makeRoom; makeRoom=null;
            if(action!=null) action();
        }
        void RenderFrame() {
            if(!shelf.ready || shelf.shuttingDown) { Complete(); return; }
            float ms=(float)clock.Elapsed.TotalMilliseconds;
            // Open the target slot early so lower entries glide aside before landing.
            if(ms>=TravelMs*.18f) OpenSpace();
            bool presented=ms<TravelMs?PaintFlight(ms):PaintMaterialize(ms-TravelMs);
            if(!presented || ms>=TravelMs+MaterializeMs) Complete();
        }
        bool PaintFlight(float ms) {
            float progress=Fraction(ms/TravelMs);
            var point=Position(progress);
            float distance=(float)Math.Sqrt((target.X-source.X)*(target.X-source.X)+(target.Y-source.Y)*(target.Y-source.Y))/zoom;
            float history=Math.Min(TrailMs/TravelMs,170/(distance*1.55f+85));
            var tail=Position(Math.Max(0,progress-history));
            var origin=new Point((int)Math.Round((point.X+tail.X)*.5f-ClientSize.Width*.5f),
                (int)Math.Round((point.Y+tail.Y)*.5f-ClientSize.Height*.5f));
            var g=layer.Graphics;
            g.ResetTransform(); g.ResetClip(); g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            var center=new PointF((point.X-origin.X)/zoom,(point.Y-origin.Y)/zoom);
            for(int i=0;i<Samples;i++) {
                float then=Math.Max(0,progress-history*i/(Samples-1));
                var past=Position(then);
                spine[i]=new PointF(center.X+(past.X-point.X)/zoom,center.Y+(past.Y-point.Y)/zoom);
            }
            float dx=spine[Samples-1].X-spine[0].X,dy=spine[Samples-1].Y-spine[0].Y;
            float length=(float)Math.Sqrt(dx*dx+dy*dy);
            float wake=Smooth(Fraction(progress/.10f))*(1-Smooth(Fraction((progress-.92f)/.08f)));
            if(length>1 && wake>0) {
                float nx=-dy/length,ny=dx/length;
                SatelliteFlight.PaintStreak(g,spine,nx,ny,14,Alpha(accent,.07f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,7.5f,Alpha(accent,.16f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,3.4f,Alpha(accent,.66f*wake));
                SatelliteFlight.PaintStreak(g,spine,nx,ny,1.1f,Alpha(accent,wake));
            }
            float size=Mix(9.5f,18,Smooth(progress));
            PaintNoteFlightStar(g,center,accent,size,1,ms*.032f);
            return layer.Present(Handle,origin);
        }
        bool PaintMaterialize(float ms) {
            float phase=Fraction(ms/MaterializeMs),ease=Smooth(phase);
            var origin=new Point((int)Math.Round(target.X-ClientSize.Width*.5f),
                (int)Math.Round(target.Y-ClientSize.Height*.5f));
            var g=layer.Graphics;
            g.ResetTransform(); g.ResetClip(); g.Clear(Color.Transparent);
            SatelliteLook.Setup(g,zoom);
            var center=new PointF((target.X-origin.X)/zoom,(target.Y-origin.Y)/zoom);
            float width=Mix(6,targetBounds.Width/zoom,ease);
            float height=Mix(6,targetBounds.Height/zoom,ease);
            float cardAlpha=Smooth(Fraction(phase/.72f))*(1-Smooth(Fraction((phase-.84f)/.16f))*.12f);
            if(width>2 && height>2 && cardAlpha>0) {
                var box=new RectangleF(center.X-width*.5f,center.Y-height*.5f,width,height);
                float radius=Math.Min(7,Math.Min(width,height)*.45f);
                using(var path=Rounded(box,radius))
                using(var fill=new SolidBrush(Alpha(surface,.96f*cardAlpha)))
                using(var border=new Pen(Alpha(accent,.78f*cardAlpha),1.25f)) {
                    g.FillPath(fill,path);
                    g.DrawPath(border,path);
                }
            }
            float starAlpha=1-Smooth(Fraction((phase-.18f)/.75f));
            if(starAlpha>.01f)
                PaintNoteFlightStar(g,center,accent,Mix(18,12,phase),starAlpha,(TravelMs+ms)*.032f);
            return layer.Present(Handle,origin);
        }
        void Complete() {
            frames.Stop();
            OpenSpace();
            var callback=finished; finished=null;
            Dispose();
            if(callback!=null) callback();
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                frames.Dispose();
                if(fineTimer) { timeEndPeriod(1); fineTimer=false; }
                layer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    static GraphicsPath SlenderStar(PointF center,float rx,float ry,float waist) {
        var p=new GraphicsPath();
        float x=center.X,y=center.Y,kx=waist*.32f,ky=waist*.32f;
        p.AddBezier(x,y-ry,x+kx,y-waist,x+waist,y-ky,x+rx,y);
        p.AddBezier(x+rx,y,x+waist,y+ky,x+kx,y+waist,x,y+ry);
        p.AddBezier(x,y+ry,x-kx,y+waist,x-waist,y+ky,x-rx,y);
        p.AddBezier(x-rx,y,x-waist,y-ky,x-kx,y-waist,x,y-ry);
        p.CloseFigure();
        return p;
    }
    static void PaintNoteFlightStar(Graphics g,PointF center,Color accent,float reach,float opacity,float phase) {
        if(opacity<=.01f || reach<=1) return;
        float twinkle=.84f+.16f*(float)Math.Sin(phase);
        float haloRadius=reach*1.65f;
        using(var halo=new GraphicsPath()) {
            halo.AddEllipse(center.X-haloRadius,center.Y-haloRadius,haloRadius*2,haloRadius*2);
            using(var glow=new PathGradientBrush(halo) {
                CenterColor=Alpha(accent,.34f*opacity*twinkle),
                SurroundColors=new[]{Alpha(accent,0)}
            }) g.FillPath(glow,halo);
        }
        Color luminous=NoteTint(accent,Color.White,.36f);
        Color glintColor=NoteTint(accent,Color.White,.54f);
        var state=g.Save();
        g.TranslateTransform(center.X,center.Y);
        g.RotateTransform(45);
        float diag=reach*.46f*twinkle;
        using(var sub=SlenderStar(PointF.Empty,diag,diag,diag*.20f))
        using(var subFill=new PathGradientBrush(sub) {
            CenterPoint=PointF.Empty,
            CenterColor=Alpha(luminous,.48f*opacity),
            SurroundColors=new[]{Alpha(accent,0)}
        }) g.FillPath(subFill,sub);
        g.Restore(state);

        float across=reach*.82f;
        using(var star=SlenderStar(center,across,reach,reach*.22f))
        using(var fill=new PathGradientBrush(star) {
            CenterPoint=center,
            CenterColor=Alpha(luminous,.76f*opacity),
            SurroundColors=new[]{Alpha(accent,.06f*opacity)}
        })
        using(var rim=new Pen(Alpha(NoteTint(accent,Color.White,.24f),.42f*opacity),.75f)) {
            g.FillPath(fill,star);
            g.DrawPath(rim,star);
        }
        float rayV=reach*.92f*twinkle, rayH=across*.92f*twinkle;
        using(var beamV=new LinearGradientBrush(new PointF(center.X,center.Y-rayV),new PointF(center.X,center.Y+rayV),
            Color.Transparent,Color.Transparent))
        using(var beamH=new LinearGradientBrush(new PointF(center.X-rayH,center.Y),new PointF(center.X+rayH,center.Y),
            Color.Transparent,Color.Transparent)) {
            var blend=new ColorBlend {
                Positions=new[]{0f,.5f,1f},
                Colors=new[]{Alpha(accent,0),Alpha(glintColor,.66f*opacity),Alpha(accent,0)}
            };
            beamV.InterpolationColors=blend;
            beamH.InterpolationColors=blend;
            using(var penV=new Pen(beamV,.9f)) g.DrawLine(penV,center.X,center.Y-rayV,center.X,center.Y+rayV);
            using(var penH=new Pen(beamH,.9f)) g.DrawLine(penH,center.X-rayH,center.Y,center.X+rayH,center.Y);
        }
        float core=Math.Max(1.5f,reach*.15f);
        using(var coreBrush=new SolidBrush(Alpha(glintColor,.80f*opacity)))
            g.FillEllipse(coreBrush,center.X-core,center.Y-core,core*2,core*2);
    }
}
