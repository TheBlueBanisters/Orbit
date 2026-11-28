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
            SatelliteReceiver.PaintImpact(g,local,accent,Math.Min(115,ms),star,18,.14f);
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
            var spine=new PointF[samples];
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
            float size=Mix(18,8,Smooth(progress));
            SatelliteReceiver.PaintImpact(g,center,accent,105,1,size,.14f);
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
}
